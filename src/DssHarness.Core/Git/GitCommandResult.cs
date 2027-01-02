namespace DssHarness.Core.Git;

/// <summary>Outcome of a git invocation.</summary>
/// <param name="ExitCode">git's exit code, read directly and never through a pipeline.</param>
/// <param name="StandardOutput">Captured stdout.</param>
/// <param name="StandardError">Captured stderr.</param>
/// <param name="TimedOut">Whether git was killed for exceeding its budget.</param>
public sealed record GitCommandResult(
    int ExitCode,
    string StandardOutput,
    string StandardError,
    bool TimedOut = false)
{
    /// <summary>Whether no git ran, for it lists the linked worktrees of a repository whose records of them the work may write (<see cref="GitMirrors"/>).</summary>
    public bool WorktreesUntold { get; init; }

    /// <summary>Whether no git ran, for this tool would not run it there (<see cref="GitMirrors"/>): it says nothing of what was asked.</summary>
    public bool NotAsked { get; init; }

    /// <summary>Whose launch, of another process, it was not run for (<see cref="NotAsked"/>); null where another process has no part in it.</summary>
    public LaunchHold? HeldBy { get; init; }

    /// <summary>Whether git reported success.</summary>
    public bool Succeeded => !TimedOut && ExitCode == 0;

    /// <summary>
    /// Each line of the output as git printed it, in order, cut by the one rule of git's output (<see cref="GitLines"/>):
    /// split at each line feed alone, every empty line left out, and never trimmed - a space at either end and every
    /// carriage return kept, for git ends its lines with a line feed alone and a name it prints may hold either.
    /// </summary>
    public IReadOnlyList<string> OutputLines => [.. GitLines.Of(StandardOutput).Where(line => line.Length > 0)];

    /// <summary>The best available description of a failure.</summary>
    public string FailureMessage
    {
        get
        {
            if (TimedOut)
            {
                return "git did not finish within its time budget.";
            }

            var error = StandardError.Trim();
            if (error.Length > 0)
            {
                return error;
            }

            var output = StandardOutput.Trim();

            // Never report a failure with nothing after the colon: a caller that
            // interpolates this must always have something to show.
            return output.Length > 0 ? output : $"git exited with code {ExitCode}.";
        }
    }

    /// <summary>
    /// <see cref="FailureMessage"/> ending a sentence, by the one owner of how a message ending in another's words ends
    /// (<see cref="Output.ReportText.Sentence"/>): one full stop after git's words, never two, so a message may end in it and
    /// a caller may say its own sentence after.
    /// </summary>
    public string FailureSentence => Output.ReportText.Sentence(FailureMessage);
}
