using System.Collections.Frozen;
using System.Globalization;
using System.Text;
using DssHarness.Core.Agents.Runtime;

namespace DssHarness.Core.Runners;

/// <summary>
/// An input's kind (<see cref="InputKind"/>): the form every giver's value is held to - by <see cref="Refusal"/>, the one
/// owner - and the argument words a run line's word that names the input alone is filled with (<see cref="Words"/>).
/// </summary>
public sealed partial record ActionInput
{
    private readonly IReadOnlyList<string> _values = [];
    private readonly FrozenSet<string> _valueSet = FrozenSet<string>.Empty;

    /// <summary>
    /// What the input's value is, or <see langword="null"/> where it declares no kind: an input an agent's call gives a
    /// value declares one, and a value an agent's call gives one that declares none is refused.
    /// </summary>
    public InputKind? Kind { get; init; }

    /// <summary>The kind of each item of a <see cref="InputKind.List"/>; null for every other kind.</summary>
    public InputKind? ItemKind { get; init; }

    /// <summary>The values a <see cref="InputKind.Choice"/> takes - or each item of a list of choices - as written, in the order declared.</summary>
    public IReadOnlyList<string> Values
    {
        get => _values;
        init
        {
            ArgumentNullException.ThrowIfNull(value);

            // None held as the record holds none by default, so an input declaring no values equals one built without.
            (_values, _valueSet) = value.Count == 0 ? ([], FrozenSet<string>.Empty) : (value, value.ToFrozenSet(StringComparer.Ordinal));
        }
    }

    /// <summary>The least whole number an <see cref="InputKind.Integer"/> takes - or each item of a list of them - in decimal digits; null where unbounded.</summary>
    public string? Minimum { get; init; }

    /// <summary>The greatest whole number an <see cref="InputKind.Integer"/> takes - or each item of a list of them - in decimal digits; null where unbounded.</summary>
    public string? Maximum { get; init; }

    /// <summary>The word a <see cref="InputKind.Boolean"/> fills a run line's word with where it is true; empty, none.</summary>
    public string WhenTrue { get; init; } = InputKinds.True;

    /// <summary>The word a <see cref="InputKind.Boolean"/> fills a run line's word with where it is false; empty, none.</summary>
    public string WhenFalse { get; init; } = InputKinds.False;

    /// <summary>What a <see cref="InputKind.Path"/> - or each item of a list of paths - is to the agent that gives it: a place it reads, or one it writes.</summary>
    public PathAccess Access { get; init; }

    /// <summary>Whether a <see cref="InputKind.Path"/> - or each item of a list of paths - names a file or a directory the tree its step runs in holds.</summary>
    public bool Exists { get; init; }

    /// <summary>The kind the value itself, or each item of a list, is held to; null where the input declares no kind.</summary>
    public InputKind? FormKind => Kind == InputKind.List ? ItemKind : Kind;

    /// <summary>
    /// The items of a <see cref="InputKind.List"/>'s value: the text between runs of white space, none empty. No item of
    /// any kind holds white space, so a value is parted one way only.
    /// </summary>
    /// <param name="value">The value.</param>
    public static IReadOnlyList<string> ListItems(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        return value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>
    /// The value a <see cref="InputKind.List"/> of <paramref name="items"/> is written as, which <see cref="ListItems"/> parts
    /// back as they were: the items joined by one space - the one writing, wherever the value goes, a host included
    /// (<see cref="CommandLineInputs.Read"/>) - each item one word, none empty and none holding white space, which this
    /// holds them to, for any other would be parted back as more items or fewer.
    /// </summary>
    /// <param name="items">The items.</param>
    /// <param name="notOneWord">The first item that is not one word - empty, or holding white space - where there is one; null otherwise.</param>
    /// <returns>The value; null where an item is not one word.</returns>
    public static string? ListValue(IEnumerable<string> items, out string? notOneWord)
    {
        ArgumentNullException.ThrowIfNull(items);

        var value = new StringBuilder();

        foreach (var item in items)
        {
            // One word is what the one parting of a list's value gives back whole, so the two never disagree.
            if (ListItems(item) is not [var one] || one.Length != item.Length)
            {
                notOneWord = item;
                return null;
            }

            value.Append(value.Length == 0 ? string.Empty : " ").Append(item);
        }

        notOneWord = null;
        return value.ToString();
    }

    /// <summary>The paths <paramref name="value"/> names, as given: a path's own, each item of a list of paths; none for any other kind.</summary>
    /// <param name="value">The value, one its kind takes.</param>
    public IReadOnlyList<string> PathsIn(string value)
        => FormKind != InputKind.Path ? [] : Kind == InputKind.List ? ListItems(value) : [value];

    /// <summary>
    /// The argument words a run line's word that is this input's name alone (<c>{name}</c>) is filled with, given
    /// <paramref name="value"/>: a <see cref="InputKind.Boolean"/>'s <see cref="WhenTrue"/> or <see cref="WhenFalse"/>,
    /// none where that word is empty; a <see cref="InputKind.Path"/>'s whole absolute path in the tree at
    /// <paramref name="root"/> (<see cref="Absolute"/>); each item of a <see cref="InputKind.List"/> a word of its own, a
    /// path's absolute. Null for every other kind, and for an input with none, whose value fills the word as its text.
    /// </summary>
    /// <param name="value">The value, one its kind takes.</param>
    /// <param name="root">The root of the tree the step runs in, on the machine that runs it.</param>
    public IReadOnlyList<string>? Words(string value, string root)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(root);

        return Kind switch
        {
            InputKind.Boolean => (value == InputKinds.True ? WhenTrue : WhenFalse) is { Length: > 0 } word ? [word] : [],
            InputKind.Path => [Absolute(root, value)],
            InputKind.List => [.. ListItems(value).Select(item => ItemKind == InputKind.Path ? Absolute(root, item) : item)],
            _ => null,
        };
    }

    /// <summary>
    /// The text <paramref name="value"/> reaches a step's environment as (<c>INPUT_&lt;NAME&gt;</c>), naming what its words
    /// name (<see cref="Words"/>): a <see cref="InputKind.Path"/>'s whole absolute path in the tree at <paramref name="root"/>
    /// (<see cref="Absolute"/>), the place the value was judged from, so the directory the step runs in never changes what it
    /// names; a <see cref="InputKind.List"/>'s items one to a line - an absolute path may hold white space where the root
    /// does - a path's absolute. Every other value, and an input with no kind's, as given.
    /// </summary>
    /// <param name="value">The value, one its kind takes.</param>
    /// <param name="root">The root of the tree the step runs in, on the machine that runs it.</param>
    public string Handed(string value, string root)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(root);

        return Kind switch
        {
            InputKind.Path => Absolute(root, value),
            InputKind.List => string.Join('\n', ListItems(value).Select(item => ItemKind == InputKind.Path ? Absolute(root, item) : item)),
            _ => value,
        };
    }

    /// <summary>
    /// The whole absolute path <paramref name="path"/> - a <see cref="InputKind.Path"/>'s value, its names parted by
    /// <c>/</c> - names in the tree at <paramref name="root"/>, spelled as the machine that runs it spells a path: what the
    /// step's program is handed, so the directory it runs in never changes what the word names.
    /// </summary>
    /// <param name="root">The root of the tree, absolute.</param>
    /// <param name="path">The path, one a path's kind takes.</param>
    public static string Absolute(string root, string path) => System.IO.Path.GetFullPath(System.IO.Path.Join(root, path));

    /// <summary>
    /// Why <paramref name="value"/> is not of the input's kind, as what follows the input's name - each item of a list held
    /// to its item kind - or null where it is, or where the input declares no kind.
    /// </summary>
    private string? KindRefusal(string value)
    {
        if (Kind is not { } kind)
        {
            return null;
        }

        if (kind != InputKind.List)
        {
            return FormRefusal(kind, value) is { } why ? $"is '{value}', which {why}" : null;
        }

        var itemKind = ItemKind ?? throw new InvalidOperationException($"Input '{Name}' is a list that declares no kind of item.");

        foreach (var item in ListItems(value))
        {
            if (FormRefusal(itemKind, item) is { } why)
            {
                return $"holds the item '{item}', which {why}";
            }
        }

        return null;
    }

    /// <summary>Why <paramref name="text"/> - a value, or an item of a list - is not one <paramref name="kind"/> takes, as what follows "which"; null where it is.</summary>
    private string? FormRefusal(InputKind kind, string text) => kind switch
    {
        InputKind.Choice => _valueSet.Contains(text) ? null : $"is none of its values: {string.Join(", ", _values.Select(each => $"'{each}'"))}",
        InputKind.Integer => IntegerProblem(text) ?? BoundProblem(text),
        InputKind.Boolean => text is InputKinds.True or InputKinds.False ? null : $"is neither {InputKinds.True} nor {InputKinds.False}",
        InputKind.Name => NameProblem(text),
        InputKind.Path => PathProblem(text),
        InputKind.Commit => Agents.Runtime.AgentCommit.IdProblem(text) is { } wrong ? $"is no commit's id or the start of one: {wrong}" : null,
        _ => throw new InvalidOperationException($"Input '{Name}' holds a list of lists, which no file declares."),
    };

    /// <summary>
    /// Why a whole number is outside the input's bounds, as what follows "which"; null where it is inside them - each held
    /// by the one order of two numbers (<see cref="Schemas.JsonSchemaSubset.CompareNumbers"/>), exact at any size in work
    /// linear in their digits, which a tool's schema holds an agent's call to as well.
    /// </summary>
    private string? BoundProblem(string digits)
        => Minimum is { } least && Schemas.JsonSchemaSubset.CompareNumbers(digits, least) < 0 ? $"is below its minimum, {least}"
            : Maximum is { } most && Schemas.JsonSchemaSubset.CompareNumbers(digits, most) > 0 ? $"is above its maximum, {most}"
            : null;

    /// <summary>
    /// Why <paramref name="text"/> is no whole number as an <see cref="InputKind.Integer"/> is written - decimal digits
    /// alone, with no sign and no leading zero - as what follows "which"; null where it is one.
    /// </summary>
    /// <param name="text">The text.</param>
    internal static string? IntegerProblem(string text)
        => text.Length == 0 || !text.All(char.IsAsciiDigit) ? "is no whole number written in decimal digits alone, with no sign"
            : text.Length > 1 && text[0] == '0' ? "begins with 0, which a whole number is written without"
            : null;

    /// <summary>
    /// One name of a <see cref="InputKind.Name"/> or a <see cref="InputKind.Path"/>, as a pattern: a letter, a digit or
    /// <c>_</c>, then ASCII letters, digits, <c>_</c> and <c>-</c>, each <c>.</c> followed by one of them - the form
    /// <see cref="NameProblem"/> holds a name to, but for the names Windows gives a device.
    /// </summary>
    private const string OneName = @"[A-Za-z0-9_][A-Za-z0-9_-]*(?:\.[A-Za-z0-9_-]+)*";

    /// <summary>
    /// The pattern a value of <paramref name="kind"/> - or each item of a list of it - matches whole, written as JSON
    /// Schema's <c>pattern</c> is (ECMA-262, read the same by .NET), which a tool's schema types the value by and the
    /// runtime checks a call's input to: a name's and a path's form as <see cref="NameProblem"/> and
    /// <see cref="PathProblem"/> hold it, but for the names Windows gives a device, which no pattern matched in time linear
    /// in the text can leave out and which <see cref="Refusal"/> refuses all the same; a commit's as
    /// <see cref="Agents.Runtime.AgentCommit.IdProblem"/> holds it. Null for every other kind, whose type and values say
    /// its form - an integer's bounds as the schema's <c>minimum</c> and <c>maximum</c>.
    /// </summary>
    /// <param name="kind">The kind.</param>
    public static string? FormPattern(InputKind kind) => kind switch
    {
        InputKind.Name => $"^{OneName}$",
        InputKind.Path => $"^{OneName}(?:/{OneName})*$",
        InputKind.Commit => $"^[0-9a-f]{{{Agents.Runtime.AgentCommit.Shortest},{Agents.Runtime.AgentCommit.Longest}}}$",
        _ => null,
    };

    /// <summary>
    /// Why <paramref name="name"/> is not one a <see cref="InputKind.Name"/> takes - ASCII letters, digits, <c>.</c>,
    /// <c>_</c> and <c>-</c>, begun by a letter, a digit or <c>_</c>, holding no <c>..</c>, not ending in <c>.</c>, which
    /// Windows drops, and no name Windows gives a device (<see cref="ConfinedPaths.DeviceStem"/>), with any extension - as
    /// what follows "which"; null where it is one.
    /// </summary>
    /// <param name="name">The name.</param>
    internal static string? NameProblem(string name)
    {
        if (name.Length == 0)
        {
            return "is empty";
        }

        foreach (var character in name)
        {
            if (!(char.IsAsciiLetterOrDigit(character) || character is '.' or '_' or '-'))
            {
                return $"holds {Shown(character)}: a name holds only ASCII letters, digits, '.', '_' and '-'";
            }
        }

        if (name[0] == '-')
        {
            return "begins with '-', which its program would read as an option";
        }

        if (name[0] == '.')
        {
            return "begins with '.': a name begins with a letter, a digit or '_'";
        }

        if (name.Contains("..", StringComparison.Ordinal))
        {
            return "holds '..'";
        }

        if (name[^1] == '.')
        {
            return "ends with '.', which Windows drops from a name";
        }

        return ConfinedPaths.DeviceStem(name) is { } stem
            ? $"is named '{stem}', which Windows reaches as its device of that name in every directory"
            : null;
    }

    /// <summary>
    /// Why <paramref name="path"/> is not one a <see cref="InputKind.Path"/> takes - names (<see cref="NameProblem"/>)
    /// parted by one <c>/</c> each, relative, with no empty, <c>.</c> or <c>..</c> segment - as what follows "which"; null
    /// where it is one.
    /// </summary>
    /// <param name="path">The path.</param>
    internal static string? PathProblem(string path)
    {
        if (path.Length == 0)
        {
            return "is empty";
        }

        if (path[0] == '/')
        {
            return "begins with '/': a path is relative to the root of the tree its step runs in";
        }

        foreach (var segment in path.Split('/'))
        {
            if (segment.Length == 0)
            {
                return "holds an empty segment: its names are parted by one '/' each, with none at its end";
            }

            if (NameProblem(segment) is { } problem)
            {
                return $"holds the segment '{segment}', which {problem}";
            }
        }

        return null;
    }

    /// <summary>A character as a refusal quotes it: itself in quotes, or its code where it is white space or a control character.</summary>
    private static string Shown(char character)
        => char.IsWhiteSpace(character) || char.IsControl(character)
            ? $"the character U+{((int)character).ToString("X4", CultureInfo.InvariantCulture)}"
            : $"'{character}'";
}
