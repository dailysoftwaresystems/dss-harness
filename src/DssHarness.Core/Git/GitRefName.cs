namespace DssHarness.Core.Git;

/// <summary>
/// git's own rules for a ref's name (<c>git check-ref-format</c>), and the one name of a commit a caller's word may give
/// git: the one owner of each, read in a pass over the name, so a name costs its own length to judge and no more.
/// </summary>
public static class GitRefName
{
    /// <summary>
    /// Why <paramref name="name"/> is no name git takes for a tag or a branch, by git's own rules for a ref's name
    /// (<c>git check-ref-format</c>): no part empty or beginning with <c>.</c> or ending with <c>.lock</c>, no <c>..</c>,
    /// no <c>@{</c>, not <c>@</c> alone, no end in <c>.</c> or <c>/</c>, and none of the control characters, the space,
    /// <c>~ ^ : ? * [ \</c>; null where it is one - a full commit SHA among them, as hex digits alone are a name too.
    /// </summary>
    /// <param name="name">A ref's name, as a caller spelled it.</param>
    public static string? Problem(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        return name switch
        {
            "" => "it is empty",
            "@" => "it is '@' alone",
            _ when name.StartsWith('/') || name.EndsWith('/') => "it begins or ends with '/'",
            _ when name.EndsWith('.') => "it ends with '.'",
            _ when name.Contains("..", StringComparison.Ordinal) => "it holds '..'",
            _ when name.Contains("@{", StringComparison.Ordinal) => "it holds '@{'",
            _ when name.Any(character => character < ' ' || character == '\u007f') => "it holds a control character",
            _ when name.IndexOfAny([' ', '~', '^', ':', '?', '*', '[', '\\']) is var at and >= 0 => $"it holds '{name[at]}'",
            _ when name.Split('/').Any(part => part.Length == 0) => "one of its parts is empty",
            _ when name.Split('/').Any(part => part.StartsWith('.')) => "one of its parts begins with '.'",
            _ when name.Split('/').Any(part => part.EndsWith(".lock", StringComparison.Ordinal)) => "one of its parts ends with '.lock'",
            _ => null,
        };
    }

    /// <summary>
    /// The help name of a command's option or argument that takes a commit's name it hands git as a revision: so the
    /// person reads <c>--base &lt;commit&gt;</c>, and a tool that gives the option an agent's word holds the word to
    /// <see cref="CommitProblem"/>.
    /// </summary>
    public const string CommitHelpName = "commit";

    /// <summary>What names a commit, as a refusal of any other name says it.</summary>
    public const string CommitNamed = "a hash, a branch, a tag or HEAD, each with ~N or ^N to step to an ancestor (HEAD~2)";

    /// <summary>
    /// Why <paramref name="name"/> is no name of a commit a caller's word may give git: one git resolves with no more of its
    /// revision grammar than a ref's name (<see cref="Problem"/>) - a hash, a branch, a tag, HEAD - and after it any number
    /// of steps to an ancestor, each <c>~</c> or <c>^</c> with a count of digits or none; null where it is one. So none of
    /// the grammar's other forms reaches git - a search of the commits' messages (<c>:/text</c>, <c>^{/text}</c>), which
    /// git matches by a regular expression in time no bound holds, a reflog's entry (<c>@{...}</c>), a peeling
    /// (<c>^{type}</c>), a path in a tree (<c>rev:path</c>), a range (<c>..</c>, <c>...</c>, <c>^!</c>) - and no word
    /// that begins with <c>-</c>, which git would read as an option.
    /// </summary>
    /// <param name="name">The name, as a caller spelled it.</param>
    public static string? CommitProblem(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        if (name.StartsWith('-'))
        {
            return "it begins with '-', which git would read as an option";
        }

        var steps = name.IndexOfAny(['~', '^']);
        var named = steps < 0 ? name : name[..steps];

        if (Problem(named) is { } problem)
        {
            return named.Length == name.Length ? problem : $"'{named}' is no name: {problem}";
        }

        for (var at = steps < 0 ? name.Length : steps; at < name.Length; at++)
        {
            if (name[at] is not ('~' or '^') && !char.IsAsciiDigit(name[at]))
            {
                return $"what follows '{named}' is no step to an ancestor: it holds '{name[at]}'";
            }
        }

        return null;
    }
}
