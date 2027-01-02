using DssHarness.Core.Results;

namespace DssHarness.Core.Git;

/// <summary>
/// The failure of a question the harness asked git for itself: git did not answer, or answered what does not read. The one
/// maker of it, for every read and write of <see cref="GitClient"/> and what reads git beside it, and the one place that
/// decides the code such a failure is raised in (<see cref="Exit"/>). Never the end of git's work that was asked for - a
/// commit, a push, a fetch of a workflow (<see cref="GitPublisher"/>) - which is the wrapped command failing.
/// </summary>
public static class GitFailure
{
    /// <summary>The code a command ends in where a question of its own that it asked git failed.</summary>
    public const int Exit = HarnessExit.FileFailed;

    /// <summary>
    /// The failure, in <paramref name="message"/>, marked as git's own (<see cref="HarnessException.GitFailed"/>): so a
    /// reader that answers it - a slot git could not say it ignores, a copy git does not answer in, a leg, a step of a run -
    /// asks the mark, never the code, which the failure of a program that was asked about shares.
    /// </summary>
    /// <param name="message">What was asked of git, and what it said.</param>
    /// <param name="innerException">What failed beneath it; null for git's own answer.</param>
    /// <param name="oneDirectorys">Whether it is of one directory alone (<see cref="HarnessException.OneDirectorys"/>).</param>
    /// <param name="worktreesUntold">Whether it is of the records of linked worktrees the work may write (<see cref="HarnessException.WorktreesUntold"/>).</param>
    /// <param name="met">
    /// The end of the git command whose words <paramref name="message"/> says, where it says any: whether git was not run at
    /// all, for this tool would not run it there (<see cref="GitCommandResult.NotAsked"/>), is read off it
    /// (<see cref="HarnessException.GitNotAsked"/>).
    /// </param>
    public static HarnessException Of(string message, Exception? innerException = null, bool oneDirectorys = false, bool worktreesUntold = false, GitCommandResult? met = null)
        => new(Exit, message, innerException) { GitFailed = true, GitNotAsked = met is { NotAsked: true }, GitHeldBy = met?.HeldBy, OneDirectorys = oneDirectorys, WorktreesUntold = worktreesUntold };

    /// <summary>
    /// The failure of git a command was asked to run - a commit, a push, a fetch - saying <paramref name="message"/>: the command's
    /// own (<see cref="HarnessExit.CommandFailed"/>), or, where this tool would not run it there, no failure of the work's but
    /// the tool's refusal (<see cref="Of"/>), which no agent is set to mend.
    /// </summary>
    /// <param name="message">What was asked of git, and what it said.</param>
    /// <param name="met">How that git ended.</param>
    public static HarnessException OfTheCommand(string message, GitCommandResult met)
    {
        ArgumentNullException.ThrowIfNull(met);
        return met.NotAsked ? Of(message, met: met) : new HarnessException(HarnessExit.CommandFailed, message);
    }

    /// <summary>
    /// <paramref name="message"/>, which says the end of the git command <paramref name="met"/>, for work that hands why it
    /// stopped on as words - save where this tool would not run that git, which is raised as what it is (<see cref="Of"/>): as
    /// words it would be taken for git that did not answer, and the work made again for nothing.
    /// </summary>
    /// <param name="message">What was asked of git, and what it said.</param>
    /// <param name="met">How that git ended.</param>
    /// <exception cref="HarnessException">This tool would not run it there.</exception>
    public static string Said(string message, GitCommandResult met)
    {
        ArgumentNullException.ThrowIfNull(met);
        return met.NotAsked ? throw Of(message, met: met) : message;
    }

    /// <summary>The same failure as the answer of a use case, for one that answers rather than raises.</summary>
    /// <param name="message">What was asked of git, and what it said.</param>
    /// <param name="details">What the answer says beneath its line.</param>
    /// <param name="met">As <see cref="Of"/> takes it: a git this tool would not run leaves nothing to try again (<see cref="CommandOutcome.GitFailed"/>).</param>
    public static CommandOutcome Answer(string message, IReadOnlyList<string>? details = null, GitCommandResult? met = null)
        => CommandOutcome.Failed(Exit, message, details) with { GitFailed = met is not { NotAsked: true }, GitHeldBy = met?.HeldBy };
}
