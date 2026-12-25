using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Json;
using DssHarness.Core.Runners;
using DssHarness.Core.Schemas;

namespace DssHarness.Core.Agents;

/// <summary>
/// <c>run_runner</c>'s <c>inputs</c>: the member its schema says - one closed object whose properties are the inputs an
/// agent's call may give a value, of every runner the run declares, by name, each typed by its kind, and a nested
/// <c>anyOf</c> of the forms at a name runners declare differently, never one at the schema's top, which the Claude API
/// refuses - and the text each value a call gives reaches the runner service as. The runner service is the authority: it
/// holds each value to the chosen runner's own declaration (<see cref="ActionInput.Refusal"/>) and refuses a name that
/// runner does not declare, naming its inputs (<see cref="CommandLineInputs.RequireRead"/>).
/// </summary>
public static class AgentRunnerInputs
{
    /// <summary>
    /// The inputs of <paramref name="file"/> - the steps a run runs - an agent's call may give a value: each that declares a
    /// kind, the action's and then each step's own, in the file's order.
    /// </summary>
    /// <param name="file">The action file, its steps those a run of the runner runs.</param>
    public static IReadOnlyList<ActionInput> Givable(ActionFile file)
    {
        ArgumentNullException.ThrowIfNull(file);

        return [.. Work.Each(file.Inputs.Concat(file.Steps.SelectMany(step => step.Inputs))).Where(input => input.Kind is not null)];
    }

    /// <summary>
    /// The <c>inputs</c> member of <c>run_runner</c>'s schema: a closed object with a property for each name an input of
    /// <paramref name="inputs"/> takes, in the order of the names. A property is the form every runner declaring the name
    /// declares, where they declare one, and an <c>anyOf</c> of the forms they declare where they differ; each form says
    /// the runners that take it, with the input's own description.
    /// </summary>
    /// <param name="runners">The runners the run declares, by name, in the order the schema names them.</param>
    /// <param name="inputs">The inputs each runner's call may give a value (<see cref="Givable"/>), by the runner's name; a runner with none is left out.</param>
    public static JsonObject Member(IReadOnlyList<string> runners, IReadOnlyDictionary<string, IReadOnlyList<ActionInput>> inputs)
    {
        ArgumentNullException.ThrowIfNull(runners);
        ArgumentNullException.ThrowIfNull(inputs);

        var known = new Dictionary<(string Name, string Form), Form>();
        var named = new Dictionary<string, List<Form>>(StringComparer.Ordinal);

        foreach (var runner in Work.Each(runners))
        {
            if (!inputs.TryGetValue(runner, out var declared))
            {
                continue;
            }

            foreach (var input in Work.Each(declared))
            {
                var shape = Shape(input);
                var key = (input.Name, shape.ToJsonString());

                if (!known.TryGetValue(key, out var form))
                {
                    known[key] = form = new Form(shape);
                    (named.TryGetValue(input.Name, out var forms) ? forms : named[input.Name] = []).Add(form);
                }

                form.TakenBy(runner, input.Description);
            }
        }

        var properties = new JsonObject();

        foreach (var (name, forms) in named.OrderBy(each => each.Key, StringComparer.Ordinal))
        {
            properties[name] = forms is [var only]
                ? only.Said()
                : new JsonObject
                {
                    ["anyOf"] = new JsonArray([.. forms.Select(form => (JsonNode)form.Said())]),
                    ["description"] = "Its form is the runner's: each says the runners that take it.",
                };
        }

        return new JsonObject
        {
            ["type"] = "object",
            ["additionalProperties"] = false,
            ["properties"] = properties,
            ["description"] = "A value for each input of the runner's action you give, by the input's name, of the input's kind - each says the "
                + "runners that take it, and one the runner you name does not declare is refused; the rest take what the runner's .env "
                + "supplies, else their defaults. Never a secret, never one the runner's .env or its secrets supply.",
        };
    }

    /// <summary>
    /// The text each value of <paramref name="given"/> - a call's <c>inputs</c>, held to its schema - reaches the runner
    /// service as, by the input's name: a string as it is, a whole number as the plain decimal digits of the one exact reading
    /// of it within the bounds the schema held it to (<see cref="JsonSchemaSubset.WholeDigits"/>, <see cref="WholeBounds"/>)
    /// - <c>7.0</c>, <c>1e2</c> and <c>-0</c> as <c>7</c>, <c>100</c> and
    /// <c>0</c>, the digits the runner's declaration reads - a boolean as <c>true</c> or <c>false</c>, and a list's items each so, as a list's value is written (<see cref="ActionInput.ListValue"/>) - none, empty. Or why the call is
    /// refused: an item that is not one word - empty, or holding white space - which no item of any kind is, and which
    /// joined would part as items it never gave.
    /// </summary>
    /// <param name="given">The call's <c>inputs</c>; null where it gives none.</param>
    /// <param name="bounds">The bounds the schema holds each whole number of them to, by the input's name (<see cref="WholeBounds"/>).</param>
    public static (IReadOnlyDictionary<string, string> Texts, string? Refusal) Texts(JsonObject? given, IReadOnlyDictionary<string, (string Least, string Most)> bounds)
    {
        ArgumentNullException.ThrowIfNull(bounds);

        var texts = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var (name, value) in Work.Each(given ?? new JsonObject()))
        {
            if (value is not JsonArray items)
            {
                texts[name] = Text(name, value, bounds);
                continue;
            }

            if (ActionInput.ListValue(Work.Each(items).Select(item => Text(name, item, bounds)), out var notOneWord) is not { } listed)
            {
                return (texts, $"inputs gives '{name}' the item '{notOneWord}', which is not one word: each item of a list is a word of its own, empty of white space");
            }

            texts[name] = listed;
        }

        return (texts, null);
    }

    /// <summary>
    /// The text a scalar value of the input <paramref name="name"/> - a call's, held to its schema - reaches the runner
    /// service as, and so the command lines its legs run: what a secret is looked for in. A whole number's digits are asked
    /// within the bounds the schema held it to (<paramref name="bounds"/>), never of a number none bounds.
    /// </summary>
    /// <param name="name">The input's name, as a refusal names it.</param>
    /// <param name="value">The value: a string, a whole number its schema's bounds hold, or a boolean.</param>
    /// <param name="bounds">The bounds the schema holds each whole number of a call's inputs to, by the input's name (<see cref="WholeBounds"/>).</param>
    internal static string Text(string name, JsonNode? value, IReadOnlyDictionary<string, (string Least, string Most)> bounds) => value?.GetValueKind() switch
    {
        JsonValueKind.String => value!.GetValue<string>(),
        JsonValueKind.Number => (bounds.TryGetValue(name, out var held) ? JsonSchemaSubset.WholeDigits(value, held.Least, held.Most) : null)
            ?? throw new InvalidOperationException($"inputs.{name} holds {value!.ToJsonString()}, which is no whole number within the bounds the schema holds it to, and the schema takes no other number."),
        JsonValueKind.True => InputKinds.True,
        JsonValueKind.False => InputKinds.False,
        var kind => throw new InvalidOperationException($"inputs.{name} holds {(kind is { } held ? held.ToString() : "null")}, which the schema takes for no input."),
    };

    /// <summary>
    /// The bounds <c>run_runner</c>'s schema holds a whole number of a call's <c>inputs</c> to, by the input's name, as
    /// <see cref="Member"/> writes them: of every runner of <paramref name="runners"/> that declares the name an integer, or a
    /// list of them, the least of their leasts and the most of their mosts, each as its form says it - 0 and the most a
    /// long holds where it declares none (<see cref="Runtime.AgentTools.WholeNumber(string?, JsonNode, JsonNode?)"/>) - so
    /// a value the schema took stands within them, and its digits (<see cref="Text"/>) are no more than they allow. Work
    /// linear in the declarations and their digits.
    /// </summary>
    /// <param name="runners">The runners the run declares, by name, as <see cref="Member"/> is given them.</param>
    /// <param name="inputs">The inputs each runner's call may give a value, by the runner's name, as <see cref="Member"/> is given them.</param>
    public static IReadOnlyDictionary<string, (string Least, string Most)> WholeBounds(IReadOnlyList<string> runners, IReadOnlyDictionary<string, IReadOnlyList<ActionInput>> inputs)
    {
        ArgumentNullException.ThrowIfNull(runners);
        ArgumentNullException.ThrowIfNull(inputs);

        var bounds = new Dictionary<string, (string Least, string Most)>(StringComparer.Ordinal);

        foreach (var runner in Work.Each(runners))
        {
            if (!inputs.TryGetValue(runner, out var declared))
            {
                continue;
            }

            foreach (var input in Work.Each(declared).Where(input => input.FormKind == InputKind.Integer))
            {
                var form = Shape(input, InputKind.Integer);
                var (least, most) = (form["minimum"]!.ToJsonString(), form["maximum"]!.ToJsonString());

                bounds[input.Name] = bounds.TryGetValue(input.Name, out var held)
                    ? (JsonSchemaSubset.CompareNumbers(least, held.Least) < 0 ? least : held.Least, JsonSchemaSubset.CompareNumbers(most, held.Most) > 0 ? most : held.Most)
                    : (least, most);
            }
        }

        return bounds;
    }

    /// <summary>
    /// The form of <paramref name="input"/> as its property says it, without the runners that take it: its kind's type - a
    /// choice's values, an integer's bounds, a list's items and their bounds - and in words what the type does not say.
    /// </summary>
    private static JsonObject Shape(ActionInput input)
    {
        var kind = input.Kind ?? throw new InvalidOperationException($"Input '{input.Name}' declares no kind, and no agent gives it a value.");
        JsonObject shape;

        if (kind == InputKind.List)
        {
            shape = new JsonObject
            {
                ["type"] = "array",
                ["items"] = Shape(input, input.ItemKind ?? throw new InvalidOperationException($"Input '{input.Name}' is a list that declares no kind of item.")),
            };

            if (input.MinItems is { } fewest)
            {
                shape["minItems"] = fewest;
            }

            if (input.MaxItems is { } most)
            {
                shape["maxItems"] = most;
            }
        }
        else
        {
            shape = Shape(input, kind);
        }

        var said = new List<string>();

        if (shape["description"] is JsonValue words)
        {
            said.Add(words.GetValue<string>());
        }

        if (kind != InputKind.List && input.Separator is { } separator)
        {
            said.Add($"Its items are parted by '{separator}'{Bounded(input)}.");
        }

        if (input.Pattern is { } pattern)
        {
            said.Add($"Its value{(kind == InputKind.List ? ", its items joined by one space," : string.Empty)} matches the .NET regular expression '{pattern}' whole.");
        }

        _ = shape.Remove("description");

        if (said.Count > 0)
        {
            shape["description"] = string.Join(' ', said);
        }

        return shape;
    }

    /// <summary>What a value - or an item of a list - of <paramref name="kind"/> is, as <paramref name="input"/> declares it: its type, and in words what the type does not say.</summary>
    private static JsonObject Shape(ActionInput input, InputKind kind)
    {
        // An integer's bounds as the file declares them, exact at any size, written by the one writer of a tool's whole
        // number, which the runtime holds a call's value to (JsonSchemaSubset): the kind takes no sign, so its least is 0
        // where it declares none, and its most a long's where it declares none, which bounds the digits its value reaches
        // the runner as (Text).
        var shape = kind == InputKind.Integer
            ? Runtime.AgentTools.WholeNumber(null, JsonDepth.ParseNode(input.Minimum ?? "0")!, input.Maximum is { } most ? JsonDepth.ParseNode(most) : null)
            : new JsonObject { ["type"] = kind == InputKind.Boolean ? "boolean" : "string" };
        var said = kind switch
        {
            InputKind.Choice => null,
            InputKind.Integer => null,
            InputKind.Boolean => null,
            InputKind.Name => "A name: ASCII letters, digits, '.', '_' and '-', begun by a letter, a digit or '_', never one Windows gives a device, such as 'nul', with any extension.",
            InputKind.Path => $"A path in the tree from its root, its names parted by '/', none one Windows gives a device: a place you {InputKinds.Spell(input.Access)}{(input.Exists ? " that the tree holds" : string.Empty)}.",
            InputKind.Commit => $"A commit's id or the start of one, {Runtime.AgentCommit.Shortest} to {Runtime.AgentCommit.Longest} lowercase hexadecimal digits, which begins the id of one commit of the tree alone.",
            _ => throw new InvalidOperationException($"Input '{input.Name}' holds a list of lists, which no file declares."),
        };

        if (kind == InputKind.Choice)
        {
            shape["enum"] = new JsonArray([.. input.Values.Select(value => (JsonNode)value)]);
        }

        // A name's, a path's and a commit's form typed as its kind's own rule writes it, which the runtime holds the call to.
        if (ActionInput.FormPattern(kind) is { } pattern)
        {
            shape["pattern"] = pattern;
        }

        if (said is not null)
        {
            shape["description"] = said;
        }

        return shape;
    }

    /// <summary>How many items a value parted by its separator holds, as <paramref name="input"/> bounds them: none said where it bounds none.</summary>
    private static string Bounded(ActionInput input) => (input.MinItems, input.MaxItems) switch
    {
        ({ } fewest, { } most) => $", from {fewest} to {most} of them",
        ({ } fewest, null) => $", at least {fewest} of them",
        (null, { } most) => $", at most {most} of them",
        _ => string.Empty,
    };

    /// <summary>One form a name's inputs are declared in, and the runners that take it - each with its input's own description.</summary>
    private sealed class Form(JsonObject shape)
    {
        private readonly List<string> _takers = [];
        private readonly HashSet<string> _seen = new(StringComparer.Ordinal);

        /// <summary>Notes that <paramref name="runner"/> takes the form, its input described by <paramref name="description"/>.</summary>
        public void TakenBy(string runner, string? description)
        {
            var taker = description is { Length: > 0 } ? $"'{runner}' ({description})" : $"'{runner}'";

            if (_seen.Add(taker))
            {
                _takers.Add(taker);
            }
        }

        /// <summary>The form as its property says it: its shape, its description ending with the runners that take it.</summary>
        public JsonObject Said()
        {
            var said = (JsonObject)shape.DeepClone();
            var takers = $"Taken by {string.Join(", ", _takers)}.";

            said["description"] = said["description"] is JsonValue words ? $"{words.GetValue<string>()} {takers}" : takers;

            return said;
        }
    }
}
