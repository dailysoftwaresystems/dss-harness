using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Text;
using DssHarness.Core.Walks;

namespace DssHarness.Core.Schemas;

/// <summary>
/// The one validator of a workflow's schemas and of the answers held to them: a small subset of JSON Schema,
/// written here rather than taken from a library so that every refusal is a short JSON path a model can act on.
/// </summary>
/// <remarks>
/// <para>
/// What a schema may say: <c>type</c> (object, array, string, integer, number, boolean, null, or one of those
/// with null as <c>["t","null"]</c>; an integer is any number with no fraction, <c>7.0</c> among them),
/// <c>properties</c> and <c>required</c>, <c>additionalProperties: false</c> - which every object holds -
/// <c>items</c>, a scalar <c>enum</c> and <c>const</c>, <c>anyOf</c>, a local non-recursive <c>$ref</c> to one of
/// the <c>$defs</c> the root holds, <c>description</c>, <c>title</c> and <c>default</c>, <c>minItems</c> and
/// <c>maxItems</c>, <c>minimum</c> and <c>maximum</c> - each a JSON number, held exactly however it is written - the three <c>format</c>s that are checked (RFC 3339's date-time and full-date, and a uuid written
/// in its hyphenated form) and an ECMA-262 <c>pattern</c> - written as .NET's, matched in time linear in the text it
/// reads (<see cref="LinearRegex"/>), and refused where .NET would read it otherwise or that matcher lacks what it
/// holds, and <c>cites</c> of an integer: the number of a tool call the agent made, of the kind it names, which stands in
/// the output kept as what the harness recorded of the call (<see cref="Agents.AgentCitations"/>), so a reader of the output
/// reads an object there (<see cref="CitedCall"/>) and a client is sent the integer alone. Anything else is refused where the definition is checked, naming the place
/// in the schema that says it. Each key is said of its own type alone - <c>properties</c>, <c>required</c> and
/// <c>additionalProperties</c> of an object, <c>items</c> and the bounds of an array, <c>minimum</c> and <c>maximum</c>
/// of an integer or a number, <c>format</c> and <c>pattern</c> of a string - so a schema that names properties says an object, and closes it. A <c>$ref</c>
/// stands alone, beside nothing but words that say nothing of a document - and, at the root, the
/// definitions it names - since the drafts disagree on whether what is said beside one is read at all.
/// </para>
/// <para>
/// A <c>$ref</c> may also name a definition of a schema file beside the one holding it -
/// <c>plan.schema.json#/$defs/workItem</c>, one file name and one definition of it. Such a definition is shared:
/// it is taken into the schema's own <c>$defs</c>, and the reference is made the local one, wherever the schema is
/// read with the files beside it (<see cref="Shared"/>) - so the work items of a plan, a self-audit and a
/// diagnosis are one definition, held once, beside the schemas that share it. A shared reference the files beside
/// the schema do not answer is left naming the file it names - one a taken definition holds to its own file's
/// definitions is written so too, never left local to name a definition of the schema's own - and the subset check
/// refuses it as it refuses a local one that names nothing. Every reader of a schema's text reads it by the one
/// reading (<see cref="Whole"/>).
/// </para>
/// <para>
/// The same class answers whether a document answers a schema, and its problems name the document's own path -
/// <c>$.output.findings[2].severity: "urgent" is not one of ...</c>, a name no identifier spells written
/// <c>$["a.b"]</c> - for a person, and for a model asked to repair its answer. Every key a schema says holds at
/// once: <c>anyOf</c> is answered by any one of its shapes, and what is said beside it is checked all the same. A
/// schema that says what the subset does not is never walked: the document check refuses it as its caller's
/// defect. Both checks are pure, over the nodes as they were parsed, and each reads a definition once however
/// many references reach it.
/// </para>
/// <para>
/// A schema and a document nest as deep as they are written, and are read so: every walk here goes down on a stack of its
/// own (<see cref="Frame{T}"/>, <see cref="JsonWalk"/>), never the thread's, and a place's path is spelt only where a
/// problem names it (<see cref="JsonPlace"/>), so neither a deep schema nor a deep answer is refused, or ends the
/// process, for its depth.
/// </para>
/// </remarks>
public static class JsonSchemaSubset
{
    /// <summary>The types a schema may name.</summary>
    private static readonly IReadOnlyList<string> Types = ["object", "array", "string", "integer", "number", "boolean", "null"];

    /// <summary>The formats that are checked; every other is refused where the schema is.</summary>
    private static readonly IReadOnlyList<string> Formats = ["date-time", "date", "uuid"];

    /// <summary>The keys that say an object's properties.</summary>
    private static readonly IReadOnlyList<string> ObjectKeys = ["properties", "required", "additionalProperties"];

    /// <summary>The keys that bound an array's length.</summary>
    private static readonly IReadOnlyList<string> Bounds = ["minItems", "maxItems"];

    /// <summary>The key that says an integer is the number of a tool call the agent made, by the kind of call it is.</summary>
    public const string Cites = "cites";

    /// <summary>The kinds of call an integer may cite: any that is numbered, one that looked for something or read it, one that measured.</summary>
    public static IReadOnlyList<string> CitedKinds { get; } = ["call", "search", "measure"];

    /// <summary>The members of a cited call as the output kept holds it: its number, its tool, what it asked and what it found.</summary>
    public static (string Call, string Tool, string Asked, string Found) CitedMembers { get; } = ("call", "tool", "asked", "found");

    /// <summary>What an integer that cites a call is typed by where the output kept is read.</summary>
    private static readonly JsonObject CitedCall = new()
    {
        ["type"] = "object",
        ["additionalProperties"] = false,
        ["required"] = new JsonArray(CitedMembers.Call, CitedMembers.Tool, CitedMembers.Asked, CitedMembers.Found),
        ["properties"] = new JsonObject
        {
            [CitedMembers.Call] = new JsonObject { ["type"] = "integer" },
            [CitedMembers.Tool] = new JsonObject { ["type"] = "string" },
            [CitedMembers.Asked] = new JsonObject { ["type"] = "string" },
            [CitedMembers.Found] = new JsonObject { ["type"] = "string" },
        },
    };

    /// <summary>The keys that bound a number's value: an integer's or any number's.</summary>
    private static readonly IReadOnlyList<string> ValueBounds = ["minimum", "maximum"];

    /// <summary>How many places a long's digits reach, as a whole number is written (<see cref="Signed"/>): the furthest the point of a number <see cref="WholeValue"/> reads stands.</summary>
    private static readonly (int Sign, string Digits) LongPlaces = (1, long.MaxValue.ToString(CultureInfo.InvariantCulture).Length.ToString(CultureInfo.InvariantCulture));

    /// <summary>
    /// What a <c>$ref</c> stands beside: words that say nothing of a document, and the definitions, which only the
    /// root holds.
    /// </summary>
    private static readonly IReadOnlyList<string> BesideAReference = ["description", "title", "default", "$defs"];

    /// <summary>How a <c>$ref</c> names a definition: the name follows, and the root's <c>$defs</c> holds it.</summary>
    private const string Definitions = "#/$defs/";

    /// <summary>
    /// How a value or a name is written into a problem: as JSON, escaping only what JSON itself must, so a model
    /// reads <c>"café"</c> as it wrote it. Nothing here is ever emitted into a web page.
    /// </summary>
    private static readonly JsonSerializerOptions Written = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>
    /// Why <paramref name="schema"/> is not a schema this engine reads, or nothing where it is: a key the subset
    /// does not take, a value of the wrong shape, an object without its <c>additionalProperties: false</c>, a
    /// <c>$ref</c> that points nowhere or into itself. Each problem names the place in the schema that says it,
    /// as a JSON path from the schema's root, and is said once: a definition's own problems are named where it is
    /// defined, however many references reach it.
    /// </summary>
    /// <param name="schema">A schema, as a file parsed it.</param>
    public static IReadOnlyList<string> SubsetProblems(JsonNode schema)
    {
        ArgumentNullException.ThrowIfNull(schema);

        var problems = new List<string>();
        var references = new List<Reference>();

        Walk(schema, JsonPlace.Root, schema, null, problems, references).Run();
        problems.AddRange(Recursions(references));

        return problems;
    }

    /// <summary>
    /// Why <paramref name="text"/>, a schema as its file holds it, is not a schema this engine reads, or nothing where it
    /// is, as the one reading of a schema's text (<see cref="Whole"/>) says it: text that is not JSON, JSON that is no
    /// object, or what <see cref="SubsetProblems"/> says of the object, its shared definitions taken in where the files
    /// beside it are read. The one check of a schema's text, made where a workflow is checked - so a run never starts
    /// over a schema no answer could be held to - and again before a step's client is taken, for the file can change
    /// between.
    /// </summary>
    /// <param name="text">The schema's text.</param>
    /// <param name="neighbours">
    /// The parsed root of the schema file a shared reference names, or <see langword="null"/> where none is read beside
    /// the schema; null where the files beside it are not read at all, and a shared reference stands refused.
    /// </param>
    public static IReadOnlyList<string> TextProblems(string text, Func<string, JsonObject?>? neighbours = null)
        => Whole(text, neighbours).Problems;

    /// <summary>
    /// A schema's text read as the engine reads it - the one reading of a schema's text, which the check of a
    /// workflow's files, the typing of a path by a step's schema and a step's own reading of its schema at a run each
    /// ask, so none of them parses or judges a schema's text another way: parsed; the definitions its references share
    /// with the schema files beside it taken in where those files are read (<see cref="Shared"/>); and held to the
    /// subset (<see cref="SubsetProblems"/>). Text that is not JSON, and JSON that is no object, is said at the root as
    /// the subset says a place that holds no schema, and read no further.
    /// </summary>
    /// <param name="text">The schema's text, as its file holds it.</param>
    /// <param name="neighbours">
    /// The parsed root of the schema file a shared reference names, or <see langword="null"/> where none is read beside
    /// the schema; null where the files beside it are not read at all, and a shared reference stands refused.
    /// </param>
    public static WholeSchema Whole(string text, Func<string, JsonObject?>? neighbours = null)
    {
        ArgumentNullException.ThrowIfNull(text);

        JsonNode? parsed;

        try
        {
            parsed = JsonDepth.ParseNode(text);
        }
        catch (JsonNameTwiceException ex)
        {
            return new WholeSchema(null, TookIn: false, [$"$: {ex.Message}"]);
        }
        catch (JsonException ex)
        {
            return new WholeSchema(null, TookIn: false, [$"$: is not JSON ({ex.Message})"]);
        }

        // JSON's null parses to no node at all, and is no schema as any other value that is not an object is not.
        if (parsed is not JsonObject schema)
        {
            return new WholeSchema(null, TookIn: false, [NoObject("$")]);
        }

        var whole = neighbours is null ? schema : Shared(schema, neighbours);

        return new WholeSchema(whole, TookIn: !JsonWalk.Same(schema, whole), SubsetProblems(whole));
    }

    /// <summary>A schema's text as the engine reads it (<see cref="Whole"/>).</summary>
    /// <param name="Schema">
    /// The schema, its shared definitions taken in where any were - whether or not it is one the subset reads; null where
    /// the text is not JSON or no object, and there is no schema to read.
    /// </param>
    /// <param name="TookIn">
    /// Whether its references took a definition in from a schema file beside it, so the schema read is no longer the
    /// file's text as it was written.
    /// </param>
    /// <param name="Problems">Why it is not a schema the engine reads, each naming its place from the schema's root; none where it is one.</param>
    public sealed record WholeSchema(JsonObject? Schema, bool TookIn, IReadOnlyList<string> Problems);

    /// <summary>What is said of a place in a schema that holds something other than a JSON object.</summary>
    /// <param name="at">The place, as a JSON path from the schema's root.</param>
    private static string NoObject(string at) => $"{at}: a schema is a JSON object";

    /// <summary>
    /// Why <paramref name="document"/> does not answer <paramref name="schema"/>, or nothing where it does: a
    /// value of the wrong type, a required property missing, a property the schema says nothing of, a scalar no
    /// <c>enum</c> holds, a format or a pattern unmet. Each problem names the document's own path, so a model
    /// asked to repair its answer is told exactly where it broke.
    /// </summary>
    /// <param name="schema">The schema to answer, free of subset problems.</param>
    /// <param name="document">The answer to check; JSON null is a null document.</param>
    /// <exception cref="ArgumentException">
    /// <paramref name="schema"/> has subset problems: no document is held to a schema this engine does not read,
    /// and a caller that asks has skipped <see cref="SubsetProblems"/> where the schema was loaded.
    /// </exception>
    public static IReadOnlyList<string> Problems(JsonNode schema, JsonNode? document) => Problems(schema, document, "$");

    /// <summary>
    /// Why <paramref name="document"/> does not answer <paramref name="schema"/>, as <see cref="Problems(JsonNode, JsonNode?)"/>
    /// says it, each path named from <paramref name="at"/>: where the document stands in a larger one -
    /// <c>$.output</c> for the output an answer's envelope holds.
    /// </summary>
    /// <param name="schema">The schema to answer, free of subset problems.</param>
    /// <param name="document">The answer to check; JSON null is a null document.</param>
    /// <param name="at">The document's own path, from the root of what holds it.</param>
    /// <exception cref="ArgumentException"><paramref name="schema"/> has subset problems.</exception>
    public static IReadOnlyList<string> Problems(JsonNode schema, JsonNode? document, string at)
        => [.. PlacedProblems(schema, document, at).Select(problem => problem.Text)];

    /// <summary>
    /// Why <paramref name="document"/> does not answer <paramref name="schema"/>, as <see cref="Problems(JsonNode, JsonNode?, string)"/>
    /// says it, each problem with the place in the document it is of: what a reader that meets the same place by another
    /// road - a count's own bound (<see cref="Orchestration.ClosureCounts"/>) - tells it by, never by the words.
    /// </summary>
    /// <param name="schema">The schema to answer, free of subset problems.</param>
    /// <param name="document">The answer to check; JSON null is a null document.</param>
    /// <param name="at">The document's own path, from the root of what holds it.</param>
    /// <exception cref="ArgumentException"><paramref name="schema"/> has subset problems.</exception>
    public static IReadOnlyList<JsonSchemaProblem> PlacedProblems(JsonNode schema, JsonNode? document, string at = "$")
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentException.ThrowIfNullOrEmpty(at);

        var subset = SubsetProblems(schema);

        if (subset.Count > 0)
        {
            throw new ArgumentException(
                $"The schema is not one this engine reads, so no document is held to it: {string.Join("; ", subset)}.",
                nameof(schema));
        }

        var root = (JsonObject)schema;
        var check = new DocumentCheck(root, at);

        return InWords(Check(root, document, JsonPlace.Root, check).Run(), check).Run();
    }

    /// <summary>
    /// <paramref name="document"/> with each text an <c>enum</c> or a <c>const</c> of <paramref name="schema"/> holds in
    /// another case spelled as the schema spells it - where exactly one of its values matches it so - and every other
    /// value as it is: a model held to a schema may answer a value in another case (the Claude API's structured outputs
    /// say so), which reads as the value it names. Under an <c>anyOf</c>, the first shape the spelled document answers
    /// spells it. The document is never changed: what comes back is a copy.
    /// </summary>
    /// <param name="schema">The schema the document is held to, free of subset problems.</param>
    /// <param name="document">The document; JSON null is a null document.</param>
    /// <exception cref="ArgumentException"><paramref name="schema"/> has subset problems.</exception>
    public static JsonNode? Respelled(JsonNode schema, JsonNode? document)
    {
        ArgumentNullException.ThrowIfNull(schema);

        var subset = SubsetProblems(schema);

        if (subset.Count > 0)
        {
            throw new ArgumentException($"The schema is not one this engine reads, so no document is spelled by it: {string.Join("; ", subset)}.", nameof(schema));
        }

        var root = (JsonObject)schema;

        return Respell(root, JsonWalk.Copy(document), new DocumentCheck(root, "$")).Run();
    }

    /// <summary>The definition of <paramref name="root"/> the local <paramref name="reference"/> names, in a schema free of subset problems.</summary>
    /// <param name="root">The schema's root.</param>
    /// <param name="reference">The reference, as the schema writes it.</param>
    internal static JsonObject DefinitionOf(JsonObject root, string reference) => (JsonObject)root["$defs"]![reference[Definitions.Length..]]!;

    /// <summary>
    /// Every schema <paramref name="schema"/> holds, itself first: each of its properties', its items', each shape of its
    /// <c>anyOf</c> and each of its definitions, and every one each of those holds - the places a copy of the schema sent
    /// to a reader that takes less than the subset is changed at.
    /// </summary>
    /// <param name="schema">A schema free of subset problems.</param>
    public static IEnumerable<JsonObject> SchemasIn(JsonObject schema)
    {
        ArgumentNullException.ThrowIfNull(schema);

        var left = new Stack<JsonObject>([schema]);

        while (left.TryPop(out var each))
        {
            yield return each;

            IEnumerable<JsonNode?> held =
            [
                .. (each["properties"] as JsonObject)?.Select(property => property.Value) ?? [],
                each["items"],
                .. each["anyOf"] as JsonArray ?? [],
                .. (each["$defs"] as JsonObject)?.Select(definition => definition.Value) ?? [],
            ];

            foreach (var inner in held.OfType<JsonObject>().Reverse())
            {
                left.Push(inner);
            }
        }
    }

    /// <summary>
    /// The schema with the definitions its references share with the schema files beside it taken in: each
    /// <c>$ref</c> that names a definition of another schema file - <c>plan.schema.json#/$defs/workItem</c>, the
    /// file beside this schema's own - and each definition those reach, in the files they come from, is copied into
    /// the schema's own <c>$defs</c> and the reference is made the local one, so schemas that share a definition
    /// hold it once, between them. A reference that names nothing the files beside the schema answer - a file not
    /// there, a definition it does not hold, or a name this schema holds already, said otherwise, or took from another
    /// file - is left naming the file it names, for <see cref="SubsetProblems"/> to refuse: a reference a taken
    /// definition holds to a definition of its own file, written there as a local one (<c>#/$defs/closureClass</c>), is
    /// written naming that file (<c>plan.schema.json#/$defs/closureClass</c>), so it is never left to bind to a
    /// definition of this schema that only shares its name. A schema whose own <c>$defs</c> is no mapping takes nothing
    /// in: its definitions and its shared references stand as they are written, for the subset check to refuse both.
    /// The schema given is never changed: what comes back is a copy.
    /// </summary>
    /// <param name="schema">A schema's root, as its file holds it.</param>
    /// <param name="neighbours">
    /// The parsed root of the schema file a reference names, or <see langword="null"/> where none is read beside
    /// the schema - missing, unreadable, or no JSON object. Where the files sit is the caller's to know; this, the
    /// one rule of sharing a definition, stays here.
    /// </param>
    public static JsonObject Shared(JsonObject schema, Func<string, JsonObject?> neighbours)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(neighbours);

        var whole = (JsonObject)JsonWalk.Copy(schema)!;
        var sharing = References(whole).Where(reference => reference.File is not null).ToList();

        // Definitions that are no mapping are never replaced by one the file did not write: they are left for the
        // subset check to refuse, and with them every shared reference, which nothing could be taken in for.
        if (sharing.Count == 0 || (whole.ContainsKey("$defs") && whole["$defs"] is not JsonObject))
        {
            return whole;
        }

        var definitions = whole["$defs"] as JsonObject ?? new JsonObject();
        whole["$defs"] = definitions;

        // Each name taken, with the file it was taken from: a name the schema already holds is answered only where
        // what it holds is the definition the file names - the very one, taken from that file, or its equal.
        var taken = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var (holder, file, name) in sharing)
        {
            if (Take(file!, name).Run() is { } local)
            {
                holder["$ref"] = local;
            }
        }

        return whole;

        // Where a reference lands once taken - <c>#/$defs/name</c> - or null where nothing answers it beside the schema.
        Frame<string?> Take(string file, string name) => new(self => Taking(self, file, name));

        IEnumerable<Frame> Taking(Frame<string?> self, string file, string name)
        {
            var offered = DefinitionIn(neighbours(file), name);

            if (definitions.ContainsKey(name)
                && !(taken.TryGetValue(name, out var from) && string.Equals(from, file, StringComparison.Ordinal))
                && !JsonWalk.Same(definitions[name], offered))
            {
                self.Give(null);
                yield break;
            }

            if (!definitions.ContainsKey(name))
            {
                if (offered is not JsonObject definition)
                {
                    self.Give(null);
                    yield break;
                }

                var copy = (JsonObject)JsonWalk.Copy(definition)!;

                definitions[name] = copy;
                taken[name] = file;

                // What the taken definition itself reaches - a definition of its own file, or of one beside that -
                // is taken with it, for a definition left pointing at a file the schema does not hold is no whole. One
                // that cannot be taken is written naming the file it reaches into, never left local: written as its own
                // file writes it, it would name whatever this schema holds by that name.
                foreach (var (holder, innerFile, innerName) in References(copy))
                {
                    var reached = innerFile ?? file;
                    var inner = Take(reached, innerName);
                    yield return inner;

                    holder["$ref"] = inner.Result ?? $"{reached}{Definitions}{innerName}";
                }
            }

            self.Give(Definitions + name);
        }
    }

    /// <summary>
    /// The definition <paramref name="name"/> of the schema <paramref name="root"/>, read beside the schema that shares
    /// it; null where the root is not read, its <c>$defs</c> is no mapping, or it holds no such definition - each of
    /// which leaves a reference to it untaken, for the subset check to refuse.
    /// </summary>
    private static JsonNode? DefinitionIn(JsonObject? root, string name)
        => (root?["$defs"] as JsonObject)?[name];

    /// <summary>
    /// Every reference the schema holds, in the order it writes them, with where each stands: the schema that says it, the
    /// file a shared one names (<see cref="Shared"/>), and the definition it names - of the schema itself where the
    /// reference is local, which the schema's own <c>$defs</c> already answers or does not, and never a take's to mend.
    /// </summary>
    private static List<(JsonObject Holder, string? File, string Name)> References(JsonNode? node)
    {
        var found = new List<(JsonObject Holder, string? File, string Name)>();

        foreach (var (_, each) in JsonWalk.Descendants(node))
        {
            if (each is not JsonObject schema || schema["$ref"] is not JsonValue reference || !reference.TryGetValue<string>(out var written))
            {
                continue;
            }

            if (SharedName(written, out var file, out var name))
            {
                found.Add((schema, file, name));
            }
            else if (written.StartsWith(Definitions, StringComparison.Ordinal)
                && written.AsSpan(Definitions.Length).IndexOfAny('/', '#') < 0
                && written.Length > Definitions.Length)
            {
                found.Add((schema, null, written[Definitions.Length..]));
            }
        }

        return found;
    }

    /// <summary>
    /// Whether <paramref name="written"/> names a definition of a schema file beside the one holding it -
    /// <c>plan.schema.json#/$defs/workItem</c>, one file name and one definition of it - and which.
    /// </summary>
    /// <param name="written">The reference, as the schema writes it.</param>
    /// <param name="file">The file it names.</param>
    /// <param name="name">The definition of that file it names.</param>
    private static bool SharedName(string written, out string file, out string name)
    {
        file = string.Empty;
        name = string.Empty;

        var beside = written.IndexOf('#');

        if (beside < 1)
        {
            return false;
        }

        file = written[..beside];

        if (file.IndexOfAny(['/', '\\']) >= 0 || file is "." or "..")
        {
            return false;
        }

        var target = written[beside..];

        if (!target.StartsWith(Definitions, StringComparison.Ordinal))
        {
            return false;
        }

        name = target[Definitions.Length..];

        return name.Length > 0 && name.IndexOfAny(['/', '#']) < 0;
    }

    /// <summary>
    /// What <paramref name="schema"/> says of the document at its root, as an expression's path or a placeholder is
    /// typed by: the kinds of value it may be, and what its members and its items are said to be.
    /// </summary>
    /// <param name="schema">A schema free of subset problems.</param>
    /// <exception cref="ArgumentException">
    /// <paramref name="schema"/> has subset problems: nothing is typed by a schema this engine does not read.
    /// </exception>
    public static Reading Read(JsonNode schema)
    {
        ArgumentNullException.ThrowIfNull(schema);

        var subset = SubsetProblems(schema);

        if (subset.Count > 0)
        {
            throw new ArgumentException(
                $"The schema is not one this engine reads, so nothing is typed by it: {string.Join("; ", subset)}.",
                nameof(schema));
        }

        return Reading.Of((JsonObject)schema);
    }

    /// <summary>
    /// What is said of the value at one place of a document: the kinds it may be, what a member of it is said to be,
    /// and what an item of it is - each place read from the schemas that say it, an <c>anyOf</c> read as its shapes,
    /// a <c>$ref</c> as the definition it names. Where nothing says what the value is, it may be anything, and so may
    /// its members and its items: a reading refuses only what no value its schema allows could be. A value that may be
    /// any of several readings (<see cref="AnyOf"/>) holds them as they are, none copied, and what is asked of it is asked
    /// of each of them once, however often it is asked (<see cref="Joined{TSelf, TAsked}"/>): what a list gathered at every
    /// depth of a flow holds is read in work and memory linear in the depth. One read for keys that ask for one another is open
    /// until they close (<see cref="Ring"/>), and may be anything until then.
    /// </summary>
    public sealed class Reading : Joined<Reading, Reading.Question>
    {
        /// <summary>The ways the value may be, any one of which it is; none where it may be any of several readings.</summary>
        private readonly IReadOnlyList<Shape> _shapes;

        /// <summary>A reading of the shapes given, any one of which the value is.</summary>
        private Reading(IReadOnlyList<Shape> shapes)
            : base(shapes.Select(shape => shape.ItemsSaid).OfType<Reading>())
        {
            _shapes = shapes;
            Kinds = Together(shapes.Select(KindsOf));
        }

        /// <summary>A reading of a value that may be any of <paramref name="among"/>.</summary>
        private Reading(IReadOnlyList<Reading> among)
            : base(among)
            => _shapes = [];

        /// <summary>A reading <paramref name="ring"/> is to say, open in it - so of any kind - until it closes.</summary>
        private Reading(JoinedRing<Reading, Question> ring)
            : base(ring)
            => _shapes = [];

        /// <summary>What is asked of a reading.</summary>
        /// <param name="What">What is asked.</param>
        /// <param name="Name">The member's name, or the kind; empty where an item is asked for.</param>
        public readonly record struct Question(Asked What, string Name);

        /// <summary>What may be asked of a reading (<see cref="Question"/>).</summary>
        public enum Asked
        {
            /// <summary>What a member of it is (<see cref="Reading.Member"/>).</summary>
            Member,

            /// <summary>What an item of it is (<see cref="Reading.Items"/>).</summary>
            Items,

            /// <summary>What it is where it is not of a kind (<see cref="Reading.Without"/>).</summary>
            Without,
        }

        /// <summary>
        /// One way the value may be: the schemas that hold of it at once, each with the root its references are read
        /// in; the kinds it is limited to beside them, where something other than a schema limits it; and the reading
        /// of its items, where that is said other than by a schema. No schema and no limit is a value of any kind.
        /// </summary>
        private sealed record Shape(IReadOnlyList<(JsonObject Root, JsonObject Schema)> Said, IReadOnlySet<string>? Limit, Reading? ItemsSaid);

        /// <summary>A value nothing says anything of: any kind, with members and items of any kind.</summary>
        public static Reading Anything { get; } = new([new Shape([], null, null)]);

        /// <summary>A value of one of <paramref name="kinds"/>, and nothing more said of it: its members and its items may be anything.</summary>
        /// <param name="kinds">The kinds, each one the subset names.</param>
        public static Reading Of(params string[] kinds)
        {
            ArgumentNullException.ThrowIfNull(kinds);

            return new([new Shape([], new HashSet<string>(kinds, StringComparer.Ordinal), null)]);
        }

        /// <summary>
        /// What keys that all ask for one another may be, each read once (<see cref="JoinedRing{TSelf, TAsked}"/>): the least that
        /// holds of it, what their readings take from outside the ring; and anything, where they take nothing.
        /// </summary>
        internal static IAskedRing<Reading> Ring() => new JoinedRing<Reading, Question>(static ring => new Reading(ring), Anything)!;

        /// <summary><paramref name="reading"/>, or <see cref="Anything"/> where there is none - one still open, where it closes as none.</summary>
        /// <param name="reading">What a read found, or null.</param>
        internal static Reading OrAnything(Reading? reading)
            => reading is null ? Anything : reading.IsOpen ? reading.Opened!.Ring.Otherwise(reading) : reading;

        /// <summary>The document at the root of <paramref name="root"/>, a schema the subset check passed.</summary>
        internal static Reading Of(JsonObject root) => new([.. Shapes(root, [root])]);

        /// <summary>A list whose items are <paramref name="items"/>.</summary>
        /// <param name="items">What each item of the list is.</param>
        public static Reading ListOf(Reading items)
        {
            ArgumentNullException.ThrowIfNull(items);

            return new([new Shape([], new HashSet<string>(["array"], StringComparer.Ordinal), items)]);
        }

        /// <summary>
        /// The kinds the value may be, in the order the subset names them; <see langword="null"/> where it may be any:
        /// a place no schema gives a type, one an <c>anyOf</c> shape leaves open, or a reading still open.
        /// </summary>
        public IReadOnlyList<string>? Kinds { get; private set; }

        /// <summary>Whether the value may be of <paramref name="kind"/>: always, where it may be any.</summary>
        /// <param name="kind">A kind the subset names.</param>
        public bool MayBe(string kind) => Kinds is not { } kinds || kinds.Contains(kind, StringComparer.Ordinal);

        /// <summary>The value read as either this or <paramref name="other"/>: any shape of the one or of the other.</summary>
        /// <param name="other">The other reading.</param>
        public Reading Or(Reading other)
        {
            ArgumentNullException.ThrowIfNull(other);

            return AnyOf([this, other])!;
        }

        /// <summary>The value read as any of <paramref name="readings"/>: the one there is as it is; <see langword="null"/> where there is none.</summary>
        /// <param name="readings">The readings.</param>
        public static Reading? AnyOf(IEnumerable<Reading> readings)
        {
            ArgumentNullException.ThrowIfNull(readings);

            List<Reading> among = [.. Work.Each(readings)];

            return among.Count switch
            {
                0 => null,
                1 => among[0],
                _ => new Reading(among),
            };
        }

        /// <summary>The value read where it is not <paramref name="kind"/>: what is left of each shape once that kind is taken out.</summary>
        /// <param name="kind">A kind the subset names.</param>
        public Reading Without(string kind)
        {
            ArgumentNullException.ThrowIfNull(kind);

            return Ask(new(Asked.Without, kind))!;
        }

        /// <summary>What <see cref="Without"/> answers of the shapes: the reading itself, where none of them may be of the kind.</summary>
        private Reading ShapesWithout(string kind)
            => !MayBe(kind)
                ? this
                : new([.. _shapes.Select(shape => shape with
                {
                    Limit = new HashSet<string>(
                        ((IEnumerable<string>?)KindsOf(shape) ?? Types).Where(each => !string.Equals(each, kind, StringComparison.Ordinal)),
                        StringComparer.Ordinal),
                })]);

        /// <summary>
        /// What the member <paramref name="name"/> of the value is said to be, or <see langword="null"/> where no value
        /// the reading allows holds it: every object a schema says closes its properties, so a member none of them
        /// names is none. Where a shape says nothing of the value's members, the member may be anything.
        /// </summary>
        /// <param name="name">The member's name.</param>
        public Reading? Member(string name)
        {
            ArgumentNullException.ThrowIfNull(name);

            return Ask(new(Asked.Member, name));
        }

        /// <summary>
        /// Whether every document of the schema this reads holds the member <paramref name="name"/> with a value that may be of
        /// <paramref name="kind"/>: each way the document may be requires it.
        /// </summary>
        /// <param name="name">The member's name.</param>
        /// <param name="kind">A kind the subset names.</param>
        public bool Requires(string name, string kind)
        {
            ArgumentNullException.ThrowIfNull(name);
            ArgumentNullException.ThrowIfNull(kind);

            return _shapes.Count > 0
                && _shapes.All(shape => shape.Said.Any(said => said.Schema["required"] is JsonArray required && required.Any(member => member!.GetValue<string>() == name)))
                && Member(name)?.MayBe(kind) is true;
        }

        /// <summary>What <see cref="Member"/> answers of the shapes: the one reading of what nothing is said of, where none says anything of it.</summary>
        private Reading? ShapesMember(string name)
        {
            var found = new List<Shape>();

            foreach (var objects in Objects())
            {
                if (objects.Count == 0)
                {
                    found.AddRange(Anything._shapes);
                }
                else if (Named(objects, name) is { } named)
                {
                    found.AddRange(Shapes(objects[0].Root, named));
                }
            }

            return found.Count == 0 ? null : found.TrueForAll(shape => ReferenceEquals(shape, Anything._shapes[0])) ? Anything : new Reading(found);
        }

        /// <summary>
        /// Which of <paramref name="names"/> a schema names a member of the value by, each once, and whether something leaves
        /// what the value holds unsaid (<paramref name="open"/>), so that a member of any name may be anything
        /// (<see cref="Member"/>). Found by the fewer - the names asked, or those a schema names - so what many lists are asked
        /// of many schemas is found in work linear in either.
        /// </summary>
        /// <param name="names">The names asked.</param>
        /// <param name="open">Whether a member of any name may be anything.</param>
        public IReadOnlyCollection<string> MembersNamed(IReadOnlySet<string> names, out bool open)
        {
            ArgumentNullException.ThrowIfNull(names);

            open = false;
            var found = new HashSet<string>(StringComparer.Ordinal);
            var met = new HashSet<Reading>([this], ReferenceEqualityComparer.Instance);
            var left = new Stack<Reading>([this]);

            while (left.TryPop(out var reading))
            {
                foreach (var among in Work.Each(reading.Among))
                {
                    if (met.Add(among))
                    {
                        left.Push(among);
                    }
                }

                foreach (var objects in reading.Objects())
                {
                    if (objects.Count == 0)
                    {
                        open = true;
                    }
                    else if (objects[0].Schema["properties"] is JsonObject properties)
                    {
                        var either = properties.Count < names.Count
                            ? Work.Each(properties).Select(property => property.Key).Where(names.Contains)
                            : Work.Each(names).Where(properties.ContainsKey);

                        found.UnionWith(either.Where(name => Named(objects, name) is not null));
                    }
                }
            }

            return found;
        }

        /// <summary>
        /// For each shape that may be an object, the schemas that say it is one: every one of them closes it
        /// (<c>additionalProperties: false</c>), so what it holds is what each of them names (<see cref="Named"/>); none where
        /// nothing here says what the value holds.
        /// </summary>
        private IEnumerable<IReadOnlyList<(JsonObject Root, JsonObject Schema)>> Objects()
            => _shapes
                .Where(shape => KindsOf(shape) is not { } kinds || kinds.Contains("object"))
                .Select(shape => (IReadOnlyList<(JsonObject Root, JsonObject Schema)>)[.. shape.Said.Where(said => SaysType(said.Schema, "object"))]);

        /// <summary>What each of <paramref name="objects"/> says the member <paramref name="name"/> is; <see langword="null"/> where one of them names none.</summary>
        private static List<JsonObject>? Named(IReadOnlyList<(JsonObject Root, JsonObject Schema)> objects, string name)
        {
            var named = new List<JsonObject>(objects.Count);

            foreach (var (_, schema) in objects)
            {
                if (schema["properties"] is not JsonObject properties || properties[name] is not JsonObject property)
                {
                    return null;
                }

                named.Add(property);
            }

            return named;
        }

        /// <summary>
        /// What an item of the value is said to be, or <see langword="null"/> where no value the reading allows is a
        /// list. Where a list's items are not said, an item may be anything.
        /// </summary>
        public Reading? Items => Ask(new(Asked.Items, string.Empty));

        /// <summary>What <see cref="Items"/> answers of the shapes.</summary>
        private Reading? ShapesItems
        {
            get
            {
                var found = new List<Reading>();

                foreach (var shape in _shapes)
                {
                    if (KindsOf(shape) is { } kinds && !kinds.Contains("array"))
                    {
                        continue;
                    }

                    if (shape.ItemsSaid is { } said)
                    {
                        found.Add(said);
                        continue;
                    }

                    // Every schema that says the items holds of each, so an item answers them all at once.
                    var items = shape.Said.Where(each => each.Schema["items"] is JsonObject).ToList();

                    found.Add(items.Count == 0
                        ? Anything
                        : new Reading([.. Shapes(items[0].Root, [.. items.Select(each => (JsonObject)each.Schema["items"]!)])]));
                }

                return AnyOf(found);
            }
        }

        /// <inheritdoc/>
        internal override bool AnswersItself(Question asked) => asked.What is Asked.Without;

        /// <inheritdoc/>
        internal override bool AnswersAsBefore(Question before, Question asked)
            => before.What is Asked.Without
                && asked.What switch
                {
                    Asked.Member => before.Name is not "object",
                    Asked.Items => before.Name is not "array",
                    _ => false,
                };

        /// <inheritdoc/>
        internal override Reading? Answer(Question asked)
            => asked.What switch
            {
                Asked.Member => ShapesMember(asked.Name),
                Asked.Items => ShapesItems,
                _ => ShapesWithout(asked.Name),
            };

        /// <inheritdoc/>
        private protected override Reading? Join(IEnumerable<Reading> found) => AnyOf(found);

        /// <inheritdoc/>
        private protected override void Settle(IReadOnlyList<Reading> among) => Kinds = Together(among.Select(reading => reading.Kinds));

        /// <summary>
        /// The kinds a value of any of <paramref name="kinds"/> may be, in the order the subset names them;
        /// <see langword="null"/> where one of them is any.
        /// </summary>
        private static IReadOnlyList<string>? Together(IEnumerable<IEnumerable<string>?> kinds)
        {
            var together = new HashSet<string>(StringComparer.Ordinal);

            foreach (var said in kinds)
            {
                if (said is null)
                {
                    return null;
                }

                together.UnionWith(said);
            }

            return [.. Types.Where(together.Contains)];
        }

        /// <summary>
        /// The shapes the schemas <paramref name="said"/> allow together, each read in <paramref name="root"/>: a
        /// reference read as the definition it names, and each <c>anyOf</c> as one shape for each of its own, beside
        /// what the rest say. A subset schema never recurses, so the reading ends.
        /// </summary>
        private static IEnumerable<Shape> Shapes(JsonObject root, IReadOnlyList<JsonObject> said)
        {
            var resolved = said.Select(schema => Resolve(root, schema)).ToList();
            IEnumerable<IReadOnlyList<JsonObject>> combinations = [[]];

            foreach (var schema in resolved)
            {
                var choices = schema["anyOf"] is JsonArray shapes
                    ? shapes.Select(shape => (IReadOnlyList<JsonObject>)[schema, Resolve(root, (JsonObject)shape!)]).ToList()
                    : [[schema]];

                combinations = combinations.SelectMany(combination => choices.Select(choice => (IReadOnlyList<JsonObject>)[.. combination, .. choice])).ToList();
            }

            return combinations.Select(combination => new Shape([.. combination.Select(schema => (root, schema))], null, null));
        }

        /// <summary>
        /// The definition a reference names, or the schema itself where it is none - and, for an integer that cites a call, what
        /// the output kept holds in its place.
        /// </summary>
        private static JsonObject Resolve(JsonObject root, JsonObject schema)
        {
            var said = schema["$ref"] is JsonValue reference ? DefinitionOf(root, reference.GetValue<string>()) : schema;

            return said.ContainsKey(Cites) ? CitedCall : said;
        }

        /// <summary>The kinds one shape allows, or <see langword="null"/> where it allows any.</summary>
        private static IReadOnlySet<string>? KindsOf(Shape shape)
        {
            IReadOnlySet<string>? kinds = shape.Limit;

            foreach (var (_, schema) in shape.Said)
            {
                if (SaidKinds(schema) is { } said)
                {
                    kinds = kinds is null ? said : new HashSet<string>(kinds.Where(said.Contains), StringComparer.Ordinal);
                }
            }

            return kinds;
        }

        /// <summary>
        /// The kinds one schema, on its own, says: its <c>type</c>, an integer being a number too; else those of its
        /// <c>const</c> or its <c>enum</c>; else <see langword="null"/>, any.
        /// </summary>
        private static IReadOnlySet<string>? SaidKinds(JsonObject schema)
        {
            if (TypeOf(schema) is { } type)
            {
                var kinds = new HashSet<string>(type.Split('+'), StringComparer.Ordinal);

                if (kinds.Contains("number"))
                {
                    kinds.Add("integer");
                }

                return kinds;
            }

            if (schema.ContainsKey("const"))
            {
                return new HashSet<string>([KindOfValue(schema["const"])], StringComparer.Ordinal);
            }

            return schema["enum"] is JsonArray options
                ? new HashSet<string>(options.Select(KindOfValue), StringComparer.Ordinal)
                : null;
        }

        /// <summary>
        /// The kind a scalar written in a schema is: a number whole as a document's number is read whole
        /// (<see cref="IsWholeNumber"/>) an integer - <c>1.0</c> and <c>1e20</c> among them - so the kinds a schema's values say
        /// are the kinds the document check holds a value to.
        /// </summary>
        private static string KindOfValue(JsonNode? value)
            => value?.GetValueKind() switch
            {
                null or JsonValueKind.Null => "null",
                JsonValueKind.String => "string",
                JsonValueKind.True or JsonValueKind.False => "boolean",
                JsonValueKind.Number when IsWholeNumber(value) => "integer",
                JsonValueKind.Number => "number",
                JsonValueKind.Array => "array",
                _ => "object",
            };
    }

    /// <summary>A <c>$ref</c> as the walk found it: the definition it sits in, if any, where it is, and the definition it names.</summary>
    /// <param name="Owner">The name of the root's definition the reference is written in; <see langword="null"/> outside them.</param>
    /// <param name="At">The reference's own place in the schema, spelt as its path where a problem names it.</param>
    /// <param name="Target">The name of the definition it reaches.</param>
    private readonly record struct Reference(string? Owner, JsonPlace At, string Target);

    /// <summary>
    /// Walks a schema, refusing what the subset does not say. Every node is walked once, where it is written: a
    /// <c>$ref</c> is noted, never followed, so its definition is walked where the root defines it. Each schema it holds is
    /// walked as a frame of its own (<see cref="Frame{T}"/>), so a schema nests as deep as it is written.
    /// </summary>
    private static Frame<bool> Walk(
        JsonNode? node,
        JsonPlace at,
        JsonNode root,
        string? owner,
        List<string> problems,
        List<Reference> references)
        => new(self => Walking(self, node, at, root, owner, problems, references));

    /// <summary>The body of <see cref="Walk"/>: the problems of one schema, each schema it holds walked in turn where it is written.</summary>
    private static IEnumerable<Frame> Walking(
        Frame<bool> self,
        JsonNode? node,
        JsonPlace at,
        JsonNode root,
        string? owner,
        List<string> problems,
        List<Reference> references)
    {
        if (node is not JsonObject schema)
        {
            problems.Add(NoObject(at.Path()));
            self.Give(true);
            yield break;
        }

        var referred = schema.ContainsKey("$ref");

        foreach (var (key, value) in schema)
        {
            if (referred && key != "$ref" && !BesideAReference.Contains(key, StringComparer.Ordinal))
            {
                problems.Add($"{at.Member(key)}: is said beside $ref, which stands alone; say it in the definition");
                continue;
            }

            switch (key)
            {
                case "description" or "title" or "default":
                    break;

                case "type":
                    TypeProblems(value, at, problems);
                    break;

                case "properties":
                    if (value is JsonObject properties)
                    {
                        var under = at.Member("properties");

                        foreach (var (name, property) in properties)
                        {
                            yield return Walk(property, under.Member(name), root, owner, problems, references);
                        }
                    }
                    else
                    {
                        problems.Add($"{at.Member("properties")}: is not a mapping of properties to schemas");
                    }

                    break;

                case "required":
                    if (value is not JsonArray required || required.Any(name => name is null || name.GetValueKind() != JsonValueKind.String))
                    {
                        problems.Add($"{at.Member("required")}: is not a list of property names");
                    }
                    else if (schema["properties"] is JsonObject named)
                    {
                        foreach (var name in required)
                        {
                            if (!named.ContainsKey(name!.GetValue<string>()))
                            {
                                problems.Add($"{at.Member("required")}: '{name.GetValue<string>()}' is named by no property");
                            }
                        }
                    }
                    else
                    {
                        problems.Add($"{at.Member("required")}: names properties the schema does not say; name them under properties");
                    }

                    break;

                case "additionalProperties":
                    if (value is not JsonValue isFalse || isFalse.GetValueKind() != JsonValueKind.False)
                    {
                        problems.Add($"{at.Member("additionalProperties")}: the subset takes false, always, so every property is one the schema names");
                    }

                    break;

                case "items":
                    yield return Walk(value, at.Member("items"), root, owner, problems, references);
                    break;

                case "enum":
                    if (value is not JsonArray options || options.Count == 0 || options.Any(option => option is not null and not JsonValue))
                    {
                        problems.Add($"{at.Member("enum")}: is not a non-empty list of scalars");
                    }

                    break;

                case "const":
                    if (value is not null and not JsonValue)
                    {
                        problems.Add($"{at.Member("const")}: is not a scalar");
                    }

                    break;

                case "anyOf":
                    if (value is JsonArray shapes && shapes.Count > 0)
                    {
                        var under = at.Member("anyOf");

                        for (var index = 0; index < shapes.Count; index++)
                        {
                            yield return Walk(shapes[index], under.Item(index), root, owner, problems, references);
                        }
                    }
                    else
                    {
                        problems.Add($"{at.Member("anyOf")}: is not a non-empty list of schemas");
                    }

                    break;

                case "$ref":
                    if (value is not JsonValue reference || reference.GetValueKind() != JsonValueKind.String)
                    {
                        problems.Add($"{at.Member("$ref")}: is not the name of a definition");
                    }
                    else if (Definition(root, reference.GetValue<string>()) is { } target)
                    {
                        references.Add(new Reference(owner, at.Member("$ref"), target));
                    }
                    else if (SharedName(reference.GetValue<string>(), out var file, out var name))
                    {
                        problems.Add(
                            $"{at.Member("$ref")}: '{reference.GetValue<string>()}' names a definition of the schema file '{file}' beside this one, and it was not taken into this schema's own definitions"
                                + $" - the file is not beside it, or holds no definition '{name}', or this schema holds the name already, said otherwise");
                    }
                    else
                    {
                        problems.Add($"{at.Member("$ref")}: '{reference.GetValue<string>()}' names no definition of this schema");
                    }

                    break;

                case "$defs":
                    if (!ReferenceEquals(schema, root))
                    {
                        problems.Add($"{at.Member("$defs")}: definitions are held at the schema's root, where '{Definitions}name' finds them");
                    }
                    else if (value is JsonObject definitions)
                    {
                        var under = at.Member("$defs");

                        foreach (var (name, definition) in definitions)
                        {
                            yield return Walk(definition, under.Member(name), root, name, problems, references);
                        }
                    }
                    else
                    {
                        problems.Add($"{at.Member("$defs")}: is not a mapping of definitions to schemas");
                    }

                    break;

                case "minItems" or "maxItems":
                    if (Count(value) is null)
                    {
                        problems.Add($"{at.Member(key)}: is not a whole number from 0");
                    }

                    break;

                case Cites:
                    if (value is not JsonValue cites || cites.GetValueKind() != JsonValueKind.String || !CitedKinds.Contains(cites.GetValue<string>(), StringComparer.Ordinal))
                    {
                        problems.Add($"{at.Member(Cites)}: is not one of {string.Join(", ", CitedKinds)}");
                    }

                    if (TypeOf(schema) != "integer")
                    {
                        problems.Add($"{at.Member(Cites)}: only an integer cites a call, by its number");
                    }

                    break;

                case "minimum" or "maximum":
                    if (value is not JsonValue bound || bound.GetValueKind() != JsonValueKind.Number)
                    {
                        problems.Add($"{at.Member(key)}: is not a number");
                    }

                    break;

                case "format":
                    if (value is not JsonValue format || format.GetValueKind() != JsonValueKind.String
                        || !Formats.Contains(format.GetValue<string>(), StringComparer.Ordinal))
                    {
                        problems.Add($"{at.Member("format")}: is not one of {string.Join(", ", Formats)}");
                    }

                    break;

                case "pattern":
                    if (value is not JsonValue pattern || pattern.GetValueKind() != JsonValueKind.String)
                    {
                        problems.Add($"{at.Member("pattern")}: is not text");
                    }
                    else if (EcmaPattern.Read(pattern.GetValue<string>(), out var unread) is null)
                    {
                        problems.Add($"{at.Member("pattern")}: {unread}");
                    }

                    break;

                default:
                    problems.Add($"{at.Member(key)}: is said by no schema this engine reads");
                    break;
            }
        }

        self.Give(true);

        // What stands beside a reference was refused key by key above, and is not refused again for what it says.
        if (referred)
        {
            yield break;
        }

        // Every object says what it holds, so a property the schema does not name is refused, and never slips
        // past by a schema that says nothing: an object's keys are said of an object alone, and an object always
        // closes its properties.
        if (SaysType(schema, "object") && !schema.ContainsKey("additionalProperties"))
        {
            problems.Add($"{at}: an object holds additionalProperties: false, saying every property is one it names");
        }

        foreach (var key in ObjectKeys)
        {
            if (schema.ContainsKey(key) && !SaysType(schema, "object"))
            {
                problems.Add($"{at.Member(key)}: only an object's properties are said");
            }
        }

        if (schema.ContainsKey("items") && !SaysType(schema, "array"))
        {
            problems.Add($"{at.Member("items")}: only an array's items are said");
        }

        foreach (var bound in Bounds)
        {
            if (schema.ContainsKey(bound) && !SaysType(schema, "array"))
            {
                problems.Add($"{at.Member(bound)}: only an array's length is bounded");
            }
        }

        foreach (var bound in ValueBounds)
        {
            if (schema.ContainsKey(bound) && !SaysType(schema, "integer") && !SaysType(schema, "number"))
            {
                problems.Add($"{at.Member(bound)}: only a number's value is bounded");
            }
        }

        if (schema.ContainsKey("format") && !SaysType(schema, "string"))
        {
            problems.Add($"{at.Member("format")}: only a string is formatted");
        }

        if (schema.ContainsKey("pattern") && !SaysType(schema, "string"))
        {
            problems.Add($"{at.Member("pattern")}: only a string is matched");
        }
    }

    /// <summary>
    /// Where a definition reaches itself: each reference, written in a definition, to one that leads back to it -
    /// directly or through others - named once at the reference's own path. A reference outside the definitions
    /// recurses through none of them, since nothing refers to the root.
    /// </summary>
    private static IEnumerable<string> Recursions(IReadOnlyList<Reference> references)
    {
        var inside = references.Where(reference => reference.Owner is not null).ToList();
        var reaches = inside.ToLookup(reference => reference.Owner!, reference => reference.Target, StringComparer.Ordinal);

        foreach (var reference in inside)
        {
            if (Leads(reaches, reference.Target, reference.Owner!))
            {
                yield return $"{reference.At}: '{Definitions}{reference.Target}' reaches itself, and a definition never recurses";
            }
        }
    }

    /// <summary>Whether following references from definition <paramref name="from"/> comes to definition <paramref name="to"/>, itself included.</summary>
    private static bool Leads(ILookup<string, string> reaches, string from, string to)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var waiting = new Stack<string>([from]);

        while (waiting.TryPop(out var name))
        {
            if (string.Equals(name, to, StringComparison.Ordinal))
            {
                return true;
            }

            if (seen.Add(name))
            {
                foreach (var next in reaches[name])
                {
                    waiting.Push(next);
                }
            }
        }

        return false;
    }

    /// <summary>Adds the problems of a <c>type</c> key's value, where it is not one the subset takes.</summary>
    private static void TypeProblems(JsonNode? value, JsonPlace at, List<string> problems)
    {
        if (value is JsonValue one && one.GetValueKind() == JsonValueKind.String)
        {
            if (!Types.Contains(one.GetValue<string>(), StringComparer.Ordinal))
            {
                problems.Add($"{at.Member("type")}: '{one.GetValue<string>()}' is not one of {TypesSaid}");
            }

            return;
        }

        if (value is JsonArray pair
            && pair.Count == 2
            && pair[0] is JsonValue first && first.GetValueKind() == JsonValueKind.String
            && Types.Contains(first.GetValue<string>(), StringComparer.Ordinal) && first.GetValue<string>() != "null"
            && pair[1] is JsonValue second && second.GetValueKind() == JsonValueKind.String && second.GetValue<string>() == "null")
        {
            return;
        }

        problems.Add($"{at.Member("type")}: is not one of {TypesSaid}");
    }

    /// <summary>The types the subset takes as a refusal of another says them: each, or one of them with null.</summary>
    private static string TypesSaid => ReportText.Listed([.. Types, "one of them with null"], "or");

    /// <summary>Whether the schema's <c>type</c> says <paramref name="type"/>, alone or with null beside it.</summary>
    private static bool SaysType(JsonObject schema, string type)
    {
        if (schema["type"] is JsonValue one && one.GetValueKind() == JsonValueKind.String)
        {
            return one.GetValue<string>() == type;
        }

        if (schema["type"] is JsonArray pair
            && pair.Count == 2
            && pair[0] is JsonValue first && first.GetValueKind() == JsonValueKind.String)
        {
            return first.GetValue<string>() == type;
        }

        return false;
    }

    /// <summary>The schema's type as the check reads it: the type named, two joined by '+', or <see langword="null"/> where none is.</summary>
    private static string? TypeOf(JsonObject schema)
    {
        if (schema["type"] is JsonValue one && one.GetValueKind() == JsonValueKind.String)
        {
            return one.GetValue<string>();
        }

        if (schema["type"] is JsonArray pair && pair.Count == 2 && pair[0] is JsonValue first && first.GetValueKind() == JsonValueKind.String)
        {
            return $"{first.GetValue<string>()}+null";
        }

        return null;
    }

    /// <summary>
    /// One document's check: the schema's root, and what each definition was found to say of each place in the
    /// document, so a definition many references reach - through the shapes of an <c>anyOf</c>, say - is read
    /// once at each place, never once per way of reaching it.
    /// </summary>
    /// <remarks>
    /// Each place of the document is one object however many shapes reach it (<see cref="Member"/>, <see cref="Item"/>), so
    /// what a definition said of it is found by the place itself; and a place's path is spelt only where a problem names
    /// it, from where the document stands in a larger one, so a deep document's paths are never all spelt.
    /// </remarks>
    /// <param name="root">The schema's root, which holds the definitions.</param>
    /// <param name="at">The document's own path, from the root of what holds it.</param>
    private sealed class DocumentCheck(JsonObject root, string at)
    {
        private readonly Dictionary<(JsonPlace Holder, string Name), JsonPlace> _members = [];
        private readonly Dictionary<(JsonPlace Holder, int Index), JsonPlace> _items = [];
        private readonly Dictionary<string, Regex> _patterns = new(StringComparer.Ordinal);

        /// <summary>The schema's root, which holds the definitions.</summary>
        public JsonObject Root { get; } = root;

        /// <summary>The problems a definition, by name, found at a place in the document.</summary>
        public Dictionary<(string Definition, JsonPlace At), IReadOnlyList<Objection>> Read { get; } = [];

        /// <summary>The place of the member <paramref name="name"/> of the object at <paramref name="holder"/>: one object, however often it is asked.</summary>
        public JsonPlace Member(JsonPlace holder, string name)
        {
            if (!_members.TryGetValue((holder, name), out var place))
            {
                place = holder.Member(name);
                _members.Add((holder, name), place);
            }

            return place;
        }

        /// <summary>The place of the item at <paramref name="index"/> of the array at <paramref name="holder"/>: one object, however often it is asked.</summary>
        public JsonPlace Item(JsonPlace holder, int index)
        {
            if (!_items.TryGetValue((holder, index), out var place))
            {
                place = holder.Item(index);
                _items.Add((holder, index), place);
            }

            return place;
        }

        /// <summary>The path of <paramref name="place"/>, from the root of what holds the document.</summary>
        public string Spelt(JsonPlace place) => place.Depth == 0 ? at : at + place.Path()[1..];

        /// <summary>A pattern the subset check passed, read once for every value of the document it is asked of.</summary>
        public Regex Pattern(string pattern)
        {
            if (!_patterns.TryGetValue(pattern, out var regex))
            {
                regex = EcmaPattern.Read(pattern, out _)!;
                _patterns.Add(pattern, regex);
            }

            return regex;
        }
    }

    /// <summary>
    /// Spells each text of <paramref name="document"/> an <c>enum</c> or a <c>const</c> holds in another case as the
    /// schema spells it, in place, where exactly one value matches it so: what <see cref="Respelled"/> gives, walked as
    /// the document check walks, each schema a frame of its own.
    /// </summary>
    private static Frame<JsonNode?> Respell(JsonObject said, JsonNode? document, DocumentCheck check)
        => new(self => Respelling(self, said, document, check));

    /// <summary>The body of <see cref="Respell"/>.</summary>
    private static IEnumerable<Frame> Respelling(Frame<JsonNode?> self, JsonObject said, JsonNode? document, DocumentCheck check)
    {
        if (said["$ref"] is JsonValue reference)
        {
            var defined = Respell((JsonObject)check.Root["$defs"]![reference.GetValue<string>()[Definitions.Length..]]!, document, check);
            yield return defined;

            self.Give(defined.Result);
            yield break;
        }

        if (said["anyOf"] is JsonArray shapes)
        {
            foreach (var shape in shapes.Cast<JsonObject>())
            {
                var spelled = Respell(shape, JsonWalk.Copy(document), check);
                yield return spelled;

                // Each shape is tried on its own copy, so what one found at a place is never read for another.
                var tried = Check(shape, spelled.Result, JsonPlace.Root, new DocumentCheck(check.Root, "$"));
                yield return tried;

                if (tried.Result.Count == 0)
                {
                    document = spelled.Result;
                    break;
                }
            }
        }

        if (document is JsonValue scalar && scalar.GetValueKind() == JsonValueKind.String)
        {
            var text = scalar.GetValue<string>();
            IEnumerable<JsonNode?> values = [.. said["enum"] as JsonArray ?? [], .. said.ContainsKey("const") ? [said["const"]] : Array.Empty<JsonNode?>()];
            var spellings = values
                .Where(value => value is JsonValue each && each.GetValueKind() == JsonValueKind.String)
                .Select(value => value!.GetValue<string>())
                .ToList();
            var alike = spellings.Where(value => string.Equals(value, text, StringComparison.OrdinalIgnoreCase)).ToList();

            self.Give(spellings.Contains(text, StringComparer.Ordinal) || alike.Count != 1 ? document : JsonValue.Create(alike[0]));
            yield break;
        }

        if (document is JsonObject map && said["properties"] is JsonObject properties)
        {
            foreach (var name in map.Select(member => member.Key).ToList())
            {
                if (properties[name] is JsonObject property)
                {
                    var member = map[name];
                    var spelled = Respell(property, member, check);
                    yield return spelled;

                    if (!ReferenceEquals(spelled.Result, member))
                    {
                        map[name] = spelled.Result;
                    }
                }
            }
        }

        if (document is JsonArray list && said["items"] is JsonObject items)
        {
            for (var index = 0; index < list.Count; index++)
            {
                var item = list[index];
                var spelled = Respell(items, item, check);
                yield return spelled;

                if (!ReferenceEquals(spelled.Result, item))
                {
                    list[index] = spelled.Result;
                }
            }
        }

        self.Give(document);
    }

    /// <summary>
    /// Checks a document against a schema the subset check passed, naming the document's own path at every break.
    /// A path names one place in the document, since a name no identifier spells is written in brackets. Each schema
    /// a member or an item is held to is checked as a frame of its own, so a document nests as deep as it is written.
    /// </summary>
    private static Frame<IReadOnlyList<Objection>> Check(JsonObject said, JsonNode? document, JsonPlace at, DocumentCheck check)
        => new(self => Checking(self, said, document, at, check));

    /// <summary>The body of <see cref="Check"/>.</summary>
    private static IEnumerable<Frame> Checking(Frame<IReadOnlyList<Objection>> self, JsonObject said, JsonNode? document, JsonPlace at, DocumentCheck check)
    {
        // A reference stands alone, so what it names is the whole of what is said here - kept as what that definition
        // found at this place, so a place two shapes read by one definition is said once (InWords).
        if (said["$ref"] is JsonValue reference)
        {
            var name = reference.GetValue<string>()[Definitions.Length..];

            if (!check.Read.TryGetValue((name, at), out var read))
            {
                var defined = Check((JsonObject)check.Root["$defs"]![name]!, document, at, check);
                yield return defined;

                read = defined.Result.Count == 0 ? [] : [new Defined(name, at, defined.Result)];
                check.Read[(name, at)] = read;
            }

            self.Give(read);
            yield break;
        }

        var problems = new List<Objection>();

        // Every key holds at once: anyOf asks one of its shapes to answer, and what is said beside it is checked
        // all the same. Where none answers, what each objected to is kept with it, so the one answering can tell
        // which shape it meant and what that shape still asks.
        if (said["anyOf"] is JsonArray shapes)
        {
            List<IReadOnlyList<Objection>>? objections = [];

            foreach (var shape in shapes)
            {
                var tried = Check((JsonObject)shape!, document, at, check);
                yield return tried;

                if (tried.Result.Count == 0)
                {
                    objections = null;
                    break;
                }

                objections.Add(tried.Result);
            }

            if (objections is not null)
            {
                problems.Add(new Unanswered(at, objections));
            }
        }

        if (said.ContainsKey("const") && !JsonWalk.Same(said["const"], document))
        {
            problems.Add(new Worded(at, $"{Said(document)} is not {Said(said["const"])}"));
        }

        if (said["enum"] is JsonArray options && !options.Any(option => JsonWalk.Same(option, document)))
        {
            problems.Add(new Worded(at, $"{Said(document)} is not one of {string.Join(", ", options.Select(option => Said(option)))}"));
        }

        if (TypeOf(said) is { } type && !Answers(type, document))
        {
            problems.Add(new Worded(at, $"{Said(document)} is not {Kind(type)}"));
            self.Give(problems);
            yield break;
        }

        if (document is JsonObject map)
        {
            foreach (var name in said["required"] as JsonArray ?? [])
            {
                if (!map.ContainsKey(name!.GetValue<string>()))
                {
                    problems.Add(new Worded(at, $"'{name.GetValue<string>()}' is required and missing"));
                }
            }

            var properties = said["properties"] as JsonObject;

            // A schema says properties only where it says an object, and closes them there, so it refuses every
            // property it does not name; one that says no type - an anyOf's, say - leaves an object's properties to
            // its shapes.
            var closed = said["additionalProperties"] is JsonValue additional && additional.GetValueKind() == JsonValueKind.False;

            foreach (var (name, value) in map)
            {
                if (properties?[name] is JsonObject property)
                {
                    var member = Check(property, value, check.Member(at, name), check);
                    yield return member;

                    problems.AddRange(member.Result);
                }
                else if (closed)
                {
                    problems.Add(new Worded(check.Member(at, name), $"is said by no property of the schema"));
                }
            }

            self.Give(problems);
            yield break;
        }

        if (document is JsonArray list)
        {
            if (Count(said["minItems"]) is { } least && list.Count < least)
            {
                problems.Add(new Worded(at, $"holds {list.Count} item{(list.Count == 1 ? string.Empty : "s")} and at least {least} {(least == 1 ? "is" : "are")} asked"));
            }

            if (Count(said["maxItems"]) is { } cap && list.Count > cap)
            {
                problems.Add(new Worded(at, $"holds {list.Count} item{(list.Count == 1 ? string.Empty : "s")} and at most {cap} {(cap == 1 ? "is" : "are")} taken"));
            }

            if (said["items"] is JsonObject items)
            {
                for (var index = 0; index < list.Count; index++)
                {
                    var item = Check(items, list[index], check.Item(at, index), check);
                    yield return item;

                    problems.AddRange(item.Result);
                }
            }

            self.Give(problems);
            yield break;
        }

        if (document is JsonValue scalar && scalar.GetValueKind() == JsonValueKind.String)
        {
            var text = scalar.GetValue<string>();

            if (said["format"] is JsonValue format && !FormatHolds(format.GetValue<string>(), text))
            {
                problems.Add(new Worded(at, $"{Said(document)} is not a {format.GetValue<string>()}"));
            }

            // Matched in time linear in the text, so a pattern never holds the check, and none is cut short.
            if (said["pattern"] is JsonValue pattern && !check.Pattern(pattern.GetValue<string>()).IsMatch(text))
            {
                problems.Add(new Worded(at, $"{Said(document)} does not match its pattern"));
            }
        }

        // A number's bounds held exactly, as each is written, however many digits or however large an exponent.
        if (document is JsonValue number && number.GetValueKind() == JsonValueKind.Number)
        {
            var value = number.ToText();

            if (said["minimum"] is JsonValue least && CompareNumbers(value, least.ToText()) < 0)
            {
                problems.Add(new Worded(at, $"{value} is less than {least.ToText()}, the least it may be"));
            }

            if (said["maximum"] is JsonValue most && CompareNumbers(value, most.ToText()) > 0)
            {
                problems.Add(new Worded(at, $"{value} is more than {most.ToText()}, the most it may be"));
            }
        }

        self.Give(problems);
    }

    /// <summary>Whether a document answers the schema's type, null answering only null and a type with null.</summary>
    private static bool Answers(string type, JsonNode? document)
    {
        foreach (var one in type.Split('+'))
        {
            if (one == "null")
            {
                if (document is null)
                {
                    return true;
                }

                continue;
            }

            if (document is null)
            {
                continue;
            }

            var answered = one switch
            {
                "object" => document is JsonObject,
                "array" => document is JsonArray,
                "string" => document is JsonValue value && value.GetValueKind() == JsonValueKind.String,
                "boolean" => document is JsonValue value && value.GetValueKind() is JsonValueKind.True or JsonValueKind.False,
                "integer" => IsWholeNumber(document),
                "number" => document is JsonValue value && value.GetValueKind() == JsonValueKind.Number,
                _ => false,
            };

            if (answered)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>One thing the document check found, kept until the check is over and then worded (<see cref="InWords"/>).</summary>
    private abstract record Objection;

    /// <summary>A problem at a place, in its words.</summary>
    /// <param name="At">The place it is of.</param>
    /// <param name="Text">The problem, after its place, which the check spells before it.</param>
    private sealed record Worded(JsonPlace At, string Text) : Objection;

    /// <summary>
    /// What the definition <paramref name="Definition"/> found at the place <paramref name="At"/>: one object, kept once for
    /// the place however many shapes read it by that definition (<see cref="DocumentCheck.Read"/>).
    /// </summary>
    /// <param name="Definition">The definition's name.</param>
    /// <param name="At">The place it read.</param>
    /// <param name="Found">What it found there.</param>
    private sealed record Defined(string Definition, JsonPlace At, IReadOnlyList<Objection> Found) : Objection;

    /// <summary>A place no shape of an <c>anyOf</c> answers, with what each shape found there, in the schema's order.</summary>
    /// <param name="At">The place.</param>
    /// <param name="Shapes">What each shape found.</param>
    private sealed record Unanswered(JsonPlace At, IReadOnlyList<IReadOnlyList<Objection>> Shapes) : Objection;

    /// <summary>
    /// What the check found, in words, in the order it found them: each problem as it was worded; a place no shape of an
    /// <c>anyOf</c> answers as one problem - the count of its shapes, then what each objected to, each shape's problems in
    /// parentheses, so the one answering can tell which shape it meant and what that shape still asks, however deep the
    /// shapes nest. What a definition found at a place is worded where it is first met, and every later shape that read the
    /// place by that definition says so in a line of its own rather than again - so the words grow with what the check
    /// read, never with the number of ways a schema's definitions reach one place. Worded on a stack of its own, as deep as
    /// the shapes nest.
    /// </summary>
    /// <param name="found">What the check found.</param>
    /// <param name="check">The check, which spells each place.</param>
    private static Frame<IReadOnlyList<JsonSchemaProblem>> InWords(IReadOnlyList<Objection> found, DocumentCheck check)
        => Wording(found, check, new HashSet<(string, JsonPlace)>());

    /// <summary>The words of <paramref name="found"/>, each definition at a place worded once over the whole check (<paramref name="worded"/>).</summary>
    private static Frame<IReadOnlyList<JsonSchemaProblem>> Wording(IReadOnlyList<Objection> found, DocumentCheck check, HashSet<(string, JsonPlace)> worded)
        => new(self => WordingOf(self, found, check, worded));

    /// <summary>The body of <see cref="Wording"/>.</summary>
    private static IEnumerable<Frame> WordingOf(Frame<IReadOnlyList<JsonSchemaProblem>> self, IReadOnlyList<Objection> found, DocumentCheck check, HashSet<(string, JsonPlace)> worded)
    {
        var words = new List<JsonSchemaProblem>();

        foreach (var objection in found)
        {
            switch (objection)
            {
                case Worded text:
                    words.Add(new(text.At, $"{check.Spelt(text.At)}: {text.Text}"));
                    break;

                case Defined defined when !worded.Add((defined.Definition, defined.At)):
                    words.Add(new(defined.At, $"{check.Spelt(defined.At)}: does not answer '{Definitions}{defined.Definition}', as said above"));
                    break;

                case Defined defined:
                    var inner = Wording(defined.Found, check, worded);
                    yield return inner;

                    words.AddRange(inner.Result);
                    break;

                case Unanswered unanswered:
                    var shapes = new List<string>();

                    foreach (var (shape, index) in unanswered.Shapes.Select((shape, index) => (shape, index)))
                    {
                        var shapeWords = Wording(shape, check, worded);
                        yield return shapeWords;

                        shapes.Add($"shape {(index + 1).ToString(CultureInfo.InvariantCulture)} ({string.Join("; ", shapeWords.Result.Select(problem => problem.Text))})");
                    }

                    words.Add(new(unanswered.At, $"{check.Spelt(unanswered.At)}: answers none of the {unanswered.Shapes.Count.ToString(CultureInfo.InvariantCulture)} shape{(unanswered.Shapes.Count == 1 ? string.Empty : "s")} its schema offers - {string.Join(", ", shapes)}"));
                    break;
            }
        }

        self.Give(words);
    }

    /// <summary>A type as a refusal says it: <c>an integer</c>, <c>a string or null</c> - a union as every schema's type is said (<see cref="ReportText.Union"/>) - <c>null</c>.</summary>
    private static string Kind(string type)
    {
        var first = type.Split('+')[0];
        var article = first == "null" ? string.Empty : (first[0] is 'a' or 'e' or 'i' or 'o' or 'u') ? "an " : "a ";

        return article + ReportText.Union(type.Split('+'));
    }

    /// <summary>
    /// A JSON value read as a whole number, where it is one - an integer as JSON Schema means one, any number with no fraction, so <c>7.0</c>
    /// and <c>1.5e1</c> are and <c>7.5</c> is not - read by the one reading of a number's digits and point
    /// (<see cref="Scientific"/>), so no number is rounded into a whole one or out of one however many digits it has, none
    /// is too large to be one, and an exponent of any length is read in work linear in its digits: whole where its point
    /// stands at or past its last significant digit, zero - no digit, its point at none - among them.
    /// </summary>
    /// <param name="value">The value, as the document holds it.</param>
    /// <returns>The number's sign, digits and point (<see cref="Scientific"/>); <see langword="null"/> for no number, or one that is not whole.</returns>
    private static (int Sign, string Digits, (int Sign, string Digits) Point)? WholeRead(JsonNode? value)
        => value is JsonValue number && number.GetValueKind() == JsonValueKind.Number && Scientific(number.ToText()) is var read && IsWhole(read)
            ? read
            : null;

    /// <summary>Whether a number read by <see cref="Scientific"/> is whole: its point stands at or past its last significant digit, zero among them.</summary>
    /// <param name="read">The number's sign, digits and point.</param>
    private static bool IsWhole((int Sign, string Digits, (int Sign, string Digits) Point) read)
        => Order(read.Point, Signed(read.Digits.Length.ToString(CultureInfo.InvariantCulture))) >= 0;

    /// <summary>
    /// The order of two JSON numbers, exact however each is written - <c>1e2</c>, <c>100</c> and <c>100.0</c> are one
    /// number - read from their digits as written, so none is rounded however many digits it has: by sign, then by where
    /// the point stands before their first significant digit, then digit by digit. Work linear in the digits written; an
    /// exponent is read as the digits it writes, however many, and added to where the digits put the point digit by digit,
    /// never made into its places nor into a number of its own. Each step of it is counted (<see cref="Work"/>) - a column
    /// added or taken, a character two numbers are compared by, a character of the digits a whole number is read as - so a
    /// test pins the work linear by its steps.
    /// </summary>
    /// <param name="first">The first, as JSON writes it.</param>
    /// <param name="second">The second, as JSON writes it.</param>
    internal static int CompareNumbers(string first, string second)
    {
        var (firstSign, firstDigits, firstPoint) = Scientific(first);
        var (secondSign, secondDigits, secondPoint) = Scientific(second);

        if (firstSign != secondSign || firstSign == 0)
        {
            return firstSign.CompareTo(secondSign);
        }

        // Of one sign: the larger magnitude stands its point further on, or, standing it alike, has the larger digits -
        // neither begins or ends with a zero, so the shorter of two that agree is the smaller. The points are compared once,
        // a step each character, and their order alone tells whether they stand alike.
        var placed = Order(firstPoint, secondPoint);
        var magnitude = placed != 0 ? placed : Ordinal(firstDigits, secondDigits);

        return firstSign * magnitude;
    }

    /// <summary>
    /// A JSON number as its sign - -1, 0 or 1 - its significant digits, no zero beginning or ending them, and the place its
    /// point stands before them, a whole number as its sign and digits (<see cref="Signed"/>): the number is <c>0.</c> those
    /// digits times ten to that place. The place is the exponent as written plus where the digits put the point, added digit
    /// by digit (<see cref="Sum"/>), so an exponent of any length is read in work linear in its digits.
    /// </summary>
    /// <param name="number">The number as JSON writes it.</param>
    private static (int Sign, string Digits, (int Sign, string Digits) Point) Scientific(string number)
    {
        var exponentAt = number.AsSpan().IndexOfAny('e', 'E');
        var significand = exponentAt < 0 ? number : number[..exponentAt];
        var negative = significand.StartsWith('-');
        var unsigned = negative ? significand[1..] : significand;
        var point = unsigned.IndexOf('.', StringComparison.Ordinal);
        var whole = point < 0 ? unsigned : unsigned[..point];
        var written = whole + (point < 0 ? string.Empty : unsigned[(point + 1)..]);
        var digits = written.TrimStart('0');

        if (digits.Length == 0)
        {
            return (0, string.Empty, (0, string.Empty));
        }

        var exponent = exponentAt < 0 ? (0, string.Empty) : Signed(number[(exponentAt + 1)..]);
        var shift = whole.Length - (written.Length - digits.Length);

        return (negative ? -1 : 1, digits.TrimEnd('0'), Sum(exponent, Signed(shift.ToString(CultureInfo.InvariantCulture))));
    }

    /// <summary>
    /// A whole number as JSON writes one - an exponent, a sign before its digits or none - as its sign, -1, 0 or 1, and its
    /// digits with no zero beginning them, none for zero: the one form two of them are added and ordered in, digit by digit.
    /// The digits are a text it makes, a step each (<see cref="Work.Text"/>).
    /// </summary>
    /// <param name="written">The number as written.</param>
    private static (int Sign, string Digits) Signed(string written)
    {
        var digits = Work.Text(written.TrimStart('-', '+').TrimStart('0'));

        return (digits.Length == 0 ? 0 : written.StartsWith('-') ? -1 : 1, digits);
    }

    /// <summary>The order of two whole numbers (<see cref="Signed"/>): by sign, then by their digits' length, then digit by digit.</summary>
    private static int Order((int Sign, string Digits) first, (int Sign, string Digits) second)
        => first.Sign != second.Sign ? first.Sign.CompareTo(second.Sign) : first.Sign * Longer(first.Digits, second.Digits);

    /// <summary>The order of two numbers of digits with no zero beginning them: the longer is larger, else the first digit apart decides (<see cref="Ordinal"/>).</summary>
    private static int Longer(string first, string second)
        => first.Length != second.Length ? first.Length.CompareTo(second.Length) : Ordinal(first, second);

    /// <summary>
    /// The order of two texts of digits, character by character from the first, a step each character compared
    /// (<see cref="Work.Step"/>): the first character apart decides, and where one ends first, it is the smaller.
    /// </summary>
    private static int Ordinal(string first, string second)
    {
        var shorter = Math.Min(first.Length, second.Length);

        for (var at = 0; at < shorter; at++)
        {
            Work.Step();

            if (first[at] != second[at])
            {
                return first[at].CompareTo(second[at]) < 0 ? -1 : 1;
            }
        }

        return first.Length.CompareTo(second.Length);
    }

    /// <summary>Two whole numbers added (<see cref="Signed"/>), digit by digit: work linear in their digits.</summary>
    private static (int Sign, string Digits) Sum((int Sign, string Digits) first, (int Sign, string Digits) second)
    {
        if (first.Sign == 0 || second.Sign == 0)
        {
            return first.Sign == 0 ? second : first;
        }

        if (first.Sign == second.Sign)
        {
            return (first.Sign, Added(first.Digits, second.Digits));
        }

        // Of two signs: the larger magnitude less the smaller, with the larger's sign.
        return Longer(first.Digits, second.Digits) switch
        {
            0 => (0, string.Empty),
            > 0 => (first.Sign, Taken(first.Digits, second.Digits)),
            _ => (second.Sign, Taken(second.Digits, first.Digits)),
        };
    }

    /// <summary>Two magnitudes added, column by column from the last digit, a step each column, no zero beginning the sum.</summary>
    private static string Added(string first, string second)
    {
        var length = Math.Max(first.Length, second.Length) + 1;
        var sum = new char[length];
        var carry = 0;

        for (var place = 0; place < length; place++)
        {
            Work.Step();
            var digit = carry + DigitAt(first, place) + DigitAt(second, place);
            sum[length - 1 - place] = (char)('0' + (digit % 10));
            carry = digit / 10;
        }

        return new string(sum).TrimStart('0');
    }

    /// <summary>The smaller of two magnitudes taken from the larger, column by column from the last digit, a step each column, no zero beginning what is left.</summary>
    private static string Taken(string larger, string smaller)
    {
        var left = new char[larger.Length];
        var borrow = 0;

        for (var place = 0; place < larger.Length; place++)
        {
            Work.Step();
            var digit = DigitAt(larger, place) - borrow - DigitAt(smaller, place);
            borrow = digit < 0 ? 1 : 0;
            left[larger.Length - 1 - place] = (char)('0' + digit + (10 * borrow));
        }

        return new string(left).TrimStart('0');
    }

    /// <summary>The digit of <paramref name="digits"/> <paramref name="place"/> places before its last; 0 past its first.</summary>
    private static int DigitAt(string digits, int place) => place < digits.Length ? digits[digits.Length - 1 - place] - '0' : 0;

    /// <summary>
    /// A count as a schema writes one - a whole number from 0, <c>2</c> and <c>2.0</c> alike - or <see langword="null"/>
    /// where the value is none, or more than a list holds: the one reading both checks share, so a bound the subset
    /// check passes is one the document check holds a document to.
    /// </summary>
    /// <param name="value">What the schema says the count is.</param>
    internal static int? Count(JsonNode? value) => Integer(value) is >= 0 and var count ? count : null;

    /// <summary>
    /// Whether <paramref name="value"/> is a JSON number that is whole (<see cref="WholeRead"/>): the one reading of a
    /// whole number - the schema's <c>integer</c> at the door, the kind a schema's own value is, a whole number's digits
    /// (<see cref="WholeDigits"/>), its value (<see cref="WholeValue"/>) and so a count (<see cref="Integer"/>) and a tool's whole number - so no reader calls whole what
    /// another does not.
    /// </summary>
    /// <param name="value">The value, as the document holds it.</param>
    internal static bool IsWholeNumber(JsonNode? value) => WholeRead(value) is not null;

    /// <summary>
    /// A JSON number that is whole as the schema's <c>integer</c> reads one (<see cref="WholeValue"/>) - <c>7</c>, <c>7.0</c> and
    /// <c>7e0</c> alike - and that an <see cref="int"/> holds, as the number it writes; <see langword="null"/> for anything
    /// else - no number, a fraction, one past what an <see cref="int"/> holds: the one reading of a count every reader of a
    /// count the schema bounds reads by, so a number the door takes is the count a reader reads, never refused there as no
    /// whole number.
    /// </summary>
    /// <param name="value">The value, as the document holds it.</param>
    internal static int? Integer(JsonNode? value) => WholeValue(value) is >= int.MinValue and <= int.MaxValue and var whole ? (int)whole : null;

    /// <summary>
    /// The value of a JSON number that is whole as the schema's <c>integer</c> reads one, exactly as JSON writes it -
    /// <c>7</c>, <c>7.0</c>, <c>0.7e1</c> and <c>7e0</c> alike, however the value is held: parsed from a text, or made as a
    /// number of any width - where a <see cref="long"/> holds it; <see langword="null"/> for anything else - no number, a
    /// fraction, one a long does not hold. The one exact reader of a whole number's value, every reader's - a count
    /// (<see cref="Integer"/>), a tool's whole number - read by the one reading of a number's digits and point
    /// (<see cref="Scientific"/>) and whole by the one test <see cref="IsWholeNumber"/> reads by, never through a double,
    /// which reads a number past 2^53 as another, nor by a parse of its own: the one reading of a whole number
    /// (<see cref="WholeRead"/>), which its digits (<see cref="WholeDigits"/>) are read by too, held to a long's places
    /// before any of them is read - its point stands at no more than the places a long's digits reach
    /// (<see cref="LongPlaces"/>) - its places (<see cref="Places"/>), a counted step each, its value, and that value held to
    /// a long's range after they are read, so <c>9999999999999999999</c>, of as many places as a long's most, is read and then
    /// refused. It never asks for its digits, nor their bounds.
    /// </summary>
    /// <param name="value">The value, as the document holds it.</param>
    internal static long? WholeValue(JsonNode? value)
    {
        if (WholeRead(value) is not { } read || Order(read.Point, LongPlaces) > 0)
        {
            return null;
        }

        // At most nineteen digits, which an unsigned long holds whatever they are: the magnitude, then its sign.
        var magnitude = 0UL;

        foreach (var digit in Places(read))
        {
            magnitude = (magnitude * 10) + (ulong)(digit - '0');
        }

        return read.Sign switch
        {
            > 0 when magnitude <= long.MaxValue => (long)magnitude,
            < 0 when magnitude <= (ulong)long.MaxValue + 1 => unchecked((long)(0UL - magnitude)),
            0 => 0,
            _ => null,
        };
    }

    /// <summary>
    /// The plain decimal digits of a JSON number that is whole as the schema's <c>integer</c> reads one, exactly as JSON
    /// writes it - <c>7.0</c>, <c>0.7e1</c> and <c>7e0</c> are <c>7</c>, <c>1e2</c> is <c>100</c>, <c>-0</c> is <c>0</c>, a
    /// number below zero its digits after <c>-</c> - from <paramref name="least"/> to <paramref name="most"/>;
    /// <see langword="null"/> for anything else - no number, a fraction, one below its least or past its most, each bound
    /// held exactly as written (<see cref="CompareNumbers"/>). The one exact reading of a whole number's digits, by the one
    /// reading of a number's digits and point (<see cref="Scientific"/>): its digits, with the zeros after them to its point
    /// (<see cref="Places"/>), which <see cref="WholeValue"/> reads too, by the same reading (<see cref="WholeRead"/>), for
    /// what a long holds. Its bounds are asked with it, so no reader asks for the
    /// digits of a number none bounds - an exponent's few digits may say as many places as it likes - and the work is linear
    /// in what is written and the places its bounds' digits allow: a call's value held to its schema's bounds, which its
    /// caller hands on (<c>run_runner</c>'s integer inputs, which reach the runner as these digits).
    /// </summary>
    /// <param name="value">The value, as the document holds it.</param>
    /// <param name="least">The least it may be, as JSON writes it.</param>
    /// <param name="most">The most it may be, as JSON writes it.</param>
    internal static string? WholeDigits(JsonNode? value, string least, string most)
    {
        ArgumentNullException.ThrowIfNull(least);
        ArgumentNullException.ThrowIfNull(most);

        if (WholeRead(value) is not { } read || value!.ToText() is var written && (CompareNumbers(written, least) < 0 || CompareNumbers(written, most) > 0))
        {
            return null;
        }

        return read.Sign == 0 ? "0"
            : read.Sign < 0 ? "-" + Places(read)
            : Places(read);
    }

    /// <summary>
    /// The places of a whole number read by <see cref="Scientific"/>: its digits, with the zeros after them to its point -
    /// none for zero - a step each place written (<see cref="Work.Step"/>), so a test pins by its steps that a whole number's
    /// value and digits are read from the one reading of it, never by a parse of their own.
    /// </summary>
    /// <param name="read">The number's sign, digits and point, whole (<see cref="IsWhole"/>).</param>
    /// <exception cref="ArgumentException">Its point stands past the places a text holds, which no reader meets: each bounds what it reads first.</exception>
    private static string Places((int Sign, string Digits, (int Sign, string Digits) Point) read)
    {
        if (read.Sign == 0)
        {
            return string.Empty;
        }

        if (!int.TryParse(read.Point.Digits, NumberStyles.None, CultureInfo.InvariantCulture, out var places))
        {
            throw new ArgumentException($"A whole number of {read.Point.Digits} places is more than a text holds; its reader bounds it before it asks.", nameof(read));
        }

        var written = new char[places];

        for (var place = 0; place < places; place++)
        {
            Work.Step();
            written[place] = place < read.Digits.Length ? read.Digits[place] : '0';
        }

        return new string(written);
    }

    /// <summary>
    /// Whether a format's text holds: an RFC 3339 date-time or full-date, or a uuid in its hyphenated form - the
    /// three the subset check lets a schema name.
    /// </summary>
    private static bool FormatHolds(string format, string text)
        => format switch
        {
            "date-time" => IsDateTime(text),
            "date" => IsFullDate(text),
            "uuid" => IsUuid(text),
            _ => throw new UnreachableException($"'{format}' is a format the subset check refuses, and no document is held to it."),
        };

    /// <summary>
    /// Whether text is an RFC 3339 date-time: a full-date, <c>T</c>, the time to the second with any fraction of
    /// it, and <c>Z</c> or the offset from UTC - <c>2026-10-18T10:00:00.123Z</c>. Each part is held to its range,
    /// and a leap second is taken only where it falls, in the last minute of a UTC day.
    /// </summary>
    private static bool IsDateTime(ReadOnlySpan<char> text)
    {
        if (text.Length < "yyyy-mm-ddThh:mm:ssZ".Length
            || !IsFullDate(text[..10])
            || text[10] is not ('T' or 't')
            || text[13] != ':'
            || text[16] != ':'
            || !Digits(text[11..13], out var hour)
            || !Digits(text[14..16], out var minute)
            || !Digits(text[17..19], out var second)
            || hour > 23
            || minute > 59
            || second > 60)
        {
            return false;
        }

        var rest = text[19..];

        if (rest[0] == '.')
        {
            var fraction = 1;

            while (fraction < rest.Length && char.IsAsciiDigit(rest[fraction]))
            {
                fraction++;
            }

            if (fraction == 1)
            {
                return false;
            }

            rest = rest[fraction..];
        }

        int offset;

        if (rest is ['Z' or 'z'])
        {
            offset = 0;
        }
        else if (rest.Length == "+hh:mm".Length
            && rest[0] is ('+' or '-')
            && rest[3] == ':'
            && Digits(rest[1..3], out var offsetHour)
            && Digits(rest[4..], out var offsetMinute)
            && offsetHour <= 23
            && offsetMinute <= 59)
        {
            offset = (rest[0] == '-' ? -1 : 1) * ((offsetHour * 60) + offsetMinute);
        }
        else
        {
            return false;
        }

        const int Day = 24 * 60;

        return second < 60 || ((((hour * 60) + minute - offset) % Day) + Day) % Day == Day - 1;
    }

    /// <summary>Whether text is an RFC 3339 full-date, <c>yyyy-mm-dd</c>, on a day its month holds.</summary>
    private static bool IsFullDate(ReadOnlySpan<char> text)
    {
        if (text.Length != "yyyy-mm-dd".Length
            || text[4] != '-'
            || text[7] != '-'
            || !Digits(text[..4], out var year)
            || !Digits(text[5..7], out var month)
            || !Digits(text[8..], out var day)
            || month is < 1 or > 12
            || day < 1)
        {
            return false;
        }

        var leap = year % 4 == 0 && (year % 100 != 0 || year % 400 == 0);
        var days = month switch
        {
            2 => leap ? 29 : 28,
            4 or 6 or 9 or 11 => 30,
            _ => 31,
        };

        return day <= days;
    }

    /// <summary>Whether text is a uuid in its hyphenated form alone: 8-4-4-4-12 hexadecimal digits, in either case.</summary>
    private static bool IsUuid(ReadOnlySpan<char> text)
    {
        if (text.Length != 36)
        {
            return false;
        }

        for (var index = 0; index < text.Length; index++)
        {
            var hyphen = index is 8 or 13 or 18 or 23;

            if (hyphen ? text[index] != '-' : !char.IsAsciiHexDigit(text[index]))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The number written in ASCII digits alone - never another script's - or <see langword="false"/> where it is not.</summary>
    private static bool Digits(ReadOnlySpan<char> text, out int value)
    {
        value = 0;

        foreach (var character in text)
        {
            if (!char.IsAsciiDigit(character))
            {
                return false;
            }

            value = (value * 10) + (character - '0');
        }

        return text.Length > 0;
    }

    /// <summary>
    /// The name of the root's definition a <c>$ref</c> reaches - <c>#/$defs/name</c> - or <see langword="null"/>
    /// where it reaches none.
    /// </summary>
    private static string? Definition(JsonNode root, string reference)
    {
        if (!reference.StartsWith(Definitions, StringComparison.Ordinal))
        {
            return null;
        }

        var name = reference[Definitions.Length..];

        return (root as JsonObject)?["$defs"] is JsonObject definitions && definitions.ContainsKey(name)
            ? name
            : null;
    }

    /// <summary>A document's value as a refusal says it: a scalar in JSON, a structure by its kind.</summary>
    private static string Said(JsonNode? document)
        => document switch
        {
            null => "null",
            JsonObject => "an object",
            JsonArray => "an array",
            _ => document.ToText(Written),
        };
}

/// <summary>
/// One reason a document does not answer a schema (<see cref="JsonSchemaSubset.PlacedProblems"/>): the place in the document
/// it is of, and its words, that place spelt first as every problem of the check is.
/// </summary>
/// <param name="At">The place in the document it is of, from the document's own root.</param>
/// <param name="Text">The problem as <see cref="JsonSchemaSubset.Problems(System.Text.Json.Nodes.JsonNode, System.Text.Json.Nodes.JsonNode?)"/> says it.</param>
public sealed record JsonSchemaProblem(JsonPlace At, string Text);
