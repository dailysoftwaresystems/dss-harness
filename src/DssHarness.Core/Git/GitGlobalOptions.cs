namespace DssHarness.Core.Git;

/// <summary>
/// git's own options, which stand before its subcommand: the one grammar of them, read by every reader that has to find
/// the subcommand a git command line runs - the tool's own git, which says whether a command runs the repository's hooks
/// and which settings it runs with (<see cref="GitHooks"/>, <see cref="GitOwnSettings"/>), and the mirrors a git command
/// reads (<see cref="GitMirrors"/>).
/// </summary>
/// <remarks>
/// An option that takes its value as the next word takes that word with it, so the word is never read as the subcommand:
/// <c>git --git-dir /r/.git commit</c> runs <c>commit</c>, not <c>/r/.git</c>. The same option with its value in the same
/// word - <c>--git-dir=/r/.git</c>, <c>-C/r</c>, <c>-ca=b</c> - is one word.
/// </remarks>
public static class GitGlobalOptions
{
    /// <summary>
    /// The letters of git's own short options that take a value - in the next word, or the rest of the same one: <c>-C</c>,
    /// the directory it starts in, and <c>-c</c>, a setting. The one list of them, which every reader of git's words reads -
    /// the subcommand's place (<see cref="SubcommandAt"/>) and the table of programs' git row
    /// (<c>ProgramRow.ValuedLetters</c>).
    /// </summary>
    public static string ValuedLetters => "Cc";

    /// <summary>
    /// git's own long options that take a value - in the next word, or after <c>=</c> in the same one - by its docs:
    /// <c>--config-env</c>, the variable a setting is read from, and those that name a place or a list:
    /// <c>--git-dir</c>, <c>--work-tree</c>, <c>--namespace</c>, <c>--super-prefix</c>, <c>--attr-source</c>,
    /// <c>--shallow-file</c> and <c>--list-cmds</c>. The one list of them, which every reader of git's words reads - the
    /// subcommand's place (<see cref="SubcommandAt"/>) and the table of programs' git row, whose value is never a remote
    /// address nor the end of its options (<c>ProgramRow.LongValued</c>).
    /// </summary>
    public static IReadOnlyList<string> LongValued { get; } =
        ["--config-env", "--git-dir", "--work-tree", "--namespace", "--super-prefix", "--attr-source", "--shallow-file", "--list-cmds"];

    /// <summary>
    /// Whether <paramref name="option"/> is one of git's own options that takes its value as the next word: one of its
    /// short options that take one alone (<see cref="ValuedLetters"/>), or one of its long ones (<see cref="LongValued"/>).
    /// </summary>
    /// <param name="option">One word before the subcommand.</param>
    public static bool TakesNextWord(string option)
    {
        ArgumentNullException.ThrowIfNull(option);

        return (option.Length == 2 && option[0] == '-' && ValuedLetters.Contains(option[1], StringComparison.Ordinal))
            || LongValued.Contains(option, StringComparer.Ordinal);
    }

    /// <summary>
    /// Where among <paramref name="words"/> the subcommand stands: the first word from <paramref name="from"/> past git's own
    /// options, each that takes the next word as its value (<see cref="TakesNextWord"/>) with it; -1 where none stands.
    /// </summary>
    /// <param name="words">The command's words.</param>
    /// <param name="from">Where git's own options begin: 0 for git's arguments alone, 1 past the program's name.</param>
    public static int SubcommandAt(IReadOnlyList<string> words, int from = 0)
    {
        ArgumentNullException.ThrowIfNull(words);

        for (var at = from; at < words.Count; at++)
        {
            if (TakesNextWord(words[at]))
            {
                at++;
            }
            else if (!words[at].StartsWith('-'))
            {
                return at;
            }
        }

        return -1;
    }
}
