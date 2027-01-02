using System.Globalization;
using System.Runtime.ExceptionServices;
using System.Text.Json.Serialization;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Legs;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Waiting;

namespace DssHarness.Core.Execution;

/// <summary>
/// How a unit's machine took it: how long it waited and, for a heavy leg, the memory in use when it was let start and the
/// room it claimed.
/// </summary>
/// <param name="Admitted">Whether it was let start; a leg that was not is <c>not-admitted</c>, and nothing of it ran.</param>
/// <param name="WaitedSeconds">How long it waited, for a slot, then for the memory, then for room for its build.</param>
/// <param name="MemoryPercent">
/// The memory in use it was let start at or, for a leg not let start while it held a slot, the reading it last took;
/// absent where it waited for a slot, or the memory was never read.
/// </param>
/// <param name="Memory">
/// The same reading as a line says it, with what it was counted from - and what the leg takes by its runs before, where
/// it was let start by that (<see cref="UnitPeaks"/>).
/// </param>
/// <param name="Unmeasured">
/// Why the memory in use could not be read, where it could not: a leg let start without it, having never read it in its
/// wait, or one not let start, having lost the count it had read.
/// </param>
/// <param name="Holders">
/// The legs that held the machine's slots, or claimed the room it needed, each as its line names it, where it was not
/// let start for want of either.
/// </param>
/// <param name="Record">The record of the machine's heavy legs it asked in: where to look at who holds and waits.</param>
/// <param name="Room">
/// The room it claimed as it was let start, as a line says it, or why that room could not be read; for a leg not let
/// start for want of room, the room it last read. Absent where its build needs nothing anyone said, and for a leg not let
/// start for any other reason.
/// </param>
/// <param name="Reclaimed">
/// What it removed of other trees' idle builds to make room as it waited for it, each time as its line said it
/// (<see cref="AdmissionRequest.MakeRoom"/>); absent where it removed nothing.
/// </param>
/// <remarks>Wherever it is read back - a ledger's line among them (<see cref="LedgerDocument"/>) - <paramref name="Admitted"/> and <paramref name="WaitedSeconds"/> must be there, as every release that wrote one wrote both; each other member is left out where it is null - <paramref name="Room"/> by every release before 0.6.6 too, and <paramref name="Reclaimed"/> by every one before 0.6.21 - and read as null.</remarks>
public sealed record AdmissionFact(
    [property: JsonRequired] bool Admitted,
    [property: JsonRequired] double WaitedSeconds,
    double? MemoryPercent = null,
    string? Memory = null,
    string? Unmeasured = null,
    IReadOnlyList<string>? Holders = null,
    string? Record = null,
    string? Room = null,
    IReadOnlyList<string>? Reclaimed = null)
{
    /// <summary>
    /// Whether it says anything a reader of a run of one leg needs: a wait of a minute or more, as one is told while it lasts
    /// (<see cref="ToldWait.Long"/>), a memory that could not be read, room made of other
    /// trees' builds, or that the leg was not let start - and not that a machine with room took it at once or within moments.
    /// </summary>
    [JsonIgnore]
    public bool IsNews => !Admitted || WaitedSeconds >= ToldWait.Long.TotalSeconds || Unmeasured is not null || Reclaimed is { Count: > 0 };

    /// <summary>
    /// The fact as an admitted leg's line says it, beside its detail: <c>admitted after 3m12s, memory 71.2% in use
    /// (commit 81 GiB of 113.7 GiB)</c>, or <c>admitted after 3m12s</c> for a unit of a class that takes a slot alone;
    /// <see langword="null"/> for a leg not let start, which says why as its detail.
    /// </summary>
    public string? Describe()
    {
        if (!Admitted)
        {
            return null;
        }

        var waited = WaitedSeconds < 1
            ? "at once"
            : $"after {LedgerReport.FormatDuration(TimeSpan.FromSeconds(WaitedSeconds))}";

        var room = Room is null ? string.Empty : $", and {Room}";
        var reclaimed = Reclaimed is null ? string.Empty : string.Concat(Reclaimed.Select(said => $"; it {said}"));

        return Memory is null && Unmeasured is null
            ? $"admitted {waited}"
            : Memory is not null
            ? $"admitted {waited}, memory {Memory}{room}{reclaimed}"
            : $"admitted {waited} without the memory in use, which could not be read: {Unmeasured}{room}{reclaimed}";
    }
}

/// <summary>What a heavy leg short of room made of it from other trees' idle builds on its machine.</summary>
/// <param name="Bytes">What was removed; nothing where no idle build could be.</param>
/// <param name="Said">What was done, or why nothing was, as the leg's line says it.</param>
public sealed record MadeRoom(long Bytes, string Said)
{
    /// <summary>
    /// Whether another leg was making room on that filesystem already, so this one removed nothing beside it: the room is to
    /// be read again once that one has made it, and nothing decided on the reading before.
    /// </summary>
    public bool Behind { get; init; }

    /// <summary>
    /// The place the walk could not see past that ended the making part way, raised by whoever asked for the room once it has
    /// said what went (<see cref="Said"/>); <see langword="null"/> where none did.
    /// </summary>
    public UntoldPathException? Untold { get; init; }
}

/// <summary>What asking a machine to take a heavy leg came to: its place there, held until disposed, or why it was not taken.</summary>
public sealed class Admission : IDisposable
{
    private readonly SlotPlace? _place;
    private readonly TimeProvider? _clock;
    private readonly long _takenAt;
    private Action? _givenBack;
    private Action<Exception>? _met;

    private Admission(SlotPlace? place, AdmissionFact fact, string? refusal, TimeProvider? clock, Action? givenBack = null)
    {
        _place = place;
        Fact = fact;
        Refusal = refusal;
        _clock = clock;
        _takenAt = clock?.GetTimestamp() ?? 0;
        _givenBack = givenBack;
    }

    /// <summary>What the leg's line says of it.</summary>
    public AdmissionFact Fact { get; }

    /// <summary>Why the leg was not let start, as its <c>not-admitted</c> line says it; <see langword="null"/> where it was.</summary>
    public string? Refusal { get; }

    /// <summary>
    /// A leg let start, holding its slot, and any room it claimed, until disposed: how long it holds them is measured on
    /// <paramref name="clock"/> from now, for what the next unit of its name costs - then <paramref name="givenBack"/>
    /// told, once.
    /// </summary>
    internal static Admission Taken(SlotPlace place, AdmissionFact fact, TimeProvider clock, Action? givenBack = null)
        => fact.Admitted ? new(place, fact, null, clock, givenBack) : throw new ArgumentException("A leg taken is one let start.", nameof(fact));

    /// <summary>A leg not let start, having given its place back.</summary>
    internal static Admission Refused(AdmissionFact fact, string refusal)
        => fact.Admitted ? throw new ArgumentException("A leg refused is one not let start.", nameof(fact)) : new(null, fact, refusal, null);

    /// <summary>
    /// A unit let start by the machine that dispatched its leg here, which holds its slot there - a heavy program of a leg in
    /// a WSL distribution of that machine - until this is disposed: then <paramref name="givenBack"/> is told, once, which
    /// says so to that machine.
    /// </summary>
    internal static Admission Lent(AdmissionFact fact, Action givenBack)
        => fact.Admitted ? new(null, fact, null, null, givenBack) : throw new ArgumentException("A unit lent a slot is one let start.", nameof(fact));

    /// <summary>
    /// Gives the leg's slot, and the room it claimed, back, once its work has ended, keeping how long it held them for what
    /// the next unit of its name costs (<see cref="UnitDurations"/>) - then tells its caller its admission has ended, once,
    /// whatever giving them back raised.
    /// </summary>
    public void Dispose() => GiveBack(() => _place?.Ran(_clock!.GetElapsedTime(_takenAt)));

    /// <summary>
    /// Gives the slot back with its unit's work never started, which says nothing of what the next unit of its name costs -
    /// then tells its caller its admission has ended, once, whatever giving it back raised.
    /// </summary>
    internal void GiveBackUnused() => GiveBack(() => _place?.Dispose());

    /// <summary>
    /// Has what giving this slot back raises told to <paramref name="met"/> before it is raised as it came: how the keeper
    /// of the asks that handed it out keeps a place met giving it back as it keeps one an ask met
    /// (<see cref="UnansweredSlots"/>), wherever it is given back - by the typed command or the phase that held it, or a
    /// unit of a leg's work.
    /// </summary>
    /// <param name="met">Told what giving the slot back raised, once, before it is raised.</param>
    internal Admission Telling(Action<Exception> met)
    {
        ArgumentNullException.ThrowIfNull(met);

        _met = met;
        return this;
    }

    /// <summary>The slots its leg is recorded in, what it was expected to take of the memory, and how long that must rest to be shown; null where it is not counted.</summary>
    private (MachineDispatchQueue Slots, PeakWeight? Expected, TimeSpan? SettleLeast)? _expecting;

    /// <summary>Has the leg taken be one expected to take <paramref name="expected"/> of the memory: what it does take is kept by <paramref name="slots"/> (<see cref="Counted"/>), where it is counted: where <paramref name="settleLeast"/> is given.</summary>
    internal Admission Expecting(PeakWeight? expected, TimeSpan? settleLeast, MachineDispatchQueue slots)
    {
        _expecting = (slots, expected, settleLeast);
        return this;
    }

    /// <summary>
    /// Tells what the calling operation starts from here until the answer is disposed that it runs within this leg
    /// (<see cref="LegAdmission.HeavyLegVariable"/>), so a command of this tool among it never waits for the leg, which waits for
    /// it. <see langword="null"/> where the leg holds no slot of its own.
    /// </summary>
    internal IDisposable? Tells()
        => _expecting is { } expecting && _place is { } place
            ? ChildrenTold.Enter(LegAdmission.HeavyLegVariable, HeavyLegTold.Of(expecting.Slots.Location, place.Entry))
            : null;

    /// <summary>
    /// Counts the memory the leg's processes take, from here until the answer is disposed: those the calling operation starts,
    /// on this machine. What of it was claimed as the leg was let start is given up as it is taken, so the machine's reading
    /// and the claim never count it twice, and the most it took is kept for its next run. Null where the leg holds no slot of
    /// its own, or is not to be counted (<see cref="AdmissionRequest.MemoryCounted"/>).
    /// </summary>
    /// <param name="hears">Whether another machine's process runs the leg's work, and tells this one what it takes (<see cref="CountedLeg.Hears"/>).</param>
    internal CountedLeg? Counted(bool hears = false)
        => _expecting is { SettleLeast: { } settleLeast } expecting && _place is { } place ? new CountedLeg(expecting.Slots, place, expecting.Expected, settleLeast, hears) : null;

    /// <summary>
    /// Gives the slot back by <paramref name="giveBack"/>, then tells its caller its admission has ended, once, whatever giving
    /// it back raised: what it raised told to whoever handed the slot out (<see cref="Telling"/>), then raised as it came.
    /// </summary>
    private void GiveBack(Action giveBack)
    {
        try
        {
            EachPart.Done(giveBack, TellGivenBack);
        }
        catch (Exception ex)
        {
            Interlocked.Exchange(ref _met, null)?.Invoke(ex);
            throw;
        }
    }

    private void TellGivenBack() => Interlocked.Exchange(ref _givenBack, null)?.Invoke();
}

/// <summary>A unit asking its machine to take it: a heavy leg, or a unit of one's work.</summary>
/// <param name="Rule">What the machine admits units by, as the command's configuration declares it.</param>
/// <param name="RunId">
/// The run the leg is part of - for a leg on an ssh host, the run of the machine that dispatched it - which its slot's
/// entry records: a wait with only legs of that run ahead of it - holding slots, or in line first - does not count
/// against the machine's limit.
/// </param>
/// <param name="Command">The command running it.</param>
/// <param name="Leg">The leg, or a unit of its work, named <c>&lt;leg&gt;/&lt;unit&gt;</c>.</param>
/// <param name="Host">The host its tree is on, as the command line names it.</param>
/// <param name="Tree">The tree it works in, on that host.</param>
/// <param name="Variant">Its build variant, where it has one.</param>
/// <param name="Progress">Says what the leg is doing now, under its own name.</param>
/// <param name="Room">
/// What its build needs of the machine's room, where something says; <see langword="null"/> where nothing does, or where
/// its build needs nothing more than its directory holds.
/// </param>
/// <param name="Priority">The run's priority, as its workflow declared it; 1 where none was declared.</param>
/// <param name="Repository">
/// The repository the leg's tree is of, as its main checkout - or the copy of it a host keeps - is spelt on this machine
/// (<see cref="Repository.IHarnessContextLoader.RepositoryOfAsync"/>): the tenant the dispatch queue charges it to, every
/// worktree, leg copy and host copy of one repository alike, and the history its cost is read from. <see langword="null"/>
/// where none is said, and the leg is charged to the tenant <see cref="MachineDispatchQueue.LocalTenant"/> alone.
/// </param>
public sealed record AdmissionRequest(
    AdmissionRule Rule,
    string RunId,
    string Command,
    string Leg,
    string Host,
    string Tree,
    string? Variant,
    Action<string> Progress,
    RoomNeed? Room = null,
    int Priority = DispatchOrder.LeastPriority,
    string? Repository = null)
{
    /// <summary>
    /// The class of the machine's queue it asks. A unit of the process class takes a slot there and nothing more: it is part
    /// of a leg whose heavy slot was taken by the machine's memory and room. Where it would run beside another of its leg's,
    /// the memory is weighed for it before it asks (<see cref="UnitMemory"/>), never while it holds its slot.
    /// </summary>
    public DispatchClassName Class { get; init; } = DispatchClassName.Heavy;

    /// <summary>
    /// Whether it waits for a slot. One that does not is refused by the first look that finds it none, without having
    /// waited: asked for beside a slot its caller holds already, which would else be held while it waited for the next.
    /// </summary>
    public bool Waits { get; init; } = true;

    /// <summary>
    /// Whether it waits for the memory of each leg let start before it to show, so two legs let start together do not both
    /// start on one reading. A unit of a leg its machine already took once - an arm of a sweep after the sweep's first -
    /// starts on one reading: the starts it would wait out are its own sweep's, and a settle for each would hold back every
    /// arm. One known to take what does not fit beside what was let start waits for that all the same, and for one about to start before it; and it waits behind a leg held back for the memory it takes itself (<see cref="LegStart.Held"/>).
    /// </summary>
    public bool Settle { get; init; } = true;

    /// <summary>
    /// Whether what it takes of the memory is counted as it runs (<see cref="Admission.Counted"/>). One that is not - a leg of a WSL distribution
    /// that cannot read it (<see cref="Hosts.HostReport.MemoryUnread"/>), or a unit of a leg's work that is counted with its leg - is never weighed by a guess: nothing would ever correct it, so each leg after it waits for its start to show, as before any run is kept.
    /// </summary>
    public bool MemoryCounted { get; init; }

    /// <summary>
    /// What its memory is kept as, where it is one of several alike of one run - an arm of a sweep: each is weighed by what any of them took. It is weighed by no guess before
    /// one of them ended, for its repository's largest leg would hold every arm back. <see langword="null"/> where it is kept as its own.
    /// </summary>
    public string? CountedAs { get; init; }

    /// <summary>What work it runs, where its command does not say it: what names the history of its memory (<see cref="PeakName.Work"/>).</summary>
    public string? Work { get; init; }

    /// <summary>
    /// How long the leg waited in its asks before this one, which this one goes on from and adds to; <see langword="null"/>
    /// for a leg that asks once.
    /// </summary>
    public AdmissionWaited? Waited { get; init; }

    /// <summary>
    /// Whether, let start without a wait, it says so (<c>admitted at once</c>): false for a heavy program its leg or an agent
    /// runs whole, which asks once for each, where a line for each that waited for nothing says nothing. One that waited
    /// says how long either way.
    /// </summary>
    public bool SaysAdmittedAtOnce { get; init; } = true;

    /// <summary>
    /// Why the unit is heavy, where what its program runs does not show it (<see cref="Runs.UnitAdmission.Why"/>, as
    /// <see cref="CommandsRun.Why"/> names each cause): said after each line its admission says - a wait, an
    /// admission after one - and after its refusal, the one place each is spelt (<see cref="Said"/>); an admission at once
    /// that says no line (<see cref="SaysAdmittedAtOnce"/>) says none of it either, nothing having waited.
    /// <see langword="null"/> where nothing says why.
    /// </summary>
    public string? Why { get; init; }

    /// <summary>
    /// The reading of its machine's rule the leg's work began by (<see cref="Runs.PlacedLeg.AdmittedBy"/>), where what asks
    /// is a unit of that work - an arm of a sweep: a look at the slots that cannot read the machine's settings file weighs
    /// the unit by the count that reading's file declared, rather than end a leg that has run with a configuration's error
    /// (<see cref="SlotPlace.WorkBegunBy"/>). <see langword="null"/> for a leg's own admission, before its work, which such a
    /// file refuses.
    /// </summary>
    public AdmissionReading? WorkBegunBy { get; init; }

    /// <summary>
    /// Drops what this machine counts as in use and could have back at once - the page cache of WSL's virtual machine - as
    /// the leg is about to wait on the memory: at most once a minute in the process, whichever leg is about to wait, the
    /// memory then read again once what the drop gives back has reached this machine's count. <see langword="null"/> where
    /// nothing is dropped for it.
    /// </summary>
    public Func<CancellationToken, Task<PageCacheDrop?>>? DropPageCache { get; init; }

    /// <summary>
    /// Makes room for the leg, where its machine says so (<see cref="Configuration.AdmissionSettings.ReclaimIdleBuilds"/>),
    /// from other trees' idle builds on the filesystem whose room it read short - given what that filesystem lacks of its
    /// need and that room - before it waits for room, at each look that finds the disk itself short: what was made, or
    /// <see langword="null"/> where no tree keeps a build there. Never for the room the other admitted legs claim: what their
    /// builds have still to write is not known, and their claims end with their work, so removing for them would remove
    /// what their builds already fill a second time. <see langword="null"/> where nothing is made for it.
    /// </summary>
    public Func<long, DiskSpace, CancellationToken, Task<MadeRoom?>>? MakeRoom { get; init; }

    /// <summary>
    /// Told each stage of the leg's admission as it is reached (<see cref="AdmissionTold"/>): what holds it back as each
    /// wait on a cause begins - the machine's queue, its memory, its room - then <see cref="AdmissionStage.Taken"/> as it
    /// is let start, and <see cref="AdmissionStage.Ended"/> once its admission ends - the slot it was let start in given
    /// back, or the leg refused or stopped while it waited: what its caller's measure counts the machine's wait by,
    /// beside <see cref="Progress"/>'s words. A wait on the machine's queue is told again as who stands ahead there
    /// changes (<see cref="QueueAhead"/>); <see langword="null"/> where nothing is told.
    /// </summary>
    public Action<AdmissionTold>? Told { get; init; }

    /// <summary>
    /// Says what was done while it waits, or came of it - a cache dropped, room made, that it was let start - which is no word
    /// of what it waits for; <see cref="Progress"/> says it where none is given.
    /// </summary>
    public Action<string>? Did { get; init; }

    /// <summary>
    /// <paramref name="said"/> - a line of the unit's admission, or its refusal - as it is said: with why the unit is heavy
    /// after it, where something says (<see cref="Why"/>).
    /// </summary>
    /// <param name="said">The line, or the refusal.</param>
    internal string Said(string said) => Why is { } why ? $"{said}; {why}" : said;
}

/// <summary>A stage of a heavy leg's admission onto its machine, as its caller is told it (<see cref="AdmissionRequest.Told"/>).</summary>
public enum AdmissionStage
{
    /// <summary>It waits for one of the machine's heavy-leg slots, in the machine's fair order.</summary>
    Queue,

    /// <summary>It waits for the machine's memory in use to fall below its limit, or to be read again.</summary>
    Memory,

    /// <summary>It waits for the room its build needs on the machine's disk.</summary>
    Room,

    /// <summary>
    /// It waits for a lock another run holds, of the tree or the build directory it works in: no question of its machine's,
    /// and no slot held meanwhile.
    /// </summary>
    Lock,

    /// <summary>It was let start, and holds its slot until its work ends.</summary>
    Taken,

    /// <summary>Its admission ended: the slot it was let start in given back, or it was refused or stopped as it waited.</summary>
    Ended,
}

/// <summary>
/// What a heavy leg's admission reached, as its caller is told it (<see cref="AdmissionRequest.Told"/>): the stage, and -
/// where the stage is the machine's queue - who stands ahead there, so a wait behind another repository's units says
/// whose they were.
/// </summary>
/// <param name="Stage">The stage reached.</param>
/// <param name="Ahead">
/// The class of the queue waited on and each tenant ahead in it, as the wait began and as the standing changes; left out
/// on every other stage, and by the start and the end.
/// </param>
public sealed record AdmissionTold(AdmissionStage Stage, QueueAhead? Ahead = null);

/// <summary>
/// Admits a heavy leg onto its machine before its work starts: first one of the machine's heavy-leg slots, as its dispatch
/// queue grants them in its fair order (<see cref="MachineDispatchQueue"/>), then the memory in use below the machine's limit - read once what every leg
/// let start before it takes shows in it: a settle after that start, or as that leg ends, so two legs taking their slots
/// together do not both start on one reading, and none waits for a leg that waits itself - and then, where its build's need is
/// known, the room that need takes, beside what every other admitted leg there claims. A leg that waits longer than the
/// machine allows is not let start, and its line names what held the slots, the memory in use it waited on, or the room
/// and who claimed it. A wait with only legs of its own run ahead of it - its command's other legs, asked for at once,
/// holding slots or in line first - does not count: it is certain to end, and is said to be its own. A wait with another
/// command's leg in line ahead counts, though only its own run's legs hold the slots: that leg takes the next slot given
/// back, for as long as its own command keeps it. Under a process slot (<see cref="UnderAProcessSlot"/>) that certain
/// wait is the only one there is, and the memory and the room are decided as they are first read. A leg about to wait on
/// the memory has what this machine could have back at once given back first, where its request says how - WSL's page
/// cache (<see cref="AdmissionRequest.DropPageCache"/>) - and reads the memory again once it has come back. A unit of the
/// process class (<see cref="AdmissionRequest.Class"/>) waits in its own line by the same rules, for a slot alone.
/// </summary>
/// <remarks>
/// Asked by the DssHarness process on the machine the leg's work runs on - for a WSL leg, the one that dispatched it -
/// which outlives that work: its slot, and the room it claimed, are given back when the work ends and, should the
/// process end first, are reclaimed by the next leg that looks at them. Waited with the monotonic clock, never the time
/// of day, which a host this serves steps by 25 seconds every few seconds.
/// </remarks>
/// <param name="slots">The machine's dispatch queue, whose heavy-leg slots it grants.</param>
/// <param name="gauge">Reads the memory in use.</param>
/// <param name="clock">Measures the wait, and how long a leg taken holds its slot.</param>
/// <param name="wait">Waits as long as it is given; production waits on <paramref name="clock"/>.</param>
/// <param name="environment">What an environment variable of this process holds; the system's own answer where none is given.</param>
public sealed class LegAdmission(
    MachineDispatchQueue slots,
    IMemoryGauge gauge,
    TimeProvider clock,
    Func<TimeSpan, CancellationToken, Task> wait,
    Func<string, string?>? environment = null)
{
    /// <summary>
    /// The environment variable the processes of a unit that holds a process slot are given: the record that slot is in,
    /// which tells a command of this tool one of them starts that it runs under the slot (<see cref="UnderAProcessSlot"/>).
    /// </summary>
    public const string ProcessSlotVariable = "DSSHARNESS_PROCESS_SLOT";

    /// <summary>
    /// <paramref name="environment"/> with the record of the process slot its processes run under
    /// (<see cref="ProcessSlotVariable"/>): what a process holding a slot is started with - a shard's and a heavy program's
    /// alike - so a command of this tool it starts runs under that slot (<see cref="UnderAProcessSlot"/>). The harness's own,
    /// set over <paramref name="environment"/> as its last layer (<see cref="PhaseEnvironment.WithOwn"/>): spelt as this tool
    /// reads it, over one the environment holds in another case.
    /// </summary>
    /// <param name="environment">The environment it would start with.</param>
    /// <param name="record">The record its slot is in.</param>
    public static IReadOnlyDictionary<string, string?> UnderSlot(IReadOnlyDictionary<string, string?> environment, string record)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentException.ThrowIfNullOrEmpty(record);

        return PhaseEnvironment.WithOwn(environment, new KeyValuePair<string, string?>(ProcessSlotVariable, record));
    }

    /// <summary>
    /// The longest a leg's wait goes without saying where it stands: said again, as it reads now, once this long has
    /// passed since its last line. A wait that says nothing for long reads as a hang - measured, a leg's one line of a
    /// 39-minute wait for the memory reached its reader with its admission, through a pipe that passed each line on only
    /// once the next came. No wait before a look runs past it: a machine's poll may be an hour, so it is cut at
    /// when the next line is due.
    /// </summary>
    public static readonly TimeSpan SaidAgainEvery = Waits.SaidEvery;

    /// <summary>
    /// How often a leg that waits for another to end, or in line for a slot, looks whether it did: what it reads is a file or
    /// two of this machine's, and a leg of a few seconds waited out a poll of thirty for a slot given back in the first.
    /// </summary>
    public static readonly TimeSpan LooksEvery = TimeSpan.FromSeconds(1);

    /// <summary>
    /// The least time between two drops of WSL's page cache for legs about to wait on the memory, whichever leg of this
    /// process asks: a drop takes the cache every build in the virtual machine reads from, and what it gives back takes
    /// most of a minute to reach this machine's count (<see cref="PageCacheDrop.HandedBackWithin"/>).
    /// </summary>
    public static readonly TimeSpan DropsAtMostEvery = TimeSpan.FromMinutes(1);

    private readonly MachineDispatchQueue _slots = slots;
    private readonly IMemoryGauge _gauge = gauge;

    /// <summary>The machine's heavy-leg records it admits by: what a leg making room on the machine is held to one at a time by.</summary>
    internal MachineDispatchQueue Records => _slots;
    private readonly TimeProvider _clock = clock;
    private readonly Func<TimeSpan, CancellationToken, Task> _wait = wait;
    private readonly Func<string, string?> _environment = environment ?? Environment.GetEnvironmentVariable;

    /// <summary>
    /// Whether this process runs under a process slot of this machine's queue, which what started it holds until it ends -
    /// the record it was given is this queue's own (<see cref="ProcessSlotVariable"/>). Nothing under a slot waits for
    /// what another command holds - a slot of either class, memory, room - for that command could be waiting for the slot
    /// it is under: its own shards run under that slot, one at a time, and ask for none. Its heavy legs wait for each other
    /// alone, which are certain to end, and only while no other command's leg is served before them
    /// (<see cref="ItsOwnGiveItASlot"/>); the memory and the room are decided as they are first read, and what does not fit
    /// then is not admitted (<see cref="AdmitAsync"/>).
    /// </summary>
    /// <exception cref="Results.HarnessException">This process was given a record, and the machine's own could not be named.</exception>
    public bool UnderAProcessSlot
        => _environment(ProcessSlotVariable) is { Length: > 0 } record
            && string.Equals(record, _slots.LocationOf(DispatchClassName.Process), StringComparison.Ordinal);

    // When WSL's page cache was last dropped for a leg about to wait, by this process: guarded, legs waiting together ask
    // together.
    private readonly Lock _dropping = new();
    private long? _droppedAt;

    /// <summary>
    /// The variable that tells what a heavy leg's work starts which leg it runs within (<see cref="HeavyLegTold"/>): a command of
    /// this tool among it runs its heavy legs one at a time under that leg's slot, whose holder waits for it, and each waits for
    /// nothing else of the machine (<see cref="SlotStanding.Lender"/>).
    /// </summary>
    public const string HeavyLegVariable = "DSSHARNESS_HEAVY_LEG";

    /// <summary>The heavy leg of this machine's queue this process runs within; <see langword="null"/> where it runs within none.</summary>
    private HeavyLegTold? Within
        => HeavyLegTold.Read(_environment(HeavyLegVariable)) is { } told && string.Equals(told.Record, _slots.Location, StringComparison.Ordinal) ? told : null;

    /// <summary>What production admits by: waits on the system's clock.</summary>
    /// <param name="slots">The machine's dispatch queue, whose heavy-leg slots it grants.</param>
    /// <param name="gauge">Reads the memory in use.</param>
    public LegAdmission(MachineDispatchQueue slots, IMemoryGauge gauge)
        : this(
            slots,
            gauge,
            TimeProvider.System,
            (delay, token) => Task.Delay(delay, TimeProvider.System, token))
    {
    }

    /// <summary>
    /// Waits until the machine takes the leg - a slot, then the memory, then room for its build where its need is known -
    /// or until it has waited as long as the machine allows. A leg taken holds its slot, and the room it claimed, until
    /// the answer is disposed; one not taken has given its place back. Under a process slot it waits for a slot of its own
    /// command's, and for nothing else (<see cref="UnderAProcessSlot"/>).
    /// </summary>
    /// <param name="request">The leg, and what its machine admits by.</param>
    /// <param name="cancellationToken">Stops the wait, giving the leg's place back.</param>
    /// <exception cref="Results.HarnessException">
    /// The machine's record of its slots, or of the room its heavy legs claim, could not be named, read or written; or, for a
    /// leg's own admission, its settings file could not be read (<see cref="AdmissionRequest.WorkBegunBy"/>).
    /// </exception>
    public async Task<Admission> AdmitAsync(AdmissionRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var rule = request.Rule;
        var asked = _clock.GetTimestamp();

        // Counted from the leg's first ask, where this is not it: what it waited then is part of what it says and may wait.
        var started = request.Waited is { } earlier ? asked - (long)(earlier.Whole.TotalSeconds * _clock.TimestampFrequency) : asked;
        var under = UnderAProcessSlot;

        // The queue's own account of the leg beside its entry: its tenant and its history - its repository's - its run's
        // priority, and the aging bound its rule declares.
        var place = _slots.Ask(
            request.RunId,
            request.Command,
            request.Leg,
            request.Host,
            request.Tree,
            request.Variant,
            request.Class == DispatchClassName.Heavy ? rule.HeavyLegs : rule.ProcessesAtOnce,
            request.WorkBegunBy,
            request.Repository,
            request.Priority,
            rule.AgeAfter,
            @class: request.Class,
            under: request.Class == DispatchClassName.Heavy ? Within : null,
            work: request.Work,
            countedAs: request.CountedAs);

        // The room as this wait last read it, the legs claiming it as a line last named them, and whether it stopped being
        // readable since.
        RoomStanding? lastRoom = null;
        IReadOnlyList<SlotEntry>? roomSaid = null;
        var roomLost = false;

        // What the wait removed of other trees' idle builds, each time as its line said it, and what making room last said:
        // the same each look would say nothing new.
        var reclaimed = new List<string>();
        string? madeSaid = null;

        // When the wait last said where it stands: once SaidAgainEvery has passed since, it says so again, as it reads now.
        var saidAt = asked;

        // What of the wait does not count against the machine's limit: the time the leg spent waiting only behind legs of
        // its own command - a WSL leg behind its command's Windows legs, asked for together - which is certain to end,
        // and is never a reason to turn it away. Counted from each look that found it so to the next look.
        var excused = request.Waited?.Excused ?? TimeSpan.Zero;
        long? ownSince = null;

        // What the leg is expected to take of the memory by its runs before, read once as it first holds its slot; null
        // where none is kept.
        PeakWeight? takes = null;
        var weighed = false;

        // The machine's record as the last look began to read it (MachineDispatchQueue.RecordOf).
        string? lookedOf = null;

        // Whether it has waited for a slot, which under a process slot is all it ever waits for.
        var waited = false;

        // What the wait holds the leg back for now, as its caller was last told (AdmissionRequest.Told).
        AdmissionStage? holding = null;
        QueueAhead? holdingOver = null;

        try
        {
            IReadOnlyList<SlotEntry>? heldBy = null;
            bool? ownSaid = null;
            MemoryReading? last = null;
            var waitingForMemory = false;
            var readingLost = false;
            var settled = false;
            var everBelow = false;

            // Whether it waits for starts it stands behind, and those as a line last named them; what it first saw of each, by
            // this process's own count of time, for a start is dated by the time of day, which a machine steps; and the legs
            // that held a slot as it came to stand and whose starts nothing tells, their record removed: those after them
            // are behind this one.
            var settling = false;
            IReadOnlyList<LegStart>? behindSaid = null;
            var seen = new Dictionary<LegStart, (long At, TimeSpan Left)>();
            HashSet<SlotEntry>? untold = null;
            var stands = false;

            // Whether it is held back for the memory it takes itself, and so keeps its number: none that comes later passes it.
            var heldBack = false;

            // The legs whose memory, claimed or taken, kept it from starting, as a line last named them.
            IReadOnlyList<SlotEntry>? besideSaid = null;

            // A drop of WSL's page cache this wait made, with the memory as read before it, until the memory read again says
            // what came back; and why a drop could not be made, as the wait last said it.
            (MemoryReading Before, PageCacheDrop Drop, long At)? dropped = null;
            string? notDropped = null;

            // Said before it waits: were it within a leg after all, it would wait for the leg that waits for it.
            if (request.Class == DispatchClassName.Heavy && HeavyLegTold.Unread(_environment(HeavyLegVariable)))
            {
                Did($"runs within no leg: what {HeavyLegVariable} holds is nothing this tool wrote, so it waits as any other");
            }

            while (true)
            {
                // Looked at every time round, the memory's wait included: a leg whose place went - its record removed
                // by hand - is back in line, and waits its turn again rather than starting on a slot it no longer holds.
                lookedOf = _slots.RecordOf(request.Class);
                var standing = _slots.Look(place);
                var lookedAt = _clock.GetTimestamp();

                if (ownSince is { } since)
                {
                    excused += _clock.GetElapsedTime(since, lookedAt);
                }

                // Under a process slot, the leg whose shard started this command holds a heavy slot all along: what counts is
                // that its own command's legs give it one.
                var behindItsOwn = standing.Ahead > 0 && standing.InLineAhead.All(entry => entry.RunId == request.RunId);
                var own = !standing.Holding && (under && standing.Lender is null ? ItsOwnGiveItASlot(standing, request.RunId) : behindItsOwn);
                ownSince = own ? lookedAt : null;

                if (!standing.Holding && (!request.Waits || (under && !own && standing.Lender is null)))
                {
                    return Refuse(
                        request,
                        place,
                        reclaimed,
                        started,
                        null,
                        standing,
                        $"not admitted {(waited ? $"after {Counted()} waiting" : "without a wait")} for {Slots(standing, request.Class)}, held by {Holders(standing)}{UnderASlot()}");
                }

                if (!standing.Holding)
                {
                    Holds(AdmissionStage.Queue, standing.TenantsAhead);
                    var whose = own
                        ? $", {(behindItsOwn ? "each its own command's" : "and it waits for its own command's alone")}, which does not count against the {LedgerReport.SaidDuration(rule.MaxWait)} it may wait"
                        : string.Empty;

                    if (heldBy is null || !heldBy.SequenceEqual(standing.Holders) || ownSaid != own)
                    {
                        Say($"waits for {Slots(standing, request.Class)} as tenant '{place.Unit.Tenant}', {Ahead(standing, request.Class)} ahead{whose}; held by {Holders(standing)}");
                        (heldBy, ownSaid) = (standing.Holders, own);
                    }
                    else if (Due())
                    {
                        Say($"still waits for {Slots(standing, request.Class)}{After()}, {Ahead(standing, request.Class)} ahead{whose}; held by {Holders(standing)}");
                    }

                    waitingForMemory = false;
                    StandBack();

                    // Never for a wait its own command's legs alone hold it to: they give their slots back as their work ends.
                    if (!own && Remaining() <= TimeSpan.Zero)
                    {
                        return Refuse(
                            request,
                            place,
                            reclaimed,
                            started,
                            null,
                            standing,
                            $"not admitted after {Counted()} waiting for {Slots(standing, request.Class)}, held by {Holders(standing)}; "
                            + $"the machine's {(request.Class == DispatchClassName.Heavy ? "heavy legs" : "process units")} are recorded in '{_slots.LocationOf(request.Class)}'");
                    }

                    waited = true;
                    await PauseInLineAsync(own).ConfigureAwait(false);
                    continue;
                }

                if (request.Class == DispatchClassName.Process)
                {
                    return LegAdmission.Take(request, place, new AdmissionFact(true, Seconds(started), Record: _slots.LocationOf(request.Class)), _clock);
                }

                (heldBy, ownSaid) = (null, null);

                if (!weighed)
                {
                    weighed = true;
                    takes = _slots.ExpectedOf(place) is { } weight && (!weight.Guess || (request.MemoryCounted && request.CountedAs is null)) ? weight : null;
                }

                // Under the slot of the leg it runs within, which was let start with what it starts in what it takes: it waits
                // for nothing more of the machine - no memory, room or start - for whatever it waited for could wait for that
                // leg, which waits for it. The room it needs is claimed all the same, for the legs that do wait for room.
                if (standing.Lender is not null)
                {
                    var (now, unread) = _gauge.Read();
                    var room = request.Room is { } needs ? RoomOf(needs, _slots.Claim(place, needs, takeUnread: true, whatever: true)) : null;

                    return Started(new AdmissionFact(true, Seconds(started), now?.Rounded, now?.Describe(), now is null ? unread ?? "it gave no reading" : null, Record: _slots.Location) { Room = room });
                }

                // Still behind a start its last look found: the memory is read again once that shows, never at each look.
                if (settling)
                {
                    if (Settling(standing) is { Count: > 0 } still)
                    {
                        if (Remaining() <= TimeSpan.Zero)
                        {
                            return Passed(still, last);
                        }

                        await SettleAsync(still, null).ConfigureAwait(false);
                        continue;
                    }

                    (settling, settled) = (false, true);
                }

                // What each leg let start is still to take, read before the memory is: one that takes some of it between the two
                // is counted twice for one look, and never not at all.
                var claims = under
                    ? []
                    : _slots.LetStart(place).ToDictionary(start => start.Holder);

                var (reading, unmeasured) = _gauge.Read();

                if (reading is null)
                {
                    var why = unmeasured ?? "it gave no reading";

                    if (last is null)
                    {
                        // Never read in this wait: let start without it - on its slot, and its room where its build's need
                        // is known, for which it may still wait - and said on its line, as a leg placed where its room could
                        // not be measured is. Refused instead, a machine whose count cannot be read would never take a heavy
                        // leg.
                        if (await TakeWithRoomAsync(new AdmissionFact(true, Seconds(started), Unmeasured: why, Record: _slots.Location), null).ConfigureAwait(false) is { } taken)
                        {
                            return taken;
                        }

                        // Waited for room: the memory is read, and what was let start waited for, again before the leg starts.
                        StandBack();
                        await PauseAsync().ConfigureAwait(false);
                        continue;
                    }

                    // Read before in this wait and not now: nothing is decided on a reading this old - one above the limit
                    // would otherwise let the leg start the moment the count failed once - so it is read again next time.
                    Holds(AdmissionStage.Memory);

                    if (!readingLost)
                    {
                        Say($"holds a heavy-leg slot, and could not read the memory in use again: {ReportText.Clause(why)}; it last read {last.Describe()}");
                        readingLost = true;
                    }
                    else if (Due())
                    {
                        Say($"holds a heavy-leg slot, and still could not read the memory in use again{After()}: {ReportText.Clause(why)}; it last read {last.Describe()}");
                    }

                    if (Remaining() <= TimeSpan.Zero)
                    {
                        return Refuse(
                            request,
                            place,
                            reclaimed,
                            started,
                            last,
                            null,
                            $"not admitted after {Counted()}: it held a heavy-leg slot, and the memory in use, last read as "
                            + $"{last.Describe()}, could not be read again: {why}",
                            why);
                    }

                    await PauseAsync().ConfigureAwait(false);
                    continue;
                }

                (last, readingLost) = (reading, false);

                if (dropped is { } pending)
                {
                    Did($"{pending.Drop.Said}, and {Waited(pending.At)} later the memory read {reading.Describe()}, from {pending.Before.Describe()}");
                    dropped = null;
                }

                // Decided on the share a line gives, so a leg is never let start at a reading its own line would show at
                // the limit.
                if (reading.Rounded < rule.MaxMemoryPercent)
                {
                    everBelow = true;

                    // Read before what was let start just before it can show in a reading: waited for, then read again.
                    if (!settled && Settling(standing) is { Count: > 0 } behind)
                    {
                        if (Remaining() <= TimeSpan.Zero)
                        {
                            return Passed(behind, reading);
                        }

                        await SettleAsync(behind, reading).ConfigureAwait(false);
                        continue;
                    }

                    if (!under && (request.Settle || takes is not null) && Beside(reading, claims) is { } beside)
                    {
                        // The others' claims, or its own memory beside theirs, would pass the limit though the reading does not
                        // yet: looked at again as a leg ends, or once a poll has passed, for the reading takes the place of a
                        // claim as it comes to show it. It keeps its number: a leg that comes later, however small, would
                        // else start past it, and the next past it again.
                        if (!heldBack)
                        {
                            _slots.HoldBack(place);
                            heldBack = true;
                        }

                        Holds(AdmissionStage.Memory);
                        waitingForMemory = false;

                        if (besideSaid is null || !besideSaid.SequenceEqual(beside.Legs))
                        {
                            Say($"holds a heavy-leg slot, and waits for the memory: {beside.Said}");
                            besideSaid = beside.Legs;
                        }
                        else if (Due())
                        {
                            Say($"holds a heavy-leg slot, and still waits for the memory{After()}: {beside.Said}");
                        }

                        if (Remaining() <= TimeSpan.Zero)
                        {
                            return Refuse(request, place, reclaimed, started, reading, null, $"not admitted after {Counted()}: it held a heavy-leg slot, and the memory was short: {beside.Said}");
                        }

                        await PauseInLineAsync(own: false).ConfigureAwait(false);
                        continue;
                    }

                    var memory = takes is { } most ? $"{reading.Describe()}, and it takes ~{DiskSpace.Size(most.Bytes)} {most.Said}" : reading.Describe();

                    if (await TakeWithRoomAsync(new AdmissionFact(true, Seconds(started), reading.Rounded, memory, Record: _slots.Location), reading).ConfigureAwait(false) is { } taken)
                    {
                        return taken;
                    }

                    // Waited for room: another leg may have started meanwhile, so what did is waited for again before this
                    // one starts on a reading; it stands in no other leg's way until then.
                    StandBack();
                    await PauseAsync().ConfigureAwait(false);
                    continue;
                }

                if (under)
                {
                    return Refuse(
                        request,
                        place,
                        reclaimed,
                        started,
                        reading,
                        null,
                        $"not admitted {PassedFor()}: it held a heavy-leg slot, and the memory {reading.Describe()} was not below {Limit(rule)}{UnderASlot()}");
                }

                // One held back for its own memory keeps its number while the reading is above the limit too: small legs that
                // come and go carry it over and under.
                if (!heldBack)
                {
                    StandBack();
                }

                Holds(AdmissionStage.Memory);
                besideSaid = null;

                if (!waitingForMemory)
                {
                    Say($"holds a heavy-leg slot, and waits for the memory {reading.Describe()} to fall below {Limit(rule)}");
                    waitingForMemory = true;
                }
                else if (Due())
                {
                    Say($"holds a heavy-leg slot, and still waits for the memory {reading.Describe()} to fall below {Limit(rule)}{After()}");
                }

                if (Remaining() <= TimeSpan.Zero)
                {
                    return Refuse(
                        request,
                        place,
                        reclaimed,
                        started,
                        reading,
                        null,
                        everBelow
                            ? $"not admitted after {Counted()}: it held a heavy-leg slot, and the memory fell below {Limit(rule)} "
                                + $"only to rise above it again before the leg could start; it last read {reading.Describe()}"
                            : $"not admitted after {Counted()}: it held a heavy-leg slot, and the memory {reading.Describe()} "
                                + $"never fell below {Limit(rule)}");
                }

                // About to wait on the memory: what this machine counts as in use and could have back - WSL's page cache - is
                // dropped first, at most once a minute whichever leg asks, and the memory read again, in place of the poll,
                // once what the drop gives back has reached this machine's count.
                if (request.DropPageCache is { } dropPageCache && DropDue() && await dropPageCache(cancellationToken).ConfigureAwait(false) is { } drop)
                {
                    if (drop.Done)
                    {
                        dropped = (reading, drop, _clock.GetTimestamp());
                        await _wait(Pause(PageCacheDrop.HandedBackWithin, Remaining(), _clock.GetElapsedTime(saidAt)), cancellationToken).ConfigureAwait(false);
                        continue;
                    }

                    // Said once, however often it is tried: the same failure each minute would say nothing new.
                    if (drop.Said != notDropped)
                    {
                        Did(drop.Said);
                        notDropped = drop.Said;
                    }
                }

                await PauseAsync().ConfigureAwait(false);
            }

            // The starts this leg stands behind whose memory no reading shows yet: each about to be made, and each made less
            // than a settle ago by a leg that still holds its slot, whose memory still grows and of which nothing says what it takes: one of which something does, a
            // guess too, is weighed by that instead (Beside). None of those for a unit asking not to settle, by a rule with no settle, and once the
            // leg has waited as long as it may; and always each leg before it held back for its own memory, which this one never
            // starts past. None under a process slot.
            IReadOnlyList<(LegStart Start, TimeSpan? Left)> Settling(SlotStanding held)
            {
                if (under)
                {
                    return [];
                }

                var settles = request.Settle && rule.SettleMost > TimeSpan.Zero && Remaining() > TimeSpan.Zero;

                // A unit that settles for nothing but is weighed by what it takes waits all the same for one about to start before it: the two would else start on one look, neither
                // having claimed anything.
                var awaitsStarts = !request.Settle && takes is not null && Remaining() > TimeSpan.Zero;
                var starts = _slots.StandToStart(place, held.Holders);
                var now = _clock.GetTimestamp();

                stands = true;
                untold ??= [.. starts.Where(start => start.Untold).Select(start => start.Holder)];

                return [.. starts
                    .Where(start => start.Held
                        || (awaitsStarts && start is { Untold: false, StartedUtc: null })
                        || (settles && (start.Untold ? untold.Contains(start.Holder) : !start.Shown && !(start is { StartedUtc: not null, Expected: not null } && last?.Whole is not null))))
                    .Select(start => (start, Left: LeftOf(start, now)))
                    .Where(start => start.Left is not { } left || left > TimeSpan.Zero)];
            }

            // Why the leg does not start on this reading though it is below the limit: with what the legs let start before are
            // still to take, and its own by its runs before, it would not be. None where no other leg was let start - waiting
            // would free nothing - and where the machine does not say how much it could give.
            (IReadOnlyList<SlotEntry> Legs, string Said)? Beside(MemoryReading read, IReadOnlyDictionary<SlotEntry, LegStart> before)
            {
                if (read.Whole is not { } whole || _slots.LetStart(place) is not { Count: > 0 } others)
                {
                    return null;
                }

                // What the biggest of those started on a guess holds already is the least any of them, this one too, may come to take. A guess is
                // claimed no longer than a settle lasts, for nothing may ever show it.
                var biggest = others.Where(start => start.Guessed).Select(start => start.Took).DefaultIfEmpty().Max();
                var own = takes is { Guess: true } ? takes with { Bytes = Math.Max(takes.Bytes, biggest) } : takes;
                var now = _clock.GetTimestamp();

                // One let start since the memory was read has shown nothing of it: all it is expected to take is claimed.
                var claiming = others
                    .Where(start => !start.Guessed || LeftOf(start, now) > TimeSpan.Zero)
                    .Select(start => (start.Holder, Bytes: (before.GetValueOrDefault(start.Holder) ?? start.Alone).ClaimedBeside(biggest)))
                    .Where(claim => claim.Bytes > 0)
                    .ToList();
                var claimed = claiming.Sum(claim => claim.Bytes);

                if ((own is null && claimed == 0) || read.Percent + (100.0 * (claimed + (own?.Bytes ?? 0)) / whole) < rule.MaxMemoryPercent)
                {
                    return null;
                }

                var beside = claimed == 0
                    ? $"beside {string.Join("; ", others.Select(start => start.Holder.Describe()))}"
                    : "with " + string.Join("; ", claiming.Select(claim => $"~{DiskSpace.Size(claim.Bytes)} still to be taken by {claim.Holder.Describe()}"));

                return (
                    [.. others.Select(start => start.Holder)],
                    $"{read.Describe()}, {beside}{(own is not null ? $", and ~{DiskSpace.Size(own.Bytes)} of its own {own.Said}" : string.Empty)}, is not below {Limit(rule)}");
            }

            // How long until a reading shows what the leg of a start took, at most; null while it has not been let start.
            TimeSpan? LeftOf(LegStart start, long now)
            {
                if (start is { Untold: false, StartedUtc: null })
                {
                    return null;
                }

                if (!seen.TryGetValue(start.Alone, out var first))
                {
                    var ago = start.StartedUtc is { } at ? _clock.GetUtcNow() - at : TimeSpan.Zero;

                    seen[start.Alone] = first = (now, rule.SettleMost - (ago > TimeSpan.Zero ? ago : TimeSpan.Zero));
                }

                return first.Left - _clock.GetElapsedTime(first.At, now);
            }

            // Not let start in all the time it may wait, for it would have started past a leg held back for its own memory.
            Admission Passed(IReadOnlyList<(LegStart Start, TimeSpan? Left)> behind, MemoryReading? read)
                => Refuse(
                    request,
                    place,
                    reclaimed,
                    started,
                    read,
                    null,
                    $"not admitted after {Counted()}: it held a heavy-leg slot, and stood behind {string.Join("; ", behind.Select(start => $"{start.Start.Holder.Describe()}, {SaidOf(start.Start, start.Left)}"))}");

            // Says which starts it waits for, as they change and at least as often as any wait does, and looks again soon: a
            // leg that ends gives back what it took, and one about to start may be let start, or go.
            Task SettleAsync(IReadOnlyList<(LegStart Start, TimeSpan? Left)> behind, MemoryReading? read)
            {
                settling = true;
                Holds(AdmissionStage.Memory);
                List<LegStart> starts = [.. behind.Select(start => start.Start.Alone)];
                var what = starts.Exists(start => start.Held) ? "to start behind what came before it" : "for what was let start before it to show in the memory";

                if (behindSaid is null || !behindSaid.SequenceEqual(starts))
                {
                    Say($"{(read is null ? string.Empty : $"memory {read.Describe()}; ")}waits {what}: {Behind()}");
                    behindSaid = starts;
                }
                else if (Due())
                {
                    Say($"still waits {what}{After()}: {Behind()}");
                }

                var next = behind.Aggregate(LooksEvery, (least, start) => start.Left is { } left ? Waits.Shorter(least, left) : least);

                return _wait(Waits.Shorter(next, Remaining()), cancellationToken);

                string Behind() => string.Join("; ", behind.Select(start => $"{start.Start.Holder.Describe()}, {SaidOf(start.Start, start.Left)}"));
            }

            static string SaidOf(LegStart start, TimeSpan? left)
                => start.Held ? "which waits for the memory it takes itself"
                    : left is not { } most
                    ? "about to start"
                    : $"{(start.Untold ? "let start when the record no longer says" : "let start")}, {LedgerReport.SaidDuration(most)} more at most";

            // Stands to start no more, where it did: what holds the leg back now is no other leg's start.
            void StandBack()
            {
                (settling, settled, untold, behindSaid, heldBack) = (false, false, null, null, false);

                if (stands)
                {
                    stands = false;
                    _slots.StandBack(place);
                }
            }
        }
        catch (Exception ex)
        {
            // Stopped or failed while it waited: its place goes back, as it does once a taken leg's work ends, and its caller
            // is told its admission has ended, each whatever the other raises, which is said beside what ended the wait.
            ExceptionDispatchInfo.Throw(EachPart.Met(ex, place.Dispose, () => request.Told?.Invoke(new AdmissionTold(AdmissionStage.Ended)))!);
            throw;
        }
        finally
        {
            if (request.Waited is { } sofar)
            {
                (sofar.Whole, sofar.Excused) = (_clock.GetElapsedTime(started), excused);
            }
        }

        // The leg taken with the room its build needs claimed, where it fits beside every other admitted leg's claim on
        // that filesystem - claimed as it is taken, so two legs let start together never both take the one room left - or
        // not taken: null where it waits for room and looks again, or the leg refused once it has waited as long as the
        // machine allows, and at once under a process slot. A room never read in this wait lets the leg start, claimed
        // against every filesystem; one read before and not now decides nothing, as a memory reading lost does not. A room
        // read short is made, where the machine says so, from other trees' idle builds there first, and claimed again.
        async Task<Admission?> TakeWithRoomAsync(AdmissionFact fact, MemoryReading? reading)
        {
            if (request.Room is not { } room)
            {
                return Started(fact);
            }

            var claim = Claim(takeUnread: lastRoom is null);

            // Made only for what the disk itself lacks of the leg's need: the other legs' claims count what their builds have
            // written already as well as what they have still to write, and end with their work, leaving their builds behind.
            if (!claim.Fits
                && claim.Disk is { } lacking
                && room.Bytes - lacking.FreeBytes is > 0 and var lacks
                && request.MakeRoom is { } makeRoom
                && await makeRoom(lacks, lacking, cancellationToken).ConfigureAwait(false) is { } made)
            {
                // Said whenever it removed something, and otherwise only where it says something new: why nothing could be,
                // or the leg making room there already.
                if (made.Bytes > 0 || made.Said != madeSaid)
                {
                    Did(made.Said);
                    madeSaid = made.Said;
                }

                if (made.Bytes > 0)
                {
                    reclaimed.Add(made.Said);
                }

                // Said first, what went; then the place that ended the making refuses the run, naming it.
                if (made.Untold is { } untold)
                {
                    ExceptionDispatchInfo.Throw(untold);
                }

                // Claimed again on the room as it is now - what another leg made before this one held the making counts -
                // where it was not made behind another, which this look decides nothing on.
                if (!made.Behind)
                {
                    claim = Claim(takeUnread: false);
                }
            }

            if (claim.Fits)
            {
                return Started(
                    fact with
                    {
                        Room = RoomOf(room, claim),
                        Reclaimed = Reclaimed(),
                    });
            }

            // Only a room read short keeps a leg waiting, or one lost since it was: what it last read is always there.
            var read = lastRoom!.Describe(room);

            if (under)
            {
                return DoesNotFit();
            }

            Holds(AdmissionStage.Room);

            if (claim.Disk is null)
            {
                if (!roomLost)
                {
                    Say($"holds a heavy-leg slot, and could not read the room again: {claim.Unmeasured}; it last read: {read}");
                    roomLost = true;
                }
                else if (Due())
                {
                    Say($"holds a heavy-leg slot, and still could not read the room again{After()}: {claim.Unmeasured}; it last read: {read}");
                }
            }

            // Said again whenever the legs claiming it change, as the legs holding the slots are.
            else if (roomSaid is null || !roomSaid.SequenceEqual(claim.Claimants))
            {
                Say($"holds a heavy-leg slot, and waits for room: {read}");
                roomSaid = claim.Claimants;
            }
            else if (Due())
            {
                Say($"holds a heavy-leg slot, and still waits for room{After()}: {read}");
            }

            return Remaining() > TimeSpan.Zero ? null : DoesNotFit();

            // Claims the room, keeping what was read of it where that is too little: what a later look that cannot read it
            // says it last read - that of the same look's, once room was made, among them.
            RoomStanding Claim(bool takeUnread)
            {
                var asked = _slots.Claim(place, room, takeUnread);

                if (asked is { Fits: false, Disk: not null })
                {
                    (lastRoom, roomLost) = (asked, false);
                }

                return asked;
            }

            Admission DoesNotFit() => Refuse(
                request,
                place,
                reclaimed,
                started,
                reading,
                null,
                $"not admitted {PassedFor()}: it held a heavy-leg slot, and "
                    + (claim.Disk is null
                        ? $"the room could not be read again: {claim.Unmeasured}; it last read: {read}"
                        : $"its build would not fit: {read}; the room each heavy leg claims is recorded in '{_slots.RoomLocation}'")
                    + UnderASlot(),
                claimants: lastRoom!.Claimants,
                record: _slots.RoomLocation,
                room: read);
        }

        // The leg let start, its start kept first: a leg that stands behind it reads the memory by it.
        Admission Started(AdmissionFact fact)
        {
            _slots.Start(place, takes?.Bytes, takes is { Guess: true });
            return Take(request, place, fact, _clock).Expecting(takes, request.MemoryCounted ? rule.SettleLeast : null, _slots);
        }

        // What the wait removed of other trees' idle builds, as an admitted leg's fact keeps it; nothing where it removed none.
        IReadOnlyList<string>? Reclaimed() => reclaimed.Count == 0 ? null : [.. reclaimed];

        // Says where the wait stands, and when it did.
        void Say(string line)
        {
            request.Progress(request.Said(line));
            saidAt = _clock.GetTimestamp();
        }

        // Says what was done meanwhile, said as recently as where the wait stands.
        void Did(string line)
        {
            (request.Did ?? request.Progress)(request.Said(line));
            saidAt = _clock.GetTimestamp();
        }

        // Tells the leg's caller what holds it back, as a wait on a cause other than the one before begins - and, where
        // it is the machine's queue, as who stands ahead there changes.
        void Holds(AdmissionStage on, QueueAhead? ahead = null)
        {
            if (holding != on || (on == AdmissionStage.Queue && !Equals(ahead, holdingOver)))
            {
                holding = on;
                holdingOver = ahead;
                request.Told?.Invoke(new AdmissionTold(on, ahead));
            }
        }

        // Whether the wait has gone SaidAgainEvery without saying where it stands.
        bool Due() => _clock.GetElapsedTime(saidAt) >= SaidAgainEvery;

        // Waits before the next look, as long as a wait that last said where it stands when this one did may.
        // A wait behind its own command's legs alone is not cut short by what is left of the time the leg may wait, which
        // that wait does not spend.
        TimeSpan ToNextLook(bool own) => Pause(rule.Poll, own ? rule.Poll : Remaining(), _clock.GetElapsedTime(saidAt));

        Task PauseAsync() => _wait(ToNextLook(own: false), cancellationToken);

        // As PauseAsync, in line for a slot: cut short once the machine's record changes, so a slot given back is taken then
        // and never only as the poll ends. What changed while the last look was made is seen as a change too.
        async Task PauseInLineAsync(bool own)
        {
            var left = ToNextLook(own);

            do
            {
                var piece = Waits.Shorter(left, LooksEvery);

                await _wait(piece, cancellationToken).ConfigureAwait(false);
                left -= piece;
            }
            while (left > TimeSpan.Zero && string.Equals(_slots.RecordOf(request.Class), lookedOf, StringComparison.Ordinal));
        }

        // What is left of the time the leg may wait: all of it but what it spent behind its own command's legs alone.
        TimeSpan Remaining() => rule.MaxWait - (_clock.GetElapsedTime(started) - excused);

        // How long the leg has waited, and what of it did not count, as a line says it.
        string Counted() => excused > TimeSpan.Zero
            ? $"{Waited(started)} ({LedgerReport.SaidDuration(excused)} of it behind its own command's legs, which does not count)"
            : Waited(started);

        // How long the leg has waited, of the time it may: what a line said again adds.
        string After() => $", after {Counted()} of the {LedgerReport.SaidDuration(rule.MaxWait)} it may wait";

        // How long the leg waited before it was refused, as its refusal says it.
        string PassedFor() => under && !waited ? "without a wait" : $"after {Counted()}";

        // Why a leg under a process slot is refused where another would wait on.
        string UnderASlot() => under
            ? "; a shard of a test started this command, and what holds it back could be waiting for that shard's process slot, so it waits for its own command's legs alone"
            : string.Empty;
    }

    /// <summary>
    /// Whether a unit of <paramref name="run"/> that waits is certain to be given a slot by the units of its run alone, whose
    /// work ends: one of them holds a slot, the holders of other runs leave one free once all of its own have ended, and
    /// none of another run's is served before it. The leg whose shard started the command, of a run of its own, is such a
    /// holder of another run, which never gives its slot back while the command runs.
    /// </summary>
    /// <param name="standing">Where the unit stands, waiting.</param>
    /// <param name="run">Its run.</param>
    private static bool ItsOwnGiveItASlot(SlotStanding standing, string run)
    {
        var others = standing.Holders.Count(holder => holder.RunId != run);

        return others < Math.Min(standing.Holders.Count, standing.Slots)
            && standing.InLineAhead.Skip(standing.Holders.Count).All(entry => entry.RunId == run);
    }

    /// <summary>
    /// How the memory in use here holds back each unit of one leg's work that would run beside another of them.
    /// </summary>
    /// <param name="rule">The rule this machine admits the leg by.</param>
    /// <param name="tells">See <see cref="UnitMemory"/>.</param>
    public UnitMemory MemoryFor(AdmissionRule rule, Func<string, (Action<string> Progress, Action<AdmissionTold>? Told)> tells)
        => new(_gauge, _clock, _wait, rule, tells);

    /// <summary>
    /// A leg this machine admitted that still holds its slot to work on a host <paramref name="on"/> takes, other than
    /// <paramref name="leg"/> of the run <paramref name="runId"/> - the leg asking and its own units, whose slots it gives
    /// back as it ends - read from the one record this admission grants the machine's heavy-leg slots by, as it stands
    /// (<see cref="MachineDispatchQueue.Line"/>); <see langword="null"/> where none does. Asked by a WSL leg as it ends,
    /// before WSL's page cache is dropped for it: the cache is the virtual machine's, which every distribution runs in, and
    /// a leg still working there would build on what the drop took.
    /// </summary>
    /// <param name="runId">The run the leg asking was admitted under.</param>
    /// <param name="leg">The leg asking, as it was admitted.</param>
    /// <param name="on">Which hosts count: those of the leg's kind.</param>
    /// <exception cref="Results.HarnessException">
    /// The record could not be named, read or written, or this machine's settings file could not be read.
    /// </exception>
    public SlotEntry? StillWorking(string runId, string leg, Func<HostId, bool> on)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(runId);
        ArgumentException.ThrowIfNullOrWhiteSpace(leg);
        ArgumentNullException.ThrowIfNull(on);

        return _slots
            .Line()
            .FirstOrDefault(standing => standing.HoldsSlot
                && !(string.Equals(standing.Entry.RunId, runId, StringComparison.Ordinal)
                    && (string.Equals(standing.Entry.Leg, leg, StringComparison.Ordinal) || standing.Entry.Leg.StartsWith(leg + "/", StringComparison.Ordinal)))
                && HostId.TryParse(standing.Entry.Host, out var host)
                && on(host))
            ?.Entry;
    }

    /// <summary>
    /// Whether WSL's page cache may be dropped for a leg about to wait - none was, by this process, within
    /// <see cref="DropsAtMostEvery"/> - and, where it may, that it is now: a drop that gave nothing back, or could not be
    /// made, counts as one.
    /// </summary>
    private bool DropDue()
    {
        lock (_dropping)
        {
            var now = _clock.GetTimestamp();

            if (_droppedAt is { } at && _clock.GetElapsedTime(at, now) < DropsAtMostEvery)
            {
                return false;
            }

            _droppedAt = now;
            return true;
        }
    }

    /// <summary>
    /// How long a wait waits before it looks again: the machine's <paramref name="poll"/>, never past what is
    /// <paramref name="left"/> of the wait, and never past when the wait is next due to say where it stands - a poll of an
    /// hour would otherwise hold that line back for an hour. Nothing where that line is due already, as the time that
    /// passes between a look and its wait can make it: the leg looks again at once, and says so, rather than waiting a
    /// poll out in silence.
    /// </summary>
    /// <param name="poll">The machine's poll.</param>
    /// <param name="left">What is left of the time the leg may wait.</param>
    /// <param name="sinceSaid">How long ago the wait last said where it stands.</param>
    internal static TimeSpan Pause(TimeSpan poll, TimeSpan left, TimeSpan sinceSaid)
        => Waits.Shorter(Waits.Shorter(poll, left), SaidAgainEvery - sinceSaid);

    /// <summary>The room a leg claimed as it was let start, or that it could not be read, as its line says it.</summary>
    private static string RoomOf(RoomNeed room, RoomStanding claim)
        => claim.Disk is null
            ? $"its room is unread, so ~{DiskSpace.Size(room.Bytes)} is claimed against every filesystem here: {claim.Unmeasured}"
            : Claimed(room, claim);

    /// <summary>
    /// The room a leg claimed as it was let start, as its line says it: <c>its build needs ~31 GiB; 40 GiB free on '/'</c>,
    /// with what the other legs claim there where they claim any.
    /// </summary>
    private static string Claimed(RoomNeed room, RoomStanding claim)
        => claim.Disk!.Against(
            DiskSpace.Needs("its build", room.Bytes),
            room.Where,
            claim.Claimed > 0 ? $", beside ~{DiskSpace.Size(claim.Claimed)} other legs claim" : string.Empty);

    /// <summary>A leg let start, holding its slot, as its line then says: how long it holds it measured on <paramref name="clock"/> from now.</summary>
    private static Admission Take(AdmissionRequest request, SlotPlace place, AdmissionFact fact, TimeProvider clock)
    {
        if (request.SaysAdmittedAtOnce || fact.WaitedSeconds >= 1)
        {
            (request.Did ?? request.Progress)(request.Said(fact.Describe()!));
        }

        if (request.Told is not { } told)
        {
            return Admission.Taken(place, fact, clock);
        }

        told(new AdmissionTold(AdmissionStage.Taken));
        return Admission.Taken(place, fact, clock, () => told(new AdmissionTold(AdmissionStage.Ended)));
    }

    /// <summary>
    /// A leg not let start, its place given back, its line naming what held it: the slots' holders and their record, or the
    /// room, the legs claiming it and the room's record - and what it removed of other trees' idle builds as it waited,
    /// which stays removed. Its caller is told its admission has ended.
    /// </summary>
    private Admission Refuse(
        AdmissionRequest request,
        SlotPlace place,
        IReadOnlyList<string> reclaimed,
        long started,
        MemoryReading? reading,
        SlotStanding? standing,
        string refusal,
        string? unmeasured = null,
        IReadOnlyList<SlotEntry>? claimants = null,
        string? record = null,
        string? room = null)
    {
        place.Dispose();
        request.Told?.Invoke(new AdmissionTold(AdmissionStage.Ended));

        var holders = standing?.Holders ?? claimants;

        return Admission.Refused(
            new AdmissionFact(
                false,
                Seconds(started),
                reading?.Rounded,
                reading?.Describe(),
                unmeasured,
                holders is null ? null : [.. holders.Select(holder => holder.Describe())],
                record ?? _slots.LocationOf(request.Class),
                room,
                reclaimed.Count == 0 ? null : [.. reclaimed]),
            request.Said(refusal));
    }

    /// <summary>The slots a unit waits for, as its line names them: <c>one of this machine's 2 heavy-leg slot(s)</c>.</summary>
    private static string Slots(SlotStanding standing, DispatchClassName @class)
        => standing.Lender is { } lender ? $"the slot of the leg it runs within, {lender.Describe()}" : $"one of this machine's {ReportText.Counted(standing.Slots, @class == DispatchClassName.Heavy ? "heavy-leg slot" : "process slot")}";

    /// <summary>The units ahead of one waiting, as its line counts them: <c>2 leg(s)</c>.</summary>
    private static string Ahead(SlotStanding standing, DispatchClassName @class)
        => ReportText.Counted(standing.Ahead, @class == DispatchClassName.Heavy ? "leg" : "unit");

    // Of a slot it is lent, the one leg that runs under it before this one; of the machine's, each that holds one.
    private static string Holders(SlotStanding standing) => string.Join("; ", (standing.Lender is null ? standing.Holders : standing.InLineAhead).Select(holder => holder.Describe()));

    /// <summary>The machine's limit, as a line gives it: <c>76%</c>.</summary>
    internal static string Limit(AdmissionRule rule) => string.Create(CultureInfo.InvariantCulture, $"{rule.MaxMemoryPercent:0.#}%");

    private double Seconds(long started) => LedgerReport.Seconds(_clock.GetElapsedTime(started));

    private string Waited(long started) => LedgerReport.SaidDuration(_clock.GetElapsedTime(started));
}
