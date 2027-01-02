using System.Text;
using System.Text.RegularExpressions;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Legs;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Text;

namespace DssHarness.Core.Execution;

/// <summary>
/// A heavy leg that asked its machine for a slot: holding one, or waiting its turn. Its members are the ones every build
/// that shares the record reads - a build that found one it does not know would refuse the record whole - so what the
/// dispatch queue keeps of the unit beyond them is kept beside it (<see cref="QueuedUnit"/>).
/// </summary>
/// <param name="Machine">The machine it runs on, by the name it had then, for whoever reads the entry.</param>
/// <param name="ProcessId">The process that asked, which holds the slot until it gives it back or ends.</param>
/// <param name="RunId">The run the leg is part of.</param>
/// <param name="AskedUtc">When it asked, for display; the order is the file's own.</param>
/// <param name="Command">The command running the leg.</param>
/// <param name="Leg">The leg.</param>
/// <param name="Host">The host its tree is on, as the command line names it.</param>
/// <param name="Tree">The tree it works in, on that host.</param>
/// <param name="Slots">
/// How many heavy legs the rule of the command that asked lets this machine run at once: the machine's own count where its
/// settings file declares one, else what that command's config.json declares. Weighed by every reader where the machine
/// declares no count of its own, as the builds before it weigh it; where it does, the machine's count is every leg's.
/// </param>
/// <param name="ProcessStamp">
/// What tells that process from a later holder of its id; see <see cref="IProcessIdentity"/>. Left out where the
/// platform would not say.
/// </param>
/// <param name="Variant">Its build variant, where it has one.</param>
public sealed record SlotEntry(
    string Machine,
    int ProcessId,
    string RunId,
    DateTimeOffset AskedUtc,
    string Command,
    string Leg,
    string Host,
    string Tree,
    int Slots,
    string? ProcessStamp = null,
    string? Variant = null) : IHeldByProcess
{
    /// <summary>The entry as a waiting leg names who holds a slot: its tree, as a lock names it, then the process.</summary>
    public string Describe()
        => $"{RunLock.TreeNamed(Host, Tree, Variant)} (leg '{Leg}', {Command}, {ProcessHolders.Describe(ProcessId, RunId, AskedUtc)})";

    /// <summary>
    /// <paramref name="text"/> as a model is told it: no holder named in it, as <see cref="Describe"/> names one, for its tree and its run may be another repository's. The one owner
    /// of it, read of the words themselves: whichever refusal they are of - a leg's, a phase's, an arm's, one a host sent back - and whatever they were put into since.
    /// </summary>
    /// <param name="text">The words, which a person reads whole.</param>
    internal static string Unnamed(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var told = new StringBuilder();
        var from = 0;

        foreach (var after in AfterTheTree.Matches(text).Cast<Match>())
        {
            _ = told.Append(text, from, Opening(text, from, after.Index) - from).Append("another leg or run of this machine");
            from = after.Index + after.Length;
        }

        return from == 0 ? text : told.Append(text, from, text.Length - from).ToString();
    }

    /// <summary>All <see cref="Describe"/> says after its tree, from the quote that ends it to the time that ends a holder.</summary>
    private static readonly Regex AfterTheTree = LinearRegex.Compile(
        @"'( variant '[^'\n]*')? on [^('\n]+ \(leg '[^'\n]*', [^,\n]+, pid [0-9]+, [^,\n]+, since [0-9-]+ [0-9:]+Z\)");

    /// <summary>
    /// Where the tree that ends at <paramref name="end"/> is opened: at the last quote before it, none before <paramref name="from"/>, that begins a rooted path, which one
    /// within a path does not. Where none does, at <paramref name="end"/>.
    /// </summary>
    private static int Opening(string text, int from, int end)
    {
        for (var at = end - 1; at >= from; at--)
        {
            if (text[at] == '\''
                && (at == 0 || char.IsWhiteSpace(text[at - 1]))
                && (text[at + 1] is '/' or '~' or '\\' || (char.IsAsciiLetter(text[at + 1]) && text[at + 2] == ':')))
            {
                return at;
            }
        }

        return end;
    }
}

/// <summary>
/// An entry of one of a machine's heavy-leg records, held by a process of that machine until it gives it back or ends: told
/// standing by that process alone, every entry of those records being the machine's whatever name it carries.
/// </summary>
internal interface IHeldByProcess
{
    /// <summary>The process holding it.</summary>
    int ProcessId { get; }

    /// <summary>What tells that process from a later holder of its id, where the platform said.</summary>
    string? ProcessStamp { get; }

    /// <summary>The entry as a line names its holder.</summary>
    string Describe();
}

/// <summary>
/// A leg making room on one filesystem of its machine from other trees' idle builds, held for as long as it lists and
/// removes them (<see cref="MachineDispatchQueue.MakeRoomOn"/>).
/// </summary>
/// <param name="Machine">The machine it runs on, by the name it had then, for whoever reads the entry.</param>
/// <param name="ProcessId">The process making the room, which holds the entry until it gives it back or ends.</param>
/// <param name="RunId">The run the leg is part of.</param>
/// <param name="SinceUtc">When it began making the room, for display.</param>
/// <param name="For">Whom the room is made for, as a line names the leg: <c>leg 'linux' of the main checkout</c>.</param>
/// <param name="Filesystem">The filesystem it makes room on, as this machine names it.</param>
/// <param name="ProcessStamp">What tells that process from a later holder of its id; left out where the platform would not say.</param>
public sealed record RoomMaking(string Machine, int ProcessId, string RunId, DateTimeOffset SinceUtc, string For, string Filesystem, string? ProcessStamp = null)
    : IHeldByProcess
{
    /// <summary>The leg making the room, as a line names it: <c>leg 'linux' of the main checkout (pid 12, run R, since ...)</c>.</summary>
    public string Describe() => $"{For} ({ProcessHolders.Describe(ProcessId, RunId, SinceUtc)})";
}

/// <summary>
/// What asking to make room on a filesystem of this machine came to: the making held, until disposed, or the leg already
/// making it there.
/// </summary>
public sealed class RoomMakingHold : IDisposable
{
    private readonly MachineDispatchQueue? _slots;
    private readonly RoomMaking? _entry;
    private bool _left;

    private RoomMakingHold(MachineDispatchQueue? slots, RoomMaking? entry, RoomMaking? by)
    {
        _slots = slots;
        _entry = entry;
        By = by;
    }

    /// <summary>The leg already making room there, where one was, and nothing was held; <see langword="null"/> where this one holds it.</summary>
    public RoomMaking? By { get; }

    /// <summary>Whether this leg holds the making of room there.</summary>
    public bool Held => _entry is not null;

    /// <summary>The making held, given back once disposed.</summary>
    internal static RoomMakingHold Taken(MachineDispatchQueue slots, RoomMaking entry) => new(slots, entry, null);

    /// <summary>Nothing held, another leg making room there.</summary>
    internal static RoomMakingHold Behind(RoomMaking by) => new(null, null, by);

    /// <summary>Gives the making of room back. Calling it twice is not an error; the second call does nothing.</summary>
    public void Dispose()
    {
        if (_left || _entry is null)
        {
            return;
        }

        _left = true;
        _slots!.StopMaking(_entry);
    }
}

/// <summary>
/// What a machine keeps of one heavy leg's start, beside the slots' record: a leg holds its slot from the moment it is
/// granted it, and takes no memory until it is let start, so what a leg behind it waits for is that start, never the slot.
/// </summary>
/// <param name="Holder">The leg's entry in the slots' record, which the row is of: a row whose entry has gone counts for nothing.</param>
/// <param name="Stood">
/// Its number among the legs that came to stand to start, each after the ones before it; 0 while it waits for a slot, the
/// memory or room, and so is about to start for no other.
/// </param>
/// <param name="StartedUtc">When it was let start; <see langword="null"/> until it is.</param>
internal sealed record LegStart(SlotEntry Holder, int Stood = 0, DateTimeOffset? StartedUtc = null)
{
    /// <summary>
    /// What it was expected to take at most, in bytes, as it was let start: what of it its machine's reading does not show
    /// yet is claimed until it does. <see langword="null"/> where no run of it is kept, and it is waited for by its start.
    /// </summary>
    public long? Expected { get; init; }

    /// <summary>Whether <see cref="Expected"/> is taken from other work, none of its own being kept (<see cref="PeakWeight.Guess"/>).</summary>
    public bool Guessed { get; init; }

    /// <summary>Whether its memory is at rest, as the process that counts it says (<see cref="MemoryGrowth"/>): a reading shows it, whatever was expected of it.</summary>
    public bool Rests { get; init; }

    /// <summary>The most it is known to have taken since, in bytes.</summary>
    public long Took { get; init; }

    /// <summary>
    /// The entry of the leg whose work started the command this leg is of (<see cref="HeavyLegTold"/>): that leg waits for this
    /// one, which so never waits for it. <see langword="null"/> for a leg of a command no leg started.
    /// </summary>
    public SlotEntry? Under { get; init; }

    /// <summary>Whether it runs under the slot of <see cref="Under"/>, which does nothing meanwhile but wait for it, and takes none of its own.</summary>
    public bool Lent { get; init; }

    /// <summary>
    /// Whether it stands to start and is held back for the memory it takes itself: no leg that came later is let start before
    /// it, or a stream of small ones would pass it for ever.
    /// </summary>
    public bool Held { get; init; }

    /// <summary>
    /// Whether a reading shows what it takes though it did not take what was expected: its memory is at rest, and, of a guess, half of that at least is taken - a leg
    /// that rests with far less, as one whose packages are fetched before it builds, has not begun what the guess is of.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Shown => Rests && (Expected is not { } expected || Took >= expected / 2);

    /// <summary>
    /// What of the memory it was expected to take no reading shows yet, in bytes: none once it took it, and none of a guess once it is <see cref="Shown"/>. A guess is no less than
    /// <paramref name="biggest"/> takes: where one started on a guess grew far past it, so may the others.
    /// </summary>
    /// <param name="biggest">The most any leg let start on a guess is known to have taken.</param>
    public long ClaimedBeside(long biggest)
        => StartedUtc is null || (Guessed && Shown) ? 0 : Math.Max(0, (Guessed ? Math.Max(Expected ?? 0, biggest) : Expected ?? 0) - Took);

    /// <summary>The start alone, without what its leg took since: the same start however often that is told.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public LegStart Alone => this with { Took = 0, Rests = false };

    /// <summary>Whether nothing is kept of its start: the record was removed while it ran.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Untold { get; init; }
}

/// <summary>One of the heavy legs in line, and whether it holds a slot: what a dry run reads to say where a holder's leg stands.</summary>
/// <param name="Entry">The leg's entry in the record.</param>
/// <param name="HoldsSlot">
/// Whether it holds one of the machine's slots: the queue granted it one (<see cref="QueuedUnit.HeldSinceUtc"/>), or
/// its row is gone (<see cref="DispatchOrder"/>).
/// </param>
public sealed record SlotInLine(SlotEntry Entry, bool HoldsSlot);

/// <summary>A heavy leg's claim on the room of one filesystem of its machine, held while its work runs.</summary>
/// <param name="Holder">The leg, as its slot's entry names it: whose process holds the claim, and gives it back.</param>
/// <param name="Bytes">What its build still needed there as it was placed, claimed whole as it was let start.</param>
/// <param name="Filesystem">
/// The filesystem its build fills, as this machine names it; <see langword="null"/> where its room could not be read as it
/// was let start, which counts against every filesystem of the machine, since nothing says which one it fills. Left out
/// of the record where it is, so read back as it was written.
/// </param>
/// <remarks>One of no bytes claims nothing: it says that a run at work holds worktrees there, which it frees as it deletes their agents (<see cref="MachineDispatchQueue.HoldTrees"/>).</remarks>
public sealed record RoomClaim(SlotEntry Holder, long Bytes, string? Filesystem = null);

/// <summary>Whether a leg's claim on its machine's room was taken, and what was there.</summary>
/// <param name="Fits">
/// Whether the leg may start: its need fitted and was claimed, or its room could not be read and was claimed against
/// every filesystem of the machine.
/// </param>
/// <param name="Disk">The room as it was read, or <see langword="null"/> where it could not be.</param>
/// <param name="Claimed">What the other legs admitted onto that room claim.</param>
/// <param name="Claimants">The legs claiming it, each as its slot's entry names it.</param>
/// <param name="Unmeasured">Why the room could not be read, where it could not.</param>
internal sealed record RoomStanding(bool Fits, DiskSpace? Disk, long Claimed, IReadOnlyList<SlotEntry> Claimants, string? Unmeasured)
{
    /// <summary>The other runs at work that hold worktrees there and claim nothing of it (<see cref="MachineDispatchQueue.HoldTrees"/>).</summary>
    public IReadOnlyList<SlotEntry> HoldingTrees { get; init; } = [];

    /// <summary>
    /// The room as a line says it of <paramref name="room"/>: <c>this leg needs ~31 GiB, as its buildSpaceGiB, 31,
    /// declares; 40 GiB free on '/', beside ~12 GiB claimed by ...</c>.
    /// </summary>
    /// <param name="room">What is needed.</param>
    /// <param name="who">What needs it, as the line names it.</param>
    /// <param name="names">Whether those that claim the rest are named, as a person is told them, or counted, as a model is.</param>
    /// <exception cref="InvalidOperationException">The room was not read.</exception>
    public string Describe(RoomNeed room, string who = "this leg", bool names = true)
    {
        ArgumentNullException.ThrowIfNull(room);

        var disk = Disk ?? throw new InvalidOperationException("A room that was not read says nothing of what it holds.");
        var beside = Claimants.Count == 0
            ? string.Empty
            : $", beside ~{DiskSpace.Size(Claimed)} claimed by {(names ? string.Join("; ", Claimants.Select(claimant => claimant.Describe())) : $"{ReportText.Counted(Claimants.Count, "other")} on this machine")}";

        return disk.Against(DiskSpace.Needs(who, room.Bytes, room.Source), room.Where, beside);
    }
}

/// <summary>Where a leg stands among the heavy legs asking its machine for a slot.</summary>
/// <param name="Holding">Whether it holds a slot.</param>
/// <param name="Holders">The legs holding the machine's slots, in the order they asked: itself among them where it holds one.</param>
/// <param name="InLineAhead">
/// The legs ahead of it in the queue's one order (<see cref="DispatchOrder"/>), first first: those holding slots, then those
/// the queue serves before it.
/// </param>
/// <param name="Slots">
/// How many heavy legs may run at once while it waits: the machine's own count where its settings file declares one, else
/// the fewest any leg ahead of it allows, its own included.
/// </param>
/// <param name="TenantsAhead">
/// Who stands ahead of it in the heavy class, as a wait on the queue is told (<see cref="QueueAhead"/>): each unit ahead's
/// tenant, in the order they stand, one whose row is gone named by the tenant <see cref="MachineDispatchQueue.LocalTenant"/>
/// - the local tenant, whose repository is not known. <see langword="null"/> where it holds, for nothing waits on its place.
/// </param>
internal sealed record SlotStanding(
    bool Holding,
    IReadOnlyList<SlotEntry> Holders,
    IReadOnlyList<SlotEntry> InLineAhead,
    int Slots,
    QueueAhead? TenantsAhead = null)
{
    /// <summary>
    /// The leg this one runs within, whose slot it holds or waits for, while that leg stands and holds one: this one waits for
    /// nothing else of the machine. <see langword="null"/> for a leg within none, and once that leg has gone.
    /// </summary>
    public SlotEntry? Lender { get; init; }

    /// <summary>How many legs are ahead of it in line.</summary>
    public int Ahead => InLineAhead.Count;
}

/// <summary>The classes of unit the machine's dispatch queue serves, each with a capacity of its own.</summary>
public enum DispatchClassName
{
    /// <summary>Heavy legs: a build, a test, a run that builds, a step marked heavy, a unit of a sweep.</summary>
    Heavy,

    /// <summary>
    /// Each shard of a leg's tests, asked for as its runner is about to start and given back as that runner ends, beside the
    /// <see cref="Heavy"/> slot its leg holds; and each heavy program a leg runs whole, for exactly its run
    /// (<see cref="PhaseRequest.ProcessSlot"/>) - a phase of a leg's build, its tests where they are not split, the whole work
    /// of a WSL leg whose tests are not, and a runner's step or a set-up's command whose program builds or runs tests
    /// (<see cref="HeavyCommands"/>).
    /// </summary>
    Process,

    /// <summary>Reasoning agents of every run and side-task: shown with their capacity, and asked by no unit yet.</summary>
    Agent,
}

/// <summary>One class of unit the dispatch queue serves, with its capacity, its holders and its waiting units.</summary>
/// <param name="Class">The class.</param>
/// <param name="Capacity">
/// How many units of it the machine takes at once; <see langword="null"/> where no section declares admission, and nothing
/// limits the class - which the process class always is, by the machine's logical processors then.
/// </param>
/// <param name="Holders">The units holding, in the order they asked.</param>
/// <param name="Waiting">The units waiting, in the order the queue serves them.</param>
/// <param name="Asked">
/// Whether any unit asks the class yet: the heavy class's are every heavy leg's, and the process class's each shard of a
/// leg's tests and each heavy program a leg runs whole; the agent class is configured and shown, and asked by
/// nothing until its units are queued.
/// </param>
public sealed record DispatchClass(
    DispatchClassName Class,
    int? Capacity,
    IReadOnlyList<DispatchUnit> Holders,
    IReadOnlyList<DispatchUnit> Waiting,
    bool Asked);

/// <summary>One unit of a dispatch class, as the queue says it: its entry, and what the fair order weighs it by.</summary>
/// <param name="Entry">Its entry in the slots' record: its tree, leg, command, process and run.</param>
/// <param name="Queued">
/// What the queue keeps of it beside its entry - its tenant, weight, priority, cost and aging bound, and since when it
/// holds; <see langword="null"/> for one whose row is gone, which holds.
/// </param>
/// <param name="Waited">How long it has waited, by when it asked; <see langword="null"/> where it holds.</param>
/// <param name="Share">
/// What its tenant is credited each round it waits (<see cref="DispatchOrder.ShareOf"/>): its weight times its priority,
/// doubled for each whole aging period it has waited - past any number where its aging bound is no minutes or its
/// doublings pass what a number holds, and then a debt is gone in one round; <see langword="null"/> where it holds.
/// </param>
/// <param name="Deficit">
/// Its tenant's deficit, the credit a unit's cost is charged against as it starts, as the queue last kept it - below
/// nothing where its tenant still owes for a unit it started; <see langword="null"/>
/// where it holds.
/// </param>
public sealed record DispatchUnit(SlotEntry Entry, QueuedUnit? Queued, TimeSpan? Waited, double? Share, double? Deficit)
{
    /// <summary>The unit as a line names it: its tree, its leg, its command and its process (<see cref="SlotEntry.Describe"/>).</summary>
    public string Said => Entry.Describe();
}

/// <summary>
/// The machine's dispatch queue, one per machine and per user of it: the admission owner of the heavy legs every command
/// this user runs there asks for, and of each shard of their tests, each class (<see cref="DispatchClassName"/>) kept in a
/// record of its own whichever repository or worktree a command runs in, with a count of its own, and fair by tenant. A unit holds a slot once the queue grants it one - a mark written in the same change of the record that
/// grants it (<see cref="QueuedUnit.HeldSinceUtc"/>) - and the units waiting are granted the slots left, in the fair
/// order (<see cref="DispatchOrder"/>): deficit round-robin over their tenants, each tenant's deficit credited its
/// share each round and a unit started once its tenant owes nothing, charged its estimated cost as it starts, so
/// a tenant with a burst of short arms and a tenant with one long build each get the machine in proportion, and neither
/// waits for the other's whole burst - a long unit leaves its tenant owing what it cost, paid back by its share each
/// round, the faster once its next unit has waited past its aging bound. The unit the fair order puts first and that does
/// not fit beside the holders holds back every unit behind it, so no unit is passed for ever. Each slot is given back when
/// its unit's work ends.
/// </summary>
/// <remarks>
/// <para>
/// One record per machine and per user of it, among that user's own state, whichever repository or worktree a command
/// runs in: separate commands - worktrees each running a gate of their own - are what share a machine's memory, and no
/// one of them can see the others' legs. A WSL distribution's legs are asked for by the command that dispatched them,
/// on this machine, since they run on it. A command typed inside a distribution is that distribution's own: it keeps
/// a record there, and cannot see the legs commands typed on Windows run.
/// </para>
/// <para>
/// Each entry carries the count its own command's rule allows, since commands of repositories that declare different
/// counts share one record: no unit is granted a slot beside more holders than the fewest any holder or it allows, so
/// no leg ever runs beside more legs than its own configuration allows. A command where no section declares admission
/// never joins the heavy legs' line; its shards join the process class's, by the built-in rule
/// (<see cref="Configuration.AdmissionSettings.BuiltInRule"/>). Where the machine's settings file declares its own count
/// (<see cref="Configuration.MachineSettings"/>), that count is every leg's, read again at each look: what a machine can
/// hold is the machine's, and a worktree whose
/// config.json was committed before the machine's count was raised would else hold every leg behind it to the old one.
/// A file that cannot be read at a look refuses a leg's own admission, before its work; a unit of a leg whose work has
/// begun - an arm of a sweep - is weighed instead by the count the file declared as that work began, which its place
/// carries (<see cref="SlotPlace.WorkBegunBy"/>), and the refusal said once: a file put wrong mid-sweep would else end a
/// leg that has run with a configuration's error.
/// </para>
/// <para>
/// The slots' record keeps what tells each leg and its process, and the count it allows. What the queue keeps of each unit
/// beyond them - its tenant, weight, priority, cost, aging bound and its hold mark - and each tenant's deficit
/// are kept in a record of their own beside it (<see cref="QueuePathFor"/>), read and written only while the slots'
/// record is held, so the two change as one; a row whose entry has left the slots' record counts for nothing, and goes
/// with the next change. An entry whose row is gone - its
/// record removed by hand while the leg stood - is counted holding, and a leg that waits puts its row back as it looks again.
/// </para>
/// <para>
/// Named by what tells this machine from every other, never by its name, which a Mac takes from each network it joins:
/// read by name, the entries of the commands still running under the old one would be another machine's to every
/// command started under the new. And one per machine, so a home two machines share holds a record for each: the lock
/// a change is made under holds on one machine, and a record both changed would lose the entries one of them wrote.
/// So every entry is this machine's, whatever name it carries.
/// </para>
/// <para>
/// A slot is held by its process, never by a timeout: an entry whose process has ended - a command that crashed, or
/// was killed, holding a slot - is reclaimed by whoever looks next, and said to be, its hold mark with it. Told by the
/// process alone, unlike the run lock's entries, which may name another machine.
/// </para>
/// <para>
/// The process class keeps the same records as the heavy class, read by the same rules, in files of its own beside them
/// (<see cref="ProcessPathFor"/>), so no shard is ever counted among the heavy
/// legs. A leg takes its heavy slot before any of its shards asks the process class, and a unit of the process class
/// asks for nothing more while it holds its slot - not a heavy leg's, nor another of its own - so each one granted ends by
/// its runner's end, and no two commands wait on each other, whatever the two counts.
/// </para>
/// <para>
/// Beside the slots, the room each admitted leg's build still needed as it was placed, by the filesystem it fills, claimed
/// whole as it was let start and held, like its slot, until its work ends: a command counts the room its own legs need as
/// it places them, and two commands each placing one leg on one host both found it room and filled its disk between them.
/// Kept in a record of its own beside the slots'.
/// </para>
/// <para>
/// And, in a third record beside them, the leg making room on each filesystem from other trees' idle builds, held while it
/// lists and removes them and, like a slot, by its process: one leg at a time on a filesystem
/// (<see cref="MakeRoomOn"/>), so the next reads the room the one before made. And how long each unit held its slot, for
/// what the next unit of its name is expected to cost (<see cref="UnitDurations"/>).
/// </para>
/// </remarks>
/// <param name="fileSystem">Reads and writes the record.</param>
/// <param name="output">Says what was reclaimed, and what could not be given back.</param>
/// <param name="identity">This process, and how the liveness of another is told.</param>
/// <param name="path">Names the slots' record, asked the first time a leg asks for a slot; the others are named beside it.</param>
/// <param name="machineSlots">
/// The count of heavy legs this machine's settings file declares, read at each look, or <see langword="null"/> where it
/// declares none; none is read where left out. Refused with the file's <see cref="Configuration.ConfigException"/> where
/// the file cannot be read.
/// </param>
/// <param name="machineProcesses">The count of process units that file declares, read and refused as the heavy legs' is.</param>
/// <param name="tenants">
/// How two tenants are told apart - a tenant names its repository by its path, so as this machine compares paths;
/// ordinal where left out.
/// </param>
/// <param name="clock">
/// The time of day a unit asks, is granted and gives its slot back at, and its wait is counted to - the system's where left
/// out. Only what is kept in the records is read from it: a wait itself is measured by its leg on the monotonic clock.
/// </param>
public sealed class MachineDispatchQueue(
    IFileSystem fileSystem,
    IHarnessOutput output,
    IProcessIdentity identity,
    Func<string> path,
    Func<int?>? machineSlots = null,
    IEqualityComparer<string>? tenants = null,
    TimeProvider? clock = null,
    Func<int?>? machineProcesses = null)
{
    /// <summary>The command name this reports under.</summary>
    public const string CommandName = "admission";

    private const string HeavyUnit = "heavy leg";

    private const string RoomSubject = "The record of the room the heavy legs admitted onto this machine claim";

    private const string RoomConsequence = "Until it can be, no heavy leg whose build's need is known is admitted onto this machine.";

    /// <summary>What a refusal calls the record of the heavy legs' starts.</summary>
    private const string StartsSubject = "The record of when the heavy legs admitted onto this machine were let start";

    /// <summary>What follows while it cannot be read or written.</summary>
    private const string StartsConsequence = "Until it can be, no heavy leg is admitted onto this machine.";

    private const string MakingSubject = "The record of the legs making room on this machine from other trees' idle builds";

    private const string MakingConsequence = "Until it can be, no leg makes room on this machine from other trees' idle builds.";

    /// <summary>
    /// The tenant every unit of a local command is charged to: within it, the unit's repository names its own
    /// (<see cref="TenantOf"/>); a unit whose repository was not said is charged to it alone.
    /// </summary>
    public const string LocalTenant = "local";

    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly IHarnessOutput _output = output;
    private readonly IProcessIdentity _identity = identity;
    private readonly IEqualityComparer<string> _tenants = tenants ?? StringComparer.Ordinal;
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly ClassLine _heavy = new(
        fileSystem,
        output,
        path,
        machineSlots ?? (() => null),
        new ClassWords(DispatchClassName.Heavy, HeavyUnit, "heavy-leg slot", "the arms of a sweep"),
        settings => settings.HeavyLegs);

    // Named beside the heavy class's record as that was named, as every record of this queue is.
    private ClassLine? _process;

    // The settings file's refusal last said at a look that weighed a unit by the count its leg's work began by: said once,
    // whichever unit looks and however often, until the file reads again or is refused in other words.
    private string? _unreadSaid;

    // Named beside the slots' record as that was named, never by naming it again: where the machine is told only by its
    // name, naming it again says so a second time.
    private Lazy<MachineWideList<RoomClaim>>? _claims;
    private Lazy<MachineWideList<RoomMaking>>? _making;
    private UnitPeaks? _peaks;

    /// <summary>Slots kept in the record at <paramref name="path"/>.</summary>
    /// <param name="fileSystem">Reads and writes the record.</param>
    /// <param name="output">Says what was reclaimed, and what could not be given back.</param>
    /// <param name="identity">This process, and how the liveness of another is told.</param>
    /// <param name="path">The record.</param>
    /// <param name="machineSlots">The count this machine's settings file declares, read at each look; none where left out.</param>
    /// <param name="tenants">How two tenants are told apart; ordinal where left out.</param>
    /// <param name="clock">The time of day kept in the records; the system's where left out.</param>
    /// <param name="machineProcesses">The count of process units that file declares, read at each look; none where left out.</param>
    public MachineDispatchQueue(
        IFileSystem fileSystem,
        IHarnessOutput output,
        IProcessIdentity identity,
        string path,
        Func<int?>? machineSlots = null,
        IEqualityComparer<string>? tenants = null,
        TimeProvider? clock = null,
        Func<int?>? machineProcesses = null)
        : this(fileSystem, output, identity, () => path, machineSlots, tenants, clock, machineProcesses)
    {
    }

    /// <summary>
    /// The record of <paramref name="platform"/>'s machine, for the user running this process. Where the machine can be
    /// told only by its name, that is said, with why: a command started after the name changes keeps a record of its own.
    /// </summary>
    /// <param name="platform">Tells this machine from every other.</param>
    /// <param name="output">Says the record is named by the machine's name, where it is.</param>
    /// <exception cref="DirectoryNotFoundException">No directory of this user's own could be named.</exception>
    public static string PathFor(IHostPlatform platform, IHarnessOutput output)
        => UserState.MachineFile(platform, output, CommandName, FilePrefix, "heavy legs", "admits its heavy legs beside the ones recorded under the old");

    /// <summary>The record's file name for the machine <paramref name="machineId"/> tells apart.</summary>
    /// <param name="machineId">What tells the machine from every other.</param>
    public static string FileNameFor(string machineId) => UserState.MachineFileName(FilePrefix, machineId);

    /// <summary>What the record's file name begins with.</summary>
    private const string FilePrefix = "admission";

    /// <summary>The directory the memory the heavy legs took is kept in, one record per name, beside the slots' record (<see cref="UnitPeaks"/>).</summary>
    /// <param name="slots">The slots' record.</param>
    public static string PeaksPathFor(string slots) => Path.ChangeExtension(slots, ".peaks");

    /// <summary>
    /// The file what is kept of the heavy legs' starts is in, beside the slots' record.
    /// </summary>
    /// <param name="slots">The slots' record.</param>
    public static string StartsPathFor(string slots) => Path.ChangeExtension(slots, ".starts.json");

    /// <summary>The record of the room admitted legs claim, beside the slots' record at <paramref name="slots"/>.</summary>
    /// <param name="slots">The slots' record.</param>
    public static string RoomPathFor(string slots) => Path.ChangeExtension(slots, ".room.json");

    /// <summary>
    /// The record of the legs making room on this machine from other trees' idle builds, beside the slots' record at
    /// <paramref name="slots"/>: one of its own, which a build before it never reads.
    /// </summary>
    /// <param name="slots">The slots' record.</param>
    public static string MakingPathFor(string slots) => Path.ChangeExtension(slots, ".making.json");

    /// <summary>
    /// The record of the process units asking this machine for a slot, beside the heavy legs' at <paramref name="slots"/>:
    /// one of its own, which a build before it never reads, with its own records beside it, named as the heavy legs' are.
    /// </summary>
    /// <param name="slots">The heavy legs' record.</param>
    public static string ProcessPathFor(string slots) => Path.ChangeExtension(slots, ".process.json");

    /// <summary>
    /// The record of what the dispatch queue keeps of each unit beyond its entry in the slots' record at
    /// <paramref name="slots"/> - its tenant, weight, priority, cost, aging bound and hold mark - and of each tenant's
    /// deficit, a debt whether or not the tenant has a unit waiting: one of its own beside it, which a build before it
    /// never reads.
    /// </summary>
    /// <param name="slots">The slots' record.</param>
    public static string QueuePathFor(string slots) => Path.ChangeExtension(slots, ".queue.json");

    /// <summary>
    /// The directory of the records of how long each unit held its slot (<see cref="UnitDurations"/>), beside the slots'
    /// record at <paramref name="slots"/>.
    /// </summary>
    /// <param name="slots">The slots' record.</param>
    public static string DurationsPathFor(string slots) => Path.ChangeExtension(slots, ".durations");

    /// <summary>
    /// The tenant a unit of <paramref name="repository"/> is charged to: <c>local/&lt;repository&gt;</c>, its path written
    /// forward as this machine spells it (<see cref="PathContainment.Forward"/>) - on Linux and macOS a backslash a
    /// character of a name, so checkouts <c>a\b</c> and <c>a/b</c> are two tenants there - for a local command, every
    /// worktree, leg copy and host copy of one repository naming it alike
    /// (<see cref="Repository.IHarnessContextLoader.RepositoryOfAsync"/>), or <see cref="LocalTenant"/> where none was said.
    /// </summary>
    /// <param name="repository">The repository the unit's tree is of, as its main checkout is spelt on this machine.</param>
    public static string TenantOf(string? repository)
        => string.IsNullOrWhiteSpace(repository) ? LocalTenant : $"{LocalTenant}/{PathContainment.Forward(repository).Trim('/')}";

    /// <summary>The slots' record, as a refusal names it for whoever must look at what it holds.</summary>
    /// <exception cref="HarnessException">No directory of this user's own could be named to keep it in.</exception>
    public string Location => File.Path;

    /// <summary>The record of <paramref name="class"/>'s slots, as a refusal names it; see <see cref="Location"/>.</summary>
    /// <param name="class">A class units ask.</param>
    /// <exception cref="HarnessException">No directory of this user's own could be named to keep it in.</exception>
    internal string LocationOf(DispatchClassName @class) => Of(@class).File.Path;

    /// <summary>The record of the room admitted legs claim, beside the slots', as a refusal names it.</summary>
    /// <exception cref="HarnessException">No directory of this user's own could be named to keep it in.</exception>
    public string RoomLocation => Claims.Path;

    private MachineWideList<SlotEntry> File => _heavy.File;

    private MachineWideList<RoomClaim> Claims
        => (_claims ??= new(() => Record<RoomClaim>(_fileSystem, () => RoomPathFor(File.Path), RoomSubject, RoomConsequence, HeavyUnit))).Value;

    private MachineWideList<RoomMaking> Making
        => (_making ??= new(() => Record<RoomMaking>(_fileSystem, () => MakingPathFor(File.Path), MakingSubject, MakingConsequence, HeavyUnit))).Value;

    private ClassLine Process => _process ??= new(
        _fileSystem,
        _output,
        () => ProcessPathFor(File.Path),
        machineProcesses ?? (() => null),
        new ClassWords(DispatchClassName.Process, "process unit", "process slot", "the shards of a test"),
        settings => settings.Processes);

    /// <summary>The line <paramref name="class"/>'s units stand in.</summary>
    private ClassLine Of(DispatchClassName @class) => @class switch
    {
        DispatchClassName.Heavy => _heavy,
        DispatchClassName.Process => Process,
        _ => throw new ArgumentOutOfRangeException(nameof(@class), @class, "No unit asks this class."),
    };

    /// <summary>
    /// Holds the making of room on <paramref name="filesystem"/> from other trees' idle builds for <paramref name="forLeg"/>,
    /// where no other leg of this machine makes room there now; where one does, holds nothing and names it. One leg at a
    /// time on a filesystem, across every command this user runs on the machine: two legs short of room there would each
    /// read the room before the other's removals gave it back, each remove what it was short of, and meet in one build.
    /// So the next leg reads the room once the one before has made it, and makes only what it still lacks.
    /// </summary>
    /// <param name="runId">The run the leg is part of.</param>
    /// <param name="forLeg">The leg, as a line names it: <c>leg 'linux' of the main checkout</c>.</param>
    /// <param name="filesystem">The filesystem, as this machine names it.</param>
    /// <exception cref="HarnessException">The record could not be named, read or written.</exception>
    internal RoomMakingHold MakeRoomOn(string runId, string forLeg, string filesystem)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(runId);
        ArgumentException.ThrowIfNullOrWhiteSpace(forLeg);
        ArgumentException.ThrowIfNullOrWhiteSpace(filesystem);

        var entry = new RoomMaking(_identity.CurrentMachine, _identity.CurrentId, runId, DateTimeOffset.UtcNow, forLeg, filesystem, _identity.Current);

        var by = Making.Update<RoomMaking?>((entries, afterwards) =>
        {
            var live = Live(entries, making => making, "the making of room on this machine", afterwards);

            // Another leg's making of room on the same filesystem, this process's own other legs among them: nothing written
            // then, beyond what was reclaimed.
            if (live.FirstOrDefault(making => string.Equals(making.Filesystem, filesystem, StringComparison.Ordinal)) is { } other)
            {
                return (live.SequenceEqual(entries) ? null : live, other);
            }

            return ([.. live, entry], null);
        },
        giveBack: behind =>
        {
            if (behind is null)
            {
                StopMaking(entry);
            }
        });

        return by is null ? RoomMakingHold.Taken(this, entry) : RoomMakingHold.Behind(by);
    }

    /// <summary>
    /// Gives a leg's making of room back. One that cannot be is said and fails nothing: it leaves the record with the next
    /// change this process makes to it, or is reclaimed as a dead holder's is once this process has ended.
    /// </summary>
    internal void StopMaking(RoomMaking entry)
        => Making.GiveBack(
            kept => kept == entry,
            ex => _output.Warn(
                CommandName,
                $"{entry.For} could not give its making of room back: {ex.Message} This process's other legs no longer count it; it "
                + "leaves the record with the next change this process makes to it, or once this process has ended."));

    /// <summary>
    /// The count of <paramref name="line"/>'s units this machine's settings file declares, read now, or
    /// <see langword="null"/> where it declares none - a file that cannot be read refused as every reader of this record handles a refusal: as the record's own
    /// could not be read, with the settings file's words, and the exit of a configuration that is wrong. But for a look at
    /// <paramref name="place"/>, where it is a unit of a leg whose work has begun (<see cref="SlotPlace.WorkBegunBy"/>):
    /// that unit is weighed by the count the file declared as that work began, and the refusal said once, until the file
    /// reads again - refused, a file put wrong mid-sweep would end a leg that has run with a configuration's error, losing
    /// its line and its verdict.
    /// </summary>
    /// <param name="line">The line read.</param>
    /// <param name="place">The place looked at; <see langword="null"/> for a reading of the whole line.</param>
    /// <exception cref="HarnessException">This machine's settings file could not be read, and no leg's work began by it.</exception>
    private int? MachineSlots(ClassLine line, SlotPlace? place)
    {
        try
        {
            var read = line.Machine();

            Volatile.Write(ref _unreadSaid, null);
            return read;
        }
        catch (Configuration.ConfigException ex) when (place?.WorkBegunBy is { } begun)
        {
            if (!string.Equals(Interlocked.Exchange(ref _unreadSaid, ex.Message), ex.Message, StringComparison.Ordinal))
            {
                _output.Warn(
                    CommandName,
                    $"{ex.Message} The units of a leg whose work had begun - {line.Words.UnitsOfWork} - are still admitted, each by the "
                    + "count the file declared as that work began.");
            }

            return begun.SettingsFile is { } declared ? line.Declared(declared) : null;
        }
        catch (Configuration.ConfigException ex)
        {
            throw new HarnessException(HarnessExit.ConfigInvalid, ex.Message, ex);
        }
    }

    /// <summary>
    /// Records a unit as asking for a slot of its class, last in line there, with what the queue keeps of it beside its
    /// entry - its tenant, weight, priority, aging bound and what its name's history says it costs - both written in one
    /// change of the slots' record, and returns its place; given back when the place is disposed.
    /// </summary>
    /// <param name="runId">The run the leg is part of.</param>
    /// <param name="command">The command running it.</param>
    /// <param name="leg">The leg, or a unit of its work, named <c>&lt;leg&gt;/&lt;unit&gt;</c>.</param>
    /// <param name="host">The host its tree is on, as the command line names it.</param>
    /// <param name="tree">The tree it works in, on that host.</param>
    /// <param name="variant">Its build variant, where it has one.</param>
    /// <param name="slots">How many units of the class the command's configuration lets this machine run at once.</param>
    /// <param name="workBegunBy">
    /// The reading of the machine's rule the leg's work began by, where what asks is a unit of that work; see
    /// <see cref="SlotPlace.WorkBegunBy"/>.
    /// </param>
    /// <param name="repository">
    /// The repository the unit's tree is of, as its main checkout is spelt on this machine: what names its tenant
    /// (<see cref="TenantOf"/>) and the history its cost is read from; <see langword="null"/> where none was said.
    /// </param>
    /// <param name="priority">The run's priority, at least 1.</param>
    /// <param name="ageAfter">How long a unit waits before its tenant's share begins to age (<see cref="AdmissionRule.AgeAfter"/>).</param>
    /// <param name="weight">The tenant's weight, above 0: 1 for every tenant of a local command.</param>
    /// <param name="class">The class the unit asks.</param>
    /// <param name="under">The heavy leg this command runs within, as it was told it; <see langword="null"/> where it runs within none.</param>
    /// <param name="work">What work the unit runs, which names the history of its memory (<see cref="PeakName.Work"/>).</param>
    /// <param name="countedAs">What its memory is kept as, where it is one of several alike (<see cref="AdmissionRequest.CountedAs"/>).</param>
    /// <exception cref="HarnessException">The record could not be named, read or written.</exception>
    internal SlotPlace Ask(
        string runId,
        string command,
        string leg,
        string host,
        string tree,
        string? variant,
        int slots,
        AdmissionReading? workBegunBy = null,
        string? repository = null,
        int priority = DispatchOrder.LeastPriority,
        TimeSpan? ageAfter = null,
        double weight = DispatchOrder.LocalWeight,
        DispatchClassName @class = DispatchClassName.Heavy,
        HeavyLegTold? under = null,
        string? work = null,
        string? countedAs = null)
    {
        var asked = Of(@class);
        SlotEntry? within = null;

        ArgumentOutOfRangeException.ThrowIfLessThan(slots, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(priority, DispatchOrder.LeastPriority);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(weight);

        var entry = new SlotEntry(
            _identity.CurrentMachine,
            _identity.CurrentId,
            runId,
            _clock.GetUtcNow(),
            command,
            leg,
            host,
            tree,
            slots,
            _identity.Current,
            variant);

        var unit = new QueuedUnit(
            entry,
            TenantOf(repository),
            priority,
            asked.Durations.CostOf(repository, command, leg),
            (ageAfter ?? TimeSpan.FromMinutes(AdmissionSettings.DefaultAgeAfterMinutes)).TotalMinutes)
        {
            Weight = weight,
        };

        asked.File.Update(
            (entries, afterwards) =>
            {
                List<SlotEntry> line = [.. Live(entries, entry => entry, asked.Words.ASlot, afterwards), entry];
                var kept = asked.Queued();

                asked.Keep(kept, kept with { Units = [.. RowsOf(kept, line).Values, unit] });

                if (@class == DispatchClassName.Heavy)
                {
                    var starts = StartsOf(line);

                    within = under is null ? null : line.Find(under.Names);
                    KeepStart(starts, new LegStart(entry) { Under = within });
                }

                return ((IReadOnlyList<SlotEntry>?)line, entry);
            },
            giveBack: placed => GiveBack(asked, placed));

        return new SlotPlace(this, entry, unit, repository, workBegunBy) { Class = @class, Under = within, Work = work ?? string.Empty, CountedAs = countedAs };
    }

    /// <summary>
    /// Where <paramref name="place"/> stands now among the units asking this machine for a slot of its class, reclaiming those whose
    /// process has ended, and granting the slots left to the units waiting, in the fair order, in the same change of the
    /// record (<see cref="DispatchOrder.Read"/>): a unit holds a slot once it is granted one, until it gives it back. A place
    /// the record lost - a record removed by hand - is asked for again, last in line, holding nothing.
    /// </summary>
    /// <param name="place">The place a leg was given, and has not given back.</param>
    /// <exception cref="ObjectDisposedException">The place was given back: a leg that gave its place back asks again.</exception>
    /// <exception cref="HarnessException">
    /// The record could not be read or written, or this machine's settings file could not be read for a leg's own admission.
    /// </exception>
    internal SlotStanding Look(SlotPlace place)
    {
        ArgumentNullException.ThrowIfNull(place);
        ObjectDisposedException.ThrowIf(place.Left, place);

        var asked = Of(place.Class);

        // Read before the record is taken, and at each look: a machine whose count is raised while units wait takes them by it.
        var machine = MachineSlots(asked, place);

        return asked.File.Update((entries, afterwards) =>
        {
            var live = Live(entries, entry => entry, asked.Words.ASlot, afterwards);
            var lost = !live.Contains(place.Entry);
            var line = lost ? [.. live, place.Entry] : live;
            var kept = asked.Queued();
            var rows = RowsOf(kept, line);

            // Lost from either record, it asks again: its entry last in line, and its row as it asked, holding nothing.
            if (lost || !rows.ContainsKey(place.Entry))
            {
                rows[place.Entry] = place.Unit;
            }

            var starts = place.Class == DispatchClassName.Heavy ? StartsOf(line) : [];
            var lender = place.Under is { } under && LendersOf(line, rows, starts).Contains(under) ? under : null;
            var holding = lender is null ? null : LentBy(lender, place, starts);
            var reading = Ordered(line, rows, kept.Tenants, starts, machine, grant: true);

            asked.Keep(kept, reading.Record);

            var standing = holding is null
                ? reading.StandingOf(place.Entry, machine, place.Class)
                : new SlotStanding(
                    holding == place.Entry,
                    reading.Holders,
                    holding == place.Entry ? [] : [holding],
                    1,
                    holding == place.Entry ? null : new QueueAhead(place.Class, [rows.GetValueOrDefault(holding)?.Tenant ?? TenantOf(null)])) { Lender = lender };

            return (line.SequenceEqual(entries) ? null : line, standing);
        },

        // The place, whatever it was granted, stays the one its unit holds and gives back.
        giveBack: null);
    }

    /// <summary>
    /// The legs of <paramref name="line"/> a leg within them runs under the slot of: each that holds one, granted or lent, and
    /// so waits for the command that leg is of.
    /// </summary>
    private static HashSet<SlotEntry> LendersOf(IReadOnlyList<SlotEntry> line, IReadOnlyDictionary<SlotEntry, QueuedUnit> rows, IReadOnlyDictionary<SlotEntry, LegStart> starts)
        => [.. line.Where(entry => rows.GetValueOrDefault(entry)?.HeldSinceUtc is not null || starts.GetValueOrDefault(entry) is { Lent: true })];

    /// <summary>
    /// The leg that runs under the slot of <paramref name="lender"/>, one at a time of those within it: <paramref name="place"/>'s
    /// from now, where none did. The lender waits for each of them, so its slot is free for one, and waited for in line they
    /// would wait for a leg that waits for them.
    /// </summary>
    private SlotEntry LentBy(SlotEntry lender, SlotPlace place, Dictionary<SlotEntry, LegStart> starts)
    {
        if (starts.Values.FirstOrDefault(start => start.Lent && start.Under == lender) is { } lent)
        {
            return lent.Holder;
        }

        KeepStart(starts, MineOf(starts, place) with { Lent = true });
        return place.Entry;
    }

    /// <summary>
    /// The queue as <paramref name="line"/> stands (<see cref="DispatchOrder.Read"/>), each leg that runs within one that holds a
    /// slot left out of the order: it takes none but that one's. The one that runs under it is among the holders, and the
    /// others wait after the legs the order serves. One whose lender has gone is a leg like any other.
    /// </summary>
    private DispatchOrder.Reading Ordered(
        IReadOnlyList<SlotEntry> line,
        IReadOnlyDictionary<SlotEntry, QueuedUnit> rows,
        IReadOnlyList<TenantDeficit> tenants,
        IReadOnlyDictionary<SlotEntry, LegStart> starts,
        int? machine,
        bool grant)
    {
        var lenders = starts.Values.Any(start => start.Under is not null) ? LendersOf(line, rows, starts) : [];
        var within = starts.Values.Where(start => start.Under is { } under && lenders.Contains(under)).ToDictionary(start => start.Holder, start => start.Lent);
        var reading = DispatchOrder.Read(within.Count == 0 ? line : [.. line.Where(entry => !within.ContainsKey(entry))], rows, tenants, machine, _clock.GetUtcNow(), _tenants, grant);

        if (within.Count == 0)
        {
            return reading;
        }

        var holders = reading.Holders.ToHashSet();

        return reading with
        {
            Holders = [.. line.Where(entry => holders.Contains(entry) || within.GetValueOrDefault(entry))],
            Waiting = [.. reading.Waiting, .. line.Where(entry => within.TryGetValue(entry, out var lent) && !lent)],
            Record = reading.Record with { Units = [.. line.Where(reading.Rows.ContainsKey).Select(entry => reading.Rows[entry])] },
        };
    }

    /// <summary>What is kept of <paramref name="place"/>'s leg, or what is where nothing is.</summary>
    private static LegStart MineOf(IReadOnlyDictionary<SlotEntry, LegStart> starts, SlotPlace place)
        => starts.GetValueOrDefault(place.Entry) ?? new LegStart(place.Entry) { Under = place.Under };

    /// <summary>
    /// Has <paramref name="place"/>, a heavy leg that holds its slot, stand among those about to start, and answers the
    /// starts it stands behind: of each leg that came to stand so before it - let start since, or still about to be -
    /// and of each among <paramref name="holders"/> whose start is not kept, the record removed while it ran. Each stands by a
    /// number given it under the slots' record's own lock, so of two asking together one stands first and the other sees it
    /// start; one that came to stand later is behind this leg in turn, so no leg waits for a stream of later ones.
    /// </summary>
    /// <param name="place">The leg's place.</param>
    /// <param name="holders">The legs that hold a slot, as its last look found them: what tells one with no row, and nothing of the rows, which may be newer.</param>
    internal IReadOnlyList<LegStart> StandToStart(SlotPlace place, IReadOnlyList<SlotEntry> holders)
        => Kept(
            place,
            starts => MineOf(starts, place) is { Stood: > 0 } stood ? stood : MineOf(starts, place) with { Stood = NextOf(starts) },
            (starts, mine) =>
            [
                .. starts.Values.Where(start => start.Holder != place.Entry && start.Stood > 0 && start.Stood < mine.Stood),
                .. holders
                    .Where(holder => holder != place.Entry && !starts.ContainsKey(holder))
                    .Select(holder => new LegStart(holder) { Untold = true }),
            ]);

    /// <summary>
    /// Keeps that <paramref name="place"/>'s leg, which stands to start, is held back for the memory it takes itself: it keeps
    /// its number, and each leg that comes to start after it waits behind it (<see cref="LegStart.Held"/>).
    /// </summary>
    /// <param name="place">The leg's place.</param>
    internal void HoldBack(SlotPlace place)
        => _ = Kept(place, starts => MineOf(starts, place) with { Held = true }, static (_, _) => []);

    /// <summary>Has <paramref name="place"/> stand among those about to start no more: what holds it back now is no other leg's start.</summary>
    /// <param name="place">The leg's place.</param>
    internal void StandBack(SlotPlace place)
        => _ = Kept(place, starts => MineOf(starts, place) with { Stood = 0, StartedUtc = null, Expected = null, Guessed = false, Rests = false, Took = 0, Held = false }, static (_, _) => []);

    /// <summary>
    /// What is kept of the start of each leg let start that runs still, but <paramref name="place"/>'s and each that runs within
    /// another whose expected memory holds its own.
    /// </summary>
    /// <param name="place">The leg's place.</param>
    internal IReadOnlyList<LegStart> LetStart(SlotPlace place)
        => Kept(
            place,
            starts => MineOf(starts, place),
            (starts, _) =>
            {
                var within = new Dictionary<SlotEntry, bool>();

                return [.. starts.Values.Where(start => start.StartedUtc is not null && start.Holder != place.Entry && !Within(start))];

                // Whether a leg it runs within was let start with what it takes known, all it starts counted: this one's
                // memory is in that already. A guess tells of other work, which may have started nothing like it. Each leg told once, however many run within it.
                bool Within(LegStart start)
                {
                    if (start.Under is not { } under || !starts.TryGetValue(under, out var above))
                    {
                        return false;
                    }

                    if (!within.TryGetValue(start.Holder, out var told))
                    {
                        within[start.Holder] = told = above is { StartedUtc: not null, Expected: not null, Guessed: false } || Within(above);
                    }

                    return told;
                }
            });

    /// <summary>Keeps that <paramref name="place"/>'s leg, which was let start, is known to have taken <paramref name="bytes"/> at most so far: it claims so much less.</summary>
    /// <param name="place">The leg's place.</param>
    /// <param name="bytes">The most it held at once.</param>
    /// <param name="rests">Whether its memory is at rest (<see cref="LegStart.Rests"/>).</param>
    internal void Took(SlotPlace place, long bytes, bool rests = false)
        => _ = Kept(place, starts => MineOf(starts, place) with { Took = bytes, Rests = rests }, static (_, _) => []);

    /// <summary>
    /// What <paramref name="place"/>'s leg is expected to take of this machine's memory at most, in bytes, by the runs of it
    /// kept, or by a guess (<see cref="UnitPeaks.Weighed"/>); <see langword="null"/> where nothing of its repository is.
    /// </summary>
    /// <param name="place">The leg's place.</param>
    internal PeakWeight? ExpectedOf(SlotPlace place) => Peaks.Weighed(NameOf(place), place.Entry.Tree);

    /// <summary>Keeps that <paramref name="place"/>'s leg, whose work ended, took <paramref name="bytes"/> at most (<see cref="UnitPeaks.Record"/>).</summary>
    /// <param name="place">The leg's place.</param>
    /// <param name="bytes">The most it held at once.</param>
    /// <param name="whole">Whether its work ran to its end and passed.</param>
    /// <param name="expected">What it was expected to take; one that took more is said, and its next run is weighed by it.</param>
    internal void KeepPeak(SlotPlace place, long bytes, bool whole, long? expected)
    {
        if (bytes > expected)
        {
            // For one who watches: a program that reads the run's answer has nothing to do by it.
            _output.Publish(new TextLine(
                LineKind.Info,
                CommandName,
                $"leg '{place.Entry.Leg}' took ~{DiskSpace.Size(bytes)} of the memory at most, where its runs before took ~{DiskSpace.Size(expected.Value)}: its next start is weighed by the more.",
                WatchedOnly: true));
        }

        Peaks.Record(NameOf(place), place.Entry.Tree, bytes, whole, _clock.GetUtcNow(), place.CountedAs is null ? null : place.Entry.RunId);
    }

    private static PeakName NameOf(SlotPlace place)
        => new(place.Repository ?? string.Empty, place.Entry.Command, place.CountedAs ?? place.Entry.Leg, place.Entry.Variant ?? string.Empty, place.Work);

    private UnitPeaks Peaks => _peaks ??= new UnitPeaks(_fileSystem, _output, PeaksPathFor(File.Path));

    /// <summary>Keeps that <paramref name="place"/>'s leg is let start now: what a leg behind it reads the memory by.</summary>
    /// <param name="place">The leg's place.</param>
    /// <param name="expected">What it is expected to take at most, in bytes (<see cref="ExpectedOf"/>).</param>
    /// <param name="guessed">Whether that is a guess.</param>
    internal void Start(SlotPlace place, long? expected = null, bool guessed = false)
        => _ = Kept(
            place,
            starts =>
            {
                var mine = MineOf(starts, place);

                return mine with { Stood = mine.Stood > 0 ? mine.Stood : NextOf(starts), StartedUtc = _clock.GetUtcNow(), Expected = expected, Guessed = guessed, Rests = false, Took = 0, Held = false };
            },
            static (_, _) => []);

    /// <summary>The number of the leg that comes to stand to start next.</summary>
    private static int NextOf(IReadOnlyDictionary<SlotEntry, LegStart> starts) => starts.Values.Select(start => start.Stood).DefaultIfEmpty().Max() + 1;

    /// <summary>Keeps the row <paramref name="made"/> makes of <paramref name="place"/>'s leg, under the slots' record's lock, and answers what <paramref name="read"/> reads of the rows then.</summary>
    private IReadOnlyList<LegStart> Kept(
        SlotPlace place,
        Func<IReadOnlyDictionary<SlotEntry, LegStart>, LegStart> made,
        Func<IReadOnlyDictionary<SlotEntry, LegStart>, LegStart, IReadOnlyList<LegStart>> read)
    {
        ArgumentNullException.ThrowIfNull(place);
        ObjectDisposedException.ThrowIf(place.Left, place);

        return _heavy.File.Update(entries =>
        {
            var starts = StartsOf(entries);
            var mine = made(starts);
            var answer = read(starts, mine);

            KeepStart(starts, mine);
            return ((IReadOnlyList<SlotEntry>?)null, answer);
        });
    }

    /// <summary>What is kept of the start of each leg of <paramref name="line"/>, read under the slots' record's lock.</summary>
    private Dictionary<SlotEntry, LegStart> StartsOf(IReadOnlyList<SlotEntry> line)
    {
        var standing = new HashSet<SlotEntry>(line);
        var starts = new Dictionary<SlotEntry, LegStart>();
        var path = StartsPathFor(File.Path);
        var kept = MachineWideFile.ReadHolds<List<LegStart>>(
            _fileSystem,
            path,
            ex => $"{StartsSubject} '{path}' could not be read: {ReportText.Sentence(ex.Message)} {StartsConsequence}",
            $"Remove it once no {HeavyUnit} runs or waits on this machine.");

        foreach (var start in kept ?? [])
        {
            if (standing.Contains(start.Holder))
            {
                starts[start.Holder] = start;
            }
        }

        return starts;
    }

    /// <summary>Keeps <paramref name="mine"/> among <paramref name="starts"/>, what is kept of the legs of the line (<see cref="StartsOf"/>), under the slots' record's lock; nothing written where it stands so already.</summary>
    private void KeepStart(Dictionary<SlotEntry, LegStart> starts, LegStart mine)
    {
        if (starts.TryGetValue(mine.Holder, out var was) && was == mine)
        {
            return;
        }

        starts[mine.Holder] = mine;

        var path = StartsPathFor(File.Path);

        MachineWideFile.Written($"{StartsSubject} '{path}'", StartsConsequence, () =>
        {
            _fileSystem.CreateDirectory(Path.GetDirectoryName(path)!);
            JsonStateFile.Write(_fileSystem, path, starts.Values.ToList(), CancellationToken.None);
        });
    }

    /// <summary>
    /// <paramref name="class"/>'s record as it stands, whole and read without its lock: what tells one state of it from the
    /// next. A unit that waits in line looks again as it changes - a slot given back, a unit asking - never only once its poll
    /// has passed. Told by what the record holds, which is one state's alone, never by its date: a change made within the tick
    /// of the file system's clock the record was dated in leaves that as it was, and a tick may last longer than the wait
    /// between two looks. A record that cannot be read tells none apart, and is looked at once the poll has passed.
    /// </summary>
    /// <param name="class">The class.</param>
    internal string? RecordOf(DispatchClassName @class)
    {
        try
        {
            var path = Of(@class).File.Path;
            var starts = StartsPathFor(path);

            // What the heavy legs let start took of the memory since is told in the record of their starts.
            return _fileSystem.ReadAllText(path) + (@class == DispatchClassName.Heavy && _fileSystem.IsFileOrUnlooked(starts) ? _fileSystem.ReadAllText(starts) : string.Empty);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return null;
        }
    }

    /// <summary>
    /// Claims the room <paramref name="room"/> needs for the leg holding <paramref name="place"/>, where it fits beside what
    /// the other legs admitted onto this machine claim on the same filesystem; where it does not, claims nothing, and
    /// returns what is there. The other claims are read, and this one written, under the room record's lock, so two legs
    /// never both claim the one room left; the free room is read just before.
    /// </summary>
    /// <param name="place">The place of a leg holding a slot, not given back.</param>
    /// <param name="room">What its build needs.</param>
    /// <param name="takeUnread">
    /// Whether a room that cannot be read lets the leg start: true where this wait has read nothing of it, so a machine
    /// whose room never reads still takes the leg; false where it read the room before, and decides nothing on a reading
    /// that old.
    /// </param>
    /// <param name="whatever">
    /// Whether it is claimed though it does not fit: for a leg that waits for no room (<see cref="SlotStanding.Lender"/>), so
    /// the legs that do wait beside it.
    /// </param>
    /// <exception cref="ObjectDisposedException">The place was given back.</exception>
    /// <exception cref="HarnessException">The record could not be named, read or written.</exception>
    /// <remarks>
    /// The other legs' claims are counted whole, though their builds may have written some of it already, which the room
    /// read now shows gone, and they are held until those legs' work ends, tests included: a leg can wait for that, and
    /// be not-admitted where that is longer than its machine allows, rather than start into a disk it fills. A room that
    /// cannot be read, taken, is claimed against every filesystem of the machine, since nothing says which one it fills.
    /// </remarks>
    internal RoomStanding Claim(SlotPlace place, RoomNeed room, bool takeUnread, bool whatever = false)
    {
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(room);
        ObjectDisposedException.ThrowIf(place.Left, place);

        // Set as the claim is decided, so it is its place's to give back whatever is said once the record is let go.
        return Claim(place.Entry, room, takeUnread, whatever, leaves: 0, () => place.Claimed = true);
    }

    /// <summary>
    /// Claims the room an agent's worktree needs for the step <paramref name="step"/> of <paramref name="run"/>, as <see cref="Claim(SlotPlace, RoomNeed, bool, bool)"/> does a
    /// build's, under the same record, so neither counts what the other claims - where it fits and leaves <paramref name="leaves"/> free beside; or, for no step,
    /// says how that stands and claims nothing. A room that cannot be read is claimed by nobody: the answer says why. The claim is given back once the tree is made, for
    /// the room read then shows it (<see cref="GiveBackATree"/>).
    /// </summary>
    /// <param name="run">The run.</param>
    /// <param name="command">The command that drives it.</param>
    /// <param name="step">The step whose agent the tree is for; null to ask alone.</param>
    /// <param name="tree">Where the run's trees are made.</param>
    /// <param name="room">What the tree needs.</param>
    /// <param name="leaves">What it is to leave free, in bytes: claimed by none.</param>
    /// <returns>How it stands, and the claim it holds; null for none.</returns>
    /// <exception cref="HarnessException">The record could not be named, read or written.</exception>
    internal (RoomStanding Standing, SlotEntry? Claim) ClaimForATree(string run, string command, string? step, string tree, RoomNeed room, long leaves)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(run);
        ArgumentNullException.ThrowIfNull(room);
        ArgumentOutOfRangeException.ThrowIfNegative(leaves);

        var entry = new SlotEntry(_identity.CurrentMachine, _identity.CurrentId, run, _clock.GetUtcNow(), command, step ?? run, HostId.Local.ToString(), tree, Slots: 1, _identity.Current);
        var claimed = false;
        var standing = Claim(entry, room, takeUnread: false, whatever: false, leaves, step is null ? null : () => claimed = true);

        return (standing, claimed ? entry : null);
    }

    /// <summary>
    /// Has the record say that <paramref name="run"/>, a run at work, holds worktrees on the filesystem of <paramref name="tree"/>, which others short of room there wait for
    /// as they do for a claim: it frees them as it deletes their agents. It takes nothing of the room. Null where that filesystem cannot be read.
    /// </summary>
    /// <param name="run">The run.</param>
    /// <param name="command">The command that drives it.</param>
    /// <param name="tree">Where the run's trees are.</param>
    /// <returns>What says so, till it is given back (<see cref="GiveBackATree"/>) or the process ends.</returns>
    /// <exception cref="HarnessException">The record could not be named, read or written.</exception>
    internal SlotEntry? HoldTrees(string run, string command, string tree)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(run);

        if (!new RoomNeed(0, string.Empty, tree, string.Empty).Reading(_fileSystem).IsMeasured(out var disk, out _))
        {
            return null;
        }

        var entry = new SlotEntry(_identity.CurrentMachine, _identity.CurrentId, run, _clock.GetUtcNow(), command, run, HostId.Local.ToString(), tree, Slots: 1, _identity.Current);

        return Claims.Update<SlotEntry?>(
            (entries, afterwards) => ([.. Live(entries, claim => claim.Holder, "a claim on this machine's room", afterwards), new RoomClaim(entry, 0, disk.Filesystem)], entry),
            giveBack: null);
    }

    /// <summary>Gives back what <see cref="ClaimForATree"/> claimed, or what <see cref="HoldTrees"/> said. One that cannot be is said and fails nothing, as a leg's is (<see cref="Leave"/>).</summary>
    /// <param name="claim">The claim.</param>
    internal void GiveBackATree(SlotEntry claim)
        => Claims.GiveBack(kept => kept.Holder == claim, ex => CouldNotGiveBack(claim, "the room it claimed", ex));

    /// <summary>The one deciding of a claim on this machine's room, for a leg's build and an agent's worktree alike; nothing is claimed where <paramref name="claimed"/> is null.</summary>
    private RoomStanding Claim(SlotEntry entry, RoomNeed room, bool takeUnread, bool whatever, long leaves, Action? claimed)
    {
        var reading = room.Reading(_fileSystem);

        return Claims.Update((entries, afterwards) =>
        {
            var live = Live(entries, claim => claim.Holder, "a claim on this machine's room", afterwards);

            // At most one claim per leg: one of its own already there is replaced, never added to.
            List<RoomClaim> kept = [.. live.Where(claim => claim.Holder != entry)];

            if (!reading.IsMeasured(out var disk, out var unmeasured))
            {
                if (!takeUnread)
                {
                    return (kept.SequenceEqual(entries) ? null : kept, new RoomStanding(false, null, 0, [], unmeasured));
                }

                claimed?.Invoke();

                return (
                    [.. kept, new RoomClaim(entry, room.Bytes)],
                    new RoomStanding(true, null, 0, [], unmeasured));
            }

            var others = kept
                .Where(claim => claim.Filesystem is null || string.Equals(claim.Filesystem, disk.Filesystem, StringComparison.Ordinal))
                .ToLookup(claim => claim.Bytes > 0);
            var taken = others[true].Sum(claim => claim.Bytes);
            var fits = whatever || disk.FreeBytes - taken - leaves >= room.Bytes;
            var claims = fits && claimed is not null;

            List<RoomClaim> written = claims ? [.. kept, new RoomClaim(entry, room.Bytes, disk.Filesystem)] : kept;

            if (claims)
            {
                claimed!();
            }

            return (
                written.SequenceEqual(entries) ? null : written,
                new RoomStanding(fits, disk, taken, [.. others[true].Select(claim => claim.Holder)], null)
                {
                    HoldingTrees = [.. others[false].Select(claim => claim.Holder).Where(holder => (holder.ProcessId, holder.RunId) != (entry.ProcessId, entry.RunId))],
                });
        },

        // What it claimed is its place's, which gives it back with its slot (SlotPlace.Claimed).
        giveBack: null);
    }

    /// <summary>
    /// Gives <paramref name="place"/>'s slot, or its place in line, back, and the room it claimed where it claimed any;
    /// its row beside the slots' record counts for nothing once its entry has gone, and leaves with the next change. One
    /// that cannot be is said and fails nothing: this process's other legs no longer count it, and it leaves the record
    /// with the next change this process makes to it, or is reclaimed as a dead holder's is once this process has ended.
    /// Where its unit was taken and ran, how long it held its slot is kept for what the next unit of its name costs.
    /// </summary>
    /// <param name="place">The place given back.</param>
    /// <param name="held">How long its unit held its slot, from when it was let start to when its work ended; <see langword="null"/> where it never started.</param>
    internal void Leave(SlotPlace place, TimeSpan? held)
    {
        var entry = place.Entry;
        var asked = Of(place.Class);

        // Each whatever another raises - a line saying one could not be given back, untellable - so none stays held for it.
        EachPart.Done(
            () => GiveBack(asked, entry),
            () =>
            {
                if (place.Claimed)
                {
                    Claims.GiveBack(kept => kept.Holder == entry, ex => CouldNotGiveBack(entry, "the room it claimed", ex));
                }
            },
            () =>
            {
                if (held is { } ran)
                {
                    asked.Durations.Record(place.Repository, entry.Command, entry.Leg, ran, _clock.GetUtcNow());
                }
            });
    }

    /// <summary>Gives <paramref name="entry"/>'s slot of the class <paramref name="asked"/>, or its place in line, back; one that cannot be is said.</summary>
    private void GiveBack(ClassLine asked, SlotEntry entry)
        => asked.File.GiveBack(kept => kept == entry, ex => CouldNotGiveBack(entry, $"its {asked.Words.Slot}", ex));

    private void CouldNotGiveBack(SlotEntry entry, string what, HarnessException ex)
        => _output.Warn(
            CommandName,
            $"leg '{entry.Leg}' could not give {what} back: {ex.Message} This process's other legs no longer count it; it "
            + "leaves the record with the next change this process makes to it, or once this process has ended.");

    /// <summary>
    /// The heavy legs still standing in their class's one order - the holders first, in the order they asked, then the units
    /// waiting, in the order the queue serves them (<see cref="DispatchOrder.Read"/>) - each with whether it holds a slot,
    /// with nothing reclaimed, granted or written: what a dry run reads to say where a holder's leg stands, and how many
    /// are ahead of it. An entry whose process has ended is passed over without a word, and stays until a leg asks or looks
    /// again. Each read of the answer is a step of the work (<see cref="Work.Looked"/>), so whoever searches it for each of
    /// something else counts that search as the work it is.
    /// </summary>
    /// <exception cref="HarnessException">The record could not be named, read or written, or this machine's settings file could not be read.</exception>
    public IReadOnlyList<SlotInLine> Line()
    {
        var reading = Standing(_heavy, MachineSlots(_heavy, place: null));

        return Work.Looked([.. reading.Holders.Select(entry => new SlotInLine(entry, true)), .. reading.Waiting.Select(entry => new SlotInLine(entry, false))]);
    }

    /// <summary>
    /// The heavy legs as they stand, for a machine that weighs whether a leg would start sooner here than elsewhere: each with
    /// what it costs and how long it held its slot, by this machine's own clock, with nothing reclaimed, granted or written; or
    /// why they could not be read, which refuses nothing.
    /// </summary>
    public HeavyLine HeavyLine()
    {
        try
        {
            var reading = Standing(_heavy, MachineSlots(_heavy, place: null));
            var now = _clock.GetUtcNow();

            return new HeavyLine([
                .. reading.Holders.Select(entry => reading.Rows.GetValueOrDefault(entry) is { } row
                    ? new HeavyStanding(true, row.Cost, row.HeldSinceUtc is { } since ? Math.Max(0, (now - since).TotalMinutes) : 0)
                    : new HeavyStanding(true, UnitDurations.Quantum, 0)),
                .. reading.Waiting.Select(entry => new HeavyStanding(false, reading.Rows.GetValueOrDefault(entry)?.Cost ?? UnitDurations.Quantum, 0)),
            ]);
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            return new HeavyLine([], ex.Message.TrimEnd('.'));
        }
    }

    /// <summary>
    /// The queue as it stands, changing nothing: each class's capacity, its holders and its waiting units, by tenant, the
    /// waiting ones in the order the queue serves them, each with what the fair order weighs it by. The capacity of a class
    /// units ask is the machine's own count where its settings file declares one, else the fewest any holder or the next
    /// unit served allows, and with no unit in line the count <paramref name="inForce"/> declares - of the process class,
    /// the built-in rule's where there is none; the agent class is <paramref name="inForce"/>'s, shown, and asked by nothing
    /// yet.
    /// </summary>
    /// <param name="inForce">
    /// The rule the units of the tree the command was typed in would be admitted by, read through
    /// <see cref="AdmissionSettings.InForce"/>; <see langword="null"/> where no section declares admission.
    /// </param>
    /// <exception cref="HarnessException">The record could not be named, read or written, or this machine's settings file could not be read.</exception>
    public IReadOnlyList<DispatchClass> Queue(AdmissionRule? inForce)
    {
        return
        [
            Standing(_heavy, inForce?.HeavyLegs),
            Standing(Process, (inForce ?? AdmissionSettings.BuiltInRule).ProcessesAtOnce),
            new DispatchClass(DispatchClassName.Agent, inForce?.Agents, [], [], Asked: false),
        ];

        DispatchClass Standing(ClassLine line, int? declared)
        {
            var machine = MachineSlots(line, place: null);
            var reading = this.Standing(line, machine);
            var now = _clock.GetUtcNow();
            var next = reading.Holders.Concat(reading.Waiting.Take(1)).ToList();

            return new DispatchClass(
                line.Words.Class,
                machine ?? (next.Count > 0 ? next.Min(entry => entry.Slots) : declared),
                [.. reading.Holders.Select(entry => new DispatchUnit(entry, reading.Rows.GetValueOrDefault(entry), null, null, null))],
                [.. reading.Waiting.Select(entry => reading.Rows.GetValueOrDefault(entry) is { } row
                    ? new DispatchUnit(entry, row, now - entry.AskedUtc, DispatchOrder.ShareOf(row, now), reading.DeficitOf(row.Tenant))
                    : new DispatchUnit(entry, null, now - entry.AskedUtc, null, null))],
                Asked: true);
        }
    }

    /// <summary><paramref name="line"/> as it stands, read under its record's lock with nothing reclaimed, granted or written.</summary>
    private DispatchOrder.Reading Standing(ClassLine line, int? machine)
        => line.File.Update(entries =>
        {
            var live = Live(entries, entry => entry, line.Words.ASlot, afterwards: null);
            var kept = line.Queued();

            var starts = line.Words.Class == DispatchClassName.Heavy ? StartsOf(live) : [];

            return ((IReadOnlyList<SlotEntry>?)null, Ordered(live, RowsOf(kept, live), kept.Tenants, starts, machine, grant: false));
        });

    /// <summary>The rows <paramref name="kept"/> holds of the entries of <paramref name="line"/>, by entry: a row whose entry has gone counts for nothing.</summary>
    private static Dictionary<SlotEntry, QueuedUnit> RowsOf(DispatchRecord kept, IReadOnlyList<SlotEntry> line)
    {
        var standing = new HashSet<SlotEntry>(line);
        var rows = new Dictionary<SlotEntry, QueuedUnit>();

        foreach (var row in kept.Units)
        {
            if (standing.Contains(row.Holder))
            {
                rows[row.Holder] = row;
            }
        }

        return rows;
    }

    /// <summary>
    /// The entries still standing, each whose holder's process has ended reclaimed - as <paramref name="what"/> - and said
    /// to be once the record is let go, where <paramref name="afterwards"/> is given: a reading that reclaims nothing and
    /// writes nothing passes none, and a dead holder's entry is passed over without a word.
    /// </summary>
    /// <remarks>
    /// Told by the process alone: every entry of these records is this machine's, whatever name it carries, so one whose
    /// id and stamp no process here carries has ended.
    /// </remarks>
    private List<T> Live<T>(IReadOnlyList<T> entries, Func<T, IHeldByProcess> holder, string what, Action<Action>? afterwards)
    {
        var kept = new List<T>();

        foreach (var entry in entries)
        {
            var held = holder(entry);

            if (_identity.IsAlive(held.ProcessId, held.ProcessStamp))
            {
                kept.Add(entry);
                continue;
            }

            afterwards?.Invoke(() => _output.Info(CommandName, ProcessHolders.Reclaimed(what, held.Describe())));
        }

        return kept;
    }

    /// <summary>The record <paramref name="path"/> names, or a refusal saying it has nowhere to be kept.</summary>
    private static MachineWideList<T> Record<T>(IFileSystem fileSystem, Func<string> path, string subject, string consequence, string unit)
    {
        string named;

        try
        {
            named = path();
        }
        catch (DirectoryNotFoundException ex)
        {
            throw new HarnessException(HarnessExit.Refused, $"{subject} has nowhere to be kept: {ReportText.Sentence(ex.Message)} {consequence}", ex);
        }

        return new(fileSystem, named, subject, consequence, $"Remove it once no {unit} runs or waits on this machine.");
    }

    /// <summary>What a class's units are called, wherever the queue says something of them.</summary>
    /// <param name="Class">The class.</param>
    /// <param name="Unit">One of its units: <c>heavy leg</c>.</param>
    /// <param name="Slot">What one holds: <c>heavy-leg slot</c>.</param>
    /// <param name="UnitsOfWork">Its units that ask once their leg's work has begun.</param>
    private sealed record ClassWords(DispatchClassName Class, string Unit, string Slot, string UnitsOfWork)
    {
        /// <summary>What one holds, as a line says it: <c>a heavy-leg slot</c>.</summary>
        public string ASlot => $"a {Slot}";
    }

    /// <summary>
    /// The line of one class's units: its slots' record, with what the queue keeps of each unit and how long each ran in
    /// records beside it, and how many of the class this machine's settings file declares. Every class is read, granted and
    /// given back by the same rules.
    /// </summary>
    /// <param name="fileSystem">Reads and writes the records.</param>
    /// <param name="output">Says what of the durations could not be kept.</param>
    /// <param name="path">Names the slots' record, asked once.</param>
    /// <param name="machine">The count this machine's settings file declares, read at each look.</param>
    /// <param name="words">What its units are called.</param>
    /// <param name="declared">The count a section declares.</param>
    private sealed class ClassLine(
        IFileSystem fileSystem,
        IHarnessOutput output,
        Func<string> path,
        Func<int?> machine,
        ClassWords words,
        Func<AdmissionSettings, int?> declared)
    {
        private readonly string _subject = $"The record of what the dispatch queue keeps of the {words.Unit}s admitted onto this machine";
        private readonly string _consequence = ConsequenceOf(words);
        private readonly Lazy<MachineWideList<SlotEntry>> _record = new(
            () => Record<SlotEntry>(fileSystem, path, $"The record of the {words.Unit}s admitted onto this machine", ConsequenceOf(words), words.Unit));
        private UnitDurations? _durations;

        public ClassWords Words { get; } = words;

        public Func<int?> Machine { get; } = machine;

        public Func<AdmissionSettings, int?> Declared { get; } = declared;

        public MachineWideList<SlotEntry> File => _record.Value;

        /// <summary>How long each unit held its slot, kept beside the slots' record.</summary>
        public UnitDurations Durations => _durations ??= new UnitDurations(fileSystem, output, DurationsPathFor(File.Path));

        /// <summary>The record of what the queue keeps of each unit beyond its entry, beside the slots'.</summary>
        private string QueuePath => QueuePathFor(File.Path);

        /// <summary>
        /// What the queue keeps beside the slots' record, read as it stands - nothing where no unit has asked of this build -
        /// or a refusal naming it: never read as empty, which is the reading that would let units start beside its holders.
        /// Read only while the slots' record is held.
        /// </summary>
        public DispatchRecord Queued()
            => MachineWideFile.ReadHolds<DispatchRecord>(
                fileSystem,
                QueuePath,
                ex => ex is System.Text.Json.JsonException
                    ? $"{_subject} '{QueuePath}' is not readable as JSON: {ReportText.Sentence(ex.Message)}"
                    : $"{_subject} '{QueuePath}' could not be read: {ReportText.Sentence(ex.Message)} {_consequence}",
                $"Remove it once no {Words.Unit} runs or waits on this machine.")
                ?? DispatchRecord.Empty;

        /// <summary>
        /// Writes <paramref name="record"/> beside the slots' record where it is not what <paramref name="kept"/> holds - only
        /// while the slots' record is held, so the two change as one - and refuses, naming it, where it cannot be written.
        /// </summary>
        public void Keep(DispatchRecord kept, DispatchRecord record)
        {
            if (kept.Units.SequenceEqual(record.Units) && kept.Tenants.SequenceEqual(record.Tenants))
            {
                return;
            }

            MachineWideFile.Written($"{_subject} '{QueuePath}'", _consequence, () =>
            {
                fileSystem.CreateDirectory(Path.GetDirectoryName(QueuePath)!);
                JsonStateFile.Write(fileSystem, QueuePath, record, CancellationToken.None);
            });
        }

        private static string ConsequenceOf(ClassWords words) => $"Until it can be, no {words.Unit} is admitted onto this machine.";
    }
}

/// <summary>A unit's place among those asking its machine for a slot of its class, given back - with any room it claimed - when disposed.</summary>
public sealed class SlotPlace : IDisposable
{
    private readonly MachineDispatchQueue _slots;

    internal SlotPlace(MachineDispatchQueue slots, SlotEntry entry, QueuedUnit unit, string? repository, AdmissionReading? workBegunBy = null)
    {
        _slots = slots;
        Entry = entry;
        Unit = unit;
        Repository = repository;
        WorkBegunBy = workBegunBy;
    }

    /// <summary>The class it asked.</summary>
    internal DispatchClassName Class { get; init; }

    /// <summary>The heavy leg whose work started its command (<see cref="HeavyLegTold"/>), which waits for it; <see langword="null"/> where none did.</summary>
    internal SlotEntry? Under { get; init; }

    /// <summary>What work the unit runs, as the history of its memory names it (<see cref="PeakName.Work"/>).</summary>
    internal string Work { get; init; } = string.Empty;

    /// <summary>What its memory is kept as, where it is one of several alike (<see cref="AdmissionRequest.CountedAs"/>); <see langword="null"/> where it is kept as its own.</summary>
    internal string? CountedAs { get; init; }

    /// <summary>What the record holds for the unit.</summary>
    public SlotEntry Entry { get; }

    /// <summary>What the queue keeps of the unit beside its entry, as it asked: holding nothing.</summary>
    public QueuedUnit Unit { get; }

    /// <summary>The repository its tree is of, as its main checkout is spelt on this machine; <see langword="null"/> where none was said.</summary>
    internal string? Repository { get; }

    /// <summary>
    /// The reading of the machine's rule its leg's work began by (<see cref="Runs.PlacedLeg.AdmittedBy"/>), where the place
    /// is a unit's of that work - an arm of a sweep: a look that cannot read the machine's settings file weighs it by the
    /// count the file declared then (<see cref="AdmissionReading.SettingsFile"/>), or by each entry's own where it declared
    /// none. <see langword="null"/> for a leg's own place, asked before its work, which such a file refuses.
    /// </summary>
    internal AdmissionReading? WorkBegunBy { get; }

    /// <summary>Whether the place was given back, after which it is never looked at, nor held, again.</summary>
    internal bool Left { get; private set; }

    /// <summary>Whether the leg claimed room on its machine, which is given back with the place.</summary>
    internal bool Claimed { get; set; }

    /// <summary>Gives the place back, its unit never having started. Calling it twice is not an error; the second call does nothing.</summary>
    public void Dispose() => GiveBack(held: null);

    /// <summary>
    /// Gives the place back once its unit's work has ended, <paramref name="held"/> after it was let start: kept for what
    /// the next unit of its name costs. Calling it twice is not an error; the second call does nothing.
    /// </summary>
    /// <param name="held">How long the unit held its slot, from when it was let start to when its work ended.</param>
    internal void Ran(TimeSpan held) => GiveBack(held);

    private void GiveBack(TimeSpan? held)
    {
        if (Left)
        {
            return;
        }

        Left = true;
        _slots.Leave(this, held);
    }
}
