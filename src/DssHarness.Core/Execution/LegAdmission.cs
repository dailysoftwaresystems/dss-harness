using System.Globalization;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Legs;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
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
/// <param name="Memory">The same reading as a line says it, with what it was counted from.</param>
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
public sealed record AdmissionFact(
    bool Admitted,
    double WaitedSeconds,
    double? MemoryPercent = null,
    string? Memory = null,
    string? Unmeasured = null,
    IReadOnlyList<string>? Holders = null,
    string? Record = null,
    string? Room = null,
    IReadOnlyList<string>? Reclaimed = null)
{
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
}

/// <summary>What asking a machine to take a heavy leg came to: its place there, held until disposed, or why it was not taken.</summary>
public sealed class Admission : IDisposable
{
    private readonly SlotPlace? _place;
    private readonly TimeProvider? _clock;
    private readonly long _takenAt;
    private Action? _givenBack;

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
    /// the next unit of its name costs (<see cref="UnitDurations"/>) - then tells its caller its admission has ended, once.
    /// </summary>
    public void Dispose()
    {
        if (_place is not null)
        {
            _place.Ran(_clock!.GetElapsedTime(_takenAt));
        }

        Interlocked.Exchange(ref _givenBack, null)?.Invoke();
    }

    /// <summary>
    /// Gives the slot back with its unit's work never started, which says nothing of what the next unit of its name costs -
    /// then tells its caller its admission has ended, once.
    /// </summary>
    internal void GiveBackUnused()
    {
        _place?.Dispose();
        Interlocked.Exchange(ref _givenBack, null)?.Invoke();
    }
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
    /// Whether, where another leg holds a slot, the memory is read again after a settle before this one starts, so two
    /// legs taking their slots together do not both start on one reading. A unit of a leg its machine already took once -
    /// an arm of a sweep after the sweep's first - starts on one reading: the slots it would wait out are held by the
    /// other units of its own sweep, which a settle for each would hold back 15 to 90 seconds an arm.
    /// </summary>
    public bool Settle { get; init; } = true;

    /// <summary>
    /// Whether, let start without a wait, it says so (<c>admitted at once</c>): false for a heavy program its leg or an agent
    /// runs whole, which asks once for each, where a line for each that waited for nothing says nothing. One that waited
    /// says how long either way.
    /// </summary>
    public bool SaysAdmittedAtOnce { get; init; } = true;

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
/// queue grants them in its fair order (<see cref="MachineDispatchQueue"/>), then the memory in use below the machine's limit - read again after a settle where another leg holds a
/// slot, so two legs taking theirs together do not both start on one reading - and then, where its build's need is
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
/// <param name="settle">Picks a settle between the least and the most; production picks at random.</param>
/// <param name="environment">What an environment variable of this process holds; the system's own answer where none is given.</param>
public sealed class LegAdmission(
    MachineDispatchQueue slots,
    IMemoryGauge gauge,
    TimeProvider clock,
    Func<TimeSpan, CancellationToken, Task> wait,
    Func<TimeSpan, TimeSpan, TimeSpan> settle,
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
    /// alike - so a command of this tool it starts runs under that slot (<see cref="UnderAProcessSlot"/>). Its names compared
    /// as <paramref name="environment"/>'s are.
    /// </summary>
    /// <param name="environment">The environment it would start with.</param>
    /// <param name="record">The record its slot is in.</param>
    public static IReadOnlyDictionary<string, string?> UnderSlot(IReadOnlyDictionary<string, string?> environment, string record)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentException.ThrowIfNullOrEmpty(record);

        var names = environment is Dictionary<string, string?> given ? given.Comparer : StringComparer.Ordinal;

        return new Dictionary<string, string?>(environment, names) { [ProcessSlotVariable] = record };
    }

    /// <summary>
    /// The longest a leg's wait goes without saying where it stands: said again, as it reads now, once this long has
    /// passed since its last line. A wait that says nothing for long reads as a hang - measured, a leg's one line of a
    /// 39-minute wait for the memory reached its reader with its admission, through a pipe that passed each line on only
    /// once the next came. No wait before a look runs past it: a machine's poll, and its settle, may each be an hour,
    /// so a poll is cut at when the next line is due, and a settle is waited whole in pieces no longer than this, the
    /// leg saying between them that it still waits to look.
    /// </summary>
    public static readonly TimeSpan SaidAgainEvery = Waits.SaidEvery;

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
    private readonly Func<TimeSpan, TimeSpan, TimeSpan> _settle = settle;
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

    /// <summary>What production admits by: waits on the system's clock, and settles for a time picked at random.</summary>
    /// <param name="slots">The machine's dispatch queue, whose heavy-leg slots it grants.</param>
    /// <param name="gauge">Reads the memory in use.</param>
    public LegAdmission(MachineDispatchQueue slots, IMemoryGauge gauge)
        : this(
            slots,
            gauge,
            TimeProvider.System,
            (delay, token) => Task.Delay(delay, TimeProvider.System, token),
            (least, most) => TimeSpan.FromSeconds(Random.Shared.Next((int)least.TotalSeconds, (int)most.TotalSeconds + 1)))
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
        var started = _clock.GetTimestamp();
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
            @class: request.Class);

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
        var saidAt = started;

        // What of the wait does not count against the machine's limit: the time the leg spent waiting only behind legs of
        // its own command - a WSL leg behind its command's Windows legs, asked for together - which is certain to end,
        // and is never a reason to turn it away. Counted from each look that found it so to the next look.
        var excused = TimeSpan.Zero;
        long? ownSince = null;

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

            // A drop of WSL's page cache this wait made, with the memory as read before it, until the memory read again says
            // what came back; and why a drop could not be made, as the wait last said it.
            (MemoryReading Before, PageCacheDrop Drop, long At)? dropped = null;
            string? notDropped = null;

            while (true)
            {
                // Looked at every time round, the memory's wait included: a leg whose place went - its record removed
                // by hand - is back in line, and waits its turn again rather than starting on a slot it no longer holds.
                var standing = _slots.Look(place);
                var lookedAt = _clock.GetTimestamp();

                if (ownSince is { } since)
                {
                    excused += _clock.GetElapsedTime(since, lookedAt);
                }

                // Under a process slot, the leg whose shard started this command holds a heavy slot all along: what counts is
                // that its own command's legs give it one.
                var behindItsOwn = standing.Ahead > 0 && standing.InLineAhead.All(entry => entry.RunId == request.RunId);
                var own = !standing.Holding && (under ? ItsOwnGiveItASlot(standing, request.RunId) : behindItsOwn);
                ownSince = own ? lookedAt : null;

                if (!standing.Holding && (!request.Waits || (under && !own)))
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

                    (waitingForMemory, settled) = (false, false);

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
                    await PauseAsync(own).ConfigureAwait(false);
                    continue;
                }

                if (request.Class == DispatchClassName.Process)
                {
                    return Take(request, place, new AdmissionFact(true, Seconds(started), Record: _slots.LocationOf(request.Class)), _clock);
                }

                (heldBy, ownSaid) = (null, null);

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

                        // Waited for room: the memory is read, and settled, again before the leg starts.
                        settled = false;
                        await PauseAsync().ConfigureAwait(false);
                        continue;
                    }

                    // Read before in this wait and not now: nothing is decided on a reading this old - one above the limit
                    // would otherwise let the leg start the moment the count failed once - so it is read again next time.
                    Holds(AdmissionStage.Memory);

                    if (!readingLost)
                    {
                        Say($"holds a heavy-leg slot, and could not read the memory in use again: {why}; it last read {last.Describe()}");
                        readingLost = true;
                    }
                    else if (Due())
                    {
                        Say($"holds a heavy-leg slot, and still could not read the memory in use again{After()}: {why}; it last read {last.Describe()}");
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
                    Say($"{pending.Drop.Said}, and {Waited(pending.At)} later the memory read {reading.Describe()}, from {pending.Before.Describe()}");
                    dropped = null;
                }

                // Decided on the share a line gives, so a leg is never let start at a reading its own line would show at
                // the limit.
                if (reading.Rounded < rule.MaxMemoryPercent)
                {
                    everBelow = true;

                    // Where another leg holds a slot, read again after a settle, and started only if still below: two legs
                    // taking their slots together would otherwise both start on one reading. A unit asking not to settle
                    // starts on this one, as a leg under a process slot does.
                    if (under || settled || !request.Settle || rule.SettleMost <= TimeSpan.Zero || !standing.Holders.Any(holder => holder != place.Entry))
                    {
                        if (await TakeWithRoomAsync(new AdmissionFact(true, Seconds(started), reading.Rounded, reading.Describe(), Record: _slots.Location), reading).ConfigureAwait(false) is { } taken)
                        {
                            return taken;
                        }

                        // Waited for room: another leg may have started meanwhile, so the memory is settled again before
                        // this one starts on a reading.
                        settled = false;
                        await PauseAsync().ConfigureAwait(false);
                        continue;
                    }

                    var settling = Waits.Shorter(_settle(rule.SettleLeast, rule.SettleMost), Remaining());

                    Holds(AdmissionStage.Memory);
                    Say($"memory {reading.Describe()}; another leg holds a slot, so it looks again in {LedgerReport.SaidDuration(settling)}");

                    // Waited whole - the memory is read again only once all of it has passed - in pieces no longer than a
                    // wait goes without saying where it stands.
                    var left = settling;

                    do
                    {
                        var piece = Waits.Shorter(left, SaidAgainEvery);

                        await _wait(piece, cancellationToken).ConfigureAwait(false);
                        left -= piece;

                        if (left > TimeSpan.Zero)
                        {
                            Say($"another leg holds a slot, so it still looks again in {LedgerReport.SaidDuration(left)}{After()}");
                        }
                    }
                    while (left > TimeSpan.Zero);

                    settled = true;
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
                        $"not admitted {Passed()}: it held a heavy-leg slot, and the memory {reading.Describe()} was not below {Limit(rule)}{UnderASlot()}");
                }

                settled = false;
                Holds(AdmissionStage.Memory);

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
                        Say(drop.Said);
                        notDropped = drop.Said;
                    }
                }

                await PauseAsync().ConfigureAwait(false);
            }
        }
        catch
        {
            // Stopped or failed while it waited: its place goes back, as it does once a taken leg's work ends.
            place.Dispose();
            request.Told?.Invoke(new AdmissionTold(AdmissionStage.Ended));
            throw;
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
                return Take(request, place, fact, _clock);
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
                    Say(made.Said);
                    madeSaid = made.Said;
                }

                if (made.Bytes > 0)
                {
                    reclaimed.Add(made.Said);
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
                return Take(
                    request,
                    place,
                    fact with
                    {
                        Room = claim.Disk is null
                            ? $"its room is unread, so ~{DiskSpace.Size(room.Bytes)} is claimed against every filesystem here: {claim.Unmeasured}"
                            : Claimed(room, claim),
                        Reclaimed = Reclaimed(),
                    },
                    _clock);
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
                $"not admitted {Passed()}: it held a heavy-leg slot, and "
                    + (claim.Disk is null
                        ? $"the room could not be read again: {claim.Unmeasured}; it last read: {read}"
                        : $"its build would not fit: {read}; the room each heavy leg claims is recorded in '{_slots.RoomLocation}'")
                    + UnderASlot(),
                claimants: lastRoom!.Claimants,
                record: _slots.RoomLocation,
                room: read);
        }

        // What the wait removed of other trees' idle builds, as an admitted leg's fact keeps it; nothing where it removed none.
        IReadOnlyList<string>? Reclaimed() => reclaimed.Count == 0 ? null : [.. reclaimed];

        // Says where the wait stands, and when it did.
        void Say(string line)
        {
            request.Progress(line);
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
        Task PauseAsync(bool own = false) => _wait(Pause(rule.Poll, own ? rule.Poll : Remaining(), _clock.GetElapsedTime(saidAt)), cancellationToken);

        // What is left of the time the leg may wait: all of it but what it spent behind its own command's legs alone.
        TimeSpan Remaining() => rule.MaxWait - (_clock.GetElapsedTime(started) - excused);

        // How long the leg has waited, and what of it did not count, as a line says it.
        string Counted() => excused > TimeSpan.Zero
            ? $"{Waited(started)} ({LedgerReport.SaidDuration(excused)} of it behind its own command's legs, which does not count)"
            : Waited(started);

        // How long the leg has waited, of the time it may: what a line said again adds.
        string After() => $", after {Counted()} of the {LedgerReport.SaidDuration(rule.MaxWait)} it may wait";

        // How long the leg waited before it was refused, as its refusal says it.
        string Passed() => under && !waited ? "without a wait" : $"after {Counted()}";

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
            request.Progress(fact.Describe()!);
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
            refusal);
    }

    /// <summary>The slots a unit waits for, as its line names them: <c>one of this machine's 2 heavy-leg slot(s)</c>.</summary>
    private static string Slots(SlotStanding standing, DispatchClassName @class)
        => $"one of this machine's {ReportText.Counted(standing.Slots, @class == DispatchClassName.Heavy ? "heavy-leg slot" : "process slot")}";

    /// <summary>The units ahead of one waiting, as its line counts them: <c>2 leg(s)</c>.</summary>
    private static string Ahead(SlotStanding standing, DispatchClassName @class)
        => ReportText.Counted(standing.Ahead, @class == DispatchClassName.Heavy ? "leg" : "unit");

    private static string Holders(SlotStanding standing) => string.Join("; ", standing.Holders.Select(holder => holder.Describe()));

    /// <summary>The machine's limit, as a line gives it: <c>76%</c>.</summary>
    internal static string Limit(AdmissionRule rule) => string.Create(CultureInfo.InvariantCulture, $"{rule.MaxMemoryPercent:0.#}%");

    private double Seconds(long started) => LedgerReport.Seconds(_clock.GetElapsedTime(started));

    private string Waited(long started) => LedgerReport.SaidDuration(_clock.GetElapsedTime(started));
}
