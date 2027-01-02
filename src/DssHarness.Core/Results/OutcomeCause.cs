namespace DssHarness.Core.Results;

/// <summary>
/// Why an outcome ended as it did, where its exit code and its lines cannot say: the refusals a caller waits on rather than
/// puts right (<see cref="OutcomeCauses.IsWaited"/>), which is how a step of a run tells what it must try again from what it
/// must report.
/// </summary>
public enum OutcomeCause
{
    /// <summary>Nothing beyond what the exit code and the lines already say.</summary>
    None,

    /// <summary>
    /// A lock another run holds refused it, and nothing else did. Nothing is wrong with the request: the same one, asked
    /// again once that run has ended, goes through - so a caller that can wait, waits, and one that cannot says who holds
    /// it. Set where exactly that is the answer: the <c>--apply</c> of refresh-, rebase-, fold- or delete-agent refused at
    /// its hold (13); their dry run refused for a run holding a tree that <c>--apply</c> takes, where the request is
    /// otherwise sound and nothing else known now stops its removal (13); a run of legs - build, test, run, a sweep,
    /// clean - that exits 13 with every leg that did not pass refused-locked (<c>LedgerReport.CauseGiven</c>); delete-worktree
    /// refused over a run at work in the worktree, or over a copy a run or a sweep holds (13), one kept in the worktree, that no
    /// other check of the deletion refuses or, the worktree gone, only ones hosts keep;
    /// and delete-agent, its dry run and its <c>--apply</c> alike, that wrote nothing before that removal and so ends in its
    /// refusal (13). Never for a run whose logs another run owns (6), which is pointed elsewhere, a lock file that cannot be
    /// read, or a deletion over such a copy that had written of its own before the removal, which is incomplete (21) and,
    /// asked again, goes on from there.
    /// </summary>
    LockHeld,

    /// <summary>
    /// Another program holding files of a worktree open refused its deletion, and nothing else did: nothing is wrong with the
    /// request, which goes through once that program has let them go. Set by delete-worktree's check of what another program
    /// holds (13), and by delete-agent, its dry run and its <c>--apply</c> alike, that wrote nothing before that removal and
    /// so ends in its refusal. Never where a run holds the tree, or a copy kept in it, which is
    /// <see cref="LockHeld"/>, its holder named.
    /// </summary>
    FilesHeld,

    /// <summary>
    /// The main tree holds part of a fold of a run that ended part way through its write, and nothing else refused it: the
    /// run's own fold step, which goes again as the run goes on, writes the rest. Set by create-agent and seed-agent, which
    /// would hand an agent that part, and by a commit step, which would write it into history (13).
    /// </summary>
    FoldUnfinished,

    /// <summary>
    /// The configuration lacks what only it can say, and nothing else failed: a step whose legs are unwitnessed for a build
    /// output nobody declared, or a compiler CMake did not identify (<see cref="Execution.BuildLacks"/>),
    /// or red for another compiler than its toolchain declares. No change of the
    /// code puts it right, so a run asks its person and starts no recovery.
    /// </summary>
    Configuration,

    /// <summary>
    /// A path in the worktree asked for would be too long for this machine, and nothing else refused it (13): set by create-worktree, and by what makes an agent's. Nothing of the request or
    /// the code is wrong, and no trying again mends it: a run asks its person, who puts right what the line names.
    /// </summary>
    PathTooLong,

    /// <summary>What stopped it goes by itself, as the mark it was met with says (<see cref="EndMend"/>): a git not run for the launch of another process, a file another program holds, a question the machine did not answer. The same request goes through then.</summary>
    Passes,

    /// <summary>A person alone puts it right, as the mark it was met with says (<see cref="EndMend"/>), whatever its code: a git this tool runs for nobody there, a build stopped for the room it left. No change of the code alters it.</summary>
    APersons,

    /// <summary>A file the work item itself changed was refused, whatever the code of the refusal (<see cref="EndMend.File"/>): the code puts it right.</summary>
    OfTheWork,
}

/// <summary>What a typed cause is to whoever met it.</summary>
public static class OutcomeCauses
{
    /// <summary>
    /// Whether <paramref name="cause"/> ends by itself, the request sound as it is: a lock another run holds, files
    /// another program holds open, a fold its run writes the rest of, or what its mark says passes. The one rule of when a stop is a wait, for a deletion's checks, the dry run and the answer
    /// of an agent's verb, and the retries of a run's step alike.
    /// </summary>
    /// <param name="cause">Why the outcome ended as it did.</param>
    public static bool IsWaited(this OutcomeCause cause) => cause is OutcomeCause.LockHeld or OutcomeCause.FilesHeld or OutcomeCause.FoldUnfinished or OutcomeCause.Passes;
}
