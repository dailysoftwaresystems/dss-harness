using DssHarness.Core.Hosts;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Worktrees;

namespace DssHarness.Core.Execution;

/// <summary>Where a holder's leg stands, from this machine's record of its heavy legs.</summary>
public enum HolderStanding
{
    /// <summary>It asked for no slot: it runs.</summary>
    NoSlot,

    /// <summary>It is in line, behind the legs holding slots: it has not started.</summary>
    Waiting,

    /// <summary>It holds a slot: it runs, or starts as soon as the memory and the room allow.</summary>
    HoldsSlot,

    /// <summary>It is a leg on an ssh host, whose own record says whether it runs or waits.</summary>
    OnHost,
}

/// <summary>
/// One run - or sweep - in the way of a dry run's <c>--apply</c>: a tree the apply takes, or a copy of the worktree a
/// deletion removes - the lock's entry for it where the lock names it, where its leg stands, and the one sentence that
/// says it. It is exactly one of two: a holder the run lock names, said on a <c>held now:</c> line; or the holder of a
/// copy kept in the worktree, or in a host's copy of it, said on the line its family says of that copy.
/// </summary>
public sealed record TreeHolder
{
    private TreeHolder(bool copy, string path, string host, LockEntry? entry, LogOwner? claim, HolderStanding? standing, int? ahead, string said, bool holdsKeptCopy)
    {
        Copy = copy;
        Path = path;
        Host = host;
        Entry = entry;
        Claim = claim;
        Standing = standing;
        Ahead = ahead;
        Said = said;
        HoldsKeptCopy = holdsKeptCopy;
    }

    /// <summary>
    /// Whether what it holds is a copy of the worktree a deletion removes, which leaves that removal unfinished - ending the
    /// deletion in the code its one owner gives a removal that did not finish (<see cref="Orchestration.AgentService.RemovalEnd"/>) -
    /// rather than a tree the apply takes, which refuses it (exit 13).
    /// </summary>
    public bool Copy { get; }

    /// <summary>The tree or the copy it holds: as the lock's entry spells it, or the copy's family where no entry names it.</summary>
    public string Path { get; }

    /// <summary>The host what it holds is on.</summary>
    public string Host { get; }

    /// <summary>
    /// The lock's entry for what it holds; <see langword="null"/> for a copy kept in the worktree that a claim of its
    /// family's own names the holder of, as a sweep's claim names a mutation worker's, for one a host answered held, and for
    /// one said held whose own lock, read apart, did not tell by whom: held all the same, its holder named by nothing.
    /// </summary>
    public LockEntry? Entry { get; }

    /// <summary>
    /// What the claim of its family's own records of it - its machine, its process, its run and when it claimed the copy -
    /// for the holder of a copy kept in the worktree, or in a host's copy of it, that such a claim names, rather than the lock;
    /// <see langword="null"/> where an entry of the lock names it. A claim that does not read holds nothing: its copy is left as one whether a sweep
    /// holds cannot be told (<see cref="Sync.WorkerLeft.Untold"/>).
    /// </summary>
    public LogOwner? Claim { get; }

    /// <summary>
    /// Where its leg stands; <see langword="null"/> for a leg of this machine where this machine's record of heavy legs
    /// could not be read, and where no entry of the lock names it.
    /// </summary>
    public HolderStanding? Standing { get; }

    /// <summary>How many legs are ahead of it in line, where it waits.</summary>
    public int? Ahead { get; }

    /// <summary>
    /// The one sentence of it: as a <c>held now:</c> line and a hold's refusal say it, or, for a copy kept in the
    /// worktree, the line its family says of that copy.
    /// </summary>
    public string Said { get; }

    /// <summary>
    /// Whether it holds a copy kept in the worktree, or in a host's copy of it, which the line its family says of the copy
    /// names, rather than a <c>held now:</c> line.
    /// </summary>
    public bool HoldsKeptCopy { get; }

    /// <summary>A holder the run lock names: said on a <c>held now:</c> line, as a hold's refusal says it.</summary>
    /// <param name="copy">Whether what it holds is a copy a deletion removes, rather than a tree the apply takes.</param>
    /// <param name="entry">The lock's entry for what it holds.</param>
    /// <param name="standing">Where its leg stands; <see langword="null"/> for a leg of this machine where this machine's record of heavy legs could not be read.</param>
    /// <param name="ahead">How many legs are ahead of it in line, where it waits.</param>
    /// <param name="said">The one sentence of it.</param>
    public static TreeHolder Named(bool copy, LockEntry entry, HolderStanding? standing, int? ahead, string said)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentException.ThrowIfNullOrWhiteSpace(said);

        return new(copy, entry.Tree, entry.Host, entry, claim: null, standing, ahead, said, holdsKeptCopy: false);
    }

    /// <summary>
    /// The holder of a copy kept in the worktree, which a deletion removes: said on the line its family says of the copy,
    /// with the lock's entry for it where the lock holds a copy of that family, and otherwise with what the family's claim
    /// on the copy records of it (<see cref="KeptCopyLine.Claim"/>).
    /// </summary>
    /// <param name="line">The line its family says of the copy held.</param>
    /// <param name="entry">The lock's entry for the copy, where the lock names its holder; <see langword="null"/> where a claim does.</param>
    /// <param name="standing">Where its leg stands, where an entry of the lock names it.</param>
    /// <param name="ahead">How many legs are ahead of it in line, where it waits.</param>
    public static TreeHolder OfKeptCopy(KeptCopyLine line, LockEntry? entry, HolderStanding? standing, int? ahead)
    {
        ArgumentNullException.ThrowIfNull(line);

        var path = line.HeldPath ?? throw new ArgumentException("A line that names no copy held names no holder.", nameof(line));

        return new(
            copy: true,
            entry?.Tree ?? path,
            entry?.Host ?? HostId.Local.ToString(),
            entry,
            entry is null ? line.Claim : null,
            standing,
            ahead,
            line.Line,
            holdsKeptCopy: true);
    }

    /// <summary>
    /// The holder of a host's copy of the worktree, or of a copy kept in it, which a deletion removes, as that host answered it:
    /// said on the line that copy is said to stay on, with what the claim on it records of its holder, where one that reads named it.
    /// </summary>
    /// <param name="held">The copy, as its host answered it.</param>
    public static TreeHolder OfHostsCopy(HostHeldCopy held)
    {
        ArgumentNullException.ThrowIfNull(held);

        return new(copy: true, held.Path, held.Host, entry: null, held.Claim, standing: null, ahead: null, held.Said, holdsKeptCopy: true);
    }
}

/// <summary>What kept a part of who holds what an <c>--apply</c> takes from being told.</summary>
/// <param name="Said">What could not be told, and why.</param>
/// <param name="Why">Why alone, in the words it was met in, as another answer over the same thing holds it.</param>
/// <param name="OfOneCopy">
/// Whether it is one copy kept in the worktree, said by its whole line, which no other words hold (<see cref="KeptCopyLine.OfOneCopy"/>);
/// false for the lock file, what else the reading of who holds met (<see cref="TreeHeld.Failed"/>), the record of the copies
/// hosts keep, a family of copies, a place and the worktree's own lock.
/// </param>
public sealed record HoldersUntold(string Said, string Why, bool OfOneCopy);

/// <summary>
/// Where the --apply of a request meets what the reading of who holds met though the lock file reads, and which lock's reading
/// met it (<see cref="HeldFailure"/>): the three places it can be met, so no lock is ever said to be met where it cannot be.
/// </summary>
public enum HeldFailureMet
{
    /// <summary>
    /// At its hold, in the repository's lock, where the --apply takes trees there - its take reads that lock and keys each of its
    /// entries on this machine as it takes them.
    /// </summary>
    Hold,

    /// <summary>
    /// At its removal, in the repository's lock as that removal asks it, of the copies hosts keep of the worktree: what this
    /// machine's record of holds, which they are kept in as well and the hold never opens, fails with; and whatever that lock
    /// meets where the --apply takes no tree there - a reading agent's whose tree is gone, so all that lock is read for then is
    /// those copies.
    /// </summary>
    RepositoryAtRemoval,

    /// <summary>
    /// At its removal, in a lock read apart for a copy kept in the worktree - the copy's own, or the record of the places of
    /// hosts' copies - which the --apply takes only as it removes that copy.
    /// </summary>
    ApartAtRemoval,
}

/// <summary>
/// What the reading of who holds met though the lock file reads (<see cref="TreeHeld.Failed"/>), which lock met it, and where the
/// --apply meets it: the one owner of its words - what was met said by the one owner of what an end means, a place the walk could not see
/// past in its refusal's words and remedy, never its bare message (<see cref="Worded"/>) - and of the line a dry run says it
/// in (<see cref="Said"/>); so every reader of it - that line, what could not be told (<see cref="TreeHeld.Untold"/>), orient,
/// the worktree's own lock (<c>WorktreeService.HolderOf</c>) - says the one place in the one way, and a place two of them met is
/// named once.
/// </summary>
public sealed record HeldFailure
{
    private HeldFailure(HarnessException failure, HeldFailureMet met)
    {
        Failure = failure;
        Met = met;
    }

    /// <summary>
    /// What was met, in its own code, words and remedy, a place the walk could not see past carried on
    /// (<see cref="HarnessException.Untold"/>), as <see cref="Worded"/> says it.
    /// </summary>
    public HarnessException Failure { get; }

    /// <summary>Where the --apply meets it, and which lock's reading met it.</summary>
    public HeldFailureMet Met { get; }

    /// <summary>Whether the --apply meets it at its hold (<see cref="HeldFailureMet.Hold"/>), else at its removal.</summary>
    public bool AtHold => Met == HeldFailureMet.Hold;

    /// <summary>What was met in its own words, with no stop after them: the words every reader of it says.</summary>
    public string Words => Failure.Message.TrimEnd('.');

    /// <summary>
    /// The line a dry run says it in, keyed by where its --apply meets it and what the lock that met it was read for: at its hold,
    /// what --apply needs; at its removal, a copy kept in the worktree where a lock read apart met it, the copies hosts keep of the
    /// worktree where the repository's did (<see cref="HeldFailureMet"/>).
    /// </summary>
    public string Said => Met switch
    {
        HeldFailureMet.Hold => $"who holds what --apply needs cannot be told: {Words}",
        HeldFailureMet.RepositoryAtRemoval => $"who holds the copies hosts keep of it cannot be told, which --apply meets at its removal: {Words}",
        _ => $"who holds a copy kept in the worktree cannot be told, which --apply meets at its removal: {Words}",
    };

    /// <summary>
    /// <paramref name="met"/>, met where <paramref name="where"/> says - which lock's reading, and where the --apply meets it - said
    /// as <see cref="Worded"/> says it.
    /// </summary>
    /// <param name="met">What the reading of who holds met: a failure no place made, or a place (<see cref="KnownCauses.UnplacedOrPlace"/>).</param>
    /// <param name="where">Which lock's reading met it, and where the --apply meets it.</param>
    public static HeldFailure Of(Exception met, HeldFailureMet where) => new(Worded(met), where);

    /// <summary>
    /// <paramref name="met"/> in the code and words it means, by the one owner of what an end means
    /// (<see cref="KnownCauses.InOtherWords(Exception, Func{string, string})"/>): a refusal or a failure as it was raised, a
    /// file failure in its own words, a place the walk could not see past in its refusal's words and remedy, the place carried
    /// on - the one wording of what the reading of who holds met, whichever lock met it.
    /// </summary>
    /// <param name="met">What the reading of who holds met: a failure no place made, or a place (<see cref="KnownCauses.UnplacedOrPlace"/>).</param>
    public static HarnessException Worded(Exception met) => KnownCauses.InOtherWords(met, line => line);
}

/// <summary>What a dry run, or an <c>--apply</c> something stopped, read of who holds what the <c>--apply</c> takes.</summary>
/// <param name="Holders">
/// Every holder: each the run lock names - of the copies hosts keep, then of the trees the --apply takes, each in the lock's order - then each that holds a copy kept in the worktree, in
/// the order its family says them.
/// </param>
/// <param name="Unread">
/// Why the lock file could not be read, where it could not - the lock's own refusal, its words and its code together, so a
/// reader that ends on it ends in that code (<see cref="RunLock.Unread"/>): that alone, never a tree of the lock's entries
/// that could not be keyed, which is told apart (<see cref="TreeHeld.Failed"/>). None of those the lock's entries would name is
/// named then; a copy kept in the worktree that a claim of its family's own holds is named all the same, as is a copy a host
/// answered held.
/// </param>
/// <param name="StandingUnread">
/// Why this machine's record of heavy legs could not be read, where a holder's leg is one of this machine's and it could
/// not: each holder is still named, without the words that say where such a leg stands. Nothing where no holder's leg
/// is one of this machine's, as the record is not read then.
/// </param>
/// <param name="Kept">
/// What the families of copies kept in the worktree say removing them would leave, each line in its family's own words
/// and with what it is to the removal, and where that removal ends, as their measure gives both (<see cref="KeptCopiesAsked.Of"/>),
/// where a deletion's dry run asked them, or its --apply once its removal stopped; <see cref="KeptCopiesAsked.None"/> where
/// neither did. A copy a run or a sweep holds that a line names is held by one of <see cref="Holders"/>.
/// </param>
public sealed record TreeHeld(IReadOnlyList<TreeHolder> Holders, HarnessException? Unread, string? StandingUnread, KeptCopiesAsked Kept)
{
    /// <summary>Asked of all the --apply takes, and nobody holds anything.</summary>
    public static TreeHeld Nobody { get; } = new([], Unread: null, StandingUnread: null, KeptCopiesAsked.None);

    /// <summary>Every line the families of copies kept in the worktree say (<see cref="KeptCopiesAsked.All"/>), those past where their removal ends among them.</summary>
    public IReadOnlyList<KeptCopyLine> KeptCopies => Kept.All;

    /// <summary>
    /// The one sentence of a record of the copies hosts keep that cannot be read, or whose copies of a tree cannot be told,
    /// <paramref name="why"/> in the words it was met in: who holds those copies (<see cref="Untold"/>) and what a deletion
    /// says is left of them alike.
    /// </summary>
    /// <param name="why">Why.</param>
    public static string HostCopiesUntold(string why) => $"which copies hosts keep of it cannot be told: {why.TrimEnd('.')}";

    /// <summary>
    /// Whether the trees alone were asked of, where the --apply is a deletion's, which takes the copies of its worktree too: who
    /// holds those is not known then, so a reading that names nobody is never <see cref="Nobody"/>.
    /// </summary>
    public bool CopiesUnasked { get; init; }

    /// <summary>Why which copies hosts keep of the worktree could not be told, so that none of them was asked of; <see langword="null"/> where it could, or was not asked.</summary>
    public HarnessException? HostCopiesUnread { get; init; }

    /// <summary>
    /// Why who holds could not be told though the lock file reads: what the reading met besides a lock file that does not read
    /// (<see cref="RunLock.Unread"/>) - a tree an entry of a lock names whose way cannot be walked (<see cref="RunLock.Key"/>), a
    /// lock's mutex the system would not open, nowhere for the machine's holds on hosts' copies to be kept - in its own code,
    /// words and remedy (<see cref="HeldFailure.Worded"/>), and where the --apply meets it (<see cref="HeldFailure.Met"/>): its
    /// take of the repository's lock, where it takes trees there, or its removal - of a copy whose own lock, or this machine's
    /// record of the places of hosts' copies, was read apart, and of the copies hosts keep, whose record of holds that take never
    /// opens, one that does not read among it: one for each lock whose reading met one, in the order listed - the locks asked
    /// apart first, the repository's last, asked of its removal, then of its hold - and none
    /// where nothing such was met. None of those a failed lock's entries would name is named then, as over a lock file that
    /// does not read; each is a part of what could not be told (<see cref="Untold"/>), answered, never raised, and the answer
    /// is decided by the first that decides (<see cref="FirstFailed"/>).
    /// </summary>
    public IReadOnlyList<HeldFailure> Failed { get; init; } = [];

    /// <summary>
    /// The failure an answer over <see cref="Failed"/> is decided by: the first met at the hold, which ends the --apply before
    /// anything else it meets, else the first met at its removal; <see langword="null"/> where none was met. The one rule of it,
    /// for a dry run (<c>DryRuns.Answer</c>), an --apply whose take could not read the lock (<c>AgentService.HoldAsync</c>) and
    /// orient alike, each of the others said beside it.
    /// </summary>
    public HeldFailure? FirstFailed => Failed.FirstOrDefault(each => each.AtHold) ?? Failed.FirstOrDefault();

    /// <summary>
    /// Where removing the copies kept in the worktree ends, as the measure of that removal gives it (<see cref="KeptCopiesAsked.Stop"/>),
    /// where something no waiting ends keeps it from finishing; <see langword="null"/> where nothing does, or nothing was asked.
    /// </summary>
    public KeptCopiesEnd? CopiesStop => Kept.Stop;

    /// <summary>
    /// Each thing that kept a part of what was asked from being told, once, with why in the words it was met in: the lock file,
    /// what else the reading of who holds met (<see cref="Failed"/>), the record of the copies hosts keep, and each copy, or
    /// family of copies, kept in the worktree that could not be told or
    /// looked for (<see cref="KeptCopyLine.Stops"/>). Whoever is named holds all the same; where nobody is, nobody knows who does.
    /// </summary>
    public IReadOnlyList<HoldersUntold> Untold
    {
        get
        {
            List<HoldersUntold> each =
            [
                .. Unread is { } locked ? [new HoldersUntold(locked.Message.TrimEnd('.'), locked.Message.TrimEnd('.'), OfOneCopy: false)] : Array.Empty<HoldersUntold>(),
                .. Failed.Select(failed => new HoldersUntold(failed.Words, failed.Words, OfOneCopy: false)),
                .. HostCopiesUnread is { } record
                    ? [new HoldersUntold(HostCopiesUntold(record.Message), record.Message.TrimEnd('.'), OfOneCopy: false)]
                    : Array.Empty<HoldersUntold>(),
                .. KeptCopies.Where(line => line.Stops).Select(line => new HoldersUntold(line.Line, line.Why, line.OfOneCopy)),
            ];

            return [.. each.DistinctBy(untold => untold.Why, StringComparer.Ordinal)];
        }
    }

    /// <summary>Whether all that the --apply takes was asked of and told, so that a reading which names nobody says nobody holds any.</summary>
    public bool Whole => !CopiesUnasked && Untold.Count == 0;

    /// <summary>
    /// Whether a run or a sweep holds a copy the deletion removes: a holder, and nothing else a family says - a directory
    /// no sync made goes with the worktree, and copies that could not be looked for name no holder here, who holds them being
    /// untold (<see cref="Untold"/>), never nobody.
    /// </summary>
    public bool HoldsCopies => Holders.Any(holder => holder.Copy);

    /// <summary>Whether a run holds a tree the apply takes, which refuses it.</summary>
    public bool HoldsATree => Holders.Any(holder => !holder.Copy);

    /// <summary>Whether a run or a sweep holds only copies, which a deletion leaves unfinished.</summary>
    public bool HoldsOnlyCopies => HoldsCopies && !HoldsATree;

    /// <summary>Whether a run or a sweep holds a copy kept in the worktree, and no run a tree: what a deletion's removal meets before any copy a host keeps.</summary>
    public bool HoldsOnlyKeptCopies => !HoldsATree && Holders.Any(holder => holder.HoldsKeptCopy);

    /// <summary>
    /// The same reading with the copies hosts answered held (<paramref name="onHosts"/>) last, which no lock of this machine's
    /// names: whether the lock could be read or not, as a host's answer is no entry of it.
    /// </summary>
    /// <param name="onHosts">The copies, as their hosts answered them.</param>
    public TreeHeld And(IReadOnlyList<HostHeldCopy> onHosts)
        => this with { Holders = [.. Holders, .. onHosts.Select(TreeHolder.OfHostsCopy)] };
}

/// <summary>What a hold that a run stood in the way of met (<see cref="TreeHolders.Refused"/>).</summary>
/// <param name="Said">The refusal the hold gives, naming the run.</param>
/// <param name="Held">The run, as a dry run at that moment names it: one holder of a tree the <c>--apply</c> takes.</param>
public sealed record HoldRefusal(string Said, TreeHeld Held);

/// <summary>
/// Who holds what a command's <c>--apply</c> takes: the run lock asked with the very requests the apply takes, joined
/// with this machine's record of heavy legs, so each holder is named with where its leg stands. Reads both - the record
/// only where a holder's leg is one of this machine's - writes neither and reclaims nothing. Every command it answers for -
/// an agent's verbs and their holds, a flow's orient step - has no <c>--force-lock</c>, so a holder this process cannot ask after is named with
/// every lock file it is kept in, as every question of who holds a lock names it (<see cref="RunLock.AskedWayOutOf(HarnessLayout, LockInTheWay)"/>).
/// </summary>
/// <param name="runLock">The lock, whose live entries in the way name the holders.</param>
/// <param name="slots">The record of heavy legs, whose line says where a holder's leg stands.</param>
/// <param name="identity">This process, which tells this machine from another and spells the holder.</param>
public sealed class TreeHolders(RunLock runLock, MachineDispatchQueue slots, IProcessIdentity identity)
{
    /// <summary>
    /// Who holds what <paramref name="takes"/> and <paramref name="removes"/> name - every live entry in the way of any of
    /// them, each copy marked as the copy it is - and who holds the copies kept in the worktree that
    /// <paramref name="kept"/> names held: every holder with where its leg stands. The lock is read here, once, for all of
    /// them - each entry then told to the requests it is in the way of - so one that cannot be read is said as that for all
    /// of them alike, and every holder is named from the same reading; a copy held in a lock of its own - a host copy's, or
    /// the record of the places of hosts' copies (<see cref="KeptCopyLine.Asked"/>) - is asked of that lock, every lock in the
    /// same one reading (<see cref="RunLock.Holders(IReadOnlyList{ValueTuple{HarnessLayout, IReadOnlyList{LockRequest}}})"/>), each
    /// file once however many locks read it, one that does not read naming no holder of its lines. Nothing is taken, written or
    /// reclaimed.
    /// </summary>
    /// <param name="layout">The repository, whose main checkout holds the lock file.</param>
    /// <param name="takes">The trees the apply takes, which a run holding refuses it.</param>
    /// <param name="removes">The copies of the worktree hosts keep, as their removal takes them, which a run holding leaves a deletion unfinished.</param>
    /// <param name="kept">
    /// What the families of copies kept in the worktree say removing them would leave, and where that removal ends; none where a
    /// deletion asked nobody.
    /// </param>
    /// <returns>
    /// What was read; <see cref="TreeHeld.Unread"/> where the lock file could not be read, beside the holders of the copies
    /// kept in the worktree that no request of that lock asks after - named by a claim of their family's own, or, for a host's
    /// copy, by its own lock or the record of the places of hosts' copies, each told apart; and anything else the
    /// reading met that a place or a failure no place made comes to (<see cref="KnownCauses.UnplacedOrPlace"/>) - where a tree an
    /// entry of a lock names leads cannot be told (<see cref="RunLock.Key"/>), above all - in <see cref="TreeHeld.Failed"/>, one
    /// for each lock that met it in the order read, in its own words and its own remedy (<see cref="HeldFailure.Worded"/>), and where the --apply meets it (<see cref="HeldFailureMet"/>) -
    /// at its hold where the repository's lock's reading met it and the --apply takes trees there, beside the same holders, at
    /// its removal where a lock read apart did, the repository's where the --apply takes no tree, or this machine's record of
    /// holds, which only the copies hosts keep are asked of, damaged or unreadable alike: the repository's own
    /// lock file reads, so no reader of it is told to wait until it does, and every reader answers it rather than ending on it -
    /// a deletion that stopped after it wrote among them, which says it after what stopped it. A stop or a defect is raised.
    /// </returns>
    public TreeHeld Read(HarnessLayout layout, IReadOnlyList<LockRequest> takes, IReadOnlyList<LockRequest> removes, KeptCopiesAsked kept)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(takes);
        ArgumentNullException.ThrowIfNull(removes);
        ArgumentNullException.ThrowIfNull(kept);

        // A copy kept in the worktree that a run holds is asked of the lock its family asked it of, as its removal asks it
        // (KeptCopyLine.Asked), so its holder is named with its entry: the repository's lock with the trees, a host copy's own
        // lock - or the record of the places of hosts' copies - each with its own questions; one a claim of its family's own
        // holds - a sweep's, on a mutation worker - is named by that claim alone, on its family's line. Which request each
        // entry is in the way of is the lock's own answer, by the rule its holds are taken by.
        var lines = kept.All;
        var held = lines.Where(said => said.HeldPath is not null).ToList();
        var entriesOf = new Dictionary<LockAsked, List<LockEntry>>();
        List<HeldFailure> failed = [];

        // Every lock read in one reading, each file once however many of them read it - the record of the places of hosts'
        // copies above all - in the lock's one order (RunLock.Holders), told by the files alone, never by which is asked first.
        var apart = held
            .Select(said => said.Asked)
            .OfType<LockAsked>()
            .Where(asked => asked.Lock != layout)
            .GroupBy(asked => asked.Lock)
            .Select(group => (Layout: group.Key, Requests: (IReadOnlyList<LockRequest>)[.. group.Select(asked => asked.Request).Distinct()]))
            .ToList();

        // The repository's lock asked twice in that one reading, as the --apply asks it: for the trees its hold takes - and the
        // copies kept in the worktree, kept in the same one file - and for the copies hosts keep, which only its removal takes.
        // Those are kept in this machine's record of holds as well, which the hold never opens: what that record fails with is
        // the removal's alone, met once all the --apply writes before it is written, never the hold's.
        IReadOnlyList<LockRequest> ofTheHold = [.. takes, .. held.Select(said => said.Asked).OfType<LockAsked>().Where(asked => asked.Lock == layout).Select(asked => asked.Request)];
        var read = _runLock.Holders([(layout, ofTheHold), (layout, removes), .. apart]);

        for (var at = 0; at < apart.Count; at++)
        {
            // One that does not read names no holder of its lines, which say it held all the same: it is no lock of the
            // repository's, whose reading this one's failure is never said as.
            if (read[at + 2].Untold is { } metApart)
            {
                if (metApart is not HarnessException apartUnread || !KnownCauses.Answerable(apartUnread) || !RunLock.Unread(apartUnread))
                {
                    // Told as what kept who holds from being told, its lines naming no holder, as one that does not read names
                    // none - met by the --apply at its removal of the copy, which alone takes this lock: each lock's, in the order read.
                    failed.Add(HeldFailure.Of(metApart, HeldFailureMet.ApartAtRemoval));
                }

                continue;
            }

            Index(apart[at].Layout, read[at + 2].InTheWay);
        }

        var (repository, removed) = (read[0], read[1]);

        // What failed the hold's question and the removal's alike - the repository's own file - is met at the hold, said once.
        if (removed.Untold is { } ofTheRemoval && !ReferenceEquals(ofTheRemoval, repository.Untold))
        {
            failed.Add(HeldFailure.Of(ofTheRemoval, HeldFailureMet.RepositoryAtRemoval));
        }

        if (repository.Untold is HarnessException unread && KnownCauses.Answerable(unread) && RunLock.Unread(unread))
        {
            // A lock that does not read drops only whom its entries would name: a copy no request of the lock asks after - held
            // by its family's claim, or a host's copy asked of its own lock or of the record of the places of hosts' copies, each
            // read apart - is named all the same.
            return new TreeHeld(Unasked(), unread, null, kept) { Failed = failed };
        }

        if (repository.Untold is { } untold)
        {
            // A lock that reads, whose reading of who holds met anything else - a tree an entry names whose way cannot be walked,
            // above all - drops whom its entries would name alike, told apart from a lock that does not read: its own words and
            // remedy, never a wait for the lock to read, and answered by every reader rather than ending it. Met where the --apply
            // meets it: at its hold where it takes trees, whose take keys this lock's every entry here; at its removal where it
            // takes none, and asks this lock only of the copies kept in the worktree as it removes them.
            return new TreeHeld(Unasked(), null, null, kept) { Failed = [.. failed, HeldFailure.Of(untold, takes.Count > 0 ? HeldFailureMet.Hold : HeldFailureMet.RepositoryAtRemoval)] };
        }

        // Each list looked at once: what is taken and who holds a copy in sets, and every entry in the way indexed once by
        // each request it is in the way of, so the joins are linear in the holders and the requests - a search of a list for
        // each of another grows as their product.
        var taking = new HashSet<LockRequest>(takes);
        var ofCopies = removed.InTheWay.Select(holding => holding.Entry).ToHashSet();

        Index(layout, repository.InTheWay);

        return Joined(
            [
                .. removed.InTheWay.Select(holding => Said(holding, copy: true)),
                .. repository.InTheWay
                    .Where(holding => holding.Of.Any(taking.Contains) && !ofCopies.Contains(holding.Entry))
                    .Select(holding => Said(holding, copy: false)),
            ],
            [
                .. held.Select(said => (Line: said, Entries: EntriesOf(said))),
            ]) with
        {
            Kept = kept,
            Failed = failed,
        };

        // Who holds each copy no request of the repository's lock asks after, where that lock was not read: named by its family's
        // claim, or by a host copy's own lock or the record of the places of hosts' copies, read apart.
        IReadOnlyList<TreeHolder> Unasked() => [.. held.Where(said => said.Asked?.Lock != layout).SelectMany(said => KeptHolders(said, EntriesOf(said), line: null))];

        // An entry in the way with its way out, as every question of who holds a lock names it.
        (LockEntry Entry, bool Copy, WayOut WayOut) Said(LockInTheWay holding, bool copy)
            => (holding.Entry, copy, _runLock.AskedWayOutOf(layout, holding));

        // Every entry in the way indexed once by each question of `of` it is in the way of.
        void Index(HarnessLayout of, IReadOnlyList<LockInTheWay> inTheWay)
        {
            foreach (var holding in inTheWay)
            {
                foreach (var request in holding.Of.Distinct())
                {
                    var question = new LockAsked(of, request);

                    if (!entriesOf.TryGetValue(question, out var entries))
                    {
                        entriesOf[question] = entries = [];
                    }

                    entries.Add(holding.Entry);
                }
            }
        }

        IReadOnlyList<LockEntry> EntriesOf(KeptCopyLine said)
            => said.Asked is { } question && entriesOf.TryGetValue(question, out var entries) ? entries : [];
    }

    /// <summary>
    /// Every holder joined with the line: each with where its leg stands and the sentence of it - and each holding a copy
    /// kept in the worktree, said on its family's line, with where its leg stands where the lock names it.
    /// </summary>
    private TreeHeld Joined(
        IReadOnlyList<(LockEntry Entry, bool Copy, WayOut WayOut)> entries,
        IReadOnlyList<(KeptCopyLine Line, IReadOnlyList<LockEntry> Entries)> kept)
    {
        var (line, standingUnread) = LineFor([.. entries.Select(entry => entry.Entry), .. kept.SelectMany(copy => copy.Entries)]);

        return new TreeHeld(
            [
                .. entries.Select(entry => Holder(entry.Entry, line, entry.Copy, entry.WayOut)),
                .. kept.SelectMany(copy => KeptHolders(copy.Line, copy.Entries, line)),
            ],
            null,
            standingUnread,
            KeptCopiesAsked.None);
    }

    /// <summary>
    /// What a hold met where the holder of <paramref name="attempt"/> stood in its way: the refusal it gives - the lock's own sentence,
    /// and where that run's leg stands, the same words a dry run's <c>held now:</c> line says after the tree it names -
    /// and the holder as a dry run at that moment reads it, from the same reading of this machine's record of heavy legs,
    /// so an <c>--apply</c> answering in one document names the run it waits on.
    /// </summary>
    /// <param name="layout">The repository, whose main checkout holds the lock file.</param>
    /// <param name="wanted">What was asked for.</param>
    /// <param name="attempt">
    /// What the take came to: who held it, and where that is a removal standing in the record of the place of a copy, that
    /// record (<see cref="LockAttempt.PlacedIn"/>) - the way out named, as the take named it, never the lock file the bare entry
    /// would be kept in.
    /// </param>
    /// <exception cref="ArgumentException"><paramref name="attempt"/> names no holder.</exception>
    public HoldRefusal Refused(HarnessLayout layout, LockRequest wanted, LockAttempt attempt)
    {
        ArgumentNullException.ThrowIfNull(wanted);
        ArgumentNullException.ThrowIfNull(attempt);

        var holder = attempt.Holder ?? throw new ArgumentException("A refusal is said of the run that held the lock, and this attempt names none.", nameof(attempt));
        var (line, standingUnread) = LineFor([holder]);
        var wayOut = _runLock.AskedWayOutOf(layout, holder, attempt.PlacedIn);

        return new HoldRefusal(
            $"{RunLock.TreeNamed(wanted.Host, wanted.Tree, wanted.Variant)} is held by {Held(holder, Tail(Stands(holder, line)), wayOut)}.",
            new TreeHeld([Holder(holder, line, copy: false, wayOut)], null, standingUnread, KeptCopiesAsked.None));
    }

    /// <summary>
    /// This machine's record of heavy legs, in line order, read only where one of <paramref name="entries"/> is a leg of
    /// this machine (<see cref="AsksThisMachine"/>), whose standing it says: <see langword="null"/>, with why, where it
    /// could not be read; <see langword="null"/>, with nothing to say, where none of them is such a leg - each stands
    /// without it then, and a record nobody needed is never said to be unreadable.
    /// </summary>
    private (HeavyLine? Line, string? Unread) LineFor(IReadOnlyList<LockEntry> entries)
    {
        if (!entries.Any(AsksThisMachine))
        {
            return (null, null);
        }

        try
        {
            return (new HeavyLine(_slots.Line()), null);
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            return (null, ex.Message.TrimEnd('.'));
        }
    }

    /// <summary>
    /// Whether the leg of <paramref name="entry"/>'s run asks this machine's record of heavy legs for its slot: a leg of
    /// this machine itself, and one in a WSL distribution, which the command that dispatched it asks for here, where it
    /// runs (<see cref="MachineDispatchQueue"/>) - every leg but one on an ssh host, which asks that host's own record.
    /// </summary>
    private static bool AsksThisMachine(LockEntry entry)
        => !(HostId.TryParse(entry.Host, out var host) && host.Kind == HostKind.Ssh);

    /// <summary>One holder: the lock's entry, joined with the line, and the sentence of it.</summary>
    private TreeHolder Holder(LockEntry entry, HeavyLine? line, bool copy, WayOut wayOut)
    {
        var stands = Stands(entry, line);

        return TreeHolder.Named(
            copy,
            entry,
            stands.Standing,
            stands.Ahead,
            $"{RunLock.TreeNamed(entry.Host, entry.Tree, entry.Variant)} is held by {Held(entry, Tail(stands), wayOut)}.");
    }

    /// <summary>
    /// Who holds the copy kept in the worktree that <paramref name="said"/> names, each said on that line: every entry of
    /// the lock for it, joined with the line; or, where no entry names one, the holder its family's claim named.
    /// </summary>
    private static IEnumerable<TreeHolder> KeptHolders(KeptCopyLine said, IReadOnlyList<LockEntry> entries, HeavyLine? line)
        => entries.Count == 0
            ? [TreeHolder.OfKeptCopy(said, entry: null, standing: null, ahead: null)]
            : entries.Select(entry =>
            {
                var stands = Stands(entry, line);

                return TreeHolder.OfKeptCopy(said, entry, stands.Standing, stands.Ahead);
            });

    /// <summary>
    /// The lock's own part of the sentence, unchanged: who holds it, since when, running what - on the tail of where its
    /// leg stands - and, for a holder this process cannot ask after, the way out the asking command has (<paramref name="wayOut"/>).
    /// </summary>
    private string Held(LockEntry entry, string tail, WayOut wayOut)
        => entry.Holder.Describe(_identity)
            + $", running '{entry.Holder.Command}'{ProcessHolders.UnstampedNote(entry.Holder.ProcessStamp, wayOut)}"
            + entry.Holder.ElsewhereNote(_identity, wayOut)
            + tail;

    /// <summary>
    /// Where the leg of <paramref name="entry"/>'s run stands, and how many legs are ahead of it where it waits - the one
    /// answer every holder and every refusal is said with: where the lock names an ssh host, that host's own record says,
    /// whatever this machine's holds; otherwise - a leg of this machine (<see cref="AsksThisMachine"/>) - it holds a slot
    /// where any of its places in this machine's line does, it waits where the line holds it further back, and it asked
    /// for no slot where the line holds it nowhere. Nothing for a leg of this machine where this machine's record of heavy
    /// legs could not be read: where that leg stands is not known then, and is never said to be a leg that asked for no
    /// slot. A place in the line names its tree as the leg spelled it, as the lock's entry of the same run does.
    /// </summary>
    /// <param name="entry">The lock's entry for what the run holds.</param>
    /// <param name="line">This machine's record of heavy legs, indexed; <see langword="null"/> where it could not be read.</param>
    private static (HolderStanding? Standing, int? Ahead) Stands(LockEntry entry, HeavyLine? line)
    {
        if (!AsksThisMachine(entry))
        {
            return (HolderStanding.OnHost, null);
        }

        return line is null ? (null, null) : line.Of(entry);
    }

    /// <summary>
    /// This machine's record of heavy legs (<see cref="MachineDispatchQueue.Line"/>), indexed once by what joins a place in
    /// it to the lock's entry of the same leg - its run, its process, its host, its tree and its variant, the names compared
    /// whatever their case, as a leg spells them in both - each with whether any of its places holds a slot and where the
    /// first of them stands: so where each holder's leg stands is one look, and telling it for every holder is linear in
    /// the holders and the line, never the line searched for each holder.
    /// </summary>
    private sealed class HeavyLine
    {
        private readonly Dictionary<(string RunId, int ProcessId, string Host, string Tree, string Variant), (bool Holds, int First)> _places = new(Places.Alike);

        /// <summary>Indexes <paramref name="line"/>, in line order, each place once.</summary>
        public HeavyLine(IReadOnlyList<SlotInLine> line)
        {
            var at = 0;

            foreach (var slot in line)
            {
                var place = (slot.Entry.RunId, slot.Entry.ProcessId, slot.Entry.Host, slot.Entry.Tree, slot.Entry.Variant ?? string.Empty);

                _places[place] = _places.TryGetValue(place, out var found) ? (found.Holds || slot.HoldsSlot, found.First) : (slot.HoldsSlot, at);
                at++;
            }
        }

        /// <summary>
        /// Where the leg of <paramref name="entry"/>'s run stands in the line: holding a slot where any of its places does,
        /// waiting behind the first of them otherwise, and asking for none where the line holds it nowhere.
        /// </summary>
        public (HolderStanding? Standing, int? Ahead) Of(LockEntry entry)
            => !_places.TryGetValue((entry.Holder.RunId, entry.Holder.ProcessId, entry.Host, entry.Tree, entry.Variant ?? string.Empty), out var place)
                ? (HolderStanding.NoSlot, null)
                : place.Holds ? (HolderStanding.HoldsSlot, null) : (HolderStanding.Waiting, place.First);

        /// <summary>A place in the line as the lock's entry of the same leg is joined to it: its run and process exactly, its names whatever their case.</summary>
        private sealed class Places : IEqualityComparer<(string RunId, int ProcessId, string Host, string Tree, string Variant)>
        {
            public static readonly Places Alike = new();

            public bool Equals((string RunId, int ProcessId, string Host, string Tree, string Variant) x, (string RunId, int ProcessId, string Host, string Tree, string Variant) y)
                => string.Equals(x.RunId, y.RunId, StringComparison.Ordinal)
                    && x.ProcessId == y.ProcessId
                    && string.Equals(x.Host, y.Host, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(x.Tree, y.Tree, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(x.Variant, y.Variant, StringComparison.OrdinalIgnoreCase);

            public int GetHashCode((string RunId, int ProcessId, string Host, string Tree, string Variant) obj)
                => HashCode.Combine(
                    StringComparer.Ordinal.GetHashCode(obj.RunId),
                    obj.ProcessId,
                    StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Host),
                    StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Tree),
                    StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Variant));
        }
    }

    /// <summary>
    /// What the sentence says of where a holder's leg stands - the endings a dry run's line may take, a closed list
    /// this type owns; nothing where it asked for no slot, or where that is not known.
    /// </summary>
    private static string Tail((HolderStanding? Standing, int? Ahead) stands)
        => stands switch
        {
            (HolderStanding.Waiting, { } ahead) => $", whose leg has not started: it waits for a heavy-leg slot, {ReportText.Counted(ahead, "leg")} ahead of it",
            (HolderStanding.HoldsSlot, _) => ", whose leg holds a heavy-leg slot: it runs, or starts as soon as the memory and the room allow",
            (HolderStanding.OnHost, _) => ", whose leg asks that host for its slot: whether it runs or waits is recorded there",
            _ => string.Empty,
        };

    private readonly RunLock _runLock = runLock;
    private readonly MachineDispatchQueue _slots = slots;
    private readonly IProcessIdentity _identity = identity;

    /// <summary>
    /// The words a sound dry run ends with where a run holds a tree its <c>--apply</c> needs: that the request is not
    /// what stops it, and that waiting is all there is to do.
    /// </summary>
    public const string Blocked = "and nothing in this request needs correcting; --apply is refused now only because a run holds what it needs, named on "
        + "the line(s) 'held now:' above: run the same command again once that run has ended or is stopped";

    /// <summary>
    /// The words a sound dry run of a deletion ends with where a run or a sweep holds only a copy of the worktree: its
    /// <c>--apply</c> would do what it does before the removal - fold and close a live agent, keep a closed one's
    /// evidence again - and could not finish the removal. Each such holder is named above with what holds it: a host's
    /// copy on a <c>held now:</c> line, a copy kept in the worktree on the line its family says of it.
    /// </summary>
    public const string RemovalHeld = "and nothing in this request needs correcting; --apply would go as far as its removal now and could not finish it, "
        + "because a run or a sweep holds a copy of its worktree, named above with what holds it: run it once that has ended or is stopped, or run it now "
        + "and run delete-agent again afterwards";

    /// <summary>
    /// The words a sound dry run of a deletion whose first write is the removal ends with where a run or a sweep holds only a
    /// copy of the tree: nothing of the deletion is written before the removal, so its <c>--apply</c> would end as
    /// the removal does, the agent left as it is. Each such holder is named above, as <see cref="RemovalHeld"/> says it: a
    /// host's copy on a <c>held now:</c> line, a copy kept in the tree on the line its family says of it.
    /// </summary>
    public const string RemovalFirstHeld = "and nothing in this request needs correcting; --apply could not finish its removal now and would leave the agent "
        + "live, because a run or a sweep holds a copy of its tree, named above with what holds it: run it once that has ended or is stopped";

    /// <summary>
    /// What a dry run that is refused for its own paths, rows or consents, or an <c>--apply</c> refused so at its hold, ends
    /// with where a run also holds what the <c>--apply</c> needs: a sentence of its own, said after the refusal's
    /// (<see cref="AndHeld"/>).
    /// </summary>
    public const string AlsoHeld = "A run also holds what --apply needs, named on the line(s) 'held now:' above.";

    /// <summary><paramref name="refusal"/> as a whole sentence, and <see cref="AlsoHeld"/> after it: the one join of the two.</summary>
    /// <param name="refusal">The refusal's own words.</param>
    public static string AndHeld(string refusal) => $"{ReportText.Sentence(refusal)} {AlsoHeld}";
}
