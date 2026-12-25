namespace DssHarness.Core.Git;

/// <summary>
/// git's own rules for a ref's name (<c>git check-ref-format</c>): the one owner of them, read in passes over the name, so a
/// name costs its own length to judge and no more; and the help name of a command's option or argument that takes a
/// commit (<see cref="CommitHelpName"/>).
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
    /// person reads <c>--base &lt;commit&gt;</c>, and a tool that gives the option an agent's commit gives it the id the
    /// harness resolved that commit to (<see cref="Agents.Runtime.AgentCommit"/>), never an agent's word.
    /// </summary>
    public const string CommitHelpName = "commit";
}
