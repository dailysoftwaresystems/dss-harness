using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Text;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>A symbol a unit names and holds no body of, while another of the tree may.</summary>
/// <param name="Symbol">Clang's name of it.</param>
/// <param name="Constructor">Whether it is the constructor a value is made by, and not what the reference names.</param>
/// <param name="Nodes">The nodes the unit declares it at: what is named where no unit holds a body.</param>
internal sealed record ClangOpen(string Symbol, bool Constructor, IReadOnlyList<string> Nodes);

/// <summary>What one name of a file is bound to, as the units that read the file alike bind it.</summary>
/// <param name="From">The node it is made from.</param>
/// <param name="Kind">How it names what it does (<see cref="CodeEdgeKinds"/>).</param>
/// <param name="Name">The name.</param>
/// <param name="Line">Its line.</param>
/// <param name="Told">Whether it is one the file's reader says of a test framework's macro.</param>
/// <param name="Targets">The nodes it is bound to, and what stands in none of the graph's files.</param>
/// <param name="Perhaps">Those of them it only may be of.</param>
/// <param name="Constructor">The constructors it runs; null where it makes no value.</param>
/// <param name="Open">What it is bound to beside those, whose body no such unit holds.</param>
/// <param name="Suites">The places of what tells the suite whose cases it is given, in whatever file (<see cref="ClangGives"/>).</param>
internal sealed record ClangShareReference(
    string From,
    string Kind,
    string Name,
    int Line,
    bool Told,
    IReadOnlyList<string> Targets,
    IReadOnlyList<string> Perhaps,
    IReadOnlyList<string>? Constructor,
    IReadOnlyList<ClangOpen> Open,
    IReadOnlyList<string> Suites);

/// <summary>A body a unit holds of what others may name.</summary>
/// <param name="Symbol">Clang's name of it.</param>
/// <param name="Node">Its node.</param>
/// <param name="Path">Its file.</param>
internal sealed record ClangDefines(string Symbol, string Node, string Path);

/// <summary>What gives the tests of a suite their cases.</summary>
/// <param name="Suite">A place that tells the suite: where what the framework's macros of it name or write is declared.</param>
/// <param name="Node">The node that gives them.</param>
internal sealed record ClangGives(string Suite, string Node);

/// <summary>
/// What the units that read a file alike say of it, with nothing of the unit in it, so one that many read is kept once: every
/// target is a node already, since a unit is asked again when any file it reads moves. What crosses units is open in it: a body
/// another unit holds, and what gives a suite its cases.
/// </summary>
/// <param name="References">Each name bound.</param>
/// <param name="Edges">What clang says of declarations of other files.</param>
/// <param name="Prototypes">Each declaration with no body whose body such a unit does not hold: its node, its line and clang's name of it.</param>
/// <param name="Marks">Each place left unbound, with why and the name it means.</param>
/// <param name="Bodies">Each body of a template the file holds, taken in by a unit, that a unit may name and not hold: one another file declares, or one under a condition. Clang's name of it, and its node.</param>
internal sealed record ClangShare(
    IReadOnlyList<ClangShareReference> References,
    IReadOnlyList<(string From, string To, int Line, string Kind)> Edges,
    IReadOnlyList<(string Node, int Line, string Symbol)> Prototypes,
    IReadOnlyList<(int Line, string Why, string Kind, string Name)> Marks,
    IReadOnlyList<(string Symbol, string Node)> Bodies)
{
    /// <summary>Whether what it says is the same whatever the unit that reads the file is built for.</summary>
    internal bool IsOfAnyProgram { get; } = Prototypes.Count == 0 && References.All(reference => reference.Open.Count == 0 && reference.Suites.Count == 0);

    /// <summary>The symbols it leaves open, each once, in order.</summary>
    internal IReadOnlyList<string> Opens() => [.. References.SelectMany(reference => reference.Open.Select(open => open.Symbol)).Concat(Prototypes.Select(prototype => prototype.Symbol)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    /// <summary>The share <paramref name="kept"/> says.</summary>
    /// <exception cref="FormatException">It says none.</exception>
    internal static ClangShare Read(JsonPart kept)
        => new(
            [.. Rows(kept, "references").Select(row => new ClangShareReference(
                Text(row[0]), Text(row[1]), Text(row[2]), row[3].GetInt32(), row[4].GetBoolean(), Texts(row[5]), Texts(row[6]), row[7].ValueKind == JsonValueKind.Null ? null : Texts(row[7]),
                [.. row[8].EnumerateArray().Select(open => new ClangOpen(Text(open[0]), open[1].GetBoolean(), Texts(open[2])))], Texts(row[9])))],
            [.. Rows(kept, "edges").Select(row => (Text(row[0]), Text(row[1]), row[2].GetInt32(), Text(row[3])))],
            [.. Rows(kept, "prototypes").Select(row => (Text(row[0]), row[1].GetInt32(), Text(row[2])))],
            [.. Rows(kept, "marks").Select(row => (row[0].GetInt32(), Text(row[1]), Text(row[2]), Text(row[3])))],
            BodiesOf(kept.GetProperty("bodies")));

    /// <summary>What <see cref="WriteBodies"/> wrote.</summary>
    internal static IReadOnlyList<(string Symbol, string Node)> BodiesOf(JsonPart kept) => [.. kept.EnumerateArray().Select(row => (Text(row[0]), Text(row[1])))];

    /// <summary>Writes <see cref="Bodies"/>, which are kept beside what the share says too, so they are found without it.</summary>
    internal void WriteBodies(Utf8JsonWriter writer)
    {
        writer.WriteStartArray();

        foreach (var (symbol, node) in Bodies)
        {
            WriteTexts(writer, [symbol, node]);
        }

        writer.WriteEndArray();
    }

    /// <summary>Writes it as <see cref="Read"/> reads it.</summary>
    internal void Write(Utf8JsonWriter writer)
    {
        writer.WriteStartObject();
        writer.WriteStartArray("references");

        foreach (var reference in References)
        {
            writer.WriteStartArray();
            writer.WriteStringValue(reference.From);
            writer.WriteStringValue(reference.Kind);
            writer.WriteStringValue(reference.Name);
            writer.WriteNumberValue(reference.Line);
            writer.WriteBooleanValue(reference.Told);
            WriteTexts(writer, reference.Targets);
            WriteTexts(writer, reference.Perhaps);

            if (reference.Constructor is { } constructor)
            {
                WriteTexts(writer, constructor);
            }
            else
            {
                writer.WriteNullValue();
            }

            writer.WriteStartArray();

            foreach (var open in reference.Open)
            {
                writer.WriteStartArray();
                writer.WriteStringValue(open.Symbol);
                writer.WriteBooleanValue(open.Constructor);
                WriteTexts(writer, open.Nodes);
                writer.WriteEndArray();
            }

            writer.WriteEndArray();
            WriteTexts(writer, reference.Suites);
            writer.WriteEndArray();
        }

        writer.WriteEndArray();
        writer.WriteStartArray("edges");

        foreach (var (from, to, line, kind) in Edges)
        {
            writer.WriteStartArray();
            writer.WriteStringValue(from);
            writer.WriteStringValue(to);
            writer.WriteNumberValue(line);
            writer.WriteStringValue(kind);
            writer.WriteEndArray();
        }

        writer.WriteEndArray();
        writer.WriteStartArray("prototypes");

        foreach (var (node, line, symbol) in Prototypes)
        {
            writer.WriteStartArray();
            writer.WriteStringValue(node);
            writer.WriteNumberValue(line);
            writer.WriteStringValue(symbol);
            writer.WriteEndArray();
        }

        writer.WriteEndArray();
        writer.WriteStartArray("marks");

        foreach (var (line, why, kind, name) in Marks)
        {
            writer.WriteStartArray();
            writer.WriteNumberValue(line);
            writer.WriteStringValue(why);
            writer.WriteStringValue(kind);
            writer.WriteStringValue(name);
            writer.WriteEndArray();
        }

        writer.WriteEndArray();
        writer.WritePropertyName("bodies");
        WriteBodies(writer);
        writer.WriteEndObject();
    }

    /// <summary>Writes <paramref name="texts"/> as a list.</summary>
    internal static void WriteTexts(Utf8JsonWriter writer, IEnumerable<string> texts)
    {
        writer.WriteStartArray();

        foreach (var text in texts)
        {
            writer.WriteStringValue(text);
        }

        writer.WriteEndArray();
    }

    /// <summary>The texts of the list <paramref name="list"/>.</summary>
    internal static IReadOnlyList<string> Texts(JsonPart list) => [.. list.EnumerateArray().Select(Text)];

    /// <summary>The text <paramref name="value"/> is.</summary>
    /// <exception cref="FormatException">It is null.</exception>
    internal static string Text(JsonPart value) => value.GetString() ?? throw new FormatException();

    private static IEnumerable<JsonPart> Rows(JsonPart kept, string name) => kept.GetProperty(name).EnumerateArray();
}

/// <summary>What one unit says of the graph's files it reads.</summary>
/// <param name="Shares">Of each, what it says (<see cref="ClangShare"/>).</param>
/// <param name="Defines">Each body it holds that others may name.</param>
/// <param name="Gives">What gives suites their cases in them.</param>
/// <param name="Tests">Those that hold what may be a test.</param>
/// <param name="Around">Those that hold what runs around every test of a program (<see cref="ClangBinding.IsAround"/>).</param>
internal sealed record ClangShared(IReadOnlyList<(string Path, ClangShare Share)> Shares, IReadOnlyList<ClangDefines> Defines, IReadOnlyList<ClangGives> Gives, IReadOnlyList<string> Tests, IReadOnlyList<string> Around);

/// <summary>
/// Makes what a unit says of each graph file it reads (<see cref="ClangShared"/>) of clang's answer: every link of the file to
/// the node its symbol is declared at, the body where the unit holds it, else its declarations. A node is told by where clang says
/// the declaration's name is written, in the extract the graph holds of that file; a declaration no node stands for is marked, and
/// never the nearest taken. Of a file, what it reads is that file's extract and those of the files it names; nothing of a unit is held once it is made.
/// </summary>
/// <param name="held">The extract the graph holds of a file, by its path.</param>
internal sealed class ClangShares(Func<string, FileExtract?> held)
{
    /// <summary>The unit's own source among its files, which clang names first.</summary>
    private const int Main = 0;

    private readonly Dictionary<string, ILookup<string, ExtractNode>> _named = new(StringComparer.Ordinal);
    private readonly Dictionary<string, NodeLines> _lines = new(StringComparer.Ordinal);

    /// <summary>What <paramref name="unit"/> says.</summary>
    internal ClangShared Of(ClangUnit unit)
    {
        var read = new Unit(unit);
        var shares = new List<(string, ClangShare)>();
        var gives = new HashSet<ClangGives>();
        var (tests, around) = (new List<string>(), new List<string>());

        // The source itself, which clang names first, where the graph holds it.
        var holder = unit.Trees.Index().Where(file => file.Item.Length > 0 && held(file.Item) is not null).Select(file => (int?)file.Index).FirstOrDefault();

        foreach (var (at, path) in unit.Trees.Index().Where(file => file.Item.Length > 0))
        {
            Work.Step();

            if (held(path) is { } extract)
            {
                shares.Add((path, ShareOf(read, at, path, extract, at == holder)));

                if (extract.Nodes.Any(node => node.Listed is not null || node.Test || node.TestByMacro || node.TestByType))
                {
                    tests.Add(path);
                }

                if (extract.Nodes.Any(ClangBinding.IsAround))
                {
                    around.Add(path);
                }

                foreach (var node in extract.Nodes.Where(node => node.SubKind == CodeSubKinds.Fixture))
                {
                    gives.UnionWith(Shared(read, at, node, CFamilyReading.SharedBy(node.Name)).Select(suite => new ClangGives(suite, node.Id.Whole())));
                }
            }
        }

        // A template's body in a file the unit takes in is that file's to say (`ClangShare.Bodies`), and where it is its declaration too, whoever names it reads it.
        var defines = unit.Declarations
            .Where(declaration => declaration.Defines && (unit.Symbols[declaration.Symbol].Shared == ClangSharing.Body
                || (unit.Symbols[declaration.Symbol].Shared == ClangSharing.Template && declaration.File == Main && read.Of[declaration.Symbol].Any(other => !other.Defines))))
            .Select(declaration => (Symbol: unit.Symbols[declaration.Symbol].Id, Node: NodeOf(read, declaration), Path: unit.Trees[declaration.File]))
            .Where(defined => defined.Node is not null)
            .Select(defined => new ClangDefines(defined.Symbol, defined.Node!.Id.Whole(), defined.Path)).Distinct().ToList();

        return new(shares, defines, [.. gives.OrderBy(one => one.Suite, StringComparer.Ordinal).ThenBy(one => one.Node, StringComparer.Ordinal)], tests, around);
    }

    private ClangShare ShareOf(Unit unit, int file, string path, FileExtract extract, bool holdsInstances)
    {
        var references = new Dictionary<(string From, string Kind, string Name, int Line, bool Told), Bound>();
        var edges = new SortedSet<(string From, string To, int Line, string Kind)>();
        var prototypes = new SortedSet<(string Node, int Line, string Symbol)>();
        var marks = new SortedSet<(int Line, string Why, string Kind, string Name)>();

        foreach (var link in unit.Links[file])
        {
            Work.Step();

            // The reader looks for what a macro is used in by the place itself: none is none, whatever the line holds.
            if ((link.Kind != ClangLinkKind.Macro || link.Within >= 0) && Within(unit, path, file, link.Within, link.Line) is { } from)
            {
                Link(unit, link, from, references, edges, marks);
            }
            else if (link.Kind == ClangLinkKind.Macro)
            {
                // Asked on the line before the one place that defines it, as a guard's macro is: whether another value stands already, of which what the file gives it is no part.
                if (unit.Of[link.Symbol].ToList() is [var only] && only.File == file && only.Line == link.Line + 1)
                {
                    continue;
                }

                // Used in no declaration - a condition on the file's lines, a line that is a macro's use alone: by the file as it is loaded.
                edges.UnionWith(Nodes(unit, link.Symbol, link.Line, marks).Where(macro => !CodeGraphOutside.Is(macro)).Select(macro => (CodeGraphIds.FileId(path), macro, link.Line, CodeEdgeKinds.Uses)));
            }
        }

        if (holdsInstances)
        {
            Instances(unit, file, path, references, edges, marks);
        }
        else
        {
            foreach (var use in unit.Uses[file])
            {
                Work.Step();

                if (Within(unit, path, file, use.Within, use.Line) is { } from)
                {
                    var name = unit.Read.Instances[use.Instance].Name;
                    _ = At(references, (from.Id.Whole(), CodeEdgeKinds.Calls, name, use.Line, false)).Targets.Add(UsedAt(path, from, name));
                }
            }
        }

        foreach (var place in unit.Unbound[file])
        {
            Work.Step();

            if (place.Kind == ClangUnboundKind.Macro)
            {
                _ = marks.Add((place.Line, "this macro may be used where nothing says: a file the graph does not hold names it, or a macro joins words that make its name. A change of it is taken for one of all its file is loaded with", CodeGraphResolverMarks.UsesUntold, string.Empty));
                continue;
            }

            if (place.Kind == ClangUnboundKind.Charset)
            {
                _ = marks.Add((place.Line, "the graph reads this file as UTF-8, which its bytes are, and clang in the character set its build names: what is not ASCII in its texts, its comments and its names may be other characters there", CodeGraphResolverMarks.OtherCharset, string.Empty));
                continue;
            }

            _ = marks.Add((
                place.Line,
                place.Kind == ClangUnboundKind.Specialized
                    ? "a template code specializes is given here what depends on another template's parameters: it is linked to the template, and which specialization is made is said nowhere"
                    : place.Kind == ClangUnboundKind.Range
                    ? "a loop over a range calls here what is no member of the range's type or its iterator's: a function clang finds by its arguments' types, which its library does not say"
                    : "a name clang binds to nothing here: it depends on a template's parameters, and what an instance runs is linked where the instance is used; or it is called through a value",
                ClangMarks.Dependent,
                place.Name));
        }

        // Its reader's own, which bear its mark whatever became of the file since.
        foreach (var reference in extract.References.Where(reference => reference.Probe))
        {
            Work.Step();
            Macro(unit, file, path, reference, references);
        }

        foreach (var declaration in unit.Declared[file].Where(declaration => !declaration.Defines))
        {
            Work.Step();

            if (NodeOf(unit, declaration) is not { Prototype: true } prototype)
            {
                continue;
            }

            var symbol = unit.Read.Symbols[declaration.Symbol];
            var bodies = unit.Of[declaration.Symbol].Where(other => other.Defines).Select(other => NodeOf(unit, other)).OfType<ExtractNode>().ToList();
            edges.UnionWith(bodies.Where(body => body.Id != prototype.Id).Select(body => (prototype.Id.Whole(), body.Id.Whole(), declaration.Line, CodeEdgeKinds.Declares)));

            if (bodies.Count == 0 && symbol.Shared != ClangSharing.None)
            {
                _ = prototypes.Add((prototype.Id.Whole(), declaration.Line, symbol.Id));
            }
        }

        return new(
            [.. references.OrderBy(one => one.Key.Line).ThenBy(one => one.Key.Kind, StringComparer.Ordinal).ThenBy(one => one.Key.Name, StringComparer.Ordinal).ThenBy(one => one.Key.From, StringComparer.Ordinal).ThenBy(one => one.Key.Told)
                .Select(one => new ClangShareReference(
                    one.Key.From, one.Key.Kind, one.Key.Name, one.Key.Line, one.Key.Told, [.. one.Value.Targets], [.. one.Value.Perhaps], one.Value.Constructor is { } constructor ? [.. constructor] : null,
                    [.. one.Value.Open.OrderBy(open => open.Key.Symbol, StringComparer.Ordinal).ThenBy(open => open.Key.Constructor).Select(open => new ClangOpen(open.Key.Symbol, open.Key.Constructor, open.Value))],
                    [.. one.Value.Suites]))],
            [.. edges],
            [.. prototypes],
            [.. marks],
            file == Main ? [] : [.. unit.Declared[file].Where(declaration => declaration.Defines && unit.Read.Symbols[declaration.Symbol].Shared == ClangSharing.Template && unit.Of[declaration.Symbol].Any(other => !other.Defines))
                .Select(declaration => (declaration.Symbol, unit.Read.Symbols[declaration.Symbol].Id, Node: NodeOf(unit, declaration)))
                .Where(body => body.Node is { } node && (CFamilyReading.IsConditional(node) || !unit.Of[body.Symbol].Any(other => !other.Defines && other.File == file)))
                .Select(body => (body.Id, body.Node!.Id.Whole())).Distinct().OrderBy(body => body.Id, StringComparer.Ordinal)]);
    }

    /// <summary>
    /// The id of what the declaration <paramref name="from"/> of the header at <paramref name="path"/> uses of the template named <paramref name="name"/>, whichever source takes it in:
    /// the header says its place leads there, on the place's own line and alike for each of them, and each source what that comes to in its unit.
    /// </summary>
    private static string UsedAt(string path, ExtractNode from, string name) => CodeGraphGeneratedMember.InFile(path, $"{name} in {from.Id.Whole()}");

    /// <summary>
    /// Links each place of the unit that uses an instance of a template to what the instance comes to (<see cref="ClangInstances"/>), a declaration only the compiler
    /// makes (<see cref="CodeGraphGeneratedMember"/>), and says what each of those runs: all of it in the one file the unit is of, once, whatever header
    /// a place stands in, by what the header says the place uses (<see cref="UsedAt"/>) - a header's own share then says nothing of an instance, and is one however many units read it -, so what a place comes to through one
    /// is the graph's to walk, never written at the place.
    /// </summary>
    private void Instances(
        Unit unit,
        int file,
        string path,
        Dictionary<(string From, string Kind, string Name, int Line, bool Told), Bound> references,
        SortedSet<(string From, string To, int Line, string Kind)> edges,
        SortedSet<(int Line, string Why, string Kind, string Name)> marks)
    {
        var uses = new List<(string Path, ExtractNode From, ClangInstanceUse Use)>();

        foreach (var use in unit.Read.Uses)
        {
            Work.Step();

            if (unit.Read.Trees[use.File] is { Length: > 0 } standing && held(standing) is not null && Within(unit, standing, use.File, use.Within, use.Line) is { } from)
            {
                uses.Add((standing, from, use));
            }
        }

        if (uses.Count == 0)
        {
            return;
        }

        // The line of a header is none of this file's.
        var first = uses.Where(use => use.Use.File == file).Select(use => use.Use.Line).DefaultIfEmpty(1).Min();
        var nodes = new Dictionary<int, IReadOnlyList<(string Node, string Kind)>>();
        var instances = new ClangInstances(unit.Read.Instances, uses.Select(use => use.Use.Instance), instance => instance.Runs.SelectMany(run => nodes.TryGetValue(run, out var known) ? known : nodes[run] = Run(run))
            .Concat(instance.Measures.SelectMany(type => Nodes(unit, type, first, marks)).Where(node => !CodeGraphOutside.Is(node)).Select(node => (node, CodeEdgeKinds.Measures))));

        foreach (var (standing, from, use) in uses)
        {
            if (instances.Of(use.Instance) is not { } set)
            {
                continue;
            }

            var name = unit.Read.Instances[use.Instance].Name;

            if (use.File == file)
            {
                _ = At(references, (from.Id.Whole(), CodeEdgeKinds.Calls, name, use.Line, false)).Targets.Add(IdOf(set));
            }
            else
            {
                _ = edges.Add((UsedAt(standing, from, name), IdOf(set), first, CodeEdgeKinds.Calls));
            }
        }

        foreach (var set in instances.All)
        {
            Work.Step();
            edges.UnionWith(set.Runs.Select(run => (IdOf(set), run.Node, first, run.Kind)));
            edges.UnionWith(set.Next.Select(next => (IdOf(set), IdOf(next), first, CodeEdgeKinds.Calls)));
            marks.UnionWith(set.Open.Select(name => (first, $"'{set.Shown}', an instance of a template used from here on, means '{name}' and clang's library does not say which", ClangMarks.Dependent, name)));
        }

        // It is of the file the unit is of: two programs of a tree may each give a template a type of one name.
        string IdOf(ClangInstances.Set set) => set.Id ??= CodeGraphGeneratedMember.InFile(path, $"{set.Shown} #{set.Digest}");

        IReadOnlyList<(string, string)> Run(int run)
        {
            var kind = unit.Read.Symbols[run].Kind switch { ClangSymbolKind.Type => CodeEdgeKinds.References, ClangSymbolKind.Function or ClangSymbolKind.Constructor => CodeEdgeKinds.Calls, _ => CodeEdgeKinds.Uses };
            return [.. Nodes(unit, run, first, marks).Where(node => !CodeGraphOutside.Is(node)).Select(node => (node, kind))];
        }
    }

    private void Link(
        Unit unit,
        ClangLink link,
        ExtractNode from,
        Dictionary<(string From, string Kind, string Name, int Line, bool Told), Bound> references,
        SortedSet<(string From, string To, int Line, string Kind)> edges,
        SortedSet<(int Line, string Why, string Kind, string Name)> marks)
    {
        var symbol = unit.Read.Symbols[link.Symbol];
        var made = symbol.Kind == ClangSymbolKind.Constructor && symbol.Of >= 0;
        var named = made ? symbol.Of : link.Symbol;
        var name = unit.Read.Symbols[named].Name;

        if (name.Length == 0)
        {
            return;
        }

        var targets = Nodes(unit, named, link.Line, marks);
        var own = from.Id.Whole();

        // What a test framework's macro writes for itself - its class, what registers it - is the macro's own, and no link of the test's.
        if (IsMacros(from))
        {
            // What no node stands for here may have its body in another file, as a function a class declares as its friend alone: it is asked for by its symbol, as from any other code.
            var isElsewhere = targets.Count == 0 && IsOpen(unit, named);
            targets = [.. targets.Where(id => id != own && !CodeGraphOutside.Is(id))];

            // How a value of that class lies, the fixture it is built on in it, no code of the test goes by.
            if (link.Kind == ClangLinkKind.Override || (targets.Count == 0 && !isElsewhere) || (link.Kind == ClangLinkKind.Layout && link.Within >= 0 && unit.Read.Symbols[link.Within].Kind == ClangSymbolKind.Type))
            {
                return;
            }
        }

        switch (link.Kind)
        {
            case ClangLinkKind.Override:
                // Whoever calls the one overridden may run this one.
                edges.UnionWith(targets.Select(over => (over, own, link.Line, CodeEdgeKinds.Dispatches)));
                break;

            default:
                break;
        }

        var kind = link.Kind switch
        {
            ClangLinkKind.Base => IsMacros(from) ? CodeEdgeKinds.References : CodeEdgeKinds.Inherits,
            ClangLinkKind.Override => CodeEdgeKinds.Overrides,
            ClangLinkKind.Call or ClangLinkKind.DispatchedCall => made ? CodeEdgeKinds.Instantiates : CodeEdgeKinds.Calls,
            ClangLinkKind.Macro => CodeEdgeKinds.Uses,
            ClangLinkKind.Layout => CodeEdgeKinds.Measures,
            _ => symbol.Kind == ClangSymbolKind.Type ? CodeEdgeKinds.References : CodeEdgeKinds.Uses,
        };

        var bound = At(references, (own, kind, name, link.Line, false));
        Take(named, targets, constructor: false);

        // One written, else what the compiler makes, which stands for the type itself.
        if (made)
        {
            bound.Constructor ??= new(StringComparer.Ordinal);

            if (unit.Of[link.Symbol].Count > 0 || OfModule(unit, link.Symbol) is { Kind: not CodeNodeKinds.Type })
            {
                Take(link.Symbol, Nodes(unit, link.Symbol, link.Line, marks), constructor: true);
            }
            else
            {
                bound.Constructor.UnionWith(targets);
            }
        }

        void Take(int of, IReadOnlyList<string> nodes, bool constructor)
        {
            var said = unit.Read.Symbols[of];

            if (IsOpen(unit, of))
            {
                bound.Open[(said.Id, constructor)] = nodes;
            }
            else
            {
                (constructor ? bound.Constructor! : bound.Targets).UnionWith(nodes);
            }
        }
    }

    /// <summary>Whether the body of the symbol <paramref name="at"/>, which <paramref name="unit"/> declares or a module it takes in does, is one another unit may hold, and this one does not. Of what a module declares, the module's own unit says whether that is its body.</summary>
    private bool IsOpen(Unit unit, int at)
        => unit.Read.Symbols[at].Shared != ClangSharing.None && !unit.Of[at].Any(declaration => declaration.Defines) && (unit.Of[at].Count > 0 || OfModule(unit, at) is not null);

    /// <summary>
    /// The nodes the symbol <paramref name="at"/> of <paramref name="unit"/> is declared at: its body's where the unit holds it, else each
    /// declaration's; what stands in none of the graph's files by its outside id. Marked at <paramref name="line"/> where no node stands
    /// for a declaration, and where the graph's file holds none clang said.
    /// </summary>
    private IReadOnlyList<string> Nodes(Unit unit, int at, int line, SortedSet<(int Line, string Why, string Kind, string Name)> marks)
    {
        var symbol = unit.Read.Symbols[at];
        var declared = unit.Of[at];

        if (declared.Count == 0)
        {
            if (symbol.File < 0)
            {
                return [];
            }

            if (unit.Read.Trees[symbol.File] is not { Length: > 0 } path)
            {
                return [CodeGraphOutside.Of(Path.GetFileName(unit.Read.Files[symbol.File]), Offsets.Replace(symbol.Id, "@@"))];
            }

            if (OfModule(unit, at) is { } given)
            {
                return [given.Id.Whole()];
            }

            Unplaced(path, symbol.Line);
            return [];
        }

        var nodes = new List<string>();

        foreach (var one in declared.Any(declaration => declaration.Defines) ? declared.Where(declaration => declaration.Defines) : declared)
        {
            Work.Step();

            // What a framework's macro writes - a test's class, a suite's type - stands for that macro's node.
            if ((NodeOf(unit, one) ?? MacroAt(unit.Read.Trees[one.File], one.Line)) is { } node)
            {
                nodes.Add(node.Id.Whole());
            }
            else
            {
                Unplaced(unit.Read.Trees[one.File], one.Line);
            }
        }

        return [.. nodes.Distinct(StringComparer.Ordinal)];

        // The one macro the reader makes no node of, of a file it reads, is a header's guard that has no text, which each such header tests: nothing the graph lacks.
        void Unplaced(string path, int declaredAt)
            => _ = (symbol.Kind != ClangSymbolKind.Macro || held(path) is null) && marks.Add((line, $"'{symbol.Name}' is declared in '{path}' at line {declaredAt.ToString(CultureInfo.InvariantCulture)}, where the graph holds no node of it", CodeGraphResolverMarks.Unplaced, string.Empty));
    }

    /// <summary>
    /// Where clang's name of a library's template that is given a lambda says at which byte of its file the lambda begins: left out, or what gives one would be another code
    /// wherever a line above it is edited.
    /// </summary>
    private static readonly Regex Offsets = LinearRegex.Compile("@[0-9]+@");

    /// <summary>The node of <paramref name="declared"/>: of its name, the innermost that holds its line, and of several that begin alike the one of its number.</summary>
    private ExtractNode? NodeOf(Unit unit, ClangDeclaration declared)
    {
        var holding = Named(unit.Read.Trees[declared.File])[unit.Read.Symbols[declared.Symbol].Name].Where(node => node.Start <= declared.Line && declared.Line <= node.End).ToList();

        if (holding.Count == 0)
        {
            return MacrosOwn(unit.Read.Trees[declared.File], unit.Read.Symbols[declared.Symbol].Name, declared.Line);
        }

        if (holding.Count == 1)
        {
            return holding[0];
        }

        var start = holding.Max(node => node.Start);
        var alike = holding.Where(node => node.Start == start).ToList();
        return alike.Count == 1 ? alike[0] : unit.Nth(declared) is var nth and > 0 && nth <= alike.Count ? alike[nth - 1] : null;
    }

    /// <summary>
    /// The node of what <paramref name="unit"/> names and declares nowhere, where the graph's file clang says it is of holds one: what a module gives, whose file clang takes in as it is made, none of its declarations walked. Null of any the unit declares.
    /// </summary>
    private ExtractNode? OfModule(Unit unit, int at)
        => unit.Of[at].Count == 0 && unit.Read.Symbols[at] is { File: >= 0 } symbol && unit.Read.Trees[symbol.File].Length > 0 ? NodeOf(unit, new ClangDeclaration(at, symbol.File, symbol.Line, Column: 0, symbol.Line, Defines: false)) : null;

    /// <summary>
    /// The node at <paramref name="line"/> that was read as the use of a macro named <paramref name="name"/>, where clang says a declaration of that name stands: a function, then, and no macro -
    /// <c>ONIDLE(Event) {...}</c> under its type, whose parameter has no name (<see cref="CFamilyReading"/>). Null where none is there.
    /// </summary>
    private ExtractNode? MacrosOwn(string path, string name, int line)
        => Lines(path).At(line) is { TestByMacro: true } use && use.Name.StartsWith(name, StringComparison.Ordinal) && use.Name.AsSpan(name.Length).TrimStart().StartsWith("(") ? use : null;

    /// <summary>The node <paramref name="line"/> is made in: that of the declaration clang says it is within, else - a test a macro writes, whose names are none of its own - the innermost that holds its line.</summary>
    private ExtractNode? Within(Unit unit, string path, int file, int within, int line)
    {
        if (within >= 0)
        {
            foreach (var one in unit.Of[within].Where(one => one.File == file))
            {
                if (NodeOf(unit, one) is { } node && node.Start <= line && line <= node.End)
                {
                    return node;
                }
            }
        }

        return Lines(path).At(line);
    }

    /// <summary>Whether <paramref name="node"/> is what a test framework's macro declares: a test, a suite, what gives a suite's tests their cases, a fixture of the whole program, or what another macro declares that may be a test.</summary>
    private static bool IsMacros(ExtractNode node) => (node.Test && !node.Textual) || node.TestByMacro || node.SubKind is CFamilyReading.SuiteKind or CFamilyReading.GlobalFixtureKind or CodeSubKinds.Fixture;

    /// <summary>The node of the framework's macro that holds <paramref name="line"/> of the file at <paramref name="path"/>; null where none does.</summary>
    private ExtractNode? MacroAt(string path, int line) => Lines(path).At(line) is { } node && IsMacros(node) ? node : null;

    /// <summary>
    /// What a test framework's macro says its own node is linked to: <paramref name="reference"/>, its reader's own, by what
    /// clang bound where the macro stands. The node of its own file it names is itself; the fixture it makes and the function
    /// it runs are what clang bound of that name in what the macro wrote; what gives a suite's tests their cases is each node
    /// that names or writes what the test's macro does too, in whatever unit. What clang bound nothing for is kept with no target, a
    /// <see cref="ExtractReference.Probe"/>, as each of these is, so the file bound again is told it again.
    /// </summary>
    private void Macro(Unit unit, int file, string path, ExtractReference reference, Dictionary<(string From, string Kind, string Name, int Line, bool Told), Bound> references)
    {
        if (Lines(path).Of(reference.From) is not { } from || !(from.Textual || IsMacros(from)))
        {
            return;
        }

        var bound = At(references, (reference.From.Whole(), reference.Kind, reference.Name, reference.Line, true));

        // The macros of that name the unit reads: one name is one macro to a preprocessor, whatever wrote it.
        if (from.Textual)
        {
            var macros = unit.Macros[reference.Name].SelectMany(symbol => unit.Of[symbol]).Select(one => NodeOf(unit, one)).OfType<ExtractNode>().Where(node => node.Id != from.Id).Select(node => node.Id.Whole()).ToHashSet(StringComparer.Ordinal);
            bound.Targets.UnionWith(macros);

            if (macros.Count > 1)
            {
                bound.Perhaps.UnionWith(macros);
            }

            return;
        }

        switch (reference.Qualifier)
        {
            case { Kind: CodeQualifierKinds.Own, Name: { } own }:
                _ = bound.Targets.Add(own.Whole());
                break;

            case { Kind: CodeQualifierKinds.Fixture }:
                bound.Suites.UnionWith(Shared(unit, file, from, CFamilyReading.SharedBy(reference.Name)));
                break;

            // Boost runs these of a fixture that has them, or whose base does.
            case { Kind: CodeQualifierKinds.Type, Name: { } fixture } when reference.Kind == CodeEdgeKinds.Calls:
                bound.Targets.UnionWith(Members(unit, Made(type: true, fixture.PastLastDot()).Select(made => made.Symbol), reference.Name).Select(member => member.Id.Whole()));
                break;

            default:
                if (reference.Kind is CodeEdgeKinds.Instantiates or CodeEdgeKinds.Calls)
                {
                    bound.Targets.UnionWith(Made(reference.Kind != CodeEdgeKinds.Calls, reference.Name).Select(made => made.Node.Id.Whole()));

                    // A macro another is given clang says of no line: it tells no use of one within a macro's text.
                    if (from.TestByMacro && bound.Targets.Count == 0)
                    {
                        bound.Targets.UnionWith(unit.Macros[reference.Name].SelectMany(symbol => unit.Of[symbol]).Select(one => NodeOf(unit, one)).OfType<ExtractNode>().Select(node => node.Id.Whole()));
                    }
                }

                break;
        }

        // Each node of the tree clang bound that name to, a type or what a call runs, in what the macro wrote, with its symbol.
        IEnumerable<(int Symbol, ExtractNode Node)> Made(bool type, string name)
            => unit.LinksOn[(file, reference.Line)].Select(link => link.Symbol)
                .Where(symbol => unit.Read.Symbols[symbol] is var said && said.Name == name && said.Kind == ClangSymbolKind.Type == type)
                .Distinct()
                .SelectMany(symbol => unit.Of[symbol].Select(one => (symbol, Node: NodeOf(unit, one))))
                .Where(made => made.Node is not null)
                .Select(made => (made.symbol, made.Node!));
    }

    /// <summary>The members named <paramref name="name"/> of each type of <paramref name="types"/>: its own, else those of the bases clang says it has, any number of them up.</summary>
    private IEnumerable<ExtractNode> Members(Unit unit, IEnumerable<int> types, string name)
    {
        var seen = types.ToHashSet();
        var left = new Queue<int>(seen);

        while (left.TryDequeue(out var type))
        {
            Work.Step();
            var own = unit.Of[type].Where(one => one.Defines)
                .SelectMany(one => NodeOf(unit, one) is { } node ? Named(unit.Read.Trees[one.File])[name].Where(member => member.Parent == node.Id) : []).ToList();

            foreach (var member in own)
            {
                yield return member;
            }

            foreach (var from in own.Count > 0 ? [] : unit.Bases[type].Where(seen.Add))
            {
                left.Enqueue(from);
            }
        }
    }

    /// <summary>The places that tell the suite <paramref name="suite"/>, of what the macro of <paramref name="node"/> names or writes: the suite's own class, and what the framework's macros write under its name.</summary>
    private static IEnumerable<string> Shared(Unit unit, int file, ExtractNode node, string suite)
        => Enumerable.Range(node.Start, node.End - node.Start + 1)
            .SelectMany(line => unit.LinksOn[(file, line)].Select(link => link.Symbol).Concat(unit.DeclaredOn[(file, line)].Select(declaration => declaration.Symbol)))
            .Distinct()
            .Where(symbol => unit.Read.Symbols[symbol].Name.Contains(suite, StringComparison.Ordinal))
            .SelectMany(symbol => unit.Of[symbol].Select(one => $"{unit.Read.Trees[one.File]}:{one.Line.ToString(CultureInfo.InvariantCulture)}:{unit.Read.Symbols[symbol].Name}"))
            .Distinct(StringComparer.Ordinal);

    private static Bound At(Dictionary<(string From, string Kind, string Name, int Line, bool Told), Bound> references, (string From, string Kind, string Name, int Line, bool Told) key)
        => references.TryGetValue(key, out var bound) ? bound : references[key] = new();

    private NodeLines Lines(string path) => _lines.TryGetValue(path, out var lines) ? lines : _lines[path] = new(held(path)?.Nodes ?? []);

    private ILookup<string, ExtractNode> Named(string path)
        => _named.TryGetValue(path, out var named) ? named : _named[path] = (held(path)?.Nodes ?? []).ToLookup(node => node.Name, StringComparer.Ordinal);

    /// <summary>What a reference is bound to.</summary>
    private sealed class Bound
    {
        internal SortedSet<string> Targets { get; } = new(StringComparer.Ordinal);

        internal SortedSet<string> Perhaps { get; } = new(StringComparer.Ordinal);

        internal SortedSet<string>? Constructor { get; set; }

        internal Dictionary<(string Symbol, bool Constructor), IReadOnlyList<string>> Open { get; } = [];

        internal SortedSet<string> Suites { get; } = new(StringComparer.Ordinal);
    }

    /// <summary>What a unit says, by where it is asked: by its files, their lines and its symbols.</summary>
    private sealed class Unit
    {
        private readonly Lazy<Dictionary<(int File, int Line, int Column, string Name), int>> _nth;

        internal Unit(ClangUnit read)
        {
            Read = read;
            Links = Work.Each(read.Links).ToLookup(link => link.File);
            Unbound = read.Unbound.ToLookup(place => place.File);
            Uses = read.Uses.ToLookup(use => use.File);
            Declared = Work.Each(read.Declarations).ToLookup(declaration => declaration.File);
            Of = [.. Enumerable.Range(0, read.Symbols.Count).Select(_ => new List<ClangDeclaration>())];

            foreach (var declaration in read.Declarations)
            {
                Of[declaration.Symbol].Add(declaration);
            }

            _linksOn = new(() => read.Links.ToLookup(link => (link.File, link.Line)));
            _declaredOn = new(() => read.Declarations.ToLookup(declaration => (declaration.File, declaration.Line)));
            _bases = new(() => read.Links.Where(link => link.Kind == ClangLinkKind.Base && link.Within >= 0).ToLookup(link => link.Within, link => link.Symbol));
            _macros = new(() => read.Symbols.Index().Where(symbol => symbol.Item.Kind == ClangSymbolKind.Macro).ToLookup(symbol => symbol.Item.Name, symbol => symbol.Index, StringComparer.Ordinal));

            // Several of one name on one line are told apart by their order, as the file's reader gives them.
            _nth = new(() =>
            {
                var last = new Dictionary<(int, int, string), int>();
                var nth = new Dictionary<(int, int, int, string), int>();

                foreach (var declaration in read.Declarations)
                {
                    var name = read.Symbols[declaration.Symbol].Name;

                    if (!nth.ContainsKey((declaration.File, declaration.Line, declaration.Column, name)))
                    {
                        nth[(declaration.File, declaration.Line, declaration.Column, name)] = last[(declaration.File, declaration.Line, name)] = last.GetValueOrDefault((declaration.File, declaration.Line, name)) + 1;
                    }
                }

                return nth;
            });
        }

        private readonly Lazy<ILookup<(int File, int Line), ClangLink>> _linksOn;
        private readonly Lazy<ILookup<(int File, int Line), ClangDeclaration>> _declaredOn;
        private readonly Lazy<ILookup<int, int>> _bases;
        private readonly Lazy<ILookup<string, int>> _macros;

        internal ClangUnit Read { get; }

        internal ILookup<int, ClangLink> Links { get; }

        internal ILookup<int, ClangUnbound> Unbound { get; }

        internal ILookup<int, ClangInstanceUse> Uses { get; }

        internal ILookup<int, ClangDeclaration> Declared { get; }

        /// <summary>Where each symbol is declared in the graph's files, by its place among the unit's.</summary>
        internal IReadOnlyList<List<ClangDeclaration>> Of { get; }

        internal ILookup<(int File, int Line), ClangLink> LinksOn => _linksOn.Value;

        internal ILookup<(int File, int Line), ClangDeclaration> DeclaredOn => _declaredOn.Value;

        /// <summary>The symbol of each base of each type, by the type's.</summary>
        internal ILookup<int, int> Bases => _bases.Value;

        /// <summary>The macros it defines, by name.</summary>
        internal ILookup<string, int> Macros => _macros.Value;

        /// <summary>Which of its name on its line <paramref name="declaration"/> is, from 1; 0 of one the unit does not declare.</summary>
        internal int Nth(ClangDeclaration declaration) => _nth.Value.GetValueOrDefault((declaration.File, declaration.Line, declaration.Column, Read.Symbols[declaration.Symbol].Name));
    }

    /// <summary>
    /// The innermost node that holds each line of a file: told of every line in one pass, for nodes stand in one another - of
    /// two that begin on one line, the one that ends first, and of two alike the later.
    /// </summary>
    internal sealed class NodeLines
    {
        private readonly List<ExtractNode?> _lines = [null];
        private readonly Dictionary<QualifiedName, ExtractNode> _byId = [];

        internal NodeLines(IReadOnlyList<ExtractNode> nodes)
        {
            var around = new Stack<ExtractNode>();

            foreach (var node in nodes.OrderBy(node => node.Start).ThenByDescending(node => node.End))
            {
                Work.Step();
                _byId[node.Id] = node;
                To(node.Start - 1, around);
                around.Push(node);
            }

            To(nodes.Count == 0 ? 0 : nodes.Max(node => node.End), around);
        }

        /// <summary>The node of the id <paramref name="id"/>; null where none has it.</summary>
        internal ExtractNode? Of(QualifiedName id) => _byId.GetValueOrDefault(id);

        /// <summary>The innermost node that holds <paramref name="line"/>; null where none does.</summary>
        internal ExtractNode? At(int line) => line < _lines.Count ? _lines[line] : null;

        /// <summary>Tells each line up to <paramref name="last"/> not told yet by the nodes begun.</summary>
        private void To(int last, Stack<ExtractNode> around)
        {
            while (_lines.Count <= last)
            {
                while (around.TryPeek(out var top) && top.End < _lines.Count)
                {
                    around.Pop();
                }

                _lines.Add(around.TryPeek(out var inner) ? inner : null);
            }
        }
    }
}
