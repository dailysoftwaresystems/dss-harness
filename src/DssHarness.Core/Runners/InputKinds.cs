namespace DssHarness.Core.Runners;

/// <summary>
/// What an action input's value is (<see cref="ActionInput.Kind"/>): the form every giver's value is held to, and what a
/// run line's argument word naming the input is filled with. An input an agent's call gives a value declares one: a value
/// of a kind is an inert word wherever it lands, for no kind but <see cref="Choice"/> holds a character a shell or a
/// program reads specially, and none begins with <c>-</c>.
/// </summary>
public enum InputKind
{
    /// <summary><c>choice</c>: one of the values the input lists (<see cref="ActionInput.Values"/>), matched exactly.</summary>
    Choice,

    /// <summary>
    /// <c>integer</c>: a whole number in decimal digits, with no sign and no leading zero, within the input's
    /// <see cref="ActionInput.Minimum"/> and <see cref="ActionInput.Maximum"/> where it declares them.
    /// </summary>
    Integer,

    /// <summary>
    /// <c>boolean</c>: <c>true</c> or <c>false</c>, filling a word with the input's <see cref="ActionInput.WhenTrue"/> or
    /// <see cref="ActionInput.WhenFalse"/>; a word left empty fills none.
    /// </summary>
    Boolean,

    /// <summary>
    /// <c>name</c>: ASCII letters, digits, <c>.</c>, <c>_</c> and <c>-</c>, begun by a letter, a digit or <c>_</c>, never
    /// holding <c>..</c>, never ending in <c>.</c> and never a name Windows gives a device.
    /// </summary>
    Name,

    /// <summary>
    /// <c>path</c>: names (<see cref="Name"/>) parted by <c>/</c>, relative to the root of the tree its step runs in; filled
    /// as the whole absolute path it names there.
    /// </summary>
    Path,

    /// <summary>
    /// <c>commit</c>: a commit's id or its start, 4 to 64 lowercase hexadecimal digits, which begins the id of one commit of
    /// the tree alone (<see cref="InputCommits"/>: once for the run where the run is given it, every leg handed the full id
    /// where every declaration of its name takes a commit - one another declaration takes as something else handed as
    /// given, each leg resolving it - and again in each leg's tree); filled as that commit's full id.
    /// </summary>
    Commit,

    /// <summary>
    /// <c>list</c>: items of the input's item kind (<see cref="ActionInput.ItemKind"/>), parted by white space; each fills an
    /// argument word of its own.
    /// </summary>
    List,
}

/// <summary>What a <c>path</c> input's value is to the agent that gives it, as its policy decides the place.</summary>
public enum PathAccess
{
    /// <summary><c>read</c>: a place the agent may read.</summary>
    Read,

    /// <summary><c>write</c>: a place the agent may write.</summary>
    Write,
}

/// <summary>How an action file spells each input kind and each access of a path, and how a spelling is read back.</summary>
public static class InputKinds
{
    /// <summary>The words a <c>boolean</c> input's value is: <c>true</c>.</summary>
    public const string True = "true";

    /// <summary>The words a <c>boolean</c> input's value is: <c>false</c>.</summary>
    public const string False = "false";

    /// <summary>Every kind's spelling, in the order a refusal lists them.</summary>
    public static IReadOnlyList<string> All { get; } = [.. Enum.GetValues<InputKind>().Select(Spell)];

    /// <summary>The kinds a list's items may be, spelled: every kind but a list's own and a boolean's, whose word may be none.</summary>
    public static IReadOnlyList<string> ItemKinds { get; } =
        [.. Enum.GetValues<InputKind>().Where(kind => kind is not (InputKind.List or InputKind.Boolean)).Select(Spell)];

    /// <summary>Every access's spelling.</summary>
    public static IReadOnlyList<string> Accesses { get; } = [.. Enum.GetValues<PathAccess>().Select(Spell)];

    /// <summary>How an action file spells <paramref name="kind"/>.</summary>
    /// <param name="kind">The kind.</param>
    public static string Spell(InputKind kind) => kind switch
    {
        InputKind.Choice => "choice",
        InputKind.Integer => "integer",
        InputKind.Boolean => "boolean",
        InputKind.Name => "name",
        InputKind.Path => "path",
        InputKind.Commit => "commit",
        InputKind.List => "list",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "This build has no spelling for that kind."),
    };

    /// <summary>How an action file spells <paramref name="access"/>.</summary>
    /// <param name="access">The access.</param>
    public static string Spell(PathAccess access) => access switch
    {
        PathAccess.Read => "read",
        PathAccess.Write => "write",
        _ => throw new ArgumentOutOfRangeException(nameof(access), access, "This build has no spelling for that access."),
    };

    /// <summary>The kind <paramref name="text"/> spells, matched exactly; null where it spells none.</summary>
    /// <param name="text">The spelling.</param>
    public static InputKind? Kind(string text)
        => Enum.GetValues<InputKind>().Where(kind => string.Equals(Spell(kind), text, StringComparison.Ordinal)).Select(kind => (InputKind?)kind).FirstOrDefault();

    /// <summary>The access <paramref name="text"/> spells, matched exactly; null where it spells none.</summary>
    /// <param name="text">The spelling.</param>
    public static PathAccess? Access(string text)
        => Enum.GetValues<PathAccess>().Where(access => string.Equals(Spell(access), text, StringComparison.Ordinal)).Select(access => (PathAccess?)access).FirstOrDefault();
}
