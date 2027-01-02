using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Results;

/// <summary>
/// A refusal that carries the exit code it should be reported with. Lets a service
/// deep in a call chain refuse precisely without every caller re-deciding what the
/// failure meant.
/// </summary>
public sealed class HarnessException(int exitCode, string message, Exception? innerException = null)
    : Exception(message, innerException)
{
    /// <summary>Exit code this failure should produce.</summary>
    public int ExitCode { get; } = exitCode;

    /// <summary>
    /// The place the walk could not see past that this end names, where it names one: set by <see cref="KnownCauses"/>
    /// alone - its refusal of the place (<see cref="KnownCauses.Refusal"/>), the refusal of work that cannot answer a step
    /// whose answer carries one (<see cref="KnownCauses.RefusalOf"/>), an end met beside one (<see cref="KnownCauses.Beside"/>), an end met beside
    /// another failure (<see cref="KnownCauses.BesideFailure"/>) and an end said in the words of the work it ended
    /// (<see cref="KnownCauses.InOtherWords"/>), each keeping the first place met - so whoever reads a
    /// raised end through
    /// <see cref="KnownCauses.Meaning"/> finds the place it carries, however it was worded, as an answer's
    /// <see cref="CommandOutcome.Untold"/> carries one. <see langword="null"/> where it names none.
    /// </summary>
    public UntoldPathException? Untold { get; internal init; }

    /// <summary>
    /// What failed, in words that say nothing of what became of the command: what one that goes on past this failure says of
    /// it, where <see cref="Exception.Message"/> ends a command and may say that nothing was changed - true of the command it
    /// ends alone. The message itself where it says nothing of that.
    /// </summary>
    public string Cause { get => field ?? Message; internal init; }

    /// <summary>What <paramref name="exception"/> says failed, for one that goes on past it: a refusal's <see cref="Cause"/>, any other's message.</summary>
    /// <param name="exception">What was caught.</param>
    public static string CauseOf(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return exception is HarnessException refused ? refused.Cause : exception.Message;
    }

    /// <summary>
    /// Whether this is the refusal of a record that is there and does not read as one, set by the reader that decides it
    /// alone - the store's refusal of a record that does not read (<see cref="Orchestration.OrchestrationStore"/>), the
    /// codebase graph's of a view that stands on a base it no longer keeps - so a reader that takes such a record for none
    /// asks this, never the exit code, which other refusals share: a lock another user on this machine holds
    /// (<see cref="Platform.MachineWideMutex.Open(string, string)"/>) refuses with it too, and is no record that does not read.
    /// </summary>
    public bool Unreadable { get; internal init; }

    /// <summary>
    /// The file this says could not be read because another program holds it, and for nothing else: set by the store's one
    /// maker of a read that could not be made (<see cref="Orchestration.OrchestrationStore"/>) and carried on by whatever says
    /// that end in other words (<see cref="KnownCauses.InOtherWords"/>, <see cref="KnownCauses.UnplacedInOtherWords"/>), so a
    /// wait that looks again anyway asks this (<see cref="FileHeld.Among"/>), never the exit code, which a file this user may
    /// not read shares. <see langword="null"/> where it says anything else.
    /// </summary>
    public FileHeld? Held { get; internal init; }

    /// <summary>
    /// Whether this refuses a copy of a tree because a path a build makes in it would be too long for this machine, which no run of the code mends: set where a leg's copy is weighed alone
    /// (<see cref="Runs.LegRunPlan"/>), so a step of the engine's asks a person (<see cref="OutcomeCause.PathTooLong"/>), and a command somebody typed is refused.
    /// </summary>
    public bool PathTooLong { get; internal init; }

    /// <summary>
    /// Whether this refuses a start that stands where a worktree should, from which git finds only the main checkout around it: set by the one rule of a command's start
    /// (<see cref="Repository.WorktreeStart"/>), and by the one start of a process where git could not be told to stop at the root
    /// (<see cref="Git.GitCeilings.Sayable"/>), which git's client reads, and says as git would.
    /// </summary>
    public bool NoTreeOfItsOwn { get; internal init; }

    /// <summary>
    /// Whether what does not read is a view of a codebase graph left standing on a base that is gone, which a whole sync of it mends: set by the
    /// graph's read alone (<see cref="Codebase.ICodebaseGraphService.ReadOnlyAsync"/>), so a reader that can tell the view's tree and shape asks that
    /// sync and reads again, and a record that does not read as one is never taken for it.
    /// </summary>
    public bool OffItsBase { get; internal init; }

    /// <summary>
    /// What this says is at a path a copy's or a tree's reading named where no file is - nothing, a directory, or a link at it
    /// or on its way (<see cref="NoFileReason"/>); <see cref="NoFileReason.None"/> where it says a file is there, or says
    /// nothing of it. Set by the reader that finds it alone (<see cref="Sync.LocalSyncTransport"/>), so whoever answers a file
    /// gone since its tree was read asks this, never the exit code, which a file that is there and could not be read -
    /// another program holds it, this account may not read it - is refused with too; and tells a link, which no reading goes
    /// through and running again meets again, from a file that went.
    /// </summary>
    public NoFileReason NoFile { get; internal init; }

    /// <summary>
    /// Whether this says a file changed while it was read - it ended before what it held as it was opened, or its pieces are
    /// not together what the first said of it - set by the reader that finds it alone
    /// (<see cref="Sync.LocalSyncTransport"/>, <see cref="Sync.SyncPieces"/>), so whoever answers a file edited since its tree
    /// was read asks this, never the exit code, as <see cref="NoFile"/> is asked of one that went.
    /// </summary>
    public bool Changed { get; internal init; }

    /// <summary>
    /// Whether this says something carried into a copy arrived otherwise than it was sent - a piece, or a file written whole,
    /// whose bytes hash otherwise than its sender said, a piece out of its turn, pieces that do not make the whole they were
    /// sent as, a file that reads back otherwise where it landed -
    /// set by its one maker (<see cref="Sync.SyncServe.ArrivedOtherwise"/>), so the host's agent that meets it answers it as
    /// what it is (<see cref="Sync.SyncServe.ArrivedOtherwisePrefix"/>) and the machine that sent it ends it as the connection's
    /// (<see cref="Hosts.HostOutages.ArrivedOtherwise"/>, marked so too: an answer that the file that arrived so was not put in
    /// its place, which no lost connection gives - the files before it in a batch were, and its pieces stay aside until they
    /// are dropped), never by the code, which a file failure the harness met shares.
    /// </summary>
    public bool ArrivedOtherwise { get; internal init; }

    /// <summary>
    /// Whether this refuses a copy of a tree because a file a sync reads is there and could not be read - another program
    /// holds it, this account may not read it, the system ended the call - as the tree or the copy was read, or as the file
    /// was carried; or because the copy could not be written - its root, its marker, a piece of the history kept in its
    /// repository, a piece of a file, a whole file, one put in place from its pieces, or the removal of a file, an emptied
    /// directory, a file's pieces or an earlier pack - for another program's hold, a full disk or the system's refusal: none
    /// of the work the copy was for was run, and nothing says the tree moved. Set by the one private maker of those refusals,
    /// through its doors (<see cref="Sync.SyncRefusals.Unread"/>, <see cref="Sync.SyncRefusals.Unwritten"/>,
    /// <see cref="Sync.SyncRefusals.Unremoved"/>) - which never sets it for a link on the way or something of the other kind at
    /// the path, which running again meets again - and where a host says it of its copy, so a leg it stops is
    /// <c>unmeasured</c> (<see cref="Execution.Verdicts.ForFailure"/>), which a flow runs again - never <c>failed</c>, a
    /// finding about the code, nor the <c>inputs-moved</c> whose exit code it shares.
    /// </summary>
    public bool Unmeasured { get; internal init; }

    /// <summary>
    /// Whether this says a question the harness asked git for itself failed - git gave no answer, or one that does not read -
    /// set by its one maker (<see cref="Git.GitFailure"/>), so a reader that answers git's failure asks this, never the exit
    /// code: whichever that is, a program that was asked about and failed is another thing. It says nothing of the work, so a
    /// leg it stops is <c>unmeasured</c> (<see cref="Execution.Verdicts.ForFailure"/>) and never <c>failed</c>, and a step of
    /// a run it ends before any leg ran is run again (<see cref="Unanswered"/>).
    /// </summary>
    public bool GitFailed { get; internal init; }

    /// <summary>
    /// Whether the git whose question failed (<see cref="GitFailed"/>) was never run, for this tool would not run it there
    /// (<see cref="Git.GitCommandResult.NotAsked"/>): a rule of the tool's decided it, which decides the same however often it
    /// is asked, so whatever it stops ends on it, in these words, and is not run again (<see cref="Unanswered"/>).
    /// </summary>
    public bool GitNotAsked { get; internal init; }

    /// <summary>
    /// Whose launch, of another process, that git was not run for (<see cref="Git.LaunchHold"/>), which ends by itself: a step
    /// of a run waits for it. Null where another process has no part in it.
    /// </summary>
    public Git.LaunchHold? GitHeldBy { get; internal init; }

    /// <summary>
    /// Who can mend what was refused, where neither the code nor another mark tells it (<see cref="EndMends.Of(Exception)"/>): set where the
    /// refusal is made, with the file of the repository's own that caused it where one did (<see cref="EndMend.File"/>). Null where the code tells it.
    /// </summary>
    public EndMend? Mend { get; internal init; }

    /// <summary>
    /// Whether git was not asked for the linked worktrees of a repository, whose records of them the work may write
    /// (<see cref="Git.GitCommandResult.WorktreesUntold"/>): said by the list alone, for the isolation, which looks at the rest of
    /// git's places all the same (<see cref="Agents.Isolation.AgentIsolation.GitPlacesAsync"/>).
    /// </summary>
    public bool WorktreesUntold { get; internal init; }

    /// <summary>
    /// Whether this is the unmeasured end of work the machine did not answer, made by its one maker
    /// (<see cref="Unanswered.Ending"/>): said once however often it is read again, and read by whoever tries that work
    /// again (<c>FlowStepResult.NotAnswered</c>). Whether anything of the work had begun is not said by it: its runner knows.
    /// </summary>
    public bool NotAnswered { get; internal init; }

    /// <summary>
    /// Whether this says a failure no place made met at what every run decides by - a file every run reads and writes to
    /// decide (<see cref="Execution.MachineWideFile"/>: the run lock, a log directory's owner, a machine's heavy-leg slots and
    /// the records beside them), or the key the run lock tells a tree by (<see cref="Execution.RunLock.Key"/>) - which stops
    /// every run on every tree alike: the same fact for every leg, so a leg that meets it ends the run
    /// (<see cref="KnownCauses.RefusalOfTheRun"/>) in its own code - a file failure the harness met
    /// (<see cref="HarnessExit.FileFailed"/>) - never a leg failed, nor one verdict per leg for one thing to put right. Set by
    /// its one maker where it is met (<see cref="KnownCauses.InAFileEveryRunDecidesBy"/>) and by the one reader of the end
    /// of a host's run, which met it there (<see cref="KnownCauses.EndOfAHostsRun"/>), and carried on as the place is
    /// (<see cref="KnownCauses.MeaningOf.EndsEveryRun"/>) by whatever raises the end on - in other words
    /// (<see cref="KnownCauses.InOtherWords"/>) or together with what was met beside it (<see cref="KnownCauses.Together"/>),
    /// which keeps it ending the run in its own code where it is the end they began as, whatever place was met beside it.
    /// One removal of copies does not end the run on it: asking what one copy alone is held by - a mutation worker's claim
    /// (<see cref="Sync.ICopyClaims.Keeping"/>), or the own lock of a leg copy or of a host's copy
    /// (<see cref="Legs.LegCopies.HeldInIt"/>) - one the disk would not give leaves that copy alone, file-failed in 16, said,
    /// and the leg going on to the rest (<see cref="Sync.WorkerLeft.Untold"/>): the copy's own fact, not every run's. The
    /// repository's own lock file is every run's, and ends a clean where it is met.
    /// </summary>
    public bool EndsEveryRun { get; internal init; }

    /// <summary>
    /// Whether this is the workflow cache's own failure - its directory that cannot be named, a record of its own that does
    /// not hold what it writes there - which a resolution reads the cache past, or
    /// ends incomplete on (<see cref="Orchestration.Flow.WorkflowCache.FailedExit"/>); never a file the disk would not give
    /// or write, which is a file failure the harness met (<see cref="HarnessExit.FileFailed"/>) wherever it is met. Set by its
    /// one maker alone (<see cref="Orchestration.Flow.WorkflowCache.Unworked"/>), so whoever reads the cache past asks this,
    /// never the exit code, which other ends share.
    /// </summary>
    public bool CachesOwn { get; internal init; }

    /// <summary>
    /// Whether this is the workflow cache's lock that could not be taken - its mutex another user's
    /// (<see cref="HarnessExit.Refused"/>), one the system would not open (<see cref="HarnessExit.FileFailed"/>) - in the
    /// code and the words its opening gave, every other mark kept: never the remote source's refusal, which a fetch or a
    /// read of the cache that raised it is not (<see cref="Orchestration.Flow.WorkflowResolution.RefusesTheSource"/>), and
    /// never the cache's own failure (<see cref="CachesOwn"/>), which a resolution reads past - so the command ends in the
    /// lock's code. Made by its one maker alone (<see cref="TheCachesLock"/>), which the cache's one owner of its lock
    /// (<c>WorkflowCache.Locked</c>), which alone tells the lock's failure from its work's, raises in the failure's place.
    /// </summary>
    public bool CachesLock { get; internal init; }

    /// <summary>
    /// Whether this refuses the removal of a copy because its marker cannot be read - one that does not hold what this tool
    /// writes there (<see cref="HarnessExit.Refused"/>), or one the disk would not give (<see cref="HarnessExit.FileFailed"/>)
    /// - so nothing tells a copy the harness made from somebody's checkout. Given by the removal of a copy alone: the
    /// marker's refusal raised in its place as a copy its one maker marks (<see cref="TheMarkerUnread"/>), its code, its words
    /// and the place it carries kept (<see cref="Sync.LocalSyncTransport.RemoveCopyAsync"/>), and where a host answers it so
    /// (<see cref="Sync.RemoteSyncTransport.RemoveCopyAsync"/>, <see cref="Sync.SyncRemoveAnswer.ProblemCode"/>), so whoever
    /// weighs a copy left for it (<see cref="Worktrees.HostCopyRemover"/>) weighs and says it as a listing found it
    /// (<see cref="Worktrees.CopyLeft.Unreadable"/>, <see cref="Sync.HostCopyFound.Problem"/>) - a removal and its dry run
    /// alike - asking this, never the exit code, which other refusals share. Its <see cref="Cause"/> is why the marker
    /// could not be read, in the words of the machine that read it.
    /// </summary>
    public bool MarkerUnread { get; internal init; }

    /// <summary>
    /// What keeps the copy this refuses to remove, where a run holds it or a leg copy kept in it, or whether one does cannot
    /// be told, as its locks were asked as it went; or where somebody's directory is where the copy would be moved first
    /// (<see cref="Sync.CopyMarkerRead.InTheWay"/>), which no run holds and no waiting ends; <see langword="null"/> of any
    /// other failure. Given by its one maker
    /// (<see cref="Sync.WorkerLeft.Keeps"/>), where the removal finds it and where a host answers it
    /// (<see cref="Sync.SyncRemoveAnswer.Kept"/>), so whoever weighs a copy left for it
    /// (<see cref="Worktrees.HostCopyRemover"/>) says and weighs it as one found so before any of it went.
    /// </summary>
    public Sync.WorkerLeft? KeptBy { get; internal init; }

    /// <summary>
    /// Whether what failed is one directory's own - it, its <c>.git</c> or the configuration there could not be looked at or
    /// does not read, or the place its <c>.git</c> file or the record of it names could not be - and nothing of git's, or of
    /// git's records, which every directory is told by. Set where such a failure is met
    /// (<see cref="KnownCauses.OfADirectory"/>, <see cref="Repository.AgentRepositoryMark.Read"/>), so a listing of several
    /// asks this, never the exit code, which git failing and a record of git's unread share: it says that directory, and
    /// lists the rest.
    /// </summary>
    public bool OneDirectorys { get; internal init; }

    /// <summary>
    /// Whether this is the code a host's agent answered, said here as the end of what was asked of it
    /// (<see cref="Sync.RemoteSyncTransport"/>): that host's end, never a defect of this process's own, whatever its code -
    /// so a host that answered in a defect's code (70) is kept as that host's answer, in that code, by whoever asks each host
    /// in turn, and every other host is still asked and answered (<see cref="KnownCauses.Answerable"/>). Set where the answer
    /// is made, and kept by every copy of the end (<see cref="KnownCauses.Remarked"/>) and every end that carries it.
    /// </summary>
    public bool AnsweredByAHost { get; internal init; }

    /// <summary>
    /// The end of a host's whole run this says, apart from the sentence that names the leg it was run for;
    /// <see langword="null"/> of any other failure. Given by the one reader of such an end
    /// (<see cref="KnownCauses.EndOfAHostsRun"/>), so whoever raises several legs' ends together
    /// (<see cref="KnownCauses.EndsOfTheRun"/>) tells one host's one cause by this, never by the words.
    /// </summary>
    public HostsEnd? OfAHost { get; internal init; }

    /// <summary>
    /// This failure as the workflow cache's lock that could not be taken (<see cref="CachesLock"/>): its code, its words,
    /// what it carries and every other mark kept - the one maker of the mark on a failure already raised, which the cache's
    /// one owner of its lock raises in the failure's place.
    /// </summary>
    internal HarnessException TheCachesLock() => KnownCauses.Remarked(this, cachesLock: true, MarkerUnread);

    /// <summary>
    /// This failure as the refusal of a copy's removal whose marker cannot be read (<see cref="MarkerUnread"/>): its code, its
    /// words, the place it carries and every other mark kept - the one maker of the mark on a failure already raised, which
    /// the removal of a copy raises in the failure's place.
    /// </summary>
    internal HarnessException TheMarkerUnread() => KnownCauses.Remarked(this, CachesLock, markerUnread: true);
}
