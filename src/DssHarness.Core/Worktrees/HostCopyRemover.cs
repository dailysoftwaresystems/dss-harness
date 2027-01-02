using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Sync;

namespace DssHarness.Core.Worktrees;

/// <summary>What removing a worktree's copies from its hosts did, host by host.</summary>
/// <param name="Lines">One line per copy asked about: removed, not there, left in place, or not yet dealt with and why.</param>
/// <param name="Unfinished">
/// For each copy not yet dealt with, and so still recorded, the verdict and the exit code its host, its lock or the record
/// left it with, each set where it is known (<see cref="CopyLeft"/>) and never guessed back from the code: refused-locked,
/// 13, where a run or a sweep holds it; failed, 13, where whether its tree is gone cannot be told; skipped-unavailable,
/// 15, where its host could not be asked; failed, 13, or file-failed, 16, where its marker could not be read; what the code
/// of a refusal met on the way comes to where removing it was refused there or here, by the one map of the code a copy was
/// left with (<see cref="Verdicts.OfACopyLeft"/>); and, where a mutation worker kept in it keeps it, what their removal
/// ends in (<see cref="WorkersRemoval.Verdict"/>, <see cref="WorkersRemoval.ExitCode"/>): one held refused-locked, one
/// that could not be removed or told the verdict and the code of what left it so, a removal of them stopped there
/// stopped, in the stopped verdict's code.
/// </param>
/// <param name="Interrupted">
/// Whether an interruption stopped the asking before every recorded copy had been asked about. Those not asked
/// about stay recorded, and are not in <paramref name="Unfinished"/>.
/// </param>
/// <param name="LeftFor">
/// Worktrees elsewhere, kept under the same name and still there, whose copies were left for them; one whose worktree
/// cannot be looked at is said on its own line instead, and is unfinished.
/// </param>
public sealed record HostCopyRemoval(
    IReadOnlyList<string> Lines,
    IReadOnlyList<CopyLeft> Unfinished,
    bool Interrupted,
    IReadOnlyList<string> LeftFor)
{
    /// <summary>
    /// The claim a give-back of the copies' locks left, or their take where a run holds one of them, where one did
    /// (<see cref="ClaimLeftException"/>), or what kept a line said of either from being told: each copy was dealt
    /// with as its line says, and the locks were given back, or the line saying one was not could not be told, so it is said
    /// beside them, never as a copy's; <see langword="null"/> where neither was met. The removal ends in its code where no copy left ranks before it (<see cref="ExitCode"/>).
    /// </summary>
    public HarnessException? ClaimLeft { get; init; }

    /// <summary>How many recorded copies the interruption left not asked about, each still recorded; none where nothing interrupted it.</summary>
    public int NotAsked { get; init; }

    /// <summary>
    /// Every place a host answered a sweep or a run still running there holds, in a copy the removal left for it - a mutation
    /// worker, a leg copy, the copy itself: whatever else keeps that copy, each named so whoever asks who holds the worktree is
    /// told; empty where no host named one.
    /// </summary>
    public IReadOnlyList<HostHeldCopy> Held { get; init; } = [];

    /// <summary>Each copy that went whole, with what its removal freed, as its host added it up while it went; <see langword="null"/> where that was not counted.</summary>
    public IReadOnlyList<(HostCopyEntry Copy, long? Bytes)> Removed { get; init; } = [];

    /// <summary>Nothing recorded, so nothing asked.</summary>
    public static HostCopyRemoval None { get; } = new([], [], Interrupted: false, []);

    /// <summary>
    /// What the removal ends with, by the one rule of a removal that leaves copies (<see cref="Verdicts.OfARemoval"/>), as
    /// a tree's workers' does (<see cref="WorkersRemoval.ExitCode"/>): <see cref="HarnessExit.Success"/> when every copy was
    /// dealt with and no claim was left (<see cref="ClaimLeft"/>), which weighs as a copy left with its code would; otherwise, of the copies of the kind the verdicts rank first (<see cref="CopyLeft.Verdict"/>) - and the
    /// interruption, stopped, where one came before every copy had been asked about - the highest code a copy was left
    /// with, but a stop's: the stopped verdict's code (<see cref="HarnessExit.Incomplete"/>), whether a copy a stop left, a
    /// removal of the workers kept in one stopped there, or the interruption ranks first - a deletion stopped part way; the
    /// command a person interrupted says 130 by its own word. So one answer stands for all of them - a removal that failed
    /// for a file the harness met (16) beside one that failed there for a program (20) ends 16, as the workers' does, and one
    /// whose workers' removal was stopped beside one left for a file the harness met ends 16 too - and each copy's own line
    /// says what kept it.
    /// </summary>
    public int ExitCode => End.ExitCode ?? HarnessExit.Success;

    /// <summary>
    /// What became of the copies, as the line of a host whose copies were dealt with says it: passed where every copy was
    /// and no claim was left; otherwise the verdict the verdicts rank first among each copy left's (<see cref="CopyLeft.Verdict"/>),
    /// a claim left's (<see cref="ClaimLeft"/>), as a copy left with its code, and, where the asking was interrupted, stopped - the one rule of a removal that leaves copies (<see cref="Verdicts.OfARemoval"/>).
    /// </summary>
    public LegVerdict Verdict => End.Verdict;

    /// <summary>What the removal ends in: each copy left by the verdict and the code it was left with, a claim left by its code, and the interruption.</summary>
    private RemovalEnd End => Verdicts.OfARemoval(
        [
            .. Unfinished.Select(copy => (copy.Verdict, copy.ExitCode)),
            .. ClaimLeft is { } claim ? [(Verdicts.OfACopyLeft(claim.ExitCode), claim.ExitCode)] : Array.Empty<(LegVerdict, int)>(),
        ],
        Interrupted);
}

/// <summary>
/// What a sweep or a run still running on a host holds of the copy it keeps of a worktree - a copy kept in that one, or that
/// one itself - as that host answered: its holder is a run of no lock of this machine's, told by the host alone.
/// </summary>
/// <param name="Host">The host, as the record of host copies names it.</param>
/// <param name="Path">The copy held, on that host.</param>
/// <param name="Said">The line that says it, in the words its host's copy is said to stay in.</param>
/// <param name="Claim">What the claim on it records of its holder; <see langword="null"/> where none that reads named one.</param>
public sealed record HostHeldCopy(string Host, string Path, string Said, LogOwner? Claim);

/// <summary>
/// One copy a removal of a worktree's copies on hosts left, still recorded: the verdict it was left with and its code, both
/// set where what left it is known, so a removal ends in what each copy says (<see cref="HostCopyRemoval.Unfinished"/>)
/// and never in a verdict guessed back from a code two causes share - a copy a run or a sweep holds typed so where that is
/// met, any other left not removed weighed by the one map of the code it was left with (<see cref="Verdicts.OfACopyLeft"/>).
/// </summary>
/// <param name="Verdict">What it was left as, as the verdicts weigh it.</param>
/// <param name="ExitCode">
/// The code it was left with: the removal's where it keeps it, but a stop's (130, or the stopped verdict's 21), which ends
/// the removal in the stopped verdict's code (<see cref="Verdicts.OfARemoval"/>, <see cref="HarnessExit.Incomplete"/>): 21
/// for a stop on a host or part way, a deletion stopped part way, while a command that was itself interrupted ends 130,
/// said by its own word (<see cref="Sync.WorkersRemoval.ExitCode"/>).
/// </param>
public readonly record struct CopyLeft(LegVerdict Verdict, int ExitCode)
{
    /// <summary>A copy a run or a sweep holds, here or on its host: refused-locked, 13, which ends by waiting.</summary>
    public static CopyLeft Held { get; } = new(LegVerdict.RefusedLocked, HarnessExit.Refused);

    /// <summary>
    /// A copy whose tree - or the tree of a worktree that holds it now - cannot be told gone or there: refused, 13, and
    /// failed by the one map of such a code (<see cref="Verdicts.OfACopyLeft"/>), as a worker whose marker does not hold
    /// what the harness writes is (<see cref="WorkerLeft.Verdict"/>) - waiting never ends it.
    /// </summary>
    public static CopyLeft Untold { get; } = NotRemoved(HarnessExit.Refused);

    /// <summary>A copy whose host could not be asked: skipped-unavailable, 15.</summary>
    public static CopyLeft Unreached { get; } = new(LegVerdict.SkippedUnavailable, HarnessExit.HostUnavailable);

    /// <summary>
    /// A copy a refusal carrying <paramref name="code"/> left - the host's, the record's or the lock's - weighed by the one
    /// map of the code a copy was left with (<see cref="Verdicts.OfACopyLeft"/>): a stop stopped, a refusal failed (a lock or
    /// a record that does not read - a hold is typed where it is met, <see cref="Held"/>), a file the harness met
    /// file-failed, a program it ran failed.
    /// </summary>
    /// <param name="code">The code the refusal carried.</param>
    public static CopyLeft Refused(int code) => NotRemoved(code);

    /// <summary>
    /// A copy whose marker could not be read as its host removed it (<see cref="HarnessException.MarkerUnread"/>), weighed as
    /// one read so before any worker in it goes, or for its dry run, is (<see cref="WorktreeReports.LeftFor"/>): its cause known,
    /// weighed by the one map of the code it was left with (<see cref="Verdicts.OfACopyLeft"/>) - one that does not hold what
    /// the harness writes failed (13), which waiting never ends, one the disk would not give file-failed (16).
    /// </summary>
    /// <param name="code">Why its marker could not be read.</param>
    public static CopyLeft Unreadable(int code) => NotRemoved(code);

    /// <summary>
    /// The code a removal that left each of <paramref name="left"/>, and met nothing else, ends in, by the one rule of a
    /// removal that leaves copies (<see cref="Verdicts.OfARemoval"/>): whichever ranks first, never whichever was met first.
    /// What a dry run foretells that removal's end by.
    /// </summary>
    /// <param name="left">Each copy left, one at least, in the order met.</param>
    public static int EndOf(IEnumerable<CopyLeft> left)
        => Verdicts.OfARemoval([.. left.Select(copy => (copy.Verdict, copy.ExitCode))], interrupted: false).ExitCode
            ?? throw new ArgumentException("A removal that left no copy has no such end.", nameof(left));

    /// <summary>A copy left not removed with <paramref name="code"/>, by the one map of such a code.</summary>
    private static CopyLeft NotRemoved(int code) => new(Verdicts.OfACopyLeft(code), code);

    /// <summary>
    /// A copy the mutation workers kept in it keep, as their removal ends (<see cref="WorkersRemoval.Verdict"/>,
    /// <see cref="WorkersRemoval.ExitCode"/>): one held refused-locked, one that could not be removed or told the verdict and
    /// the code of what left it so, a removal of them stopped part way stopped in the stopped verdict's code;
    /// <see langword="null"/> where nothing of them keeps it.
    /// </summary>
    /// <param name="workers">What removing the workers kept in it did, or would do.</param>
    public static CopyLeft? KeptBy(WorkersRemoval workers)
    {
        ArgumentNullException.ThrowIfNull(workers);

        return workers.ExitCode is { } code ? new CopyLeft(workers.Verdict, code) : null;
    }
}

/// <summary>Removes a worktree's copies from the hosts that hold one, as its deletion's last part.</summary>
public interface IHostCopyRemover
{
    /// <summary>
    /// Asks each host holding a copy of the worktree at <paramref name="tree"/> to remove it - and of any worktree
    /// kept under the same name that is seen to be gone - never one of a worktree of that name that is still there, and
    /// never one whose worktree cannot be looked at (<see cref="HostCopyRecord.Look(string, string)"/>), which stays
    /// recorded, refused, with a line saying why.
    /// </summary>
    /// <param name="context">The repository, from the command that deletes the worktree.</param>
    /// <param name="worktree">The name the worktree's copies are kept under.</param>
    /// <param name="tree">The worktree's own directory on this machine.</param>
    /// <param name="treeConfig">
    /// The configuration the worktree ran on, read before it was deleted, or <see langword="null"/> where it was gone
    /// already or could not be read. A host is reached through it first: the worktree's branch may declare a host the
    /// configuration the command runs in does not.
    /// </param>
    /// <param name="records">What the deletion this is part of has read already, for it and every other tree it deletes.</param>
    /// <param name="cancellationToken">
    /// Stops the asking, which then answers with what it had done: a copy not yet asked about stays recorded.
    /// </param>
    /// <exception cref="HarnessException">The record of which hosts hold a copy cannot be read: refused.</exception>
    Task<HostCopyRemoval> RemoveAsync(
        HarnessContext context,
        string worktree,
        string tree,
        HarnessConfig? treeConfig,
        RemovalRecords records,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The locks the removal of the copies hosts keep of the worktree at <paramref name="tree"/> takes, one for each copy,
    /// exactly as the removal takes it (<see cref="HostCopyRemover.RemovalLock"/>), without asking any host anything or
    /// reading the run lock: whoever asks the lock with them reads it, and says what it cannot read. Nothing is removed,
    /// written or reclaimed.
    /// </summary>
    /// <param name="context">The repository, from the command that deletes the worktree.</param>
    /// <param name="worktree">The name the worktree's copies are kept under.</param>
    /// <param name="tree">The worktree's own directory on this machine.</param>
    /// <param name="runId">A run the question is asked under, never recorded: it names nothing.</param>
    /// <param name="records">What the deletion this is asked for has read already, for it and every other tree it deletes.</param>
    /// <exception cref="HarnessException">
    /// The record of which hosts hold a copy cannot be read, or, where it records a copy under the worktree's name, the
    /// system fails to walk the way to the worktree's tree or to a tree the record names (<see cref="HostCopyRecord.KeyOf"/>):
    /// in the code of what was met - a damaged record refused, a file failure the harness met
    /// (<see cref="HarnessExit.FileFailed"/>), in its own words. A deletion with no copy recorded walks nothing - its locks
    /// and its removal alike (<see cref="TreeKeys.OwnOf"/>).
    /// </exception>
    IReadOnlyList<LockRequest> RemovalLocks(HarnessContext context, string worktree, string tree, RunId runId, RemovalRecords records);

    /// <summary>
    /// The hosts this machine's record names a copy on of a tree not on this machine - seen to be gone, or that cannot be
    /// looked at - each once, spelt as the record spells it, in the order the record holds them: every host
    /// <see cref="RemoveGoneAsync"/> has a copy to deal with, or to say it keeps, on, whether or not a leg declared now runs
    /// there.
    /// </summary>
    /// <param name="context">The repository.</param>
    /// <exception cref="HarnessException">The record of which hosts hold a copy cannot be read: refused.</exception>
    IReadOnlyList<string> HostsHoldingGone(HarnessContext context);

    /// <summary>
    /// Asks <paramref name="host"/> to remove each copy this machine records it holding of a tree that is seen to be gone
    /// from this machine - told by the tree the record names, never by the name the copy is kept under, so a copy of a
    /// worktree still here is never reached, whatever other tree once had its name - each as deleting its worktree would
    /// remove it, under the same lock, at the path the record names; or, measuring only, says what each holds there and what
    /// removing it would do, removing nothing and forgetting nothing. A copy whose tree cannot be looked at
    /// (<see cref="HostCopyRecord.Look(string, string)"/>) is neither: it stays recorded, refused, its line saying why.
    /// </summary>
    /// <param name="context">The repository, from the command that removes them.</param>
    /// <param name="host">The host whose copies are dealt with, spelt as the record spells it.</param>
    /// <param name="measureOnly">Whether to say what each holds and would become, and change nothing.</param>
    /// <param name="cancellationToken">
    /// Stops the asking, which then answers with what it had done: a copy not yet asked about stays recorded.
    /// </param>
    /// <exception cref="HarnessException">The record of which hosts hold a copy cannot be read: refused.</exception>
    Task<HostCopyRemoval> RemoveGoneAsync(
        HarnessContext context,
        string host,
        bool measureOnly,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Asks its host to remove the one copy <paramref name="copy"/> records, of a tree gone from this machine, as
    /// <see cref="RemoveGoneAsync"/> removes each: one whose tree is there again is left, its line saying so.
    /// </summary>
    /// <param name="context">The repository, from the command that removes it.</param>
    /// <param name="copy">The copy, as this machine's record holds it.</param>
    /// <param name="cancellationToken">Stops the asking, which leaves the copy recorded.</param>
    /// <exception cref="HarnessException">The record of which hosts hold a copy cannot be read: refused.</exception>
    Task<HostCopyRemoval> RemoveGoneCopyAsync(HarnessContext context, HostCopyEntry copy, CancellationToken cancellationToken = default);

    /// <summary>
    /// Asks each host this machine records holding a copy of a tree at <paramref name="directory"/>, or inside it, to remove
    /// it, once the tree is gone from this machine - each as <see cref="RemoveGoneAsync"/> removes one: what is left on hosts
    /// of the trees a run made in its own directory. One whose tree is still there is left, its line saying so; where none is
    /// recorded, no host is asked.
    /// </summary>
    /// <param name="context">The repository.</param>
    /// <param name="directory">The directory, a whole path of this machine.</param>
    /// <param name="records">What the deletion this is part of has read already, for it and every tree it deletes.</param>
    /// <param name="cancellationToken">
    /// Stops the asking, which then answers with what it had done: a copy not yet asked about stays recorded.
    /// </param>
    /// <exception cref="HarnessException">The record of which hosts hold a copy cannot be read: refused.</exception>
    Task<HostCopyRemoval> RemoveUnderAsync(HarnessContext context, string directory, RemovalRecords records, CancellationToken cancellationToken = default);
}

/// <inheritdoc cref="IHostCopyRemover"/>
/// <remarks>
/// A copy is removed only where the harness made it: one it took over was somebody's directory first, and one
/// that holds no mark of the harness's is nothing the harness knows it may remove. Each is removed under the lock a
/// leg this machine runs there holds while it builds, taken with everything kept inside the copy, so a copy one of its
/// runs or sweeps is using is never removed from under it, no sweep starts in it while it goes, and it is forgotten
/// before that lock is let go. A copy not dealt
/// with - its host cannot be asked, a run or a sweep holds it, or removing it failed - stays recorded, so deleting the
/// worktree again asks once more.
/// <para>
/// The mutation workers a host keeps in the copy go first, each as a copy is removed, by its marker and its claim: each a
/// copy of it a sweep there made. One still in use - a sweep still running there holds it - says the copy is, which
/// then stays, and is still recorded.
/// </para>
/// <para>
/// This machine's lock says only what its own runs hold. A run a host was sent goes on there when the connection, or the
/// command here that sent it, has ended, and holds the copy in the copy's own lock alone: the host asks that lock, and each
/// leg copy's in it, before any of the copy goes (<see cref="ISyncTransport.RemoveWorkersAsync"/>), and a run holding either
/// keeps the copy, held.
/// </para>
/// </remarks>
/// <param name="inspector">Reaches a host, and makes sure the harness there can be asked.</param>
/// <param name="transports">Asks the harness on a host.</param>
/// <param name="runLock">The lock a leg holds on the copy it works in.</param>
/// <param name="record">Reads and changes the record.</param>
public sealed class HostCopyRemover(
    IHostInspector inspector,
    ISyncTransportFactory transports,
    RunLock runLock,
    HostCopyRecord record) : IHostCopyRemover
{
    /// <summary>One over a record that takes each drive letter as it is spelt (<see cref="HostCopyRecord"/>).</summary>
    /// <param name="inspector">Reaches a host, and makes sure the harness there can be asked.</param>
    /// <param name="transports">Asks the harness on a host.</param>
    /// <param name="runLock">The lock a leg holds on the copy it works in.</param>
    /// <param name="fileSystem">Reads and changes the record.</param>
    /// <param name="platform">How this machine compares paths.</param>
    internal HostCopyRemover(
        IHostInspector inspector,
        ISyncTransportFactory transports,
        RunLock runLock,
        IFileSystem fileSystem,
        IHostPlatform platform)
        : this(inspector, transports, runLock, new HostCopyRecord(fileSystem, platform.PathComparison))
    {
    }

    private static readonly IReadOnlyDictionary<string, EmulatorConfig> NoEmulators =
        new Dictionary<string, EmulatorConfig>(StringComparer.OrdinalIgnoreCase);

    private static readonly IReadOnlyDictionary<string, DeveloperEnvironmentConfig> NoEnvironments =
        new Dictionary<string, DeveloperEnvironmentConfig>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Why a copy stays where a stop ended its host's answer as the workers kept in it went: that host alone knows how far that got.</summary>
    private const string WorkersStoppedUnanswered =
        "the removal of the mutation workers kept in it was stopped, and how far it got there is not known here; asking again finishes it";

    private readonly IHostInspector _inspector = inspector;
    private readonly ISyncTransportFactory _transports = transports;
    private readonly RunLock _runLock = runLock;
    private readonly HostCopyRecord _record = record ?? throw new ArgumentNullException(nameof(record));

    /// <summary>
    /// The lock a copy's removal takes: the copy whole, on the host that holds it, with everything kept inside it
    /// (<see cref="RunLock.RemovalCommand"/>) - which a run holding it, building in it or replacing it, is named by, and so
    /// is a sweep this machine runs there, holding its key in the copy's <c>.m</c>, while no sweep can take one there
    /// once the removal holds it - and which the removal and the question a dry run asks of it both spell.
    /// </summary>
    /// <param name="host">The host holding the copy.</param>
    /// <param name="path">The copy's path on that host.</param>
    /// <param name="runId">The run taking it.</param>
    public static LockRequest RemovalLock(HostId host, string path, RunId runId)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(runId);

        return new LockRequest
        {
            Host = host.ToString(),
            Tree = path,
            Scope = LockScope.TreeExclusive,
            RunId = runId,
            Command = RunLock.RemovalCommand,
        };
    }

    public IReadOnlyList<LockRequest> RemovalLocks(HarnessContext context, string worktree, string tree, RunId runId, RemovalRecords records)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentException.ThrowIfNullOrWhiteSpace(worktree);
        ArgumentException.ThrowIfNullOrWhiteSpace(tree);
        ArgumentNullException.ThrowIfNull(runId);
        ArgumentNullException.ThrowIfNull(records);

        var locks = new List<LockRequest>();

        // The same copies the removal deals with, by its one reading (HostCopyRecord.RemovalCopiesOf), no more: another
        // worktree's under the same name, there still or not to be told gone, is not this one's to remove, and one seen to be
        // gone is. A way the system fails to walk to any tree ends the question.
        var copies = Told(() => _record.RemovalCopiesOf(context.Layout, worktree, tree, records))!;

        if (copies.Untold.FirstOrDefault(copy => copy.Failure is not null)?.Failure is { } failed)
        {
            throw KnownCauses.UnplacedInOtherWords(failed, why => why);
        }

        foreach (var entry in copies.Removed)
        {
            if (HostId.TryParse(entry.Host, out var host) && host.Kind != HostKind.Local)
            {
                locks.Add(RemovalLock(host, entry.Path, runId));
            }
        }

        return locks;

        // A way the system fails to walk ends the question as the record's own failure does, in its own words and code, so
        // the asker says it as it says that, never raised past it.
        static T? Told<T>(Func<T?> key)
            where T : class
        {
            try
            {
                return key();
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                throw KnownCauses.UnplacedInOtherWords(ex, why => why);
            }
        }
    }

    public Task<HostCopyRemoval> RemoveAsync(
        HarnessContext context,
        string worktree,
        string tree,
        HarnessConfig? treeConfig,
        RemovalRecords records,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentException.ThrowIfNullOrWhiteSpace(worktree);
        ArgumentException.ThrowIfNullOrWhiteSpace(tree);
        ArgumentNullException.ThrowIfNull(records);

        return DealWithEachAsync(context, records.CopiesOf(_record, context.Layout).Under(worktree), tree, treeConfig, measureOnly: false, cancellationToken);
    }

    public IReadOnlyList<string> HostsHoldingGone(HarnessContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return [.. NotThere(context.Layout).Select(entry => entry.Host).Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    public Task<HostCopyRemoval> RemoveGoneAsync(
        HarnessContext context,
        string host,
        bool measureOnly,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentException.ThrowIfNullOrWhiteSpace(host);

        IReadOnlyList<HostCopyEntry> gone = [.. NotThere(context.Layout).Where(entry => string.Equals(entry.Host, host, StringComparison.OrdinalIgnoreCase))];

        return DealWithEachAsync(context, gone, tree: null, treeConfig: null, measureOnly, cancellationToken);
    }

    public Task<HostCopyRemoval> RemoveGoneCopyAsync(HarnessContext context, HostCopyEntry copy, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(copy);

        return DealWithEachAsync(context, [copy], tree: null, treeConfig: null, measureOnly: false, cancellationToken);
    }

    public Task<HostCopyRemoval> RemoveUnderAsync(HarnessContext context, string directory, RemovalRecords records, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);

        var under = _record.Under(context.Layout, directory, records);

        return under.Count == 0
            ? Task.FromResult(HostCopyRemoval.None)
            : DealWithEachAsync(context, under, tree: null, treeConfig: null, measureOnly: false, cancellationToken);
    }

    /// <summary>
    /// The copies the record holds of trees that are not on this machine, told by the tree each is recorded of - a name a
    /// worktree here bears now never reaches one: each seen to be gone, which the clean removes, and each whose tree cannot
    /// be looked at, which it keeps recorded, saying why, and never removes.
    /// </summary>
    private IEnumerable<HostCopyEntry> NotThere(HarnessLayout layout) => _record.All(layout).Where(entry => _record.Look(entry).Presence != TreePresence.There);

    /// <summary>
    /// Deals with each of <paramref name="entries"/>, one copy at a time: removes it where the harness made it, under the
    /// lock a leg there takes, forgetting it before that lock is let go - or, measuring only, says what it holds and what
    /// removing it would do.
    /// </summary>
    /// <param name="context">The repository.</param>
    /// <param name="entries">The copies, as the record holds them.</param>
    /// <param name="tree">
    /// The worktree being deleted, whose copies these are or of which another kept under its name left them; or
    /// <see langword="null"/> where each is the copy of a tree not on this machine, said with whose it was. Any copy but the
    /// deleted worktree's own is removed only where its tree is seen to be gone, then and again once its removal holds the
    /// lock: one whose tree is there is left, and one whose tree cannot be looked at stays recorded, refused.
    /// </param>
    /// <param name="treeConfig">The configuration the worktree ran on, where there is one to reach a host through first.</param>
    /// <param name="measureOnly">Whether to say what each holds and would become, and change nothing.</param>
    /// <param name="cancellationToken">Stops the asking; a copy not yet asked about stays recorded.</param>
    private async Task<HostCopyRemoval> DealWithEachAsync(
        HarnessContext context,
        IReadOnlyList<HostCopyEntry> entries,
        string? tree,
        HarnessConfig? treeConfig,
        bool measureOnly,
        CancellationToken cancellationToken)
    {
        var layout = context.Layout;
        var runId = RunId.New();
        var lines = new List<string>();
        var unfinished = new List<CopyLeft>();
        var leftFor = new List<string>();

        // The tree told once, each entry's tree once, compared by key (HostCopyRecord.KeyOf): linear in the entries.
        var keys = _record.Keys();
        TreeKey? ownKey = null;

        // Whether the removal of a copy's workers was stopped part way: by this command's interruption, it is that
        // interruption's, though the copy it stopped in was the last one recorded.
        var cut = false;

        // Each entry's line, in the entries' order, filled as it is dealt with: every copy this removal takes is taken first,
        // all in one change of each lock file, the record read again once they are all held, each removed, and every one gone
        // forgotten in one write before every lock is let go in one change of each lock file - linear in the entries however
        // many it removes.
        List<Slot> slots = [.. entries.Select(entry => new Slot(entry))];
        var handles = new List<RunLockHandle>();

        // What the copies' take met beside the runs it named as holding them: nothing is held then, so giving up meets nothing.
        HarnessException? tookMet = null;

        // Every lock given back once the answer is made, each copy's line in it: a claim left as they were is said beside it.
        return await RunLockHandle.WhileHeldAsync(handles, DealtWithAsync, Beside).ConfigureAwait(false);

        async Task<HostCopyRemoval> DealtWithAsync()
        {
            try
            {
                try
                {
                    // The deleted worktree's own tree told first, only where a copy is recorded (TreeKeys.OwnOf), as its locks
                    // tell it: where the system fails to walk its way, no copy can be told its own or another's, so each is
                    // not yet dealt with, in the failure's code. One that is gone, as the worktree is once its deletion
                    // removed it, is keyed by where the part of its way that stands leads, the rest as spelt
                    // (IFileSystem.ResolveLinks), so each copy is told by it still.
                    if (await SettledAsync(slots, () =>
                    {
                        ownKey = keys.OwnOf(tree, entries);
                        return Task.CompletedTask;
                    }).ConfigureAwait(false))
                    {
                        foreach (var slot in slots)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            await SettledAsync([slot], () => LookAtAsync(slot)).ConfigureAwait(false);
                        }

                        if (measureOnly)
                        {
                            await MeasureAskedAsync().ConfigureAwait(false);
                        }
                        else
                        {
                            await TakeAskedAsync().ConfigureAwait(false);
                            await RemoveTakenAsync().ConfigureAwait(false);
                        }
                    }
                }
                finally
                {
                    // Forgotten before the locks are let go, so that no run of a worktree of this name can take a lock between
                    // its copy going and its entry going, make the copy again, and find it recorded already.
                    ForgetGone();
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // Answered rather than thrown, so what was done before the interruption is still said: a copy already
                // removed is no longer recorded, and nothing else would ever say it went.
                return Answer(interrupted: true);
            }

            return Answer(interrupted: cut && cancellationToken.IsCancellationRequested);
        }

        // The answer beside what giving the locks up met: a claim left, or a line that could not be told.
        static HostCopyRemoval Beside(HostCopyRemoval removal, Exception met) => removal with { ClaimLeft = Refusal(met) };

        // What letting the lock files go met, in its own words and code.
        static HarnessException Refusal(Exception met) => met switch
        {
            HarnessException refused => refused,
            UntoldPathException untold => KnownCauses.Refusal(untold),
            _ => KnownCauses.UnplacedInOtherWords(met, why => why),
        };

        // The removal's answer: each entry's line that was said, in order, and what is left of each.
        HostCopyRemoval Answer(bool interrupted)
        {
            foreach (var slot in slots.Where(slot => slot.Said is not null))
            {
                lines.Add(slot.Said!);

                if (slot.Left is { } left)
                {
                    unfinished.Add(left);
                }
            }

            return new HostCopyRemoval(lines, unfinished, interrupted, [.. leftFor.Distinct()])
            {
                ClaimLeft = tookMet,
                NotAsked = interrupted ? slots.Count(slot => slot.Said is null) : 0,
                Held = [.. slots.SelectMany(slot => slot.Held)],
                Removed = [.. slots.Select(slot => slot.Went).OfType<(HostCopyEntry, long?)>()],
            };
        }

        // One step of the removal that can fail, for the copies it concerns: what it meets - the record or a lock that could
        // not be read or written, or a file failure such as the way to a tree the system fails to walk (HostCopyRecord.KeyOf),
        // said in its own words and code (KnownCauses.UnplacedInOtherWords) - leaves each of them not yet dealt with, still
        // recorded, in the failure's code, rather than ending the removal: the copies already dealt with are still said to
        // be, and the ones gone forgotten. The one owner of that rule, for every step; false where the step failed.
        async Task<bool> SettledAsync(IReadOnlyList<Slot> concerned, Func<Task> step)
        {
            HarnessException failure;

            try
            {
                await step().ConfigureAwait(false);
                return true;
            }
            catch (HarnessException ex) when (KnownCauses.Answerable(ex))
            {
                failure = ex;
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                failure = KnownCauses.UnplacedInOtherWords(ex, why => why);
            }

            foreach (var slot in concerned)
            {
                NotYet(slot, failure);
            }

            return false;
        }

        // What is said of a copy whose record, or lock, could not be read or written.
        static void NotYet(Slot slot, HarnessException ex)
        {
            slot.Said = $"{slot.Entry.Host}: its copy at '{slot.Entry.Path}' is not yet dealt with: {ex.Message.TrimEnd('.')}";
            slot.Left = CopyLeft.Refused(ex.ExitCode);
            slot.Forgets = Forgetting.None;
        }

        // Every entry gone forgotten in one write, each one's line saying whether it is.
        void ForgetGone()
        {
            var forgetting = slots.Where(slot => slot.Forgets != Forgetting.None).ToList();

            try
            {
                _record.Forget(layout, [.. forgetting.Select(slot => slot.Entry)]);
            }
            catch (HarnessException ex) when (KnownCauses.Answerable(ex))
            {
                foreach (var slot in forgetting)
                {
                    if (slot.Forgets == Forgetting.Removed)
                    {
                        slot.Said = $"{slot.Said}, and it could not be forgotten here, so it is still recorded: {ex.Message.TrimEnd('.')}";
                        slot.Left = CopyLeft.Refused(ex.ExitCode);
                    }
                    else
                    {
                        NotYet(slot, ex);
                    }
                }

                return;
            }

            foreach (var slot in forgetting.Where(slot => slot.Forgets != Forgetting.Removed))
            {
                slot.Said = $"{slot.Said}, and {(slot.Forgets == Forgetting.Named ? "it " : string.Empty)}is no longer recorded";
            }
        }

        // Each copy taken removed, by the record as it is read again once every one is held: a worktree of the same name
        // elsewhere can have claimed one since the record was first read - as it may, once the tree it was recorded for is
        // gone - and synced into it: what it holds now is not this deletion's to remove.
        async Task RemoveTakenAsync()
        {
            var taken = slots.Where(slot => slot.Taken is not null).ToList();

            if (taken.Count == 0)
            {
                return;
            }

            RecordedCopies? now = null;

            if (!await SettledAsync(taken, () =>
            {
                now = _record.Holdings(layout);
                return Task.CompletedTask;
            }).ConfigureAwait(false))
            {
                return;
            }

            foreach (var slot in taken)
            {
                await SettledAsync([slot], () => RemoveHeldAsync(slot, slot.Taken!, now!)).ConfigureAwait(false);
            }
        }

        // What is done about one entry before the record is read again. Another tree's - kept under the same name somewhere
        // else, or one found not here a moment ago - is dealt with only where it is seen to be gone, as the last thing that
        // knows its copies are there. One there is not this removal's, and one whose tree cannot be looked at stays recorded,
        // refused and said: a tree that cannot be seen may still be there, using its copies. Any other is said and done where
        // no host is asked, measured, or its copy taken - its lock held to the removal's end.
        async Task LookAtAsync(Slot slot)
        {
            var entry = slot.Entry;

            if (keys.Spared(ownKey, entry) is { } look)
            {
                if (look.Presence == TreePresence.There)
                {
                    if (tree is null)
                    {
                        slot.Said = $"{entry.Host}: left '{entry.Path}' in place: the worktree at '{entry.Tree}' is there again";
                    }
                    else
                    {
                        leftFor.Add(entry.Tree);
                    }

                    return;
                }

                (slot.Said, slot.Left) = (Untold(entry.Host, entry, look), CopyLeft.Untold);
                return;
            }

            if (!HostId.TryParse(entry.Host, out var host) || host.Kind == HostKind.Local)
            {
                Forgotten(slot, $"{entry.Host}: no host this build keeps a copy on, so nothing {Was("asked")} to remove '{entry.Path}'");
                return;
            }

            // A record is read, not trusted: it never has a directory removed that is not where a worktree's copy
            // is kept. The main checkout's copy, above all, is the host's repositoryPath itself, and a record
            // naming it - written by hand, or wrongly - would otherwise have deleting a worktree take it.
            if (entry.KeptBeside() is null)
            {
                Forgotten(slot, $"{host}: '{entry.Path}' is not where a worktree's copy is kept, so nothing {Was("asked")} to remove it");
                return;
            }

            // Reached through the first configuration that declares the host: the worktree's own, read before it
            // went - its branch may declare a host the configuration this command runs in does not - and then that
            // one. A host neither declares cannot be reached, now or later: asked about, its copy would stay
            // recorded for good, and every deletion of this name fail over it.
            if (new[] { treeConfig, context.Config }.FirstOrDefault(config => config is not null && HostCopies.DeclaredFor(config, host) is not null)
                is not { } declaring)
            {
                Forgotten(
                    slot,
                    $"{host}: no configuration here declares it any more, so nothing {Was("asked")} to remove its copy at '{entry.Path}', which stays there for you to remove",
                    named: false);
                return;
            }

            var through = ReferenceEquals(declaring, context.Config) ? context : new HarnessContext(layout, declaring) { HostItems = context.HostItems };

            slot.Asked = new TakenCopy(host, through);
        }

        // The dry run's take: every copy asked, asked of the lock as the removal takes them, in one reading of each lock file
        // however many (RunLock.HeldByEach), and nothing taken - a run or a sweep holding a copy keeps it from the removal,
        // so the measuring ends as the removal would - and each other measured.
        async Task MeasureAskedAsync()
        {
            var asked = slots.Where(slot => slot.Asked is not null).ToList();

            if (asked.Count == 0)
            {
                return;
            }

            IReadOnlyList<string?> holders = [];

            if (!await SettledAsync(asked, () =>
            {
                holders = _runLock.HeldByEach(layout, [.. asked.Select(slot => RemovalLock(slot.Asked!.Host, slot.Entry.Path, runId))]);
                return Task.CompletedTask;
            }).ConfigureAwait(false))
            {
                return;
            }

            foreach (var (slot, holder) in asked.Zip(holders))
            {
                cancellationToken.ThrowIfCancellationRequested();

                var (host, through) = (slot.Asked!.Host, slot.Asked.Through);

                await SettledAsync([slot], async () => (slot.Said, slot.Left) = holder is not null
                        ? Stays(host, slot.Entry, holder, CopyLeft.Held)
                        : await MeasureAsync(through, host, slot.Entry).ConfigureAwait(false))
                    .ConfigureAwait(false);
            }
        }

        // Every copy asked taken in one change of each lock file, however many: each held by another run stays, said so - and
        // where one is and letting the files go met something, each other was given back, so is not yet dealt with, for that.
        async Task TakeAskedAsync()
        {
            var asked = slots.Where(slot => slot.Asked is not null).ToList();

            if (asked.Count == 0)
            {
                return;
            }

            var took = new LockAttempts([], Met: null);

            if (!await SettledAsync(asked, async () => took = await _runLock
                    .TryAcquireEachAsync(layout, [.. asked.Select(slot => RemovalLock(slot.Asked!.Host, slot.Entry.Path, runId))], LockForcing.Unoffered, cancellationToken)
                    .ConfigureAwait(false)).ConfigureAwait(false))
            {
                return;
            }

            tookMet = took.Met is { } met ? Refusal(met) : null;

            foreach (var (slot, attempt) in asked.Zip(took.Each))
            {
                if (attempt.Handle is { } handle)
                {
                    handles.Add(handle);
                    slot.Taken = slot.Asked;
                }
                else if (attempt.HeldBy is { } holder)
                {
                    (slot.Said, slot.Left) = Stays(slot.Asked!.Host, slot.Entry, holder, CopyLeft.Held);
                }
                else
                {
                    NotYet(slot, tookMet!);
                }
            }
        }

        // One copy this removal holds removed, as the record read again under every lock says it is.
        async Task RemoveHeldAsync(Slot slot, TakenCopy held, RecordedCopies now)
        {
            var (entry, host, through) = (slot.Entry, held.Host, held.Through);

            switch (now.Holding(entry))
            {
                case null:
                    slot.Said = $"{host}: '{entry.Path}' is no longer recorded, so nothing was asked to remove it";
                    return;

                // A tree whose way could not be walked is told by its spelling alone, so another spelling of it is not
                // told one with it: said as that, never as a claim of another worktree.
                case { } claimed when (keys.Of(claimed.Identity()), keys.Of(entry.Identity())) is var (nowKey, wasKey) && !TreeKeys.Same(nowKey, wasKey):
                    (slot.Said, slot.Left) = (nowKey?.Unwalkable ?? wasKey?.Unwalkable) is { } unwalkable
                        ? ($"{host}: its copy at '{entry.Path}' stays, and is still recorded: whether the worktree at '{claimed.Tree}' that holds it "
                            + $"now is the one at '{entry.Tree}' cannot be told - {unwalkable.TrimEnd('.')}", CopyLeft.Untold)
                        : ($"{host}: left '{entry.Path}' in place: the worktree at '{claimed.Tree}' has claimed it since", (CopyLeft?)null);
                    return;

                // Dealt with as a gone tree's: a tree made again at that place since it was found gone has it back, and
                // one that cannot be looked at now keeps it as one never seen gone does.
                case { } again when keys.Spared(ownKey, again) is { } look:
                    (slot.Said, slot.Left) = look.Presence == TreePresence.There
                        ? ($"{host}: left '{entry.Path}' in place: the worktree at '{again.Tree}' is there again", (CopyLeft?)null)
                        : (Untold(host.ToString(), entry, look), CopyLeft.Untold);
                    return;
            }

            CopyRemoval removal;
            long? freed;
            CopyMarkerRead read;
            var workers = WorkersRemoval.None;

            // Whether the removal of the workers kept in it has been asked of its host, and then that of the copy itself.
            var taking = false;
            var going = false;

            try
            {
                var report = await _inspector
                    .InspectAsync(through, host, NoEmulators, NoEnvironments, [], cancellationToken: cancellationToken)
                    .ConfigureAwait(false);

                if (!report.Available)
                {
                    (slot.Said, slot.Left) = Stays(host, entry, report.Reason, CopyLeft.Unreached);
                    return;
                }

                await using var transport = _transports.For(report);

                // Asked about before any goes, as in the worktree itself: a copy kept for a worker - one a sweep
                // still running holds, or one that cannot be told - has lost nothing, a worker no sweep holds included.
                var asked = await transport.RemoveWorkersAsync(entry.Path, measureOnly: true, cancellationToken).ConfigureAwait(false);

                // Nothing has gone yet, so an interruption here is the asking's own: this copy is one of the rest.
                cancellationToken.ThrowIfCancellationRequested();

                if (KeptBy(host, entry, asked) is { } kept)
                {
                    (slot.Said, slot.Left, slot.Held) = kept;
                    return;
                }

                // Its marker read before any worker goes - that one copy's, weighing nothing and listing nothing beside it -
                // and judged as its dry run judges it: a copy whose marker cannot be read, or that has none and cannot be
                // looked in, or with something of somebody's where it would be moved, is left for that whole, the workers
                // kept in it with it, so what the dry run says is what is done.
                read = await transport.ReadMarkerAsync(entry.Path, cancellationToken: cancellationToken).ConfigureAwait(false);

                if (LeftFor(host, entry, read) is { } unread)
                {
                    (slot.Said, slot.Left) = unread;
                    return;
                }

                taking = true;
                workers = await transport.RemoveWorkersAsync(entry.Path, cancellationToken: cancellationToken).ConfigureAwait(false);

                // A sweep that took one between the asking and the removal keeps the copy as well, and so does one
                // that could not be removed, a place the walk could not see past, or a removal stopped part way: the others are
                // gone by then, which is said.
                if (KeptBy(host, entry, workers) is { } late)
                {
                    cut = workers.Interrupted;
                    (slot.Said, slot.Left, slot.Held) = late;
                    return;
                }

                going = true;
                (removal, freed) = await transport.RemoveCopyAsync(entry.Path, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException ex) when (taking && cancellationToken.IsCancellationRequested)
            {
                // Stopped as the copy itself went, or as its workers did with no answer of which: how far is its host's to
                // know, so the line says that, and which workers had gone by then where that was answered, before the stop ends
                // the rest. Still recorded, so asking again finishes it.
                (slot.Said, slot.Left) = Stays(
                    host,
                    entry,
                    going ? LocalSyncTransport.StoppedPartWay + Went(workers) : WorkersStoppedUnanswered,
                    CopyLeft.Refused(KnownCauses.CodeOfWhatStopped(ex)));
                throw;
            }
            catch (HarnessException ex) when (KnownCauses.Answerable(ex) && ex.MarkerUnread)
            {
                // Its marker could not be read there: said and weighed as its dry run, reading it, finds it - never by
                // the code alone, which other refusals share.
                (slot.Said, slot.Left) = Stays(host, entry, WorktreeReports.MarkerUnread(ex.Cause) + Went(workers), CopyLeft.Unreadable(ex.ExitCode));
                return;
            }
            catch (HarnessException ex) when (KnownCauses.Answerable(ex) && ex.KeptBy is { } late && CopyLeft.KeptBy(new WorkersRemoval([], [late])) is not null)
            {
                // A run took it, or a leg copy in it, since they were asked about: it stays for that, as one found held before
                // any worker went does, its holder named as that one's is.
                (slot.Said, slot.Left, slot.Held) = KeptBy(host, entry, workers with { Left = [late] })!.Value;
                return;
            }
            catch (HarnessException ex) when (KnownCauses.Answerable(ex))
            {
                (slot.Said, slot.Left) = Stays(host, entry, ex.Message.TrimEnd('.') + Went(workers), CopyLeft.Refused(ex.ExitCode));
                return;
            }

            // Of a copy left where it is, what was aside of it went all the same: nothing else would say so.
            var aside = removal is CopyRemoval.Adopted or CopyRemoval.NotACopy && read.AsideTaken is not null
                ? "; what an earlier removal of it left aside was removed"
                : string.Empty;

            slot.Said = $"{host}: {Said(removal, entry)}{aside}{Workers(removal, workers)}";
            slot.Forgets = Forgetting.Removed;
            slot.Went = removal == CopyRemoval.Removed ? (entry, freed) : null;
        }

        // What measuring one copy finds: whether a sweep there keeps it, what it holds, and what removing it would do.
        async Task<(string Said, CopyLeft? Unfinished)> MeasureAsync(HarnessContext through, HostId host, HostCopyEntry entry)
        {
            try
            {
                var report = await _inspector
                    .InspectAsync(through, host, NoEmulators, NoEnvironments, [], cancellationToken: cancellationToken)
                    .ConfigureAwait(false);

                if (!report.Available)
                {
                    return Stays(host, entry, report.Reason, CopyLeft.Unreached);
                }

                await using var transport = _transports.For(report);

                if (KeptBy(host, entry, await transport.RemoveWorkersAsync(entry.Path, measureOnly: true, cancellationToken).ConfigureAwait(false)) is { } kept)
                {
                    return (kept.Said, kept.Left);
                }

                // The copy as it is recorded - the very directory its removal acts on - its marker read as the removal reads it
                // and weighed, nothing beside it listed: whatever the host's item or config.json say of where the host keeps this
                // machine's copies now, and whether the host may list the directory it is kept in or only look it up there.
                var read = await transport.ReadMarkerAsync(entry.Path, weigh: true, cancellationToken).ConfigureAwait(false);

                // As the removal deals with what it finds there, the copy and what an earlier removal left aside of it
                // (CopyMarkerRead.Removal, CopyMarkerRead.AsideTaken): one left for what was read of it is said so (LeftFor).
                return LeftFor(host, entry, read) ?? (read.Removal, read.AsideTaken) switch
                {
                    (CopyRemoval.Absent, null) => ($"{host}: would find nothing at '{entry.Path}' to remove, and forget it", null),
                    (CopyRemoval.Absent or CopyRemoval.Removed, _) => ($"{host}: would remove its copy at '{entry.Path}'{Whose(entry)}, {WorktreeReports.Held(read)}", null),
                    (_, var aside) => (
                        $"{host}: would leave '{entry.Path}' in place, {WorktreeReports.Held(read.Holds)}, and forget it, as {WorktreeReports.Origin(read.Origin!.Value)}"
                            + (aside is null ? string.Empty : $"; would remove what an earlier removal of it left aside, {WorktreeReports.Held(aside.Read.Holds)}"),
                        null),
                };
            }
            catch (HarnessException ex) when (KnownCauses.Answerable(ex))
            {
                return Stays(host, entry, ex.Message, CopyLeft.Refused(ex.ExitCode));
            }
        }

        // A copy left for what its host read of it, before any worker in it goes, or for its dry run, its cause known, in the
        // code of why and the one wording of it (WorktreeReports.LeftFor); or none.
        (string Said, CopyLeft? Unfinished)? LeftFor(HostId host, HostCopyEntry entry, CopyMarkerRead read)
            => WorktreeReports.LeftFor(read) is { } left ? Stays(host, entry, left.Why, CopyLeft.Refused(left.Code)) : null;

        // An entry no host can be asked about: forgotten with the rest, and said so once it is; measured, said as what removing
        // it would do.
        void Forgotten(Slot slot, string said, bool named = true)
        {
            if (measureOnly)
            {
                slot.Said = $"{said}, and {(named ? "it " : string.Empty)}would be forgotten";
                return;
            }

            slot.Said = said;
            slot.Forgets = named ? Forgetting.Named : Forgetting.Unnamed;
        }

        // How a step the removal takes is said: done, or, measured, what would be.
        string Was(string done) => measureOnly ? $"would be {done}" : $"was {done}";

        // Whose a copy was, where it is not the worktree being deleted's own.
        string Whose(HostCopyEntry entry) => Own(entry) ? string.Empty : $", of the worktree that was at '{entry.Tree}'";

        string Said(CopyRemoval removal, HostCopyEntry entry) => removal switch
        {
            CopyRemoval.Removed => $"removed its copy at '{entry.Path}'{Whose(entry)}",
            CopyRemoval.Absent => $"found nothing at '{entry.Path}' to remove",
            CopyRemoval.Adopted => $"left '{entry.Path}' in place: the harness took that directory over, so it is yours to remove",
            _ => $"left '{entry.Path}' in place: nothing there says the harness made it",
        };

        // What was done about the mutation workers kept in a copy, after what was done about the copy.
        static string Workers(CopyRemoval removal, WorkersRemoval workers)
        {
            var gone = (workers.Removed.Count, removal) switch
            {
                (0, _) => string.Empty,
                (var count, CopyRemoval.Removed) => $", with the {ReportText.Counted(count, "mutation worker")} kept in it, {DiskSpace.Size(workers.Bytes)}",
                var (count, _) => $"; the {ReportText.Counted(count, "mutation worker")} kept in it were removed, {DiskSpace.Size(workers.Bytes)}",
            };

            // A copy removed whole took with it whatever was left in it: only a directory nothing says the harness made
            // is left in a copy that is removed, since any other keeps it.
            return (workers.Left.Count, removal) switch
            {
                (0, _) => gone,
                (_, CopyRemoval.Removed) => $"{gone}; {ReportText.Apart(workers.Left.Select(worker => WorktreeReports.WentWithItsTree(worker.Path, KeptCopyLine.Called(worker.Copy))))}",
                _ => $"{gone}; left in it: {ReportText.Apart(workers.Left.Select(worker => $"'{worker.Path}', {worker.Why.TrimEnd('.')}"))}",
            };
        }

        static (string Said, CopyLeft? Left) Stays(HostId host, HostCopyEntry entry, string? why, CopyLeft left)
            => ($"{host}: its copy at '{entry.Path}' stays, and is still recorded: {why?.TrimEnd('.') ?? "no reason was given"}", left);

        // Whether an entry is the copy of the worktree being deleted itself, which goes whatever else bears its name.
        bool Own(HostCopyEntry entry) => TreeKeys.Same(ownKey, keys.Of(entry.Identity()));

        // What is said of a copy whose tree cannot be looked at: it stays, refused, and is never read as a gone tree's.
        static string Untold(string host, HostCopyEntry entry, TreeLook look)
            => $"{host}: its copy at '{entry.Path}' stays, and is still recorded: whether the worktree at '{entry.Tree}' is gone cannot "
                + $"be told - {look.Why.TrimEnd('.')} - and a copy is removed only for a tree seen to be gone";

        // What a copy is left as where the workers its host answered of keep it - its line, with which went before that, what it is
        // left as, and each place of it that a sweep or a run there holds - or null where nothing of them does. The one answer of
        // every way a copy is left for them - found so as it was asked about, or as they were removed, ended there by a place the
        // walk could not see past, or taken since as the copy itself went - so none of them says a copy left and names nobody.
        static (string Said, CopyLeft? Left, IReadOnlyList<HostHeldCopy> Held)? KeptBy(HostId host, HostCopyEntry entry, WorkersRemoval workers)
        {
            var keeps = Keeps(workers);

            // A place that ended their removal once one had gone is why the copy stays, refused, as it is where none had.
            if (workers.Untold is { } place)
            {
                var refused = KnownCauses.Refusal(place.Raised());
                keeps = (refused.Message, CopyLeft.Refused(refused.ExitCode));
            }

            if (keeps is not { } kept)
            {
                return null;
            }

            var (said, left) = Stays(host, entry, kept.Why.TrimEnd('.') + Went(workers), kept.Left);

            return (said, left, HeldIn(host, entry, workers));
        }

        // What of the mutation workers kept in a copy keeps the copy, and what that leaves it as - the verdict and the code
        // their removal ends in (CopyLeft.KeptBy), never one guessed back from the code: one a sweep still running holds,
        // refused-locked, which ends by waiting; one that could not be removed, or told, the verdict and the code of what
        // left it so - a file the system would not let go file-failed 16, as the copy itself is for the same failure; a
        // marker that does not hold what the harness writes failed 13 - each worded as a worktree's refusal words it
        // (KeptCopyLine.Keeping); or a removal of them that was stopped, stopped in the stopped verdict's code. A run working
        // there in the copy itself, or in a leg copy in it, keeps it by the same weighing, named as what it holds. Null where
        // nothing of them does.
        static (string Why, CopyLeft Left)? Keeps(WorkersRemoval workers)
            => CopyLeft.KeptBy(workers) is not { } left
                ? null
                : (workers.Kept is { } kept ? KeptCopyLine.Keeping(kept) : "the removal of the mutation workers kept in it was stopped before each had been dealt with", left);

        // Each place of a copy that stays that a sweep or a run still running there holds, as its host answered - a mutation
        // worker, a leg copy, the copy itself: said as the copy's own line says the one that keeps it.
        static IReadOnlyList<HostHeldCopy> HeldIn(HostId host, HostCopyEntry entry, WorkersRemoval workers)
            => [.. workers.Left
                .Where(worker => worker.As == WorkerLeftAs.Held)
                .Select(worker => new HostHeldCopy(host.ToString(), worker.Path, Stays(host, entry, KeptCopyLine.Keeping(worker), CopyLeft.Held).Said, worker.Claim))];

        // Which workers went before whatever keeps the copy was met: said on the copy's own line, as nothing else would. None of
        // those only measured, which stand (WorkersRemoval.Measured).
        static string Went(WorkersRemoval workers)
            => workers.Measured || workers.Removed.Count == 0
                ? string.Empty
                : $"; {ReportText.Counted(workers.Removed.Count, "mutation worker")} kept in it were removed before that, {DiskSpace.Size(workers.Bytes)}";
    }

    /// <summary>What becomes of an entry's record once the removal is done with it.</summary>
    private enum Forgetting
    {
        /// <summary>It stays recorded.</summary>
        None,

        /// <summary>Its copy went: forgotten, the line saying the removal.</summary>
        Removed,

        /// <summary>No host is asked about it: forgotten, the line saying it is, naming it.</summary>
        Named,

        /// <summary>The same, the line naming nothing.</summary>
        Unnamed,
    }

    /// <summary>A copy this removal holds the lock of until it ends, and how its host is reached.</summary>
    /// <param name="Host">The host.</param>
    /// <param name="Through">The context its host is reached through.</param>
    private sealed record TakenCopy(HostId Host, HarnessContext Through);

    /// <summary>One entry the removal deals with: its line, what is left of it, and what becomes of its record.</summary>
    /// <param name="entry">The entry.</param>
    private sealed class Slot(HostCopyEntry entry)
    {
        /// <summary>The entry.</summary>
        public HostCopyEntry Entry { get; } = entry;

        /// <summary>Its line, once said; <see langword="null"/> for a copy taken and never reached.</summary>
        public string? Said { get; set; }

        /// <summary>What is left of it, where it is not dealt with.</summary>
        public CopyLeft? Left { get; set; }

        /// <summary>What of it its host answered a sweep or a run there holds, where it stays.</summary>
        public IReadOnlyList<HostHeldCopy> Held { get; set; } = [];

        /// <summary>The copy and what its removal freed, where it went.</summary>
        public (HostCopyEntry Copy, long? Bytes)? Went { get; set; }

        /// <summary>What becomes of its record.</summary>
        public Forgetting Forgets { get; set; }

        /// <summary>Its copy, where this removal asks to take it, with every other it asks, in one change of each lock file.</summary>
        public TakenCopy? Asked { get; set; }

        /// <summary>Its copy, where this removal took it and removes it once every one is taken.</summary>
        public TakenCopy? Taken { get; set; }
    }
}
