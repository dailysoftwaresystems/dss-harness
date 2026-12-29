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
    public static HarnessException Of(string message, Exception? innerException = null, bool oneDirectorys = false, bool worktreesUntold = false)
        => new(Exit, message, innerException) { GitFailed = true, OneDirectorys = oneDirectorys, WorktreesUntold = worktreesUntold };

    /// <summary>The same failure as the answer of a use case, for one that answers rather than raises.</summary>
    /// <param name="message">What was asked of git, and what it said.</param>
    /// <param name="details">What the answer says beneath its line.</param>
    public static CommandOutcome Answer(string message, IReadOnlyList<string>? details = null)
        => CommandOutcome.Failed(Exit, message, details) with { GitFailed = true };
}
