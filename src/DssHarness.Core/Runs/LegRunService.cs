using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Legs;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.SetUps;
using DssHarness.Core.Space;
using DssHarness.Core.Sync;
using DssHarness.Core.Testing.Shards;
using DssHarness.Core.Tools;
using DssHarness.Core.Waiting;
using DssHarness.Core.Worktrees;

namespace DssHarness.Core.Runs;

/// <summary>What a leg-running command was asked to do.</summary>
/// <param name="Directory">The directory the command was invoked in.</param>
/// <param name="LegNames">The legs named with <c>--legs</c>, or null when it was left out.</param>
/// <param name="ForceLock">
/// What the command's <c>--force-lock</c> takes, read as the command began (<see cref="LegRunService.ForcingAsync"/>): what
/// stood then, where it was given; named as the way out only where the command has it - <see cref="LockForcing.Unoffered"/>,
/// as null is, for a flow's leg step and an agent's <c>build_leg</c> and <c>measure</c>, which name the file to remove instead.
/// </param>
/// <param name="Json">Whether the ledger is wanted as data rather than as a table.</param>
/// <param name="UseStaged">Whether to act on what is already staged on a host, without syncing again.</param>
/// <param name="Time">Whether to report the profile timing.</param>
/// <param name="Here">
/// The host this machine is to the machine that dispatched the legs here, which runs every selected
/// leg on this machine, under that host's settings; <see langword="null"/> where this machine places
/// them itself. Without it the host would be free to dispatch the leg onward, putting the verdict
/// one further hop from the reader, and would read its settings as 'local' - which, in the
/// configuration the two machines share, is the one that dispatched it.
/// </param>
/// <param name="RemoteArguments">
/// The command's own options, passed on to a host running a leg for this run so that it runs the
/// same command. Never <c>--legs</c> or <c>--json</c>, which the dispatch supplies itself.
/// </param>
public sealed record LegRunRequest(
    string Directory,
    IReadOnlyList<string>? LegNames,
    LockForcing? ForceLock = null,
    bool Json = false,
    bool UseStaged = false,
    bool Time = false,
    HostId? Here = null,
    IReadOnlyList<string>? RemoteArguments = null)
{
    /// <summary>
    /// The run's priority, as a workflow declared it: what multiplies its tenant's share of the dispatch queue's fair
    /// order, the least (<see cref="DispatchOrder.LeastPriority"/>) where nothing declared one.
    /// </summary>
    public int Priority { get; init; } = DispatchOrder.LeastPriority;

    /// <summary>
    /// How each leg's tests are split into shards, each a unit of its machine's process class; <see langword="null"/> where
    /// no leg's are.
    /// </summary>
    public ShardSplit? Split { get; init; }

    /// <summary>
    /// How many shards of all the legs together the run lets run at once; <see langword="null"/> where it says nothing, and
    /// where no leg's tests are split.
    /// </summary>
    public int? ShardsAtOnce { get; init; }

    /// <summary>
    /// The turns the legs' shards take of <see cref="ShardsAtOnce"/>, made once the legs are placed;
    /// <see langword="null"/> until then, and where the run says no count.
    /// </summary>
    internal ShardShares? Shares { get; init; }

    /// <summary>
    /// What the command has each leg do, which decides the programs a host must have to be given
    /// one. Said by every command, because what one needs is not what another does.
    /// </summary>
    public required LegWorkload Workload { get; init; }

    /// <summary>
    /// Where the run reads the tree's <see cref="HarnessLayout.DirectoryName"/> from, where a leg tool's call runs it
    /// (<see cref="Application.Legs.LegWorkRequest.Committed"/>): the configuration the legs are placed, measured and
    /// each run on this machine in the tree itself by, as the commit the tree's HEAD named as a leg tool's call began, before its check, holds it. Null
    /// where the tree's files are read.
    /// </summary>
    public CommittedHarness? Committed { get; init; }

    /// <summary>
    /// The lock each leg's work takes, by the leg, the run and the command; <see langword="null"/> for the one a build of
    /// it takes - its tree shared and its variant its own (<see cref="PlacedLeg.BuildLock(RunId, string)"/>). A command whose work never
    /// touches the leg's tree or its build directory - a sweep of mutation arms, which works in copies of its own - takes
    /// a key of its own instead, so it never holds a build of the leg off for hours, nor waits for one.
    /// </summary>
    public Func<PlacedLeg, RunId, string, LockRequest>? Lock { get; init; }

    /// <summary>
    /// What the command exits with where no selected leg can run and no failure turned one away:
    /// <see cref="LegsExit.Unavailable"/>, as <c>legs</c> answers. A command whose legs reach a verdict that already
    /// decides that code says another, so that within the command no code has two meanings: a sweep's arms reach
    /// <c>violated</c>, which is 1.
    /// </summary>
    public int NothingRunsExit { get; init; } = LegsExit.Unavailable;

    /// <summary>
    /// Where the legs this machine runs itself work, for this run: as the configuration places each, or in place or in a
    /// copy for them all. Never sent to a host: a host's legs work in its copies whatever it says.
    /// </summary>
    public LocalTrees LocalTrees { get; init; } = LocalTrees.AsConfigured;

    /// <summary>
    /// The directory this run's verdicts of its mutation arms are recorded in, where it records them; <see langword="null"/>
    /// where it records none. Said once in its ledger, so a reader of the document knows where what it holds was kept.
    /// </summary>
    public string? MutationRecord { get; init; }

    /// <summary>
    /// What one dispatched leg is given of its own, asked once for a leg it dispatches and appended after
    /// <see cref="RemoteArguments"/>: the one way a dispatched leg is given an argument no other leg has - a sweep under
    /// <c>--pending</c> gives its host what the record holds of that leg's own arms. <see langword="null"/> where the
    /// command gives a dispatched leg nothing.
    /// </summary>
    public Func<PlacedLeg, IReadOnlyList<HostArgument>>? RemoteArgumentsOf { get; init; }

    /// <summary>
    /// What each leg runs where the command runs a run's work items together (<see cref="Testing.Affected.AffectedTogether"/>),
    /// asked once of a leg before anything of it starts, here or on its host: a leg it gives nothing to run ends there,
    /// <see cref="LegVerdict.SkippedNotSelected"/>, nothing of it started; one it leaves whole has that, and why, on its line
    /// however its work then ends. Its units the command gives it as it gives every leg its filter. <see langword="null"/>
    /// where the command runs no work items together.
    /// </summary>
    public Func<PlacedLeg, Testing.Affected.AffectedTogether?>? Together { get; init; }

    /// <summary>
    /// What reads the notes one dispatched leg's host writes while it runs - each whole note, its kind and its text - or
    /// <see langword="null"/> where the command reads none. Asked once for a leg it dispatches, and only where the
    /// command's own run keeps what the notes carry: a sweep's notes feed its record of verdicts.
    /// </summary>
    public Func<PlacedLeg, Action<string, string>?>? HostNotes { get; init; }

    /// <summary>
    /// What the command refuses of a leg before its work starts that does not wait on the leg's build, asked before the
    /// leg waits for its machine's slot - so a run its own work would refuse is refused before the wait rather than after
    /// it, and ends as it would have once the leg ran - or <see langword="null"/> where it asks nothing then. Asked of a
    /// leg whose slot this process asks for: here, of a leg this process runs - an ssh host's own run of the legs it was
    /// sent among them, before it admits them; and of a WSL distribution, by the command run there, for a leg it runs and
    /// this machine admits. A leg that waits for no slot is asked nothing here: its work refuses it as it starts, after no
    /// wait. Nor is one whose work would never start - its isolation refused, or its developer environment not set up -
    /// which ends with its own line, as it would have once it had waited.
    /// </summary>
    public LegAdmissionCheck? AdmissionCheck { get; init; }

    /// <summary>
    /// Who is told of the run's legs as it goes - every leg placed and where it works, each copy once it is made, each
    /// leg once it has ended - or <see langword="null"/> where nobody is: a step of an orchestrator run lets its tree go
    /// by it. Never sent to a host: the machine that placed a leg says where it works and when its copy is made.
    /// </summary>
    public ILegRunWatch? Watch { get; init; }

    /// <summary>
    /// Whether a leg waits for a lock another run holds instead of ending refused-locked: said by a step of an orchestrator
    /// run and by an agent's leg tool call, which have nobody at a command line to run it again, and for which a tree in use
    /// is no failure (<see cref="Application.Legs.LegCommandRequest.WaitsForLocks"/>). A host's run of such a leg is told so
    /// by the machine that sent it (<see cref="Dispatch.WaitsForLocks"/>). A typed command says nothing, and is refused at
    /// once, naming the holder.
    /// </summary>
    public bool WaitsForLocks { get; init; }

    /// <summary>
    /// Whether the run, once it is stopped, brings back what its legs left on their hosts before it answers
    /// (<see cref="LeftOnHosts"/>). That lasts as long as a host takes to end its run, so only who may wait for it says so: a
    /// command line, which a second interrupt ends. Where nobody does, no host is asked and the answer names the command that
    /// asks them: a step of an orchestrator run is waited for no longer than <see cref="PointOfNoReturn.SafePauseDrain"/> once
    /// it is stopped, and one still asking by then would be recorded as a runner that did not end.
    /// </summary>
    public bool BringsLeftBack { get; init; }

    /// <summary>
    /// What work of the command each leg runs, where the command alone does not tell it: what the history of a leg's memory is
    /// kept by beside its command, name and variant (<see cref="PeakName.Work"/>). <see langword="null"/> where it does.
    /// </summary>
    public string? WorkOf { get; init; }

    /// <summary>
    /// Whether the memory each leg takes is kept for its next run: not of one asked for its listing, which runs none of the
    /// work a leg is weighed by.
    /// </summary>
    public bool CountsMemory { get; init; } = true;

    /// <summary>
    /// What holds the work of each leg this machine runs itself inside the operating system's isolation - a run's machine
    /// step's, whose legs build, test and run what its agents wrote - or <see langword="null"/> where the work runs as the
    /// configuration says, outside any. Never sent to a host: a leg another machine runs is that machine's, as its whole
    /// line is.
    /// </summary>
    public ILegIsolation? Isolation { get; init; }

    /// <summary>
    /// What the run holds of the trees its legs read and work in while that part of its work goes on - a side-task's leg
    /// tool call the main tree's write lock, which the engine's folds and commits wait for - or <see langword="null"/>
    /// where it holds nothing of them. The one owner of its order is the run (<see cref="SharedTreeHold"/>): taken around
    /// the reading of the trees its copies are made of, before any leg waits for its slot, and by each leg that works in
    /// its tree itself once the leg is admitted, for its work - never while a leg waits for its slot, nor while a leg
    /// works in a copy, whose reading is checked against the tree as every copy's is. Taken once for the legs that hold
    /// it side by side, and let go as the last of them ends. What it throws ends the run as a refusal of the run does,
    /// nothing more of the leg run. Never sent to a host: a leg another machine runs works in that machine's copy.
    /// </summary>
    public Func<CancellationToken, Task<IDisposable?>>? TreeHold { get; init; }

    /// <summary>
    /// What follows the run's writes of the tree its legs work in - a runner that writes the tree, an agent's codebase graph
    /// synced by what the tree holds now - or <see langword="null"/> where nothing does. Run as the last leg that worked in
    /// the tree itself leaves it, still inside what the run holds of the tree (<see cref="TreeHold"/>, the one owner of its
    /// order, <see cref="SharedTreeHold"/>): so it reads the tree as the legs' writes left it, before anything that waited
    /// for the hold - a fold of the engine's - has it; and again, still inside, where a leg came in and worked meanwhile.
    /// However the leg ended, and never stopped part way. Never sent to a host: a leg another machine runs writes that
    /// machine's copy.
    /// </summary>
    public Func<Task>? TreeWritten { get; init; }

    /// <summary>
    /// Whether each leg the run builds goes on past the units that fail to build (<see cref="Build.KeepGoing.Option"/>):
    /// refused before any host is measured where the run builds none of its legs, or a leg's build tool has no known way
    /// (<see cref="Build.KeepGoing.Require"/>), and given on to a host for each leg it builds there.
    /// </summary>
    public bool KeepGoing { get; init; }
}

/// <summary>
/// One run's hold of the trees its legs read and work in (<see cref="LegRunRequest.TreeHold"/>), shared by every part of
/// the run that holds it at once: taken by the first to enter while none holds it - the rest that enter meanwhile waiting
/// on that one take - held while any is inside, and let go as the last leaves. So the legs that work in the tree side by
/// side work under one take, never each waiting on the other's, and nothing holds it between them. What follows the run's
/// writes of the tree (<see cref="LegRunRequest.TreeWritten"/>) is run by the last part to leave a take a part worked in
/// the tree under, that part still inside: so it reads the tree as the writes left it, under the take they were made
/// under, before anything waiting for the hold has it - and again, still inside, where a part came in and worked while it
/// ran. A run that holds nothing of its trees holds this all the same, its take answering nothing.
/// </summary>
/// <param name="take">Takes the hold; what it answers is let go as the last part leaves. Null where the run holds nothing of its trees.</param>
/// <param name="written">What follows the run's writes of the tree; null where nothing does.</param>
internal sealed class SharedTreeHold(Func<CancellationToken, Task<IDisposable?>>? take, Func<Task>? written)
{
    private readonly Func<CancellationToken, Task<IDisposable?>>? _take = take;

    private readonly Func<Task>? _written = written;

    private readonly Lock _gate = new();

    private Task<IDisposable?>? _taking;

    private int _inside;

    /// <summary>Whether a part worked in the tree under the take that is held, its writes not yet followed.</summary>
    private bool _worked;

    /// <summary>The place of a part that holds nothing of the tree: a leg that works in a copy of it.</summary>
    public static IAsyncDisposable Outside { get; } = new Nowhere();

    /// <summary>Enters the hold - taking it where none is inside - and answers the part's place in it, which leaves it as it is disposed.</summary>
    /// <param name="works">Whether the part works in the tree itself, so what follows the run's writes follows its work.</param>
    /// <param name="cancellationToken">Stops the take this entry begins.</param>
    /// <exception cref="Results.HarnessException">The hold could not be taken: as its take says.</exception>
    public async Task<IAsyncDisposable> EnterAsync(bool works, CancellationToken cancellationToken)
    {
        Task<IDisposable?> taking;

        lock (_gate)
        {
            taking = _taking ??= TakeAsync(cancellationToken);
            _inside++;
        }

        try
        {
            await taking.ConfigureAwait(false);
        }
        catch
        {
            Leave();
            throw;
        }

        if (works && _written is not null)
        {
            lock (_gate)
            {
                _worked = true;
            }
        }

        return new Inside(this);
    }

    /// <summary>The take, whatever it throws carried by its task: every part waiting on it then leaves as it fails.</summary>
    /// <param name="cancellationToken">Stops the take.</param>
    private async Task<IDisposable?> TakeAsync(CancellationToken cancellationToken)
        => _take is null ? null : await _take(cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// One part leaving: the last inside a take a part worked in the tree under follows those writes first, still inside -
    /// and again for a part that came in and worked while it did - then leaves. What follows that throws leaves the part
    /// all the same, and is thrown.
    /// </summary>
    private async ValueTask LeaveAsync()
    {
        while (true)
        {
            var (follows, release) = Leaving();

            if (!follows)
            {
                release?.Dispose();
                return;
            }

            try
            {
                await _written!().ConfigureAwait(false);
            }
            catch
            {
                Leave();
                throw;
            }
        }
    }

    /// <summary>
    /// One part leaving, decided as one step under the gate: the last inside a take a part worked in the tree under stays to
    /// follow the writes; any other has left, answering the hold to let go where it was the last.
    /// </summary>
    private (bool Follows, IDisposable? Release) Leaving()
    {
        lock (_gate)
        {
            if (_inside == 1 && _worked)
            {
                _worked = false;
                return (true, null);
            }

            return (false, Left());
        }
    }

    /// <summary>One part leaving, nothing followed: the last to leave lets the hold go, so the next to enter takes it again.</summary>
    private void Leave()
    {
        IDisposable? release;

        lock (_gate)
        {
            release = Left();
        }

        release?.Dispose();
    }

    /// <summary>One part has left, the gate held: the hold to let go where it was the last, the next to enter taking it again; null else.</summary>
    private IDisposable? Left()
    {
        if (--_inside > 0 || _taking is not { } taken)
        {
            return null;
        }

        _taking = null;
        _worked = false;

        return taken.IsCompletedSuccessfully ? taken.Result : null;
    }

    /// <summary>One part's place in the hold, which leaves it once.</summary>
    private sealed class Inside(SharedTreeHold hold) : IAsyncDisposable
    {
        private int _left;

        public ValueTask DisposeAsync() => Interlocked.Exchange(ref _left, 1) == 0 ? hold.LeaveAsync() : ValueTask.CompletedTask;
    }

    /// <summary>The place of a part that holds nothing of the tree, which it leaves at no cost.</summary>
    private sealed class Nowhere : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

/// <summary>
/// Decides the operating system's isolation the work of one leg this machine runs is held inside
/// (<see cref="LegRunRequest.Isolation"/>): each leg's own, for each works in a tree of its own - the step's tree, or its
/// copy of it. The run's records it keeps are the tool's own, which nothing the leg runs writes.
/// </summary>
public interface ILegIsolation
{
    /// <summary>The isolation the phases of the leg that works in <paramref name="legTree"/> run inside, or why none.</summary>
    /// <param name="legTree">The tree the leg works in.</param>
    /// <param name="writes">
    /// What the leg's work writes inside its tree's configuration directory, written there and nothing else of it
    /// (<see cref="LegWorkload.WritesIn"/>): each action's build directory for the run and the leg.
    /// </param>
    /// <param name="starts">What the leg's work starts that this machine's isolation may not serve, for which the leg alone is refused.</param>
    /// <param name="cancellationToken">Stops the questions of the trees.</param>
    Task<Agents.Isolation.ExecutionIsolation> ForLegAsync(string legTree, IReadOnlyList<string> writes, IReadOnlyList<IsolatedStart> starts, CancellationToken cancellationToken);

    /// <summary>
    /// The isolation of the work of a leg placed in the WSL distribution <paramref name="distribution"/>: none, which the
    /// configuration's mode refuses or runs saying so (<see cref="Agents.Isolation.ExecutionIsolation.InDistribution"/>).
    /// </summary>
    /// <param name="distribution">The distribution.</param>
    Agents.Isolation.ExecutionIsolation ForDistribution(string distribution);
}

/// <summary>
/// What a command refuses of a leg before its work starts that does not wait on the leg's build: asked before the leg
/// waits for its machine's slot (<see cref="LegRunRequest.AdmissionCheck"/>).
/// </summary>
/// <param name="Here">
/// Asks it of a leg this process runs, given the leg's work as it would start, its build not yet made, and nothing of it
/// begun: what refuses it throws the refusal, as the work would.
/// </param>
/// <param name="OnHost">
/// What the command is given after <see cref="LegRunRequest.RemoteArguments"/> to ask it on the host of a leg another
/// machine's process runs and this machine admits - a WSL distribution's - in the host's copy and by its own values, and
/// run nothing.
/// </param>
public sealed record LegAdmissionCheck(Func<LegWork, CancellationToken, Task> Here, IReadOnlyList<string> OnHost);

/// <summary>One unit of a leg's work asking its machine to take it: an arm of a sweep, or a shard of its tests.</summary>
/// <param name="Unit">The unit, as the machine's record of its class names it after its leg: <c>leg/unit</c>.</param>
/// <param name="Room">What the unit needs of the machine's room, where something says; <see langword="null"/> where nothing does.</param>
/// <param name="Settle">Whether it settles before it starts where another leg holds a slot (<see cref="AdmissionRequest.Settle"/>).</param>
public sealed record UnitAdmission(string Unit, RoomNeed? Room = null, bool Settle = true)
{
    /// <summary>
    /// The class of the machine's queue it asks: the heavy class for a unit in the place of its leg, and the process class
    /// for one its leg runs beside others while the leg holds its own heavy slot.
    /// </summary>
    public DispatchClassName Class { get; init; } = DispatchClassName.Heavy;

    /// <summary>
    /// What the memory it takes is kept as among its leg's units, where it is counted by itself and is one of several alike (<see cref="AdmissionRequest.CountedAs"/>): a sweep's
    /// arms, and its workers; <see langword="null"/> where it is counted with its leg.
    /// </summary>
    public string? CountedAs { get; init; }

    /// <summary>Whether it waits for a slot (<see cref="AdmissionRequest.Waits"/>).</summary>
    public bool Waits { get; init; } = true;

    /// <summary>Whether, let start without a wait, its line says so (<see cref="AdmissionRequest.SaysAdmittedAtOnce"/>).</summary>
    public bool SaysAdmittedAtOnce { get; init; } = true;

    /// <summary>
    /// Whether, of a leg a WSL distribution runs for the machine it runs on, the unit is let start by that machine, which
    /// holds its slot there (<see cref="Hosts.HostAgentRequest.AsksForSlots"/>): a heavy program does; a shard is let run by
    /// its leg's grant (<see cref="LegWork.GrantShards"/>), which holds its slot there already.
    /// </summary>
    public bool AsksTheDispatcher { get; init; }

    /// <summary>
    /// Why its program is heavy, where the command's own words do not show it
    /// (<see cref="Execution.CommandsRun.Why"/>, which names each cause): said after each line its admission says, and after its refusal
    /// (<see cref="AdmissionRequest.Why"/>), on this machine or on the one a WSL leg asks (<see cref="ShardsNote.Why"/>);
    /// <see langword="null"/> where nothing says why.
    /// </summary>
    public string? Why { get; init; }

    /// <summary>
    /// A heavy program its leg runs whole - a phase of its build, its tests where they are not split, a runner's step, a
    /// set-up's command, a sweep's build or run - by the name <paramref name="unit"/>: it holds one of its machine's process
    /// slots for exactly its run, asked of the machine that sent the leg where the leg runs in a WSL distribution of it, and
    /// its leg's line says nothing of one it took without a wait.
    /// </summary>
    /// <param name="unit">The program's name among its leg's units.</param>
    /// <param name="waits">
    /// Whether it waits for a slot: false for one whose run lowers its machine's load - a set-up's down command - which takes
    /// one free at once or runs without (<see cref="Execution.UnansweredSlots.FreeSlotAsync"/>).
    /// </param>
    /// <param name="why">Why it is heavy, where something says (<see cref="Why"/>).</param>
    public static UnitAdmission HeavyProgram(string unit, bool waits = true, string? why = null)
        => new(unit) { Class = DispatchClassName.Process, SaysAdmittedAtOnce = false, AsksTheDispatcher = true, Waits = waits, Why = why };
}

/// <summary>What one leg is asked to do once its tree is ready.</summary>
/// <param name="Leg">The placed leg.</param>
/// <param name="Context">The repository and its configuration.</param>
/// <param name="RunId">This run's id, which every log is scoped to.</param>
/// <param name="RunDirectory">Where this run's logs go.</param>
/// <param name="Time">Whether to report the profile timing.</param>
public sealed record LegWork(
    PlacedLeg Leg,
    HarnessContext Context,
    RunId RunId,
    string RunDirectory,
    bool Time)
{
    /// <summary>
    /// Asks the machine the leg's work runs on to take one unit of it, by the admission a heavy leg is taken by, where
    /// this process is on that machine: holding its slot, and any room it claimed, until the answer is disposed;
    /// <see langword="null"/> where nothing is asked. Asked by a command whose workload admits each unit
    /// (<see cref="LegWorkload.AdmitsEachUnit"/>), which holds no slot for the leg, where the machine declares admission;
    /// and of the process class by each shard of a leg's tests, whose leg holds its own, whether or not it does, and by each
    /// heavy program its work runs whole (<see cref="UnitAdmission.HeavyProgram"/>).
    /// </summary>
    public Func<UnitAdmission, CancellationToken, Task<Admission?>> AdmitUnit { get; init; } = (_, _) => Task.FromResult<Admission?>(null);

    /// <summary>Whether the leg is the run's only one, so the line the run ends on is its line (<see cref="LegLedger.OneLeg"/>).</summary>
    public bool Alone { get; init; }

    /// <summary>
    /// How the memory of the machine the leg's work runs on holds back each shard of its tests that would run beside
    /// another, where this process is on that machine and the machine declares admission; <see langword="null"/> where
    /// either is not so, and no shard is held back by it.
    /// </summary>
    public UnitMemory? Memory { get; init; }

    /// <summary>Says what the leg is doing now, under its own name.</summary>
    public Action<string> Progress { get; init; } = _ => { };

    /// <summary>
    /// Keeps what a work item's changes chose of the leg's tests as it is chosen, before any of them runs
    /// (<see cref="Execution.LegLedger.Chose"/>), so the leg's line says it whatever ends its work.
    /// </summary>
    public Action<Testing.Affected.AffectedLeg> Chose { get; init; } = _ => { };

    /// <summary>
    /// The turns the leg's shards take, with those of the run's other legs (<see cref="ShardShares.Turns"/>); of a leg
    /// another machine dispatched here, the most it lets run at once (<see cref="Dispatch.ShardsAtOnce"/>).
    /// <see langword="null"/> where any number may.
    /// </summary>
    public ShardTurns? Turns { get; init; }

    /// <summary>
    /// Asks the machine that dispatched the leg here how many of its shards may run at once, of as many as could, once they
    /// are ready to start: none starts before it answers, and it is told once none runs any more, as the answer is
    /// disposed. A place the walk could not see past that machine met holding them is raised as it came, kept with the
    /// leg's slot asks (<see cref="UnansweredSlots.GrantShards"/>). <see langword="null"/> where it is not asked
    /// (<see cref="Dispatch.AsksForShards"/>).
    /// </summary>
    public Func<int, CancellationToken, Task<ShardGrant>>? GrantShards { get; init; }

    /// <summary>
    /// Which developer environment the leg's toolchain names was set up for its work, on the machine running it;
    /// <see langword="null"/> where it names none.
    /// </summary>
    public DeveloperEnvironmentFact? DeveloperEnvironment { get; init; }

    /// <summary>Whether the leg's build goes on past the units that fail to build (<see cref="LegRunRequest.KeepGoing"/>).</summary>
    public bool KeepGoing { get; init; }

    /// <summary>
    /// The build of the leg its work runs, as the run was asked to build it: the leg's own (<see cref="PlacedLeg.BuildRequestFor(HarnessConfig, string, bool)"/>),
    /// going on past its failing units where the run was asked to, and reading the tree's .harness-config where its work
    /// does (<see cref="HarnessContext.Committed"/>). Made here, once, for every command that builds a leg, so the run's
    /// options reach each of their builds or none - and each phase of each holds one of its machine's process slots for its
    /// run, asked as every unit of the work is (<see cref="AdmitUnit"/>).
    /// </summary>
    /// <param name="time">Whether the build reports its profile timing.</param>
    /// <exception cref="HarnessException">The leg builds nothing; see <see cref="PlacedLeg.BuildableProject"/>.</exception>
    public BuildRequest BuildRequest(bool time = false)
        => Leg.BuildRequestFor(Context.Config, RunDirectory, time) with
        {
            KeepGoing = KeepGoing,
            ProcessSlot = (phase, token) => AdmitUnit(UnitAdmission.HeavyProgram(phase), token),
            Committed = Context.Committed,
        };
}

/// <summary>
/// What every leg-running command shares: selecting legs, measuring the hosts, refusing what cannot
/// run, taking the locks, syncing each tree once, running the legs together, and reporting a ledger.
/// </summary>
/// <remarks>
/// One implementation for <c>build</c>, <c>test</c>, <c>run</c> and <c>check-mutations</c>, so the isolation
/// rules cannot hold for one command and not another. Each command supplies only what a leg actually does.
/// </remarks>
public sealed class LegRunService(
    IHarnessContextLoader contextLoader,
    LegsService legsService,
    LegExecutor legExecutor,
    RunLock runLock,
    LogOwnership logOwnership,
    ISyncService syncService,
    ISyncTransportFactory transportFactory,
    RemoteLegRunner remoteLegs,
    LegAdmission admission,
    IWslPageCache pageCache,
    IRepositoryTrees trees,
    KeepAwake keepAwake,
    DeveloperEnvironmentProvider developerEnvironments,
    ProgramFloors programFloors,
    Git.IGitClient gitClient,
    Platform.IPathBudget pathBudget,
    IFileSystem fileSystem,
    IHostPlatform platform,
    IFilePermissions filePermissions,
    IWindowsPlaces windows,
    IHarnessOutput output,
    RunStops stops,
    RunStates states,
    LeftOnHosts leftOnHosts,
    MachineSettingsFile machineSettings,
    CommandOrigin? origin = null,
    LegSetUps? setUps = null,
    HostNotes? notes = null,
    HostAsks? asks = null,
    TimeProvider? clock = null,
    UnusedVariants? unused = null,
    HostVariantRecord? sent = null,
    IProcessContext? process = null)
{
    private readonly IHarnessContextLoader _contextLoader = contextLoader;
    private readonly IProcessContext _process = process ?? new ProcessContext();
    private readonly LegsService _legsService = legsService;
    private readonly LegExecutor _legExecutor = legExecutor;
    private readonly RunLock _runLock = runLock;
    private readonly LogOwnership _logOwnership = logOwnership;
    private readonly ISyncService _syncService = syncService;
    private readonly ISyncTransportFactory _transportFactory = transportFactory;
    private readonly RemoteLegRunner _remoteLegs = remoteLegs;
    private readonly LegAdmission _admission = admission;
    private readonly IWslPageCache _pageCache = pageCache;
    private readonly IRepositoryTrees _trees = trees;
    private readonly KeepAwake _keepAwake = keepAwake;
    private readonly DeveloperEnvironmentProvider _developerEnvironments = developerEnvironments;
    private readonly ProgramFloors _programFloors = programFloors;
    private readonly Git.IGitClient _gitClient = gitClient;
    private readonly Platform.IPathBudget _pathBudget = pathBudget;
    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly IHostPlatform _platform = platform;

    /// <summary>Whether a file is one a command's start would run: the predicate a set-up's confinement reads its program by.</summary>
    private readonly IFilePermissions _filePermissions = filePermissions;
    private readonly IWindowsPlaces _windows = windows;
    private readonly IHarnessOutput _output = output;

    /// <summary>What this machine declares of itself, which wins over what config.json declares for it.</summary>
    private readonly MachineSettingsFile _machineSettings = machineSettings;

    /// <summary>
    /// The other trees' idle builds a leg short of room removes, where its machine says so: one leg at a time on a
    /// filesystem, as the machine's heavy-leg records the admission reads hold it.
    /// </summary>
    private readonly IdleBuilds _idleBuilds = new(runLock, fileSystem, admission.Records, TimeProvider.System, new Space.RepositoryLoss(gitClient, fileSystem, platform, output));

    /// <summary>Who the command runs for: on a host, the run of the machine that asked, which its legs' slots are recorded under.</summary>
    private readonly CommandOrigin _origin = origin ?? CommandOrigin.Typed;

    /// <summary>What brings a leg's set-ups up and down, where its run is asked to set up.</summary>
    private readonly LegSetUps? _setUps = setUps;

    /// <summary>What tells the machine that dispatched this run to this host how its legs' admission here goes, as notes.</summary>
    private readonly HostNotes? _notes = notes;

    /// <summary>What asks that machine how many of a leg's shards may run at once here, where it says.</summary>
    private readonly HostAsks? _asks = asks;

    /// <summary>The stop another process asks of a run (<c>stop-run</c>), which the run looks for while it owns its directory.</summary>
    private readonly RunStops _stops = stops;

    /// <summary>Reads how far the legs a stop left had come, from the records they left.</summary>
    private readonly RunStates _states = states;

    /// <summary>Brings back what they left on the hosts that ran them.</summary>
    private readonly LeftOnHosts _leftOnHosts = leftOnHosts;

    /// <summary>Times the waits between the tries a stage on a host lost under it is given (<see cref="HostOutages.StageAsync{T}"/>).</summary>
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    /// <summary>Takes away what variants no leg names any more left in the trees and on the hosts a run reached; <see langword="null"/> where nothing does.</summary>
    private readonly UnusedVariants? _unused = unused;

    /// <summary>Keeps which variants are built on which host; <see langword="null"/> where nothing does.</summary>
    private readonly HostVariantRecord? _sent = sent;

    /// <summary>
    /// Runs <paramref name="work"/> on every selected leg and reports the ledger.
    /// </summary>
    /// <param name="commandName">The command reporting, which prefixes every line it writes.</param>
    /// <param name="runId">
    /// The run, begun and said by the command that asks for it before anything could refuse it, which every record and
    /// the ledger name.
    /// </param>
    /// <param name="request">What the command was asked to do.</param>
    /// <param name="work">What one leg does once its tree is ready.</param>
    /// <param name="cancellationToken">Stops the run.</param>
    public async Task<CommandOutcome> RunAsync(
        string commandName,
        RunId runId,
        LegRunRequest request,
        Func<LegWork, CancellationToken, Task<LegEntry>> work,
        CancellationToken cancellationToken = default)
        => (await ExecuteAsync(commandName, runId, request, work, cancellationToken).ConfigureAwait(false))
            .ToOutcome(request.Json, _output.Shown);

    /// <summary>
    /// What a command's <c>--force-lock</c> takes (<see cref="LockForcing"/>): where given, every hold of the locks its legs may
    /// take, and the owner of its run's directory, as they stand now. Asked first of all by whatever makes a
    /// <see cref="LegRunRequest"/>, before it reads what changed or anything else that takes time, so nothing taken meanwhile
    /// is.
    /// </summary>
    /// <param name="directory">The directory the command was invoked in.</param>
    /// <param name="force">What the command's option comes to.</param>
    /// <param name="runId">The run, whose directory it claims.</param>
    /// <param name="cancellationToken">Stops the reading of the repository.</param>
    internal async Task<LockForcing> ForcingAsync(string directory, LockForce force, RunId runId, CancellationToken cancellationToken)
    {
        if (force != LockForce.Given)
        {
            return force == LockForce.Offered ? LockForcing.Offered : LockForcing.Unoffered;
        }

        var layout = (await _contextLoader.LoadAsync(directory, cancellationToken).ConfigureAwait(false)).Layout;

        return LockForcing.Given(_runLock.Stood(layout), _logOwnership.Stood(layout.RunDirectory(runId.Value)));
    }

    /// <summary>
    /// Places the legs <paramref name="request"/> selects, as <see cref="ExecuteAsync"/> places them, and asks
    /// <see cref="LegRunRequest.AdmissionCheck"/> of each this process runs, as it is asked before the leg waits for its
    /// slot - with nothing synced, locked, admitted or run, and no run kept: what the machine a WSL distribution runs on asks
    /// of the distribution before it takes the slot of a leg the distribution runs.
    /// </summary>
    /// <param name="request">What the command was asked to do, with the check it asks of each leg.</param>
    /// <param name="cancellationToken">Stops the survey and the checks.</param>
    /// <returns>The legs checked, by name: a leg that could not be placed is left to the run, which says why.</returns>
    /// <exception cref="HarnessException">The run, or the check of one of its legs, refused.</exception>
    public async Task<IReadOnlyList<string>> CheckBeforeAdmissionAsync(LegRunRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var (context, placed, _) = await PlaceAsync(request, commandName: null, cancellationToken).ConfigureAwait(false);
        var runs = placed.Where(leg => !leg.Dispatched).ToList();

        if (request.AdmissionCheck is { } check)
        {
            // Under a run of its own that is never begun: what the check works out from the run - where an action's
            // working space would be - is the shape of every run's, and nothing of it is made.
            var runId = RunId.New();
            var runDirectory = context.Layout.RunDirectory(runId.Value);

            foreach (var leg in runs)
            {
                await check.Here(new LegWork(leg, RunsIn(context, leg), runId, runDirectory, request.Time) { KeepGoing = request.KeepGoing }, cancellationToken).ConfigureAwait(false);
            }
        }

        return [.. runs.Select(leg => leg.Name)];
    }

    /// <summary>
    /// The repository, and the legs <paramref name="request"/> selects placed on the hosts measured for them, with the
    /// lines of those no host could take - after what the whole run would refuse before any host is measured.
    /// </summary>
    private async Task<(HarnessContext Context, IReadOnlyList<PlacedLeg> Placed, IReadOnlyList<LegEntry> Skipped)> PlaceAsync(
        LegRunRequest request,
        string? commandName,
        CancellationToken cancellationToken)
    {
        // As the commit the tree's HEAD named as a leg tool's call began, before its check, holds it, where a leg tool's run is placed
        // (LegRunRequest.Committed).
        var context = await _contextLoader.LoadAtAsync(request.Directory, request.Committed, cancellationToken).ConfigureAwait(false);

        // A leg tool's run runs what its commit holds, in the tree that commit is of: a leg the commit's configuration has
        // act on another tree - one naming a worktree - would run what that tree holds now, which no check looked at, and
        // a copy of it would be made from no commit. Refused in words before any host is measured, every such leg the run
        // selects named in the one refusal, so the copy of a tree the commit is not of stays the defect it is
        // (ReadSourcesAsync).
        if (request.Committed is { } committed)
        {
            var elsewhere = LegSelection.Resolve(context.Config, request.LegNames).Legs
                .Select(leg => (leg.Name, Tree: LegTrees.Here(context, leg.Leg, request.Here)))
                .Where(leg => !Of(committed, leg.Tree))
                .ToList();

            if (elsewhere.Count > 0)
            {
                var acting = elsewhere is [var one]
                    ? $"The leg '{one.Name}' acts on the worktree '{one.Tree}', not on '{committed.Tree}'"
                    : $"The legs {string.Join(", ", elsewhere.Select(leg => $"'{leg.Name}' (the worktree '{leg.Tree}')"))} act on worktrees other than '{committed.Tree}'";

                throw new HarnessException(
                    HarnessExit.Refused,
                    $"{acting}, whose commit {committed.Commit} a leg tool's call runs: {(elsewhere.Count == 1 ? "that worktree holds" : "each holds")} "
                        + $"what was written there since, which no check looked at. Select {(elsewhere.Count == 1 ? "a leg that names" : "legs that name")} "
                        + "no worktree. Nothing was run.");
            }
        }

        // Asked of the legs the command line selects, before any host is measured: a run asked to set up that nothing it
        // runs names a set-up for, or with a line a leg's system cannot start, would otherwise be found out leg by leg,
        // each after its tree was synced and its earlier set-ups brought up. Their commands are read as the tree's HEAD holds
        // them: never while its .harness-config differs from HEAD (HarnessConfigAtHead) - and, for a leg tool's run, as the
        // commit the tree's HEAD named as the call began, before its check, holds them, read so above, with no second look
        // a write could race.
        if (request.Workload.SetUp)
        {
            SetUpsOrRefuse().Require(context.Config, context.Layout.RepositoryRoot, LegSelection.Resolve(context.Config, request.LegNames).Legs, request.Workload);

            if (request.Committed is null)
            {
                await HarnessConfigAtHead.RequireAsync(_gitClient, _fileSystem, context, LegSetUps.Option, cancellationToken).ConfigureAwait(false);
            }
        }

        // And a run asked to go on past failing units, for the same reason: a leg whose build tool has no known way, or a
        // run that builds none of its legs, would otherwise be found out once its hosts were measured and its trees synced.
        if (request.KeepGoing)
        {
            KeepGoing.Require(context.Config, LegSelection.Resolve(context.Config, request.LegNames).Legs, request.Workload);
        }

        // Hosts are measured before anything runs, and DssHarness on each is brought to this
        // machine's build there, so a leg never starts on a host that turns out not to answer. A leg that names no host goes
        // where it ends first, and one that uses what an earlier command left - its build, or the tree already staged - to the
        // machine that holds it (LegPlacing).
        var report = await _legsService
            .CheckAsync(request.Directory, request.LegNames, request.Workload, request.Here, request.LocalTrees, request.Committed, commandName is null ? null : PlacingOf(request, commandName), cancellationToken)
            .ConfigureAwait(false);

        // Read only where a leg is to work in a copy made here, on a machine that holds a path to a limit.
        var copied = _pathBudget.Bounds(context.Config.Worktrees.PathLimit)
            ? report.Placements.Where(placement => placement.Runnable && LegTrees.InLocalCopy(context, placement.Leg.Leg, report.Here, report.LocalTrees) && LegTrees.BuildsHere(placement.Leg.Leg, _platform.PlatformKey)).ToList()
            : [];
        var reserves = await PathReserves.ReadAsync(
            context,
            [.. copied.Select(placement => (VariantKey.For(context.Config, placement.Leg.Leg, _platform.PlatformKey), VariantKey.ProjectFor(context.Config, placement.Leg.Leg)))],
            token => _trees.HereAsync(context, report.Here, token),
            _gitClient,
            _fileSystem,
            line => _output.Warn(LegsService.CommandName, line),
            cancellationToken).ConfigureAwait(false);
        var placed = LegRunPlan.From(context, report, _platform, _pathBudget, reserves, out var skipped);

        return (context, placed, skipped);
    }

    /// <summary>
    /// How <paramref name="request"/>'s legs that name no host are placed; <see langword="null"/> where the command, or its
    /// runner, says that they work here - in the tree itself, or in this machine's copy of it.
    /// </summary>
    private static LegPlacing? PlacingOf(LegRunRequest request, string commandName)
        => request.LocalTrees != LocalTrees.AsConfigured ? null : new LegPlacing(
            TimedAs(request, commandName),
            request.Workload is { Test: true, Build: false } ? LegUses.Build : request.UseStaged ? LegUses.Tree : LegUses.Nothing);

    /// <summary>
    /// Whether <paramref name="leg"/> works in the directory a later command that names neither looks in: not in a sweep's
    /// workers, nor in a copy of its own on a host, nor here in place or in a copy where the configuration says the other. What
    /// is built elsewhere is no newer build of what a test or a clean finds there.
    /// </summary>
    private static bool LeavesWhereItIsLookedFor(HarnessContext context, LegRunRequest request, PlacedLeg leg)
        => request.Workload is { CopyOnHosts: false, AdmitsEachUnit: false }
            && (leg.Dispatched || leg.LocalCopy == LegTrees.InLocalCopy(context, leg.Leg, request.Here, LocalTrees.AsConfigured));

    /// <summary>What a leg's times are kept by: the command, and what work of it each leg runs.</summary>
    private static string TimedAs(LegRunRequest request, string commandName) => request.WorkOf is { } work ? $"{commandName} {work}" : commandName;

    /// <summary>
    /// Whether <paramref name="tree"/> is the tree <paramref name="committed"/>'s commit is of, matched by where each leads,
    /// links resolved on both sides - so a tree reached through a link, a linked worktrees root, is the tree its commit was
    /// taken of: the one rule a leg tool's run judges the tree a leg acts on, and a copy is made from, by.
    /// </summary>
    private bool Of(CommittedHarness committed, string tree)
        => PathContainment.LeadToOnePlace(_fileSystem, tree, committed.Tree, _platform.PathComparison);

    /// <summary>
    /// The repository as a leg's work runs by it: a context made for the leg's copy, where it works in one - whose tree is
    /// the copy, and whose machine state, values, secrets and the lock among it, stays where this machine keeps it - and the
    /// repository's own otherwise.
    /// </summary>
    private HarnessContext RunsIn(HarnessContext context, PlacedLeg leg)
        => leg.LocalCopy ? _contextLoader.ForCopy(context, leg.HostTreeRoot) : context;

    /// <summary>
    /// Runs <paramref name="work"/> on every selected leg and answers what it reached, in the terms its caller answers
    /// in: what the build, test and run use cases answer with - which a step of an orchestrator run will call - and the
    /// commands' own bodies below them.
    /// </summary>
    /// <param name="commandName">The command reporting, which prefixes every line it writes.</param>
    /// <param name="runId">
    /// The run, begun and said by the command that asks for it before anything could refuse it, which every record and
    /// the ledger name.
    /// </param>
    /// <param name="request">What the command was asked to do.</param>
    /// <param name="work">What one leg does once its tree is ready.</param>
    /// <param name="cancellationToken">Stops the run.</param>
    public async Task<LegRunResult> ExecuteAsync(
        string commandName,
        RunId runId,
        LegRunRequest request,
        Func<LegWork, CancellationToken, Task<LegEntry>> work,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(commandName);
        ArgumentNullException.ThrowIfNull(runId);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(work);

        (HarnessContext Context, IReadOnlyList<PlacedLeg> Legs)? reached = null;
        var result = await ExecutedAsync(commandName, runId, request, work, (context, legs) => reached = (context, legs), cancellationToken).ConfigureAwait(false);

        // On a host the machine that sent the legs asks for it, by its own records.
        if (_unused is not null && request.Here is null && reached is var (at, placed))
        {
            await TakeUnusedAsync(commandName, _unused, at, placed, cancellationToken).ConfigureAwait(false);
        }

        return result;
    }

    /// <summary>
    /// Takes away what variants no leg names any more left in the trees of <paramref name="placed"/>, and on the hosts they reached:
    /// nothing else would, for a person may never run an orchestrator, whose end does it for the whole repository
    /// (<see cref="RunLeftovers"/>). The legs are over: what cannot go is said, and changes nothing of what they came to.
    /// </summary>
    private async Task TakeUnusedAsync(string commandName, UnusedVariants unused, HarnessContext context, IReadOnlyList<PlacedLeg> placed, CancellationToken cancellationToken)
    {
        try
        {
            var trees = placed.Select(leg => leg.TreeRoot).Distinct(_platform.PathComparer()).Select(tree => new RepositoryTree(tree, RepositoryTree.Of(context, tree, _platform.PathComparison))).ToList();
            var hosts = placed.Where(leg => leg.Dispatched).Select(leg => leg.Host.Host.ToString()).ToHashSet(StringComparer.Ordinal);
            IReadOnlyList<SpaceRemoval> taken =
            [
                .. await unused.TakeHereAsync(context, trees, cancellationToken).ConfigureAwait(false),
                .. hosts.Count > 0 ? await unused.TakeOnHostsAsync(context, hosts, cancellationToken).ConfigureAwait(false) : [],
            ];

            foreach (var line in LeftoversTaken.Lines(taken))
            {
                _output.Info(commandName, line);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The next run of these legs takes them.
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || KnownCauses.Answerable(ex))
        {
            _output.Warn(commandName, $"what variants no leg names any more left could not all be looked for: {ReportText.Sentence(ex.Message)}");
        }
    }

    private async Task<LegRunResult> ExecutedAsync(
        string commandName,
        RunId runId,
        LegRunRequest request,
        Func<LegWork, CancellationToken, Task<LegEntry>> work,
        Action<HarnessContext, IReadOnlyList<PlacedLeg>> reached,
        CancellationToken cancellationToken)
    {
        var (context, placed, skipped) = await PlaceAsync(request, commandName, cancellationToken).ConfigureAwait(false);
        var factor = context.Config.Defaults.DurationWarningFactor;

        if (placed.Count == 0)
        {
            var nothing = LegRunPlan.NothingRuns(skipped, request.NothingRunsExit);

            // Before the run has a directory: there is none to name.
            return Stopped(commandName, request, runId, nothing.ExitCode, nothing.Message, LedgerReport.From(skipped, factor), nothing.Details ?? [], runDirectory: null);
        }

        // Before any copy is made: a tree whose .legs git does not ignore would have every copy a run made there committed
        // by git add -A, so the run is refused naming init, with nothing made - as a sweep is for the workers it makes
        // (SlotIgnored) - not even the run's directory of records. Not asked on what is already staged, which makes nothing.
        if (!request.UseStaged)
        {
            foreach (var tree in placed.Where(leg => leg.LocalCopy).GroupBy(leg => leg.TreeRoot, _platform.PathComparer()))
            {
                if (await SlotIgnored.RefusalAsync(
                        _gitClient,
                        tree.Key,
                        $"{HarnessLayout.LegsDirectoryName}/{tree.First().Variant.CopyKey}",
                        $"the copies of '{tree.Key}' its legs work in",
                        cancellationToken)
                    .ConfigureAwait(false) is { } unignored)
                {
                    throw new HarnessException(HarnessExit.Refused, $"{unignored} Nothing was run.");
                }
            }
        }

        var runDirectory = context.Layout.RunDirectory(runId.Value);

        // The run's own record stands in front of the caller's watch, told all it is told: whoever asks what this run is
        // doing, here or from another process, reads it there.
        using var record = new RunLog(_fileSystem, _output, _clock, commandName, request.Watch);
        request = request with { Watch = record, WaitsForLocks = request.WaitsForLocks || _origin.Dispatched is { WaitsForLocks: true } };

        // Each try a leg's work makes of an ssh host lost under it is kept in the leg's records as it is made, so a run
        // killed while it waits still has every try.
        var ledger = new LegLedger(
            _output,
            commandName,
            dispatched: request.Here is not null,
            record,
            new OutageRecords(_fileSystem, runDirectory, _output, commandName),
            _clock);

        RunRecordsIgnore.Keep(_fileSystem, context.Layout);

        foreach (var entry in skipped)
        {
            ledger.Record(entry);
        }

        LegRunPlan.KeepAsked(ledger, placed);

        // Said before anything syncs, whether the command named its legs or not: where a leg reaches a host, which tree each
        // leg works in and which copy on which host each is synced to - so a reader sees whose copy its legs will write into
        // before they write. Nothing is refused for it; a run whose legs stay on this machine says nothing.
        var copies = CopiesOf(context, placed, request.UseStaged);

        ledger.Copies(copies);

        reached(context, placed);

        // Every refusal of the whole run is asked above: once taken, the claim is followed at once by the try below that
        // gives it up, so no run that ended here - whatever ended it, what the caller's watch was told among it - leaves it
        // held for the next run to call abandoned.
        var claim = await _logOwnership.ClaimAsync(runDirectory, runId, request.ForceLock, cancellationToken).ConfigureAwait(false);

        if (!claim.Taken)
        {
            // Two runs writing one set of logs would each read the other's output as its own, which
            // is why this is its own verdict and its own exit code rather than a lock refusal - and
            // the verdict of every leg this run would have started. Nor is it waited out as a lock is:
            // the remedy is to point this run elsewhere, so it carries no cause a caller would retry on.
            var held = $"another run owns '{runDirectory}': {claim.HeldBy}";

            return Stopped(
                commandName,
                request,
                runId,
                LegExit.LogHeld,
                held,
                LedgerReport.From([.. skipped, .. placed.Select(leg => leg.Entry(LegVerdict.LogHeld, held))], factor, copies: copies),
                [$"logs: {runDirectory}"],
                runDirectory);
        }

        // The watch for a stop asked of the run, and the run's own token that both it and an interrupt cancel, once the
        // watch has begun; and each tree as it was read for its copies, where any leg works in one.
        RunStopWatch? stop = null;
        CancellationTokenSource? stopping = null;
        IReadOnlyDictionary<string, Task<SyncSource>>? sources = null;

        try
        {
            // Made as it was claimed: a front end is told where the run's records are as they begin, not only once it ends,
            // and so is the caller's watch - a step of an orchestrator run keeps it, so a crash while the legs work is closed
            // where their records last moved.
            _output.Publish(new RecordWritten("run directory", runDirectory));
            record.Began(runId, runDirectory);

            // Before any leg reads its tree - the reading for the copies below among it: a leg in a copy reads the tree only
            // until its copy is made, and one in the tree itself until it ends.
            record.Placed([.. placed.Select(leg => new LegPlace(leg.Name, leg.Synced) { Host = leg.Dispatched && request.Here is null ? leg.Host.Host.ToString() : null })]);

            // A leg another machine dispatched here is held to the count that machine gave it. Under a process slot, which
            // holds one process at once, the run's shards run one at a time, wherever they run.
            if (request.Split is not null
                && (_admission.UnderAProcessSlot ? 1 : request.Here is null ? request.ShardsAtOnce : _origin.Dispatched?.ShardsAtOnce) is { } shardsAtOnce)
            {
                request = request with { Shares = ShardShares.Of(shardsAtOnce, placed.Count) };
            }

            // A stop another process asks of the run (stop-run) is looked for from here, where the run owns its directory, to
            // where its legs end, and stops the run as an interrupt does: the run's own token is the one both cancel.
            stop = _stops.Watch(runDirectory, commandName, cancellationToken);
            stopping = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, stop.Stopping);

            // Trees another run holds, by tree: a verdict for the legs that need one, as a variant
            // another run holds is, and no end to the legs that do not.
            var lockedTrees = new ConcurrentDictionary<string, LoneLockAttempt>(LegPlan.TreeKeyComparer);

            // The hosts' copies of the tree the legs' own copies are kept in, each synced once a run where it is not there yet.
            var holders = new ConcurrentDictionary<string, Lazy<Task<LoneLockAttempt?>>>(LegPlan.TreeKeyComparer);

            // A run on this machine that ended holding its own directory - most likely killed, or stopped with its
            // machine - may have written no verdict, and nothing would ever claim that directory again: said here, once,
            // and let go. Inside this try, so that whatever happens in it, this run's own directory is still given up. A
            // stop asked of such a run that it never took goes with it: nothing will take it now.
            _ = _stops.ReleaseAbandonedBeside(runDirectory, context.Layout.RunDirectory, commandName);

            // Left out entirely where nothing is remote, or where the run acts on what each host already holds
            // (--use-staged), rather than supplied and made to do nothing: the executor reports a sync transition per
            // tree, and a run that never leaves this machine should not announce a transfer it did not make. Nothing is
            // read for carrying then either.
            Func<string, CancellationToken, Task>? syncTree = null;

            // What the run holds of the trees its legs read and work in, taken once for every part that holds it at once, and
            // what follows its writes of the tree, run inside it.
            var treeHold = new SharedTreeHold(request.TreeHold, request.TreeWritten);

            if (!request.UseStaged && placed.Any(leg => leg.Synced))
            {
                IReadOnlyDictionary<string, Task<SyncSource>> read;

                // Read while the run holds the trees, before any leg waits for its slot: so a copy is made of the tree as
                // it stood at one moment, never of one a fold was part way through writing.
                var reading = await treeHold.EnterAsync(works: false, stopping.Token).ConfigureAwait(false);

                await using (reading.ConfigureAwait(false))
                {
                    read = sources = await ReadSourcesAsync(placed, request.Committed, commandName, stopping.Token).ConfigureAwait(false);
                }

                syncTree = (treeKey, token) => SyncTreeAsync(context, placed, treeKey, runId, request, read, lockedTrees, holders, ledger, token);
            }

            LegExecution execution;

            try
            {
                execution = await _legExecutor
                    .RunAsync(
                        new LegExecutionRequest
                        {
                            Legs = [.. placed.Select(leg => leg.ToPlan())],
                            MaxParallelLegs = context.Config.Defaults.MaxParallelLegs,
                            MaxParallelLegsTotal = context.Config.Defaults.MaxParallelLegsTotal,
                            SyncTree = syncTree,
                            RunLeg = async (plan, token) =>
                            {
                                // Every phase of the leg's work, its set-ups' among them, is told the run's own record under the leg's name.
                                using var phases = PhaseWatch.Enter(record.PhasesOf(plan.Name));

                                return await RunLegAsync(
                                    context, placed, plan, runId, runDirectory, request, work, commandName, ledger, lockedTrees, sources, treeHold, token).ConfigureAwait(false);
                            },
                        },
                        ledger,
                        stopping.Token)
                    .ConfigureAwait(false);
            }
            catch (HarnessException ex) when (KnownCauses.Answerable(ex))
            {
                // The legs' lines are kept beside the end they raised, whatever it is, by the one owner of what such a run
                // comes to (LegRunResult.OfAnEnd). Whether the run was stopped is asked of that end alone: the executor
                // raises the stop first wherever a leg could have seen it.
                await stop.EndAsync(KnownCauses.Stopped(ex)).ConfigureAwait(false);

                return await RecordedAsync(record, context, ledger, placed, request.BringsLeftBack, LegRunResult.OfAnEnd(
                    commandName,
                    runId,
                    runDirectory,
                    ledger,
                    factor,
                    ex,
                    reached => [.. Logs(runDirectory, reached, placed, path => AsOpened(context.Layout.RepositoryRoot, path)), .. LeftUnfinished(ledger.Unfinished)],
                    request.MutationRecord)).ConfigureAwait(false);
            }

            // The legs have ended: the watch ends before the report is made, so a stop asked while it is made is taken
            // back, never taken by a run whose work is done, nor said to have stopped it - and so is one the watch took as
            // the legs ended, after the executor saw its token for the last time.
            await stop.EndAsync(execution.Cancelled).ConfigureAwait(false);

            return await RecordedAsync(record, context, ledger, placed, request.BringsLeftBack, Report(commandName, context, ledger, execution, runId, runDirectory, placed, request.MutationRecord)).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // What ended the run with no result of its own, as the command that raises it ends: the one reading of an end.
            var meaning = KnownCauses.MeaningAmong(ex);
            record.End(meaning.ExitCode, meaning.Message, unfinished: ledger.Unfinished);

            // What ended the run before its legs' work could answer for it - a tree that could not be read for its copies -
            // and is no stop: one the watch had taken by then stopped nothing, and is taken back as one no leg saw is.
            if (stop is not null && !KnownCauses.Stopped(ex))
            {
                await stop.EndAsync(stopped: false).ConfigureAwait(false);
            }

            throw;
        }
        finally
        {
            // What was packed of each tree's history for its copies goes with the reading of it.
            foreach (var read in sources?.Values.Where(read => read.IsCompletedSuccessfully) ?? [])
            {
                read.Result.Dispose();
            }

            // The watch ends, taking back a request it never took, before the directory is given up: a stop asked too late
            // is never taken by a run that has ended, nor recorded taken among its records. A run that ended before its
            // watch began gives its directory up all the same.
            Task GiveUp() => _logOwnership.ReleaseAsync(runDirectory, runId, CancellationToken.None);

            try
            {
                await (stop is null ? GiveUp() : stop.EndThenAsync(GiveUp)).ConfigureAwait(false);
            }
            finally
            {
                stopping?.Dispose();
            }
        }
    }

    /// <summary>
    /// <paramref name="result"/>, what it came to kept as the last line of the run's own record - and, where a stop left legs
    /// with no line, how far each had come, read back from that record and the logs it names once nothing writes them, a host's
    /// brought back first where <paramref name="bringsLeftBack"/> (<see cref="LegRunRequest.BringsLeftBack"/>): the run was
    /// stopped already, so only a second interrupt ends that. Where not, each such leg names the command that asks its host.
    /// </summary>
    private async Task<LegRunResult> RecordedAsync(RunLog record, HarnessContext context, LegLedger ledger, IReadOnlyList<PlacedLeg> placed, bool bringsLeftBack, LegRunResult result)
    {
        record.End(result.ExitCode, result.Message, result.Stopped ? null : result.Report.VerdictGiven(result.Unfinished), result.Unfinished);

        if (result.Unfinished.Count == 0 || result.RunDirectory is not { } runDirectory)
        {
            return result;
        }

        var (run, unread) = _states.AsLeft(runDirectory);

        if (bringsLeftBack && run?.Legs.Any(LeftOnHosts.Left) == true)
        {
            await _leftOnHosts.BringAsync(context, result.Command, run, placed, ledger.LeftLost, CancellationToken.None).ConfigureAwait(false);
            (run, unread) = _states.AsLeft(runDirectory);
        }

        return result with
        {
            AsLeft = run,
            Details = [.. result.Details, .. run is null ? [unread!] : RunStateReports.LeftUnfinished(run, path => AsOpened(context.Layout.RepositoryRoot, path))],
        };
    }

    /// <summary>
    /// Syncs one host's tree, once, however many legs share it.
    /// </summary>
    /// <remarks>
    /// Legs of one tree on one host share its copy there. If each synced it they would race over the
    /// same files, and the leg that lost would build sources another leg was halfway through
    /// replacing. The copy is taken exclusively while it is rewritten, and shared afterwards while
    /// the variants build. A sync that lost its ssh host is made again whole on the schedule, under the
    /// same hold of the copy and from the run's one reading of the tree (<see cref="StageAsync{T}"/>).
    /// </remarks>
    private async Task SyncTreeAsync(
        HarnessContext context,
        IReadOnlyList<PlacedLeg> placed,
        string treeKey,
        RunId runId,
        LegRunRequest request,
        IReadOnlyDictionary<string, Task<SyncSource>> sources,
        ConcurrentDictionary<string, LoneLockAttempt> lockedTrees,
        ConcurrentDictionary<string, Lazy<Task<LoneLockAttempt?>>> holders,
        LegLedger ledger,
        CancellationToken cancellationToken)
    {
        var leg = placed.First(candidate => LegPlan.TreeKeyComparer.Equals(candidate.TreeKey, treeKey));

        if (!leg.Synced)
        {
            return;
        }

        if (leg.Dispatched)
        {
            KeepWhatIsBuilt(context, placed.Where(candidate => LegPlan.TreeKeyComparer.Equals(candidate.TreeKey, treeKey)));
        }

        // The tree this leg declares, as the run read it when it began - not whatever tree the command was typed in. A
        // leg naming a worktree measures that worktree; sending the main checkout instead would report the worktree's
        // name over the main checkout's sources. A tree that could not be read raises its failure here, in the sync of
        // each copy made from it, where that copy's legs report it.
        var source = await sources[leg.TreeRoot].ConfigureAwait(false);

        // A copy of the leg's own on a host is kept in the host's copy of the tree, which every command working in that
        // copy - a clean, a test, a deletion - expects to hold the tree: synced first where it is not there yet, once a
        // run however many legs keep their copies in it.
        if (leg.KeptIn is { } keptIn
            && await holders
                .GetOrAdd(
                    CompositeKey.Of(leg.Host.Host.ToString(), keptIn),
                    _ => new(() => SyncHolderAsync(context, placed, leg, keptIn, source, runId, request, ledger, cancellationToken)))
                .Value
                .ConfigureAwait(false) is { } holderHeld)
        {
            lockedTrees[treeKey] = holderHeld;
            return;
        }

        var attempt = await TakenAsync(
                context,

                // The tree on the host, which is what the legs sharing this sync also lock, taken whole as the sync command
                // takes it. Locked by the source instead, the exclusive hold taken while the copy is replaced and the shared
                // holds taken while its variants build would sit in two different key spaces and never exclude each other.
                LegCopies.Whole(leg.HostTreeRoot, SyncService.CommandName, leg.Host.Host) with { RunId = runId },
                request,
                [.. placed.Where(candidate => LegPlan.TreeKeyComparer.Equals(candidate.TreeKey, treeKey)).Select(candidate => candidate.Name)],
                ledger,
                cancellationToken)
            .ConfigureAwait(false);

        if (attempt.Handle is not { } handle)
        {
            // About this tree and this moment, as a variant another run holds is: each leg that needs
            // the tree records it as refused-locked, and the legs on other trees still report. Raised
            // from here it ended the whole run, as though it were a configuration every leg shares.
            // A lock file nobody can use is not this, and is raised as the refusal of the run it is.
            lockedTrees[treeKey] = attempt;
            return;
        }

        await RunLockHandle.WhileHeldAsync([handle], async () =>
        {
            // A transport that will not start is reported by the runner that starts it, as that host
            // being unavailable. A file that moved since the run began raises as inputs-moved, the
            // verdict of this copy's legs alone, and nothing of them runs.
            // Marked with this run as the copy is finished, so each leg that takes it afterwards finds whether it still
            // holds this run's reading. A leg's own copy on this machine is never taken over: a directory this tool did
            // not make at its path is refused naming what a person can do, not --adopt. One transport for every try, so
            // each waits for the request the one before it lost to end on the host.
            await using var transport = _transportFactory.For(leg.Host);

            await StageAsync(
                    ledger,
                    leg,
                    HostOutageStage.Sync,
                    new HostWork($"the sync of '{leg.HostTreeRoot}' to {leg.Host.Host}"),
                    [.. placed.Where(candidate => LegPlan.TreeKeyComparer.Equals(candidate.TreeKey, treeKey)).Select(candidate => candidate.Name)],
                    token => _syncService.SyncAsync(
                        source,
                        transport,
                        leg.HostTreeRoot,
                        new SyncOptions { Run = runId, Adoptable = !leg.LocalCopy && leg.KeptIn is null, KeptIn = leg.KeptIn },
                        token),
                    cancellationToken)
                .ConfigureAwait(false);
        }).ConfigureAwait(false);
    }

    /// <summary>Records which variants <paramref name="legs"/> build on their host: what tells later that a build there is of one no leg names any more. Without the record that build is only left there, so no leg waits or fails for it.</summary>
    private void KeepWhatIsBuilt(HarnessContext context, IEnumerable<PlacedLeg> legs)
    {
        try
        {
            _sent?.Used(context.Layout, legs.Select(leg => new HostVariant(leg.Host.Host.ToString(), leg.KeptIn ?? leg.HostTreeRoot, leg.TreeRoot, leg.Variant.DirectoryName)));
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            _output.Detail(SyncService.CommandName, $"what is built on hosts could not be recorded: {ReportText.Sentence(ex.Message)}");
        }
    }

    /// <summary>
    /// Makes <paramref name="work"/>, a stage of the work on <paramref name="leg"/>'s host that <paramref name="legs"/> wait
    /// on, whole - and whole again on the schedule each time its ssh host is lost under it (<see cref="HostOutages.StageAsync{T}"/>):
    /// each wait said as a warning of the command's naming those legs, and each try recorded on each of their lines.
    /// </summary>
    private Task<T> StageAsync<T>(
        LegLedger ledger,
        PlacedLeg leg,
        HostOutageStage stage,
        HostWork subject,
        IReadOnlyList<string> legs,
        Func<CancellationToken, Task<T>> work,
        CancellationToken cancellationToken)
        => HostOutages.StageAsync(
            new HostStage(
                stage,
                leg.Host.Host,
                subject,
                line => _output.Warn(ledger.CommandName, $"{string.Join(", ", legs)}: {line}"),
                outage =>
                {
                    foreach (var waiting in legs)
                    {
                        ledger.Outage(waiting, outage);
                    }
                }),
            work,
            _clock,
            cancellationToken);

    /// <summary>
    /// Syncs the tree to <paramref name="keptIn"/>, the host's copy of it <paramref name="leg"/>'s own copy is kept in,
    /// where it is not there yet as a copy this tool finished - under the lock every sync of that copy takes, so no run's
    /// sync of it runs beside this one - and answers the take another run's hold of that copy refused, or <see langword="null"/>.
    /// </summary>
    /// <remarks>
    /// One that is there, finished, is left as it is, and no lock taken: it may be in use, by a run whose tree a sync would
    /// move under it - the reason the leg works in a copy of its own. One a sync began and did not finish is synced as any
    /// command would; and one a takeover began, or a directory this tool did not make, is refused as any sync of a host's
    /// copy refuses it, naming --adopt, rather than having a copy made inside it. Where the ssh host is lost under it, it is
    /// looked at and synced again whole on the schedule (<see cref="StageAsync{T}"/>), the copy's hold kept once taken.
    /// </remarks>
    private async Task<LoneLockAttempt?> SyncHolderAsync(
        HarnessContext context,
        IReadOnlyList<PlacedLeg> placed,
        PlacedLeg leg,
        string keptIn,
        SyncSource source,
        RunId runId,
        LegRunRequest request,
        LegLedger ledger,
        CancellationToken cancellationToken)
    {
        await using var transport = _transportFactory.For(leg.Host);
        var held = new List<RunLockHandle>();

        // The take another run's hold refused: nothing is held then, so nothing giving a lock up meets hides it.
        LoneLockAttempt? refused = null;
        IReadOnlyList<string> legs = [.. placed.Where(candidate => candidate.Host.Host == leg.Host.Host && string.Equals(candidate.KeptIn, keptIn, StringComparison.Ordinal)).Select(candidate => candidate.Name)];

        await RunLockHandle.WhileHeldAsync(held, async () => refused = await StageAsync<LoneLockAttempt?>(
                ledger,
                leg,
                HostOutageStage.HolderSync,
                new HostWork($"the sync of '{keptIn}' to {leg.Host.Host}"),
                legs,
                async token =>
                {
                    var found = await transport.InspectAsync(keptIn, cancellationToken: token).ConfigureAwait(false);

                    if (found is { Exists: true, Mark: CopyMark.Complete })
                    {
                        return null;
                    }

                    if (held.Count == 0)
                    {
                        var attempt = await TakenAsync(
                                context,
                                LegCopies.Whole(keptIn, SyncService.CommandName, leg.Host.Host) with { RunId = runId },
                                request,
                                legs,
                                ledger,
                                token)
                            .ConfigureAwait(false);

                        if (attempt.Handle is not { } handle)
                        {
                            return attempt;
                        }

                        held.Add(handle);

                        // Looked at again where the lock may have been waited for: the run that held it may have made the copy,
                        // and one that is there is in use by whoever it was made for.
                        if (request.WaitsForLocks)
                        {
                            found = await transport.InspectAsync(keptIn, cancellationToken: token).ConfigureAwait(false);

                            if (found is { Exists: true, Mark: CopyMark.Complete })
                            {
                                return null;
                            }
                        }
                    }

                    // Said where the sync goes on to write: a directory a takeover began, or this tool did not make, it
                    // refuses, and that refusal says what it is.
                    if (!found.Exists || found.Mark == CopyMark.Unfinished)
                    {
                        _output.Info(
                            SyncService.CommandName,
                            $"{leg.Host.Host}: '{keptIn}' {(found.Exists ? "is a copy whose last sync did not finish" : "is not there yet")}, so the tree is "
                            + "synced to it first, to keep the legs' own copies in");
                    }

                    // The host's copy, which --adopt takes over as any sync of it does: a directory this tool did not make
                    // there is refused naming that, never the remedy of a leg's own copy on this machine.
                    await _syncService
                        .SyncAsync(source, transport, keptIn, new SyncOptions { Run = runId }, token)
                        .ConfigureAwait(false);

                    return null;
                },
                cancellationToken).ConfigureAwait(false))
            .ConfigureAwait(false);

        return refused;
    }

    /// <summary>
    /// Reads, once each, the trees the legs among <paramref name="placed"/> that work in a synced copy are synced from, all of them before
    /// any leg's work, so every copy of a tree is made from the one reading (see
    /// <see cref="ISyncService.ReadSourceAsync"/>), and says which commit each was read at - its
    /// <see cref="HarnessLayout.DirectoryName"/> as <paramref name="committed"/> holds it where one is given, the commit a
    /// leg tool's call's HEAD named before its check (<see cref="ISyncService.ReadCommittedSourceAsync"/>), so each copy runs
    /// what a commit holds: the tree it is of, matched by where each leads, links resolved on both sides.
    /// </summary>
    /// <returns>Each tree's reading by its root, or what stopped it.</returns>
    /// <exception cref="InvalidOperationException">A copy is made from a tree the commit given is not of: a defect.</exception>
    /// <remarks>
    /// Read side by side, and waited for whether each was read or not: a tree that could not be read raises nothing here,
    /// but in the sync of each copy made from it - a file in it that could not be opened, or that moved while it was read,
    /// there alone, while the legs on other trees and on this machine still run; git that would not answer in it as what
    /// stands in the way of each copy, a refusal of the run (13), which ends it.
    /// </remarks>
    private async Task<IReadOnlyDictionary<string, Task<SyncSource>>> ReadSourcesAsync(
        IReadOnlyList<PlacedLeg> placed,
        CommittedHarness? committed,
        string commandName,
        CancellationToken cancellationToken)
    {
        var comparer = _platform.PathComparer();
        var trees = placed
            .Where(leg => leg.Synced)
            .Select(leg => leg.TreeRoot)
            .Distinct(comparer)
            .ToList();

        // Said, because a large tree takes a while to read, and nothing else is said until it is: each tree that fits the
        // line, and every one said again below, on a line of its own, as it is read - or in its copies' syncs, where it
        // could not be.
        _output.Info(commandName, $"reading {Names.Line([.. trees.Select(tree => $"'{tree}'")], "the lines below")} for {(trees.Count == 1 ? "its" : "their")} copies");

        // The tree the call's commit is of, matched to each tree a copy is made from (Of). A run given a commit copies only
        // the tree it is of, a leg acting on another refused before it was placed (PlaceAsync): one it is not of would be
        // read as it is, after the check - a defect, never a reason to read the tree.
        if (committed is not null && trees.FirstOrDefault(tree => !Of(committed, tree)) is { } other)
        {
            throw new InvalidOperationException($"A run given the commit {committed.Commit} of '{committed.Tree}' copies '{other}', a tree that commit is not of.");
        }

        var sources = trees.ToDictionary(
            tree => tree,
            tree => Task.Run(
                () => committed is not null
                    ? _syncService.ReadCommittedSourceAsync(tree, committed, cancellationToken)
                    : _syncService.ReadSourceAsync(tree, cancellationToken),
                cancellationToken),
            comparer);

        await Task.WhenAll(sources.Values.Cast<Task>()).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

        // Which tree each copy will hold, as it was read: what each leg on one of them names again with its verdict.
        foreach (var tree in trees.Where(tree => sources[tree].IsCompletedSuccessfully))
        {
            _output.Info(commandName, sources[tree].Result.Read.Said);
        }

        return sources;
    }

    /// <summary>
    /// What a run ends with when something other than its legs ended it, with the legs that had a
    /// line by then.
    /// </summary>
    /// <param name="commandName">The command the run reports under.</param>
    /// <param name="request">What the command was asked to do.</param>
    /// <param name="runId">The run, which its document names whatever ended it.</param>
    /// <param name="exitCode">What the process exits with.</param>
    /// <param name="message">The line it ends on.</param>
    /// <param name="reached">
    /// The ledger so far: the legs' lines, and what a leg with none left running, which the table form says after them.
    /// </param>
    /// <param name="details">What the table form says beneath the line.</param>
    /// <param name="runDirectory">
    /// Where the run keeps its records, once it has a directory; <see langword="null"/> before.
    /// </param>
    /// <remarks>
    /// Asked for data, the ledger is the whole of standard output whatever ended the run: the document,
    /// with the code and the line the process ends on. Written as text instead - a table, a list of
    /// reasons - it reached the machine that dispatched the leg as a host whose answer could not be
    /// read, where the host had said exactly what happened.
    /// </remarks>
    private static LegRunResult Stopped(
        string commandName,
        LegRunRequest request,
        RunId runId,
        int exitCode,
        string message,
        LedgerReport reached,
        IReadOnlyList<string> details,
        string? runDirectory)
        => LegRunResult.Ended(commandName, runId, runDirectory, reached, exitCode, message, unfinished: [], details, request.MutationRecord);

    /// <summary>The legs a stop left without a verdict, as the run's text form names them; nothing where it left none.</summary>
    private static IEnumerable<string> LeftUnfinished(IReadOnlyList<string> legs)
        => legs.Count > 0 ? [$"left unfinished: {string.Join(", ", legs)}"] : [];

    /// <summary>
    /// Where a run's records are, as its text form says it: this run's directory, then each leg's own directory of
    /// records and the logs in it - from the run's directory where it is below it, so no path is said twice, and a host's
    /// leg's whole, as the host spelled it, since a host runs a leg under a run of its own;
    /// then where each leg's tries of a lost host are kept, a leg stopped with no line among them (<see cref="LedgerReport.OutageRecords"/>).
    /// </summary>
    /// <param name="runDirectory">The run's directory.</param>
    /// <param name="report">The run's ledger.</param>
    /// <param name="placed">Each leg and its host.</param>
    /// <param name="told">How a path of this machine's is written.</param>
    private static IEnumerable<string> Logs(string runDirectory, LedgerReport report, IReadOnlyList<PlacedLeg> placed, Func<string, string> told)
    {
        yield return $"logs: {told(runDirectory)}";

        foreach (var line in report.Lines.Where(line => line.Records is { Length: > 0 }))
        {
            var host = HostOf(line.Leg, placed);
            var records = line.Records!.StartsWith(runDirectory + Path.DirectorySeparatorChar, StringComparison.Ordinal) ? line.Records[(runDirectory.Length + 1)..] : line.Records;

            yield return LegRecords.Said(line.Leg, host, records, [.. (line.Logs ?? []).Select(log => Path.GetFileName(log.File))]);
        }

        foreach (var line in report.Lines.Where(line => line.HostLedger is { Length: > 0 }))
        {
            if (HostOf(line.Leg, placed) is { } host)
            {
                yield return LegRecords.HostLedgerSaid(line.Leg, host, told(line.HostLedger!));
            }
        }

        foreach (var (leg, record) in report.OutageRecords)
        {
            yield return LegRecords.OutagesSaid(leg, told(record));
        }
    }

    /// <summary>The host <paramref name="leg"/> was placed on; <see langword="null"/> where it was placed on none.</summary>
    private static HostId? HostOf(string leg, IReadOnlyList<PlacedLeg> placed) => placed.FirstOrDefault(one => one.Name == leg)?.Host.Host;

    /// <summary>
    /// <paramref name="path"/> as a run's text names it, so that it opens from where the command was typed: from the tree's top,
    /// with <c>/</c>, where that is where it was typed and the path is in the tree; and whole everywhere else - typed below the
    /// top, in another directory with <c>--directory</c>, or in one since removed, which is no place to open a path from.
    /// <c>--json</c> holds each path whole.
    /// </summary>
    private string AsOpened(string top, string path)
        => CurrentDirectory.OrNone(() => _process.CurrentDirectory) is { } here
            && string.Equals(Path.TrimEndingDirectorySeparator(here), Path.TrimEndingDirectorySeparator(top), StringComparison.Ordinal)
            && path.StartsWith(Path.TrimEndingDirectorySeparator(top) + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            ? PathContainment.Forward(path[(Path.TrimEndingDirectorySeparator(top).Length + 1)..])
            : path;

    private async Task<LegEntry?> RunLegAsync(
        HarnessContext context,
        IReadOnlyList<PlacedLeg> placed,
        LegPlan plan,
        RunId runId,
        string runDirectory,
        LegRunRequest request,
        Func<LegWork, CancellationToken, Task<LegEntry>> work,
        string commandName,
        LegLedger ledger,
        ConcurrentDictionary<string, LoneLockAttempt> lockedTrees,
        IReadOnlyDictionary<string, Task<SyncSource>>? sources,
        SharedTreeHold treeHold,
        CancellationToken cancellationToken)
    {
        var leg = placed.First(candidate => candidate.Name == plan.Name);
        var started = Stopwatch.GetTimestamp();

        // Where the leg works, on every line it ends with: its tree, or a copy of it - a host's, which this machine makes.
        var tree = leg.Synced && request.Here is null
            ? new WorkedTree(leg.HostTreeRoot) { CopyOf = leg.TreeRoot, Build = leg.WorkedBuild }
            : new WorkedTree(leg.HostTreeRoot) { Build = leg.WorkedBuild };

        if (lockedTrees.TryGetValue(leg.TreeKey, out var treeHeld))
        {
            return Refused(treeHeld);
        }

        // Its copy is made: the sync of the tree it works in has ended, or nothing was synced - a run on what is staged
        // reads no tree at all. A sync that failed never reaches here, and its leg is told of only as it ends.
        if (leg.Synced)
        {
            request.Watch?.CopyMade(leg.Name);
        }

        // The tree shared and this variant exclusive: variants build side by side, but never while
        // their sources are being replaced. A command keyed apart takes its own.
        var building = request.Lock?.Invoke(leg, runId, ledger.CommandName) ?? leg.BuildLock(runId, ledger.CommandName);
        var attempt = await TakenAsync(context, building, request, [leg.Name], ledger, cancellationToken).ConfigureAwait(false);

        if (attempt.Handle is not { } handle)
        {
            // The one refusal that is a verdict rather than an end to the run: it is about this leg
            // and this moment, so the other legs still report, and one locked leg never hides them.
            // A lock file nobody can use - one that does not read, or one the disk would not give or write - is raised
            // instead, as the end of the run it is (KnownCauses.RefusalOfTheRun).
            return Refused(attempt);
        }

        // The leg's line where another run holds its lock or its tree's, naming it, and what letting the lock files go met
        // beside it: a claim left ends the run once the line is recorded, as one left after the leg's work does.
        LegEntry Refused(LoneLockAttempt refused)
        {
            var line = Ended(leg, LegVerdict.RefusedLocked, refused.HeldBy!, started) with { Tree = tree };

            return refused.Met is { } met ? RunLockHandle.Beside(line, met) : line;
        }

        // Every other refusal is left to propagate. A configuration a leg cannot satisfy — an
        // undeclared program in an action file, a project that names no toolchain — is the same
        // fact for every leg, and turning it into a per-leg verdict would report it as many times
        // as there are legs, under a verdict that named the wrong cause and an exit code that said
        // a lock was held.
        var handles = new List<RunLockHandle> { handle };

        return await RunLockHandle.WhileHeldAsync(handles, async () =>
        {
            // The copy, once the leg holds it: what it holds now is what the leg would test. Read by this machine, which
            // made it - a host is never told whose reading its copy should hold.
            if (tree.CopyOf is not null)
            {
                var (held, moved) = await CopyHeldAsync(leg, runId, request.UseStaged, cancellationToken).ConfigureAwait(false);

                tree = tree with { Reading = held, Staged = request.UseStaged };

                if (moved is not null)
                {
                    return Ended(leg, LegVerdict.InputsMoved, moved, started) with { Tree = tree, Mend = new EndMend(EndMendedBy.ItsOwnTime) };
                }
            }

            // A copy made for this run is the newest there is of the tree, whatever becomes of the leg's work.
            var moves = _legsService.Machines is not null && leg.MayMove(context.Config, request.Here);

            var leaves = moves && LeavesWhereItIsLookedFor(context, request, leg);

            if (leaves && leg.Synced && !request.UseStaged)
            {
                _legsService.Machines!.Left(leg.TreeRoot, leg.Variant.DirectoryName, leg.Named.ToString(), builds: false);
            }

            // The rule its machine admits it by, read once as its work begins, and carried with it: its slot, its floor and
            // the page cache dropped as it ends all answer to this reading, nothing reads the machine's settings file again
            // after its work, and a unit of its work that finds the file unreadable is weighed by this reading's count - a file
            // edited meanwhile would else fail a leg that had run.
            leg = leg with { AdmittedBy = AdmittedBy(context, leg, request.Here) };

            // Whether the leg's work starts at all, decided before it is checked and before it waits for its slot: the
            // isolation a run's step holds it inside - a WSL distribution's, which refuses the leg under required, among it -
            // and the developer environment its toolchain names. A leg whose work would never start ends with its own line,
            // as it did once it had waited, and is never checked: a check's refusal would end the run in its place, and a
            // distribution the isolation forbids the leg to run in would be asked to run DssHarness for it.
            using var start = await StartAsync(context, leg, request, runId, ledger, started, cancellationToken).ConfigureAwait(false);

            if (start.Ended is { } ended)
            {
                return ended with { Tree = tree };
            }

            // A heavy leg waits here, once its tree is synced, its lock taken and its start decided, until its machine takes
            // it: a leg in a copy still under its lock, for the copy holds the reading its run made, and one in the tree itself
            // under none (AdmittedAsync). Its slot is given back when its work ends, and before the lock is. Checked first, so what its work would refuse as it starts is
            // refused before the wait; and what a start of a host's check that failed as it started said is said on whatever
            // the leg then reaches, as what a start of its run there said is.
            var check = await CheckBeforeTheSlotAsync(context, start.Leg, request, runId, runDirectory, ledger, cancellationToken).ConfigureAwait(false);

            if (check.Ended is { } checkedOut)
            {
                return Ended(start.Leg, checkedOut.Verdict, checkedOut.Detail ?? string.Empty, started) with { Retried = checkedOut.Retried, Tree = tree };
            }

            // How long it waited to be let start in all, however often it asks.
            var waited = new AdmissionWaited();

            while (true)
            {
                Admission? admitted;

                try
                {
                    admitted = await AdmittedAsync(context, start.Leg, building, handles, request, runId, ledger, waited, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (check.Restarts.On(ex) is { } said)
                {
                    throw said;
                }

                using (admitted)
                {
                    if (admitted is { Refusal: { } refusal })
                    {
                        return check.Restarts.On(Ended(start.Leg, LegVerdict.NotAdmitted, refusal, started)) with { Admission = admitted.Fact, Tree = tree };
                    }

                    // It held nothing of its tree while it waited, so a deletion may have taken it.
                    if (!leg.InCopy && admitted is not null && !_fileSystem.IsDirectoryOrUnlooked(leg.HostTreeRoot))
                    {
                        return check.Restarts.On(Ended(start.Leg, LegVerdict.InputsMoved, $"'{leg.HostTreeRoot}' was removed while the leg waited to be let start: nothing of it ran", started)) with { Tree = tree, Mend = new EndMend(EndMendedBy.ItsOwnTime) };
                    }

                    // A leg that works in its tree itself holds what the run holds of the tree once it is admitted, for its
                    // work and the reading of what it built - never while it waited for its slot (LegRunRequest.TreeHold) - and
                    // what follows the run's writes of the tree runs as the last such leg leaves, still inside it
                    // (LegRunRequest.TreeWritten).
                    var held = leg.Synced ? SharedTreeHold.Outside : await treeHold.EnterAsync(works: true, cancellationToken).ConfigureAwait(false);

                    await using var leaving = held.ConfigureAwait(false);

                    // Its memory counted where it was asked for so (AdmissionRequest.MemoryCounted): by this process where it runs the work, else heard of the one that
                    // does. In a WSL distribution this one is that: the machine that dispatched the leg holds its slot, and is told.
                    using var told = admitted?.Tells();

                    if (admitted is not null && request.CountsMemory && RunsElsewhere(start.Leg, request) && start.Leg.Host.MemoryUnread is { } uncounted)
                    {
                        ledger.Transition(leg.Name, $"what it takes of the memory is not counted, so a leg after it waits for its start to show: {uncounted}");
                    }

                    using var counted = admitted?.Counted(hears: RunsElsewhere(start.Leg, request));
                    using var tells = _origin.Dispatched?.MemoryRests is { } rests && _asks is { } asks ? new ToldMemory(rests, asks.Tell) : null;

                    var builds = request.Workload.On(leg.Os).Build;

                    if (leaves && (builds || !request.UseStaged))
                    {
                        _legsService.Machines!.Left(leg.TreeRoot, leg.Variant.DirectoryName, leg.Named.ToString(), builds);
                    }

                    var began = Stopwatch.GetTimestamp();
                    var entry = await RunTakenLegAsync(context, start, runId, runDirectory, request, work, commandName, ledger, counted, started, check.Restarts, cancellationToken).ConfigureAwait(false);

                    // Another run holds what it builds in there, as the distribution answers it: nothing of the leg ran, and its slot
                    // here is given back, to be asked for again once that run may have let go.
                    if (admitted is not null && WaitsHere(start.Leg, request) && entry.Verdict == LegVerdict.RefusedLocked)
                    {
                        admitted.GiveBackUnused();
                        await HeldThereAsync(start.Leg, entry, request, ledger, cancellationToken).ConfigureAwait(false);
                        continue;
                    }

                    if (counted is not null)
                    {
                        counted.Whole = entry.RanToItsEnd;
                    }

                    // How long it takes there, for where it goes next: of a leg that passed alone, for one that failed may have
                    // ended early - and without what an ssh host's own admission held it for. Whether it built from nothing is told
                    // only where the leg was placed by it, so one kept here by an option keeps no time.
                    if (leaves && request.LocalTrees == LocalTrees.AsConfigured && entry.Verdict == LegVerdict.Passed && request.Workload.On(leg.Os).Heavy && LegPlacement.Candidates(context.Config, leg.Leg).Count > 1)
                    {
                        var took = Stopwatch.GetElapsedTime(began) - TimeSpan.FromSeconds(entry.Admission?.WaitedSeconds ?? 0);

                        _legsService.Machines!.Ran(context.Layout.MainCheckoutRoot, TimedAs(request, commandName), leg.Name, leg.Named.ToString(), leg.Cold, took > TimeSpan.Zero ? took : TimeSpan.Zero, DateTimeOffset.UtcNow);
                    }

                    // What it built of each file its digest names, taken before its line is kept: as the leg's line is made, it
                    // still holds the tree it worked in. Read as its work reads it, which can have written what is there.
                    using (Inside(start))
                    {
                        tree = request.Here is null ? await BuiltAsync(tree, entry.Digest, sources, cancellationToken).ConfigureAwait(false) : tree;
                    }

                    return (admitted is null ? entry : entry with { Admission = admitted.Fact }) with { Tree = tree };
                }
            }
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// <paramref name="tree"/> with what the leg built of each file of it <paramref name="digest"/>'s places name
    /// (<see cref="WorkedTree.Built"/>): for a copy, each file as the run's reading of the tree it was made of read it - the
    /// copy holds that reading, checked file by file as it was made, so the content is proven whatever the tree holds now -
    /// and for the tree itself, each file as it holds it now, the leg's work ended and its line not yet kept. A file the
    /// reading did not carry, or the tree no longer holds or cannot be read, holds nothing proven. As it was where the digest
    /// names no file of the tree, or the copy holds no reading of this run's - a run on what is staged.
    /// </summary>
    private async Task<WorkedTree> BuiltAsync(WorkedTree tree, ResultDigest? digest, IReadOnlyDictionary<string, Task<SyncSource>>? sources, CancellationToken cancellationToken)
    {
        if (digest?.FilesInTree() is not { Count: > 0 } files)
        {
            return tree;
        }

        var built = new Dictionary<string, FileContent>(StringComparer.Ordinal);

        if (tree.CopyOf is { } copyOf)
        {
            if (tree.Staged || sources?.GetValueOrDefault(copyOf) is not { IsCompletedSuccessfully: true } read)
            {
                return tree;
            }

            foreach (var file in files)
            {
                if (read.Result.Files.Entries.TryGetValue(file, out var entry))
                {
                    built[file] = entry.Identity;
                }
            }

            return tree with { Built = built };
        }

        foreach (var file in files)
        {
            try
            {
                built[file] = await FileContentHash.OfAsync(_fileSystem, Path.Combine(tree.Path, file), cancellationToken).ConfigureAwait(false);
            }
            catch (Exception unread) when (KnownCauses.FileFailure(unread))
            {
                // Gone or unreadable: nothing proves what the leg built of it.
            }
        }

        return tree with { Built = built };
    }

    /// <summary>
    /// What <paramref name="leg"/>'s copy holds now that the leg holds it, and why the leg is to test nothing there; no
    /// reason where it holds the tree the leg is to test.
    /// </summary>
    /// <remarks>
    /// The copy's sync releases it before its legs take it, and another command's sync of the same copy can run in
    /// between: the later leg would then test that command's tree under this run's name. So each leg asks the copy, under
    /// its own lock, whose reading it holds - this run's, or nothing it runs. A run on what is staged synced nothing, and
    /// tests what the copy holds: one a sync or a takeover of began and did not finish holds no tree a run began with,
    /// and one that is not there, or that no sync of this tool marked, holds nothing current either. Either way nothing of
    /// the leg runs.
    /// </remarks>
    private async Task<(CopyReading? Held, string? Moved)> CopyHeldAsync(PlacedLeg leg, RunId runId, bool staged, CancellationToken cancellationToken)
    {
        await using var transport = _transportFactory.For(leg.Host);
        var found = await transport.InspectAsync(leg.HostTreeRoot, cancellationToken: cancellationToken).ConfigureAwait(false);
        var copy = $"{leg.Named}: '{leg.HostTreeRoot}'";

        if (staged)
        {
            var mark = found.Exists ? found.Mark : CopyMark.None;

            return (found.Reading, SyncService.PartMade(mark) is { } partMade
                ? $"{copy} {partMade}: --use-staged has nothing current to run there. "
                    + (mark == CopyMark.AdoptionStopped
                        ? $"Finish taking it over with '{ToolPackage.Command} sync --adopt \"{leg.Named}\"', and run again."
                        : "Run without --use-staged, which syncs it first.")
                : mark == CopyMark.None
                    ? $"{copy} holds no copy this tool made: --use-staged has nothing current to run there. Run without --use-staged, which syncs it first."
                    : null);
        }

        if (found is { Exists: true, Mark: CopyMark.Complete, Reading: { } held } && held.IsBy(runId))
        {
            return (held, null);
        }

        // The tree with its host, as every line names one - RunLock.TreeNamed, the one owner of that shape.
        var named = RunLock.TreeNamed(leg.Named.ToString(), leg.HostTreeRoot, variant: null);

        return (null, found is { Exists: true, Mark: CopyMark.Complete }
            ? $"{named} was synced again{(found.Reading?.ReadBy is { } by ? $" by {RunLine.Message(by)}" : string.Empty)} after "
                + "this run made it the tree it read, so it no longer holds that tree."
            : $"{named} no longer holds the tree this run read into it: "
                + (found.Exists && SyncService.PartMade(found.Mark) is { } stopped ? $"it {stopped}." : "it is not there, or no sync of this tool finished it."));
    }

    /// <summary>
    /// Takes what <paramref name="asked"/> asks for, for <paramref name="legs"/>, or answers which run holds it: where the
    /// run's legs wait for a lock (<see cref="LegRunRequest.WaitsForLocks"/>), once its holder has let it go or ended, for as
    /// long as that takes (<see cref="UnheldAsync"/>). A take that met something letting the lock files go is answered as it
    /// is, for what it met ends the run.
    /// </summary>
    private async Task<LoneLockAttempt> TakenAsync(HarnessContext context, LockRequest asked, LegRunRequest request, IReadOnlyList<string> legs, LegLedger ledger, CancellationToken cancellationToken)
    {
        while (true)
        {
            var attempt = await _runLock.TryAcquireAsync(context.Layout, asked, request.ForceLock ?? LockForcing.Unoffered, cancellationToken).ConfigureAwait(false);

            if (attempt.Taken || !request.WaitsForLocks || attempt.Met is not null)
            {
                return attempt;
            }

            await UnheldAsync(context, asked, attempt, request, legs, ledger, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Waits for as long as a run that stands holds what <paramref name="asked"/> asks for, which <paramref name="held"/> was
    /// refused for: looked at every second (<see cref="Waits.LooksAgainEvery"/>), said on each of <paramref name="legs"/> with
    /// whose it is and since when as the wait begins, as another run comes to hold it, and every five minutes, and told as any
    /// wait to be let start is (<see cref="AdmissionStage.Lock"/>). Ends too where who holds it cannot be told, which the
    /// next take says.
    /// </summary>
    private async Task UnheldAsync(HarnessContext context, LockRequest asked, LockAttempt held, LegRunRequest request, IReadOnlyList<string> legs, LegLedger ledger, CancellationToken cancellationToken)
    {
        var (said, holder) = (held.HeldBy, held.Holder?.Holder);

        var waits = legs.Select(ledger.Wait).ToList();

        void Say(TimeSpan waited)
        {
            var line = new WaitTold($"what the leg builds in: {said}", waited, null, null).Line();

            foreach (var wait in waits)
            {
                wait.Say(line);
            }
        }

        void Tell(AdmissionStage stage)
        {
            foreach (var leg in legs)
            {
                Told(leg, leg, request.Watch, _notes, _origin)?.Invoke(new AdmissionTold(stage));
            }
        }

        Tell(AdmissionStage.Lock);

        try
        {
            Say(TimeSpan.Zero);

            _ = await Waits.ForAsync(
                async stop =>
                {
                    while (_runLock.AskHolder(context.Layout, asked) is { Holder.Holder: { } now } standing)
                    {
                        if ((now.RunId, now.ProcessId) != (holder?.RunId, holder?.ProcessId))
                        {
                            (said, holder) = (standing.Said, now);
                            Say(TimeSpan.Zero);
                        }

                        await Task.Delay(Waits.LooksAgainEvery, _clock, stop).ConfigureAwait(false);
                    }

                    return true;
                },
                new WaitWatch("a lock", told => Say(told.Waited), null, _clock),
                cancellationToken).ConfigureAwait(false);

            cancellationToken.ThrowIfCancellationRequested();
        }
        finally
        {
            waits.ForEach(wait => wait.Dispose());
            Tell(AdmissionStage.Ended);
        }
    }

    /// <summary>
    /// Asks its machine to take <paramref name="leg"/> (<see cref="AdmitAsync"/>), a leg that works in its tree itself holding
    /// nothing of the tree while it only waits: its lock is given up as it asks and taken again once it is let start, so a run
    /// that could work there meanwhile does. Where another run took it by then, the leg gives its slot back - a slot kept by a
    /// leg that waits for a run that waits for a slot would hold both for ever - waits for that run, a typed command's leg as
    /// any, for it held the lock when it asked, and asks again. A leg in a copy keeps its lock: the copy holds the reading its
    /// run made, which another run's sync would replace.
    /// </summary>
    /// <param name="context">The repository and its configuration.</param>
    /// <param name="leg">The leg.</param>
    /// <param name="building">The lock its work is done under.</param>
    /// <param name="handles">What the leg holds, that lock among it: what its work ends by giving up.</param>
    /// <param name="request">The run.</param>
    /// <param name="runId">The run.</param>
    /// <param name="ledger">The run's ledger.</param>
    /// <param name="waited">How long the leg waited to be let start so far, which each ask goes on from; the waits for another run are none of it.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    private async Task<Admission?> AdmittedAsync(
        HarnessContext context,
        PlacedLeg leg,
        LockRequest building,
        List<RunLockHandle> handles,
        LegRunRequest request,
        RunId runId,
        LegLedger ledger,
        AdmissionWaited waited,
        CancellationToken cancellationToken)
    {
        if (leg.InCopy || !WaitsForASlotHere(leg, request))
        {
            return await AdmitAsync(context, leg, request, runId, ledger, waited, cancellationToken).ConfigureAwait(false);
        }

        while (true)
        {
            var admitted = await RunLockHandle.HoldingNoneAsync(handles, () => AdmitAsync(context, leg, request, runId, ledger, waited, cancellationToken)).ConfigureAwait(false);

            if (admitted is { Refusal: not null })
            {
                return admitted;
            }

            LoneLockAttempt attempt;

            try
            {
                attempt = await _runLock.TryAcquireAsync(context.Layout, building, request.ForceLock ?? LockForcing.Unoffered, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                admitted?.GiveBackUnused();
                throw;
            }

            if (attempt.Handle is { } handle)
            {
                handles.Add(handle);
                return admitted;
            }

            admitted?.GiveBackUnused();

            // What letting the lock files go met ends the run, as it does where a lock is asked for first.
            if (attempt.Met is { } met)
            {
                ExceptionDispatchInfo.Throw(met);
            }

            await UnheldAsync(context, building, attempt, request, [leg.Name], ledger, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Asks the machine <paramref name="leg"/>'s work runs on to take it, where the leg waits for a slot of it here
    /// (<see cref="WaitsForASlotHere"/>); <see langword="null"/> where it does not.
    /// </summary>
    /// <remarks>
    /// Asked by a process on the machine the work runs on, which outlives that work: this one, for a leg of this machine
    /// or of one of its WSL distributions, which run on it and are counted against its memory; the host's own, for a leg
    /// on an ssh host, which is a machine of its own. A distribution running a leg this machine dispatched to it asks
    /// nothing: this machine's process took it before dispatching it, and the distribution's own figures do not show this
    /// machine's memory.
    /// </remarks>
    private async Task<Admission?> AdmitAsync(
        HarnessContext context,
        PlacedLeg leg,
        LegRunRequest request,
        RunId runId,
        LegLedger ledger,
        AdmissionWaited waited,
        CancellationToken cancellationToken)
        => WaitsForASlotHere(leg, request)
            ? await AskAsync(context, leg, request, runId, ledger, leg.Name, new UnitAdmission(leg.Name, leg.Need), workBegunBy: null, cancellationToken, waited).ConfigureAwait(false)
            : null;

    /// <summary>
    /// Whether <paramref name="leg"/> waits here for a slot of the machine its work runs on: this process is on that
    /// machine, the machine declares admission, and the leg is heavy - or runs in a WSL distribution under a workload
    /// admitting each unit of its work, which this machine takes whole, its units asking nothing there.
    /// </summary>
    private static bool WaitsForASlotHere(PlacedLeg leg, LegRunRequest request)
    {
        // Heavy as it is on this leg's system: a heavy step limited by runOn, or one that builds, makes the legs of those
        // systems alone heavy. A workload admitting each unit of its work holds no slot for the leg - but for a leg in a
        // WSL distribution, which this machine takes whole, its units asking nothing there.
        var workload = request.Workload.On(leg.Leg.Os);

        return (workload.Heavy || (workload.AdmitsEachUnit && leg.Named.Kind == HostKind.Wsl)) && AdmissionHere(leg, request) is not null;
    }

    /// <summary>
    /// Whether <paramref name="leg"/>, of a run whose legs wait for a held lock, waits here for one held in the WSL distribution
    /// that runs it: this machine holds a slot of its own for it, which a wait there would keep from every other leg for as
    /// long as the other run stands. One that holds none waits there, as an ssh host's does.
    /// </summary>
    private static bool WaitsHere(PlacedLeg leg, LegRunRequest request)
        => request.WaitsForLocks && leg.Dispatched && leg.Named.Kind == HostKind.Wsl && WaitsForASlotHere(leg, request);

    /// <summary>
    /// Waits, holding no slot, before <paramref name="leg"/> is asked of its distribution again, which refused it for the run
    /// <paramref name="held"/> names: as long as this machine's rule has a wait look again after, told as every wait for a lock
    /// is (<see cref="AdmissionStage.Lock"/>).
    /// </summary>
    private async Task HeldThereAsync(PlacedLeg leg, LegEntry held, LegRunRequest request, LegLedger ledger, CancellationToken cancellationToken)
    {
        var told = Told(leg.Name, leg.Name, request.Watch, _notes, _origin);

        told?.Invoke(new AdmissionTold(AdmissionStage.Lock));

        using var standing = ledger.Wait(leg.Name);

        try
        {
            void Say(TimeSpan waited) => standing.Say(new WaitTold($"what the leg builds in on {leg.Named}: {held.Detail}", waited, null, null).Line());

            Say(TimeSpan.Zero);

            _ = await Waits.ForAsync(
                async stop =>
                {
                    await Task.Delay(AdmissionHere(leg, request)!.Poll, _clock, stop).ConfigureAwait(false);
                    return true;
                },
                new WaitWatch("a lock", wait => Say(wait.Waited), null, _clock),
                cancellationToken).ConfigureAwait(false);

            cancellationToken.ThrowIfCancellationRequested();
        }
        finally
        {
            told?.Invoke(new AdmissionTold(AdmissionStage.Ended));
        }
    }

    /// <summary>
    /// Asks the command's check of <paramref name="leg"/> (<see cref="LegRunRequest.AdmissionCheck"/>) before the leg waits
    /// for its slot, where it waits for one here (<see cref="WaitsForASlotHere"/>) and its work would start
    /// (<see cref="StartAsync"/>) - so a run its own work would refuse is refused before the wait rather than after it,
    /// ending as it would have once the leg ran: of a leg this process runs, here, as its work would start, in its
    /// developer environment; of one a distribution runs - the only leg another machine's process runs whose slot this
    /// process asks for - by the distribution, whose check reads its copy, which the sync made, and its own values, which
    /// no sync carries.
    /// </summary>
    /// <returns>
    /// What each start of the distribution's check that failed as a defect before anything ran said, which the leg's line
    /// says whatever it then reaches; and the line the leg ends with where the check ended it, as the leg's run there would
    /// have ended - <c>poisoned</c> where the distribution's DssHarness failed so again, started once more, <c>unmeasured</c>
    /// where it ended on what that machine could not do - no slot is waited for to learn it again.
    /// <see cref="HostCheck.Passed"/> where the check was asked here and refused nothing, or the command asks nothing of
    /// the leg.
    /// </returns>
    /// <exception cref="HarnessException">The check refused the run, as its work would have refused it.</exception>
    private async Task<HostCheck> CheckBeforeTheSlotAsync(
        HarnessContext context,
        PlacedLeg leg,
        LegRunRequest request,
        RunId runId,
        string runDirectory,
        LegLedger ledger,
        CancellationToken cancellationToken)
    {
        if (request.AdmissionCheck is not { } check || !WaitsForASlotHere(leg, request))
        {
            return HostCheck.Passed;
        }

        if (!leg.Dispatched)
        {
            await check.Here(new LegWork(leg, RunsIn(context, leg), runId, runDirectory, request.Time) { KeepGoing = request.KeepGoing }, cancellationToken).ConfigureAwait(false);

            return HostCheck.Passed;
        }

        using var wait = ledger.Wait(leg.Name);
        wait.Say($"asking {leg.Host.Host} to check the leg there before it waits for a slot here");

        return await _remoteLegs
            .CheckAsync(ledger.CommandName, leg, [.. request.RemoteArguments ?? [], .. check.OnHost], outage => ledger.Outage(leg.Name, outage), cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Whether this process asks the machine <paramref name="leg"/>'s work runs on to take that work. It does not where the
    /// work runs on an ssh host, whose own process asks, nor where this process runs a leg in a WSL distribution for the
    /// machine the distribution runs on, which asked.
    /// </summary>
    private static bool AsksHere(PlacedLeg leg, LegRunRequest request)
        => !((request.Here is null && leg.Host.Host.Kind == HostKind.Ssh) || request.Here is { Kind: HostKind.Wsl });

    /// <summary>
    /// The rule the machine <paramref name="leg"/>'s work runs on declares, where this process asks that machine to take
    /// the work (<see cref="AsksHere"/>); <see langword="null"/> where it does not, or the machine declares no admission.
    /// </summary>
    private static AdmissionRule? AdmissionHere(PlacedLeg leg, LegRunRequest request) => AsksHere(leg, request) ? RuleOf(leg) : null;

    /// <summary>
    /// Asks the machine <paramref name="leg"/>'s work runs on to take <paramref name="asking"/> - the leg, or a unit of its
    /// work, which carries the reading that work began by (<paramref name="workBegunBy"/>,
    /// <see cref="AdmissionRequest.WorkBegunBy"/>) - where this process asks that machine (<see cref="AsksHere"/>). One of
    /// the heavy class is asked for where the machine declares admission; one of the process class always is, by the
    /// built-in rule where it declares none, but for one that runs under a slot this process is already under
    /// (<see cref="LegAdmission.UnderAProcessSlot"/>). <see langword="null"/> where nothing is asked.
    /// </summary>
    /// <remarks>See <see cref="AdmitAsync"/> for which process asks, on which machine.</remarks>
    private async Task<Admission?> AskAsync(
        HarnessContext context,
        PlacedLeg leg,
        LegRunRequest request,
        RunId runId,
        LegLedger ledger,
        string asking,
        UnitAdmission unit,
        AdmissionReading? workBegunBy,
        CancellationToken cancellationToken,
        AdmissionWaited? waited = null)
    {
        var process = unit.Class == DispatchClassName.Process;

        // A heavy program of a leg this process runs in a WSL distribution is let start by the machine the distribution runs
        // on, which holds one of its process slots for it until the program ends: asked of it, as the leg's shards are.
        if (process && unit.AsksTheDispatcher && request.Here is { Kind: HostKind.Wsl } && _origin.Dispatched is { AsksForSlots: true })
        {
            return await LentAsync(unit, cancellationToken).ConfigureAwait(false);
        }

        // Under the slot this process already runs under, as its turn says (LegRunRequest.Shares).
        if (!AsksHere(leg, request)
            || (process && _admission.UnderAProcessSlot)
            || (RuleOf(leg) ?? (process ? AdmissionSettings.BuiltInRule : null)) is not { } rule)
        {
            return null;
        }

        // Charged to its repository whichever tree it works in - a worktree, a leg's copy, a host's copy of either - as the
        // one owner of that question spells it on this machine.
        var repository = await _contextLoader.RepositoryOfAsync(context, cancellationToken).ConfigureAwait(false);

        using var wait = ledger.Wait(leg.Name);
        string Unit(string message) => process ? $"{unit.Unit}: {message}" : message;

        // On an ssh host, under the run of the machine that dispatched the leg, and at that run's priority: its command's
        // other legs there ask under it too, and a wait for slots only they hold does not count.
        return await _admission
            .AdmitAsync(
                new AdmissionRequest(
                    rule,
                    _origin.Dispatched?.RunId?.Value ?? runId.Value,
                    ledger.CommandName,
                    asking,
                    leg.Host.Host.ToString(),
                    leg.HostTreeRoot,
                    leg.Variant.DirectoryName,
                    message => wait.Say(Unit(message)),
                    unit.Room,
                    _origin.Dispatched?.Priority ?? request.Priority,
                    repository)
                {
                    Class = unit.Class,
                    Waits = unit.Waits,
                    Settle = unit.Settle,
                    SaysAdmittedAtOnce = unit.SaysAdmittedAtOnce,
                    Why = unit.Why,
                    WorkBegunBy = workBegunBy,
                    Work = request.WorkOf,

                    // By this process, or by a WSL distribution's, which said it can as it was surveyed. A unit of a leg's work is counted with the leg,
                    // but where the leg holds no slot of its own and each unit does.
                    MemoryCounted = request.CountsMemory && (workBegunBy is null ? !(RunsElsewhere(leg, request) && leg.Host.MemoryUnread is not null) : unit.CountedAs is not null),
                    CountedAs = unit.CountedAs is { } alike ? $"{leg.Name}/{alike}" : null,
                    Waited = waited,
                    Told = Told(leg.Name, asking, request.Watch, _notes, _origin),
                    Did = message => wait.Did(Unit(message)),

                    // What this machine counts as in use and could have back: the page cache of WSL's virtual machine, which
                    // holds what every distribution's builds read and wrote until it idles for minutes.
                    DropPageCache = token => _pageCache.DropAsync(context, token),

                    // Room made from the other trees' idle builds on this machine, where it says so: the trees as they are
                    // listed at each look, a worktree made or a run ended since counted.
                    MakeRoom = rule.ReclaimIdleBuilds
                        ? async (shortfall, read, token) => MadeRoom(await _idleBuilds.MakeRoomAsync(
                            IdleScope(context, leg, request.Here, runId, await _trees.HereAsync(context, request.Here, token).ConfigureAwait(false)),
                            read,
                            shortfall,
                            shortfall,
                            token).ConfigureAwait(false))
                        : null,
                },
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// How this machine's memory holds back the units of <paramref name="leg"/>'s work that would run beside others of it,
    /// where this process asks the machine to take that work and it declares admission (<see cref="AdmissionHere"/>);
    /// <see langword="null"/> where either is not so.
    /// </summary>
    private UnitMemory? MemoryHere(PlacedLeg leg, LegRunRequest request, LegLedger ledger)
        => AdmissionHere(leg, request) is { } rule
            ? _admission.MemoryFor(
                rule,
                unit => (message => ledger.Transition(leg.Name, $"{unit}: {message}"), Told(leg.Name, $"{leg.Name}/{unit}", request.Watch, _notes, _origin)))
            : null;

    /// <summary>
    /// What answers the process that runs <paramref name="leg"/> on another machine how many of its shards may run at once
    /// (<see cref="HoldForShardsAsync"/>), as it asks once they are ready to start, and - where the leg runs in a WSL
    /// distribution of this machine - each heavy program it is about to run for one of this machine's process slots
    /// (<see cref="HoldForProgramAsync"/>); <see langword="null"/> where it asks nothing: its tests are not split, or they run
    /// on an ssh host, whose own process asks for each shard and each heavy program, and the run says no count.
    /// </summary>
    private DispatchedShards? ShardsOf(
        HarnessContext context,
        PlacedLeg leg,
        LegRunRequest request,
        RunId runId,
        LegLedger ledger,
        CancellationToken cancellationToken)
    {
        // A distribution runs on this machine, which can ask it whether what it started there has ended - and which holds a
        // process slot here for each heavy program it runs, its process there asking for nothing of its own.
        var here = leg.Named.Kind == HostKind.Wsl;
        var shards = request.Split is not null && (here || request.Shares is not null);

        return shards || here
            ? new DispatchedShards(
                (asked, token) => HoldForShardsAsync(context, leg, request, runId, ledger, asked, token),
                here ? (agent, saying) => _remoteLegs.UntilAgentEndsAsync(leg, agent, message => saying(() => ledger.Transition(leg.Name, message))) : null,
                cancellationToken)
            {
                ForShards = shards,
                Programs = here ? (program, token) => HoldForProgramAsync(context, leg, request, runId, ledger, program, token) : null,
            }
            : null;
    }

    /// <summary>
    /// Holds what lets <paramref name="asked"/> shards of <paramref name="leg"/>, which another machine's process runs, run
    /// at once, or as many of them as it can. One turn of the run's is waited for, and then each other that is free is
    /// taken, up to the most one leg takes together (<see cref="ShardShares.Each"/>). A leg in a WSL distribution runs on
    /// this machine, where its process there asks for nothing (<see cref="AsksHere"/>): one process slot is waited for then,
    /// and each other that is free is taken, up to one for each turn, while the memory in use is below the machine's limit.
    /// So what holds a turn or a slot waits for no other of its kind, nor for a heavy slot, which the leg holds already.
    /// </summary>
    private async Task<ShardsHeld> HoldForShardsAsync(
        HarnessContext context,
        PlacedLeg leg,
        LegRunRequest request,
        RunId runId,
        LegLedger ledger,
        int asked,
        CancellationToken cancellationToken)
    {
        var most = Math.Min(asked, request.Shares?.Each ?? asked);
        var memory = MemoryHere(leg, request, ledger);
        var held = new ShardsHeld(most);

        try
        {
            if (request.Shares is { Turns: var turns })
            {
                using var wait = ledger.Wait(leg.Name);
                held.Turns = await turns.TakeAsync(most, () => wait.Say(turns.Waits), cancellationToken).ConfigureAwait(false);
                most = held.Turns.Count;
            }

            for (var shard = 1; shard <= most; shard++)
            {
                if (shard > 1 && memory?.High() is { } high)
                {
                    ledger.Transition(leg.Name, $"runs at most {shard - 1} of its shards at once: the memory {high.Describe()} is not below {memory.Limit}");
                    break;
                }

                var unit = new UnitAdmission($"shards.{shard}") { Class = DispatchClassName.Process, Waits = shard == 1 };
                var slot = await AskAsync(context, leg, request, runId, ledger, $"{leg.Name}/{unit.Unit}", unit, leg.AdmittedBy, cancellationToken).ConfigureAwait(false);

                if (!held.Took(slot))
                {
                    break;
                }
            }

            held.GiveBackSpareTurns();
            return held;
        }
        catch (Exception ex)
        {
            // Given back whatever was met - a stop, a place, a refusal - and what that meets said beside it.
            ExceptionDispatchInfo.Throw(EachPart.Met(ex, held.Dispose)!);
            throw;
        }
    }

    /// <summary>
    /// Holds one of this machine's process slots for the heavy program <paramref name="program"/> of <paramref name="leg"/>,
    /// which runs in a WSL distribution of this machine whose process there asks for nothing of its own: asked as a heavy
    /// program of a leg here is (<see cref="UnitAdmission.HeavyProgram"/>) - waited for, or taken free at once or not at
    /// all, as its process asked - and held until that process says the program has ended, or the dispatch ends with it
    /// (<see cref="DispatchedShards"/>).
    /// </summary>
    private async Task<ShardsHeld> HoldForProgramAsync(
        HarnessContext context,
        PlacedLeg leg,
        LegRunRequest request,
        RunId runId,
        LegLedger ledger,
        UnitAdmission program,
        CancellationToken cancellationToken)
    {
        var held = new ShardsHeld(1);

        _ = held.Took(await AskAsync(context, leg, request, runId, ledger, $"{leg.Name}/{program.Unit}", program, leg.AdmittedBy, cancellationToken).ConfigureAwait(false));
        return held;
    }

    /// <summary>
    /// Asks the machine that dispatched this leg here, the one its WSL distribution runs on, for one of its process slots for
    /// the heavy program <paramref name="program"/> (<see cref="ShardsNote"/>), saying why it is heavy where it says
    /// (<see cref="UnitAdmission.Why"/>), which that machine's lines and refusal say after their own - waited for there, or
    /// taken free at once or not at all where the program does not wait (<see cref="UnitAdmission.Waits"/>): what it answered, held until disposed
    /// - which tells it so - or why it gave none, as it said it.
    /// </summary>
    private async Task<Admission> LentAsync(UnitAdmission program, CancellationToken cancellationToken)
    {
        var asks = _asks ?? throw new InvalidOperationException("A heavy program another machine lets start was given nothing to ask it with.");
        var asked = Stopwatch.GetTimestamp();
        var grant = await ShardsNote.AskAsync(asks, 1, program.Unit, atOnce: !program.Waits, program.Why, cancellationToken).ConfigureAwait(false);
        var waited = Stopwatch.GetElapsedTime(asked).TotalSeconds;

        if (grant.Refusal is { } refusal)
        {
            grant.Dispose();
            return Admission.Refused(new AdmissionFact(false, waited), refusal);
        }

        return Admission.Lent(new AdmissionFact(true, waited), grant.Dispose);
    }

    /// <summary>
    /// What asks the machine that dispatched a leg here how many of its shards may run at once
    /// (<see cref="LegWork.GrantShards"/>); <see langword="null"/> where it is not asked.
    /// </summary>
    private Func<int, CancellationToken, Task<ShardGrant>>? GrantOf(LegRunRequest request)
    {
        if (request.Split is null || _origin.Dispatched is not { AsksForShards: true })
        {
            return null;
        }

        var asks = _asks ?? throw new InvalidOperationException("A run whose shards another machine lets run was given nothing to ask it with.");

        return (shards, token) => ShardsNote.AskAsync(asks, shards, token);
    }

    /// <summary>
    /// Who is told each stage of <paramref name="asking"/>'s admission here: the run's watch, where it has one; and the machine
    /// that dispatched this run to this host, where one did, by a note (<see cref="AdmissionNote"/>) - one line of JSON
    /// (<see cref="NotedAdmission"/>) - which its own watch is told; <see langword="null"/> where neither asks.
    /// </summary>
    internal static Action<AdmissionTold>? Told(string leg, string asking, ILegRunWatch? watch, HostNotes? notes, CommandOrigin origin)
    {
        var noted = origin.Dispatched is null ? null : notes;

        // Both where there are both: a host's run keeps its own record of its legs, and the machine that dispatched them
        // hears of them all the same.
        return watch is null && noted is null ? null : told =>
        {
            watch?.Admitting(leg, asking, told);
            noted?.Write(AdmissionNote, JsonSerializer.Serialize(new NotedAdmission(leg, asking, told), JsonStateFile.LineOptions));
        };
    }

    /// <summary>
    /// What reads the notes the host of a dispatched leg writes as it runs: a stage of a leg's admission
    /// there, which <paramref name="watch"/> is told, and every other note the command's own reader takes
    /// (<paramref name="command"/>); <see langword="null"/> where neither reads any.
    /// </summary>
    internal static Action<string, string>? NotesOf(Action<string, string>? command, ILegRunWatch? watch)
        => watch is null ? command
            : (kind, text) =>
            {
                if (kind != AdmissionNote)
                {
                    command?.Invoke(kind, text);
                }

                // Dropped where it does not read as one this build writes, as a damaged note is: the step then counts that
                // wait as its run, never a wrong cause.
                else if (Read(text) is { } noted)
                {
                    watch.Admitting(noted.Leg, noted.Asking, noted.Told);
                }
            };

    /// <summary>
    /// What reads the notes the host of a dispatched leg writes as it runs: what the leg takes of this machine's memory there, which <paramref name="counted"/> hears, and
    /// every other note <paramref name="others"/> does. One of the memory that does not read tells nothing: what was heard before it stands.
    /// </summary>
    private static Action<string, string>? HeardBy(CountedLeg? counted, Action<string, string>? others)
        => counted is null ? others
            : (kind, text) =>
            {
                if (kind != MemoryNote.Kind)
                {
                    others?.Invoke(kind, text);
                }
                else if (MemoryNote.Read(text) is { } note)
                {
                    counted.Hears(note);
                }
            };

    /// <summary>Whether another machine's process runs <paramref name="leg"/>'s work for this one: a WSL distribution's, or an ssh host's.</summary>
    private static bool RunsElsewhere(PlacedLeg leg, LegRunRequest request) => leg.Dispatched && request.Here is null;

    /// <summary>A note a host writes as a leg's admission there reaches a stage: the leg, what asked, and what it reached, as one line of JSON.</summary>
    internal sealed record NotedAdmission(string Leg, string Asking, AdmissionTold Told);

    /// <summary>The kind of note a host writes as a leg's admission there reaches a stage.</summary>
    internal const string AdmissionNote = "admission";

    /// <summary>Reads one note of a leg's admission, as this build writes it; null where the note does not read.</summary>
    private static NotedAdmission? Read(string text)
    {
        try
        {
            return JsonSerializer.Deserialize<NotedAdmission>(text, JsonStateFile.LineOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// The least room <paramref name="leg"/>'s builds here leave free on each filesystem they fill - its machine's
    /// <c>admission.minFreeGiB</c>, where that machine declares admission and the leg's work is heavy or admits each of
    /// its units - or <see langword="null"/>, and nothing stops its builds for room.
    /// </summary>
    /// <remarks>
    /// The machine is the one the leg's work runs on, as its admission reads it: for a WSL distribution's leg, the Windows
    /// machine it runs on, whose drive its disk grows on. That drive is held to the floor as well, through its mount in
    /// the distribution, where the machine that sent the leg named it - the distribution's own room is its virtual disk's,
    /// which a full drive does not shrink - and where it was not, or is mounted nowhere here, the build is told why.
    /// </remarks>
    /// <param name="context">The repository and its configuration.</param>
    /// <param name="leg">The leg.</param>
    /// <param name="request">The run.</param>
    /// <param name="runId">The run.</param>
    /// <param name="trees">The repository's trees on the machine the build runs on, as they were listed as its work began.</param>
    private RoomFloor? FloorOf(HarnessContext context, PlacedLeg leg, LegRunRequest request, RunId runId, RepositoryTreesFound trees)
    {
        var workload = request.Workload.On(leg.Leg.Os);

        if (!(workload.Heavy || workload.AdmitsEachUnit) || RuleOf(leg) is not { MinFreeBytes: > 0 } rule)
        {
            return null;
        }

        return Floor() with
        {
            // Room made from the other trees' idle builds on the machine the build runs on, where it says so, before the
            // build is stopped: none where all of them would not bring it back to the floor, and else as many as it is short
            // of beneath the floor and its need as it was admitted beyond it.
            MakeRoom = rule.ReclaimIdleBuilds
                ? async (read, least, most, token) => MadeRoom(await _idleBuilds.MakeRoomAsync(IdleScope(context, leg, request.Here, runId, trees), read, least, most, token).ConfigureAwait(false))
                : null,
            Need = leg.Need?.Bytes ?? 0,
        };

        RoomFloor Floor()
        {
            if (request.Here is not { Kind: HostKind.Wsl })
            {
                return RoomFloor.Of(leg.Name, rule.MinFreeBytes);
            }

            if (_origin.Dispatched?.DiskImageDrive is not { } drive)
            {
                return RoomFloor.Unwatching(
                    leg.Name,
                    rule.MinFreeBytes,
                    "the machine that sent this leg named no drive where WSL keeps this distribution's disk, so only the distribution's "
                    + "own room is held to admission.minFreeGiB");
            }

            var (mount, why) = WindowsDriveMounts.Of(_fileSystem, drive);

            return mount is not null
                ? RoomFloor.Beside(leg.Name, rule.MinFreeBytes, mount, ", where WSL keeps its disk")
                : RoomFloor.Unwatching(
                    leg.Name,
                    rule.MinFreeBytes,
                    $"the drive where WSL keeps this distribution's disk, {drive}, could not be found here, so only the distribution's own "
                    + $"room is held to admission.minFreeGiB: {why}");
        }
    }

    /// <summary>
    /// The trees whose idle builds <paramref name="leg"/> may remove to make room on the machine whose trees
    /// <paramref name="trees"/> lists - every one but the leg's own and the copies of it its legs work in - and where the lock
    /// that holds each one's builds is: <paramref name="context"/>'s, for this machine's trees, and each copy's own, for a
    /// host's, each of which is a repository of its own.
    /// </summary>
    private IdleBuildsScope IdleScope(HarnessContext context, PlacedLeg leg, HostId? here, RunId runId, RepositoryTreesFound trees)
        => IdleBuildsScope.Beside(
            trees,
            leg.TreeRoot,
            leg.HostTreeRoot,
            leg.Name,
            HostCopies.KeptAs(here) is null ? context.Layout : null,
            runId.Value,
            _platform.PathComparison);

    /// <summary>What making room came to, as admission and the floor read it; <see langword="null"/> where nothing was there to remove.</summary>
    private static MadeRoom? MadeRoom(ReclaimedRoom? room) => room is null ? null : new MadeRoom(room.Bytes, room.Describe()) { Behind = room.Behind is not null, Untold = room.Untold };

    /// <summary>
    /// The admission rule of the machine <paramref name="leg"/>'s work runs on, read now, as that work begins, or why it
    /// could not be: for a WSL distribution's leg, the Windows machine it runs on, whose memory its virtual machine takes and
    /// whose drive its disk grows on. Its slots, its floor and its page cache all answer to that one reading. Each field is
    /// the one that machine's settings file declares, else the one config.json declares for it, else its defaults', from the
    /// sections <see cref="AdmissionSection.For"/> names - what <c>legs</c> says of the host too.
    /// </summary>
    /// <remarks>
    /// The settings file is read by the process on that machine: this one's own, and on a host the host's own. In a WSL
    /// distribution a leg was sent to (<paramref name="here"/>), it is the file of the machine that sent it, carried with
    /// the leg (<see cref="Dispatch.MachineAdmission"/>): the distribution's own is another machine's to it.
    /// </remarks>
    private AdmissionReading AdmittedBy(HarnessContext context, PlacedLeg leg, HostId? here)
        => AdmissionReading.Of(() => AdmissionSection.For(leg.Host.Host, here, () => _machineSettings.Answer(path => path), _origin.Dispatched, context.Config));

    /// <summary>
    /// The admission rule <paramref name="leg"/> carries, as it was read as its work began, or <see langword="null"/> where
    /// its machine declares none.
    /// </summary>
    /// <exception cref="HarnessException">The rule could not be read then: a configuration's refusal, which ends the run.</exception>
    /// <exception cref="InvalidOperationException">The leg's work has not begun: nothing read its rule yet.</exception>
    private static AdmissionRule? RuleOf(PlacedLeg leg)
        => (leg.AdmittedBy ?? throw new InvalidOperationException($"Leg '{leg.Name}' carries no admission rule: it is read as its work begins.")).RuleInForce();

    /// <summary>
    /// Why WSL's page cache is not dropped as <paramref name="leg"/>, a WSL leg, ends - as its line says it after "as the leg
    /// ended, " - where another leg this machine admitted still works in WSL, or whether one does could not be read; or
    /// <see langword="null"/> where none does, and the cache may be dropped. Asked of the admission's own record of the legs
    /// it admitted (<see cref="LegAdmission.StillWorking"/>), under the run the leg was admitted under.
    /// </summary>
    private string? StillWorkingInWsl(PlacedLeg leg, RunId runId)
    {
        try
        {
            return _admission.StillWorking(_origin.Dispatched?.RunId?.Value ?? runId.Value, leg.Name, host => host.Kind == HostKind.Wsl) is { } other
                ? $"WSL's page cache was not dropped: leg '{other.Leg}' still runs there, in {other.Host}"
                : null;
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            // Its verdict is in hand: a record that cannot be read ends nothing here, and drops nothing that may be in use.
            return $"WSL's page cache was not dropped: whether another leg this machine admitted still runs there could not be read: {ex.Message.TrimEnd('.')}";
        }
    }

    /// <summary>The trees of <paramref name="trees"/> but the one <paramref name="leg"/> works in: the repository's other trees here.</summary>
    private RepositoryTreesFound Beside(RepositoryTreesFound trees, PlacedLeg leg)
        => trees with { Trees = [.. trees.Trees.Where(tree => !PathContainment.AreSame(tree.Root, leg.HostTreeRoot, _platform.PathComparison))] };

    /// <summary>
    /// <paramref name="leg"/>'s line, reaching <paramref name="verdict"/> for <paramref name="detail"/> before its own work
    /// ran, and how long it took since it was <paramref name="started"/>.
    /// </summary>
    private static LegEntry Ended(PlacedLeg leg, LegVerdict verdict, string detail, long started)
        => leg.Entry(verdict, detail) with { Duration = Stopwatch.GetElapsedTime(started) };

    /// <summary>
    /// Clears <paramref name="directory"/>, a leg's build directory below <paramref name="root"/>, before the leg's build
    /// begins again on a host that restarted under its run before, saying through <paramref name="say"/> what became of it:
    /// cleared, not there, or a link - kept, since what it holds is wherever it points. Removed in place, by the one way a
    /// build directory is deleted (<see cref="BuildDirectoryRemoval.Delete"/>): the leg holds its build's lock, so nothing
    /// else builds in it.
    /// </summary>
    /// <exception cref="HarnessException">
    /// It could not be cleared, which ends the leg before its build: a failure in a place the leg's own work writes, in the
    /// code its one owner gives it (<see cref="KnownCauses.InALegsPlace"/>) - a file failure the harness met (16), a link
    /// on the way the leg's own (20) - read into the leg's verdict as any end its work raises is
    /// (<see cref="Verdicts.ForFailure"/>), never a defect of this tool's.
    /// </exception>
    private void ClearAfterRestart(string root, string directory, Action<string> say)
    {
        const string Restarted = "the host restarted under the run of this leg before this one";

        if (_fileSystem.IsLink(directory))
        {
            say($"{Restarted}, and its build directory '{directory}' is a link, so nothing of it is cleared: what it holds is wherever it points");
            return;
        }

        if (!_fileSystem.IsDirectoryOrUnlooked(directory))
        {
            say($"{Restarted}, and its build directory '{directory}' is not there: nothing is cleared");
            return;
        }

        try
        {
            var freed = BuildDirectoryRemoval.Delete(_fileSystem, root, directory);

            say($"{Restarted}, so its build directory '{directory}' is cleared before the build begins again: {DiskSpace.Size(freed)} removed");
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw KnownCauses.InALegsPlace(
                ex,
                why => $"{Restarted}, and its build directory '{directory}' could not be cleared before the build began again, "
                    + $"so nothing was built on what a build cut short may have left: {why}");
        }
    }

    /// <summary>What brings a leg's set-ups up and down: given to every service a run asked to set up is made with.</summary>
    private LegSetUps SetUpsOrRefuse()
        => _setUps ?? throw new InvalidOperationException("A run asked to set up was given nothing to set up with.");

    /// <summary>
    /// <see cref="LegSetUps.Option"/> for a dispatched leg whose work names a set-up, where the run is asked to set up:
    /// the host brings them up, around the work it runs. Never for one whose work names none - its host would refuse an
    /// option that changes nothing for it.
    /// </summary>
    private static string[] SetUpOption(HarnessContext context, PlacedLeg leg, LegRunRequest request)
        => request.Workload.SetUpsOf(context.Config, leg.Leg).Count > 0 ? [LegSetUps.Option] : [];

    /// <summary>
    /// <see cref="KeepGoing.Option"/> where the run was asked to go on past failing units and builds <paramref name="leg"/>:
    /// a host given it for a leg it does not build would refuse it, the run building none of the legs it is given.
    /// </summary>
    private static string[] KeepGoingOption(PlacedLeg leg, LegRunRequest request)
        => request.KeepGoing && request.Workload.On(leg.Leg.Os).Build ? [KeepGoing.Option] : [];

    /// <summary>
    /// What a set-up's commands - run outside the operating system's isolation - may not read where the leg's work is held
    /// inside it under required (<paramref name="held"/>): the tree the leg works in, the run's and the main checkout,
    /// each of which the agents wrote; and the empty directory outside them the decision made for the lines to run from.
    /// Null where the leg holds no such isolation. Each command read in the environment its process starts with, as the
    /// runner the set-ups' commands start by reads it (<paramref name="sees"/>).
    /// </summary>
    /// <exception cref="InvalidOperationException">The decision holds the leg's work under required and made no such directory.</exception>
    private SetUpConfinement? Confinement(
        HarnessContext context,
        PlacedLeg leg,
        Agents.Isolation.ExecutionIsolation? held,
        Func<IReadOnlyDictionary<string, string?>, IReadOnlyDictionary<string, string?>> sees)
        => held is { Mode: Agents.Isolation.AgentIsolationMode.Required }
            ? new SetUpConfinement(
                [.. new[] { leg.HostTreeRoot, context.Layout.RepositoryRoot, context.Layout.MainCheckoutRoot }.Distinct(StringComparer.OrdinalIgnoreCase)],
                held.Outside ?? throw new InvalidOperationException("A leg's work held inside the isolation under required was given no directory outside the trees for its set-ups' commands."),
                _fileSystem,
                _platform,
                _filePermissions,
                sees)
            : null;

    /// <summary>
    /// Decides, before anything of <paramref name="leg"/> starts - before it is checked and before it waits for its slot -
    /// whether its work starts at all, and what it starts with: of a leg another machine runs, whether a WSL distribution's
    /// leg may run there outside the isolation a run's step holds its legs' work inside; of a leg this process runs, the
    /// developer environment its toolchain names, set up here, and the isolation its work is held inside.
    /// </summary>
    /// <returns>
    /// The leg as its work starts, with what it holds for that work; or the line it ended with, its work never started -
    /// skipped where its isolation is refused, failed where its developer environment will not set up, and a tool missing
    /// where that environment's PATH lacks a program the leg starts.
    /// </returns>
    private async Task<LegStart> StartAsync(
        HarnessContext context,
        PlacedLeg leg,
        LegRunRequest request,
        RunId runId,
        LegLedger ledger,
        long started,
        CancellationToken cancellationToken)
    {
        // Where the command runs a run's work items together: a leg they kept nothing on and left whole nowhere runs no test,
        // nothing of it asked, here or of its host; one they left whole says so, and why, whatever then ends it.
        if (request.Together?.Invoke(leg) is { } together)
        {
            if (together.RunsNothing)
            {
                return new LegStart(leg) { Ended = Ended(leg, LegVerdict.SkippedNotSelected, Testing.Affected.AffectedTogether.Nothing, started) };
            }

            if (together.Line(leg.Name) is { } whole)
            {
                ledger.Chose(leg.Name, whole);
            }
        }

        if (RunsElsewhere(leg, request))
        {
            // A WSL distribution runs on this machine outside its isolation, and reaches its drives - the slots and every
            // tree's git files among them - under /mnt, written: where the run's step holds its legs' work inside the
            // isolation, the leg is skipped under required, saying so, nothing of it asked of the distribution - not even
            // its check - and runs there under preferred, its line saying so.
            if (leg.Named.Kind == HostKind.Wsl && request.Isolation?.ForDistribution(leg.Named.Name) is { } distribution)
            {
                if (distribution.Refusal($"leg '{leg.Name}'") is { } refused)
                {
                    return new LegStart(leg) { Ended = Ended(leg, LegVerdict.SkippedUnavailable, refused, started) };
                }

                if (distribution.Notice is { } outside)
                {
                    ledger.Transition(leg.Name, outside);
                }
            }

            return new LegStart(leg);
        }

        var environmentName = LegPrograms.DeveloperEnvironmentOf(context.Config, leg.Leg, request.Workload);
        DeveloperEnvironmentSetup? setUp = null;

        if (environmentName is not null)
        {
            setUp = await SetUpDeveloperEnvironmentAsync(environmentName, leg, ledger, cancellationToken).ConfigureAwait(false);

            if (setUp.HasFailed)
            {
                // The survey found the instance and the leg was placed here for it, so an environment
                // that will not set up now is the leg failing, as a program that will not start once a
                // leg began is: read as a skip, a gate that accepts an incomplete run passed it.
                return new LegStart(leg) { Ended = Ended(leg, LegVerdict.Failed, setUp.Failure, started) };
            }

            if (await MissingInDeveloperEnvironmentAsync(context.Config, leg, request.Workload, environmentName, setUp, cancellationToken).ConfigureAwait(false) is { } missing)
            {
                return new LegStart(leg) { Ended = Ended(leg, missing.Verdict, missing.Reason, started) with { DeveloperEnvironment = setUp.Fact } };
            }

            leg = leg with { DeveloperEnvironment = setUp.Environment, DeveloperEnvironmentFact = setUp.Fact };
        }

        // The work of a run's machine step's leg builds, tests and runs what its agents wrote: held inside the operating
        // system's isolation, the leg's own, decided before anything of it starts. Where the isolation is required and
        // cannot be had for the leg's tree, the leg is skipped saying why; where it is preferred and there is none, the
        // leg's line says what runs outside it. Its temporary directory goes with the leg. What its work writes in the tree's
        // configuration directory - an action's build directory for this run - is written there, and nothing else of it.
        var held = request.Isolation is { } isolation
            ? await isolation.ForLegAsync(leg.HostTreeRoot, request.Workload.WritesIn(leg.HostTreeRoot, runId.Value, leg.Name), ContainedLeg.Starts(context.Config, leg.Leg, request.Workload, context.Config.Hosts.Local, _fileSystem, leg.HostTreeRoot), cancellationToken).ConfigureAwait(false)
            : null;
        var start = new LegStart(leg) { DeveloperEnvironment = setUp, Held = held };

        if (held is null)
        {
            return start;
        }

        if (held.Refusal($"leg '{leg.Name}'") is { } heldRefused)
        {
            return start with { Ended = Ended(leg, LegVerdict.SkippedUnavailable, heldRefused, started) };
        }

        if (held.Notice is { } heldOutside)
        {
            ledger.Transition(leg.Name, heldOutside);
        }

        // A leg whose ground writes one of git's linked worktrees says so on its line, as a launch over one says it at its
        // start: inside the isolation git add and git fetch fail there.
        foreach (var linked in held.LinkedWorktrees)
        {
            ledger.Transition(leg.Name, linked);
        }

        foreach (var hidden in held.HiddenOnADrive)
        {
            ledger.Transition(leg.Name, hidden);
        }

        foreach (var sdk in held.UnreadiedSdks)
        {
            ledger.Transition(leg.Name, sdk);
        }

        foreach (var unlaid in held.UnlaidPackages)
        {
            ledger.Transition(leg.Name, unlaid);
        }

        // What a phase's own command line leaves read, said as that phase starts.
        held.Told = said => ledger.Transition(leg.Name, said);

        return start;
    }

    /// <summary>
    /// What decided, before anything of a leg started, whether its work starts (<see cref="StartAsync"/>): the leg as its
    /// work starts, the developer environment set up for it and the isolation its work is held inside - or the line it
    /// ended with, its work never started. Disposed as the leg ends, giving back the isolation it held.
    /// </summary>
    /// <param name="Leg">The leg as its work starts: in the developer environment set up for it, where its toolchain names one.</param>
    private sealed record LegStart(PlacedLeg Leg) : IDisposable
    {
        /// <summary>The line the leg ended with before its work started; <see langword="null"/> where it starts.</summary>
        public LegEntry? Ended { get; init; }

        /// <summary>The developer environment set up for the leg's work here; <see langword="null"/> where its toolchain names none.</summary>
        public DeveloperEnvironmentSetup? DeveloperEnvironment { get; init; }

        /// <summary>The isolation the leg's work here is held inside; <see langword="null"/> where the run holds it inside none.</summary>
        public Agents.Isolation.ExecutionIsolation? Held { get; init; }

        /// <inheritdoc/>
        public void Dispose() => Held?.Dispose();
    }

    /// <summary>
    /// What the leg <paramref name="start"/> started does once its lock is taken and, where it is heavy, its machine has
    /// taken it, saying on whatever it reaches what each start of a host's check of it that failed as it started said
    /// (<paramref name="checkRestarts"/>).
    /// </summary>
    private async Task<LegEntry> RunTakenLegAsync(
        HarnessContext context,
        LegStart start,
        RunId runId,
        string runDirectory,
        LegRunRequest request,
        Func<LegWork, CancellationToken, Task<LegEntry>> work,
        string commandName,
        LegLedger ledger,
        CountedLeg? counted,
        long started,
        HostRestarts checkRestarts,
        CancellationToken cancellationToken)
    {
        var leg = start.Leg;

        // A leg placed on another machine runs on that machine. Doing the work here instead
        // would produce a verdict about the machine that typed the command, under the name of
        // the leg that was supposed to check a different one — which is the whole failure a
        // harness exists to prevent, wearing a green colour.
        if (RunsElsewhere(leg, request))
        {
            leg = leg with { ShardsAtOnce = request.Shares?.Each, WaitsForLocks = request.WaitsForLocks && !WaitsHere(leg, request), MemoryRests = counted?.RestsAfter };

            // What lets its shards run here is held only while they may: its process there builds the leg and lists its
            // tests before it asks, and says once the last shard has ended.
            var shards = ShardsOf(context, leg, request, runId, ledger, cancellationToken);

            // What one dispatched leg is given of its own, after the command's own options, and what reads the notes its
            // host writes while it runs: asked of it alone, here, once - no other leg is asked for.
            var own = request.RemoteArgumentsOf?.Invoke(leg) ?? [];
            var onNote = HeardBy(counted, NotesOf(request.HostNotes?.Invoke(leg), request.Watch));
            LegEntry ended;

            // What ended the leg's run there, where it raised: what this machine met answering its asks - a failure, a place
            // whose answer reached nobody - is said beside it, never dropped for it.
            Exception? ending = null;

            try
            {
                ended = await _remoteLegs
                    .RunAsync(
                        commandName,
                        leg,
                        [.. request.RemoteArguments ?? [], .. SetUpOption(context, leg, request), .. KeepGoingOption(leg, request), .. own],
                        runId,
                        request.Priority,
                        onNote,
                        facts => ledger.SetUpsEnded(leg.Name, facts),
                        checkRestarts,
                        shards,
                        outage => ledger.Outage(leg.Name, outage),
                        begun =>
                        {
                            ledger.BegunThere(leg.Name, runId);
                            request.Watch?.HostRunNamed(leg.Name, leg.Host.Host, begun, leg.HostTreeRoot);
                        },
                        cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                ending = ex;
                throw;
            }
            finally
            {
                // However it ended, before the leg gives back its own slot: a shard may still run there. The wait raises nothing,
                // so once none does, what ended the run there - a stop, a failure - keeps what the asks met beside it
                // (DispatchedShards.Beside), and what they met beside no other end ends the leg below: every way out reads it.
                if (shards is not null)
                {
                    await shards.EndedAsync().ConfigureAwait(false);

                    if (ending is not null && shards.Beside(ending) is { } both)
                    {
                        throw both;
                    }
                }
            }

            shards?.ThrowIfFailed();

            // A place this machine met for an ask of the leg's process whose answer reached nobody: the line is kept beside it,
            // never lost to it. One answered is the process's, which its line ends the run refused naming already.
            ended = shards?.Unheard is { } unheard ? ended.WithRefusalMet(unheard) : ended;

            // The log of the phase it did not pass, brought back into this run's records, so the whole of what that phase
            // printed is one read away here as a leg of this machine's is.
            ended = await BroughtBackAsync(leg, ended, runDirectory, ledger, cancellationToken).ConfigureAwait(false);

            // And the whole line the host answered, kept where the run was asked for, whatever the leg reached: where its
            // records and each of its logs are on the host is then found from the issuing tree's records of the run, as a
            // leg this machine ran is, not only from the output of a command that may be long gone.
            ended = KeepHostLine(leg, ended, runDirectory, ledger.CommandName);

            // What a WSL leg read and wrote stays in its virtual machine's page cache, which this machine counts as in use
            // until the virtual machine idles for minutes: dropped as the leg ends - before its slot is given back - where
            // this machine admits its heavy legs by the memory. Not waited for: what comes back is the next wait's to read.
            // A leg refused a held lock read and wrote nothing, and the run that holds it builds on that cache.
            // Nothing to drop is said too: the leg had just run in a distribution a host reaches, so WSL listing none of them
            // running leaves its cache where it was. Skipped while another leg this machine admitted still works in WSL, by
            // the admission's own record of the legs it admitted: the cache is the one virtual machine's, and that leg's
            // build would go on reading what the drop took from under it.
            if (leg.Named.Kind == HostKind.Wsl && leg.AdmittedBy is { Unread: { } unread })
            {
                // Never refused here, its verdict in hand: a light leg is admitted by no rule, and runs whatever the machine's
                // settings file says - a heavy one was refused before its work for want of it.
                ledger.Transition(leg.Name, $"as the leg ended, WSL's page cache was not dropped: whether this machine admits its heavy legs by the memory could not be read as the leg began: {unread}");
            }
            else if (leg.Named.Kind == HostKind.Wsl && ended.Verdict != LegVerdict.RefusedLocked && RuleOf(leg) is not null)
            {
                try
                {
                    var still = StillWorkingInWsl(leg, runId);
                    var dropped = still is null ? await _pageCache.DropAsync(context, cancellationToken).ConfigureAwait(false) : null;

                    ledger.Transition(
                        leg.Name,
                        "as the leg ended, " + (still ?? dropped?.Said
                            ?? "WSL's page cache was not dropped: WSL listed no distribution a WSL host reaches as running, though this leg had just run in one"));
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    // The leg's verdict is in hand, and a stop asked for while the cache drops takes nothing of it: the run
                    // ends as a stopped run does, with this leg reported and recorded.
                    ledger.Transition(leg.Name, "as the leg ended, WSL's page cache was not dropped: the run was stopped first");
                }
            }

            return ended;
        }

        // Held awake for as long as the leg's own work runs here, by the command this machine
        // declares - under the section the machine that dispatched the leg knows it by.
        await using var awake = _keepAwake.Hold(commandName, leg.Name, leg.HostSettings, leg.Host.ProgramDirectories.All, cancellationToken);

        var setUp = start.DeveloperEnvironment;

        // The repository's other trees here, whose build directory a process found beside the leg works in is told by,
        // listed as its work begins: a worktree made since the run began - an agent's, by its orchestrator - is among them.
        // The floor makes room from their idle builds, where the machine says so.
        var treesHere = await _trees.HereAsync(context, request.Here, cancellationToken).ConfigureAwait(false);
        var working = leg with
        {
            Floor = FloorOf(context, leg, request, runId, treesHere),
            Beside = Beside(treesHere, leg),
        };

        // A leg that works in a copy of its tree runs by the configuration and the actions of the reading: a context made
        // for the copy, whose tree is the copy and whose machine state - values, secrets, the lock - stays where this
        // machine keeps it. Records stay in the run's own directory, as they do for a host's leg.
        var runsIn = RunsIn(context, working);
        var runsAs = working;

        // The run of the leg before this one was gone, the host having restarted under it mid-build: what its build was cut
        // short writing may look newer than its source to the build tool, so the build directory is cleared before the build
        // begins again - as the machine that asked decided (HostOutages.ClearsTheBuild), and said here as it is done.
        if (request.Here is not null && _origin.Dispatched is { ClearsBuildDirectory: true })
        {
            ClearAfterRestart(runsIn.Layout.RepositoryRoot, runsAs.BuildDirectory, message => ledger.Transition(runsAs.Name, message));
        }

        // The isolation decided as the leg started (StartAsync), given back as the leg ends.
        var held = start.Held;

        // Each unit of the work - the work's own and a set-up's command - asked by the reading the leg's work began by, should
        // the machine's settings file be put wrong as it runs; and its shards' grant asked of the machine that dispatched it
        // here (GrantOf). Every one through the leg's one keeper of the place an ask met in the machine's slot records - a
        // unit's through UnansweredSlots.AdmitAsync, the grant through UnansweredSlots.GrantShards - so once one has, no down
        // command of the leg asks them again (UnansweredSlots).
        var asks = new UnansweredSlots(
            (unit, admitted) => AskAsync(context, runsAs, request, runId, ledger, $"{runsAs.Name}/{unit.Unit}", unit, runsAs.AdmittedBy, admitted),
            GrantOf(request));

        // Every phase the work starts runs inside the leg's isolation, held for the work alone: a set-up's commands, brought
        // up around it, run outside it as the configuration gives them - under required reading nothing the agents wrote
        // (SetUpConfinement).
        async Task<LegEntry> Work(CancellationToken token)
        {
            using var holding = Inside(start);
            using var withholding = held is null ? null : PhaseIsolation.Withholding(held.Withheld);

            return await work(
                new LegWork(runsAs, runsIn, runId, runDirectory, request.Time)
                {
                    // Each unit by the reading the leg's work began by, should the machine's settings file be put wrong as it runs.
                    AdmitUnit = asks.AdmitAsync,
                    Alone = ledger.OneLeg,
                    Memory = request.Split is null ? null : MemoryHere(runsAs, request, ledger),
                    Progress = message => ledger.Transition(runsAs.Name, message),
                    Chose = chosen => ledger.Chose(runsAs.Name, chosen),
                    Turns = request.Shares?.Turns,
                    GrantShards = asks.GrantShards,
                    DeveloperEnvironment = setUp?.Fact,
                    KeepGoing = request.KeepGoing,
                },
                token).ConfigureAwait(false);
        }

        // A leg's set-ups come up in the tree its work runs in, on this machine - the copy, the host's copy, the tree -
        // before that work starts, and go down after it, whatever it ended with: as the configuration of the reading its
        // work runs by declares them.
        var setUps = request.Workload.SetUpsOf(runsIn.Config, working.Leg);
        var entry = setUps.Count == 0
            ? await Work(cancellationToken).ConfigureAwait(false)
            : await SetUpsOrRefuse()
                .AroundAsync(
                    runsIn.Config,
                    working,
                    setUps,
                    runId,
                    runDirectory,
                    await _contextLoader.RepositoryOfAsync(runsIn, cancellationToken).ConfigureAwait(false),
                    message => ledger.Transition(working.Name, message),
                    (verdict, detail) => Ended(working, verdict, detail, started),
                    facts => ledger.SetUpsEnded(working.Name, facts),
                    Work,
                    asks,
                    Confinement(context, runsAs, held, SetUpsOrRefuse().Sees),
                    cancellationToken)
                .ConfigureAwait(false);

        entry = setUp is null ? entry : entry with { DeveloperEnvironment = setUp.Fact };

        // A build or a test that reads a name kept from it fails in words of its own, which do not say that it was there.
        if (entry.Verdict == LegVerdict.Failed && held?.WithheldSaid is { } withheld)
        {
            entry = entry with { Detail = entry.Detail.Length == 0 ? withheld : $"{entry.Detail}; {withheld}" };
        }

        // What the leg's work left in the trees' git directories that no git may go on over fails the leg, saying it - looked
        // at however the leg ended, a stop among the ways, within the look's own bound.
        if (held is not null && await held.AfterwardAsync(CancellationToken.None).ConfigureAwait(false) is { } made)
        {
            entry = entry with { Verdict = LegVerdict.Failed, Detail = made };
        }

        // The remedy a leg in place that ended inputs-moved is owed: where the command could have run it on a copy, one
        // name says how. Never for a leg that worked in one, nor under a command that takes no such option, whose reader
        // the remedy would send nowhere - nor where the placement's own rule puts the leg in no copy of its own whatever
        // the command says: a leg another machine sent here, or one typed in a copy a sync made, works in a copy already.
        if (entry.Verdict == LegVerdict.InputsMoved
            && !working.LocalCopy
            && !working.Dispatched
            && request.LocalTrees != LocalTrees.InPlace
            && LegTrees.InLocalCopy(context, working.Leg, request.Here, LocalTrees.Copy))
        {
            entry = entry with
            {
                Detail = $"{entry.Detail}; the leg worked in '{working.TreeRoot}' itself - legs.{working.Name}.localCopy, "
                    + "defaults.localCopy for every leg, or --local-copy for one run, runs it on a copy a later write does not reach",
            };
        }

        // Where the leg's own records are, named on its line and in the ledger from what is there: this machine's run
        // kept them, whatever tree the work happened in. A dispatched leg's are the host's to name, as its whole line is.
        if (!working.Dispatched)
        {
            var records = new LegRecords(runDirectory, working.Name);
            var logs = records.Logs(_fileSystem);

            entry = _fileSystem.IsDirectoryOrUnlooked(records.Directory)
                ? entry with { Records = records.Directory, Logs = logs }
                : entry with { Records = null, Logs = null };
        }

        return entry;
    }

    /// <summary>
    /// Each placed leg and the place it works in, where any of them reaches a host (<see cref="PlacedLeg.Dispatched"/>): a leg
    /// a host runs names the tree here synced to that host's copy, as the copy's own place says it
    /// (<see cref="HostCopyPlace.Describe"/>) - or, on what is already staged, the copy it works in as it stands - and one this
    /// machine runs names the tree it works in. None where every leg stays on this machine, nothing being synced to a host.
    /// </summary>
    /// <param name="context">The repository the legs were placed in.</param>
    /// <param name="placed">The legs placed, in order.</param>
    /// <param name="useStaged">Whether the run works in what each host already holds, nothing synced.</param>
    private IReadOnlyList<LegCopy> CopiesOf(HarnessContext context, IReadOnlyList<PlacedLeg> placed, bool useStaged)
    {
        if (!placed.Any(leg => leg.Dispatched))
        {
            return [];
        }

        return
        [
            .. placed.Select(leg =>
            {
                var host = leg.Host.Host.ToString();

                if (!leg.Dispatched)
                {
                    return new LegCopy(
                        leg.Name,
                        host,
                        leg.TreeRoot,
                        leg.HostTreeRoot,
                        leg.LocalCopy ? $"runs here, in a copy of '{leg.TreeRoot}' at '{leg.HostTreeRoot}'" : $"runs here, in '{leg.TreeRoot}'");
                }

                var place = HostCopyPlace.Of(context, leg.Host.Host, leg.TreeRoot, _platform.PathComparison);
                var works = leg.KeptIn is null ? string.Empty : $", the leg in a copy of its own at '{leg.HostTreeRoot}' in that copy's {HarnessLayout.LegsDirectoryName}";

                return new LegCopy(
                    leg.Name,
                    host,
                    leg.TreeRoot,
                    place.Copy,
                    $"runs on {host}, which {place.Describe(leg.TreeRoot)}: "
                        + (useStaged ? "it works in what that copy holds, nothing synced, as --use-staged asks" : "this run syncs that copy from it")
                        + works);
            }),
        ];
    }

    /// <summary>
    /// <paramref name="line"/>, the line a host answered for <paramref name="leg"/>, kept in this run's records as a ledger of
    /// the one leg (<see cref="LegRecords.HostLedger"/>) - as the ledger is written, so its one reader reads it back
    /// (<see cref="LedgerDocument.Read"/>), the host's paths as the host spelt them - and the line naming where it is kept.
    /// One that cannot be written is warned of, naming the file and why, and the line goes on without it: the verdict is
    /// the leg's, and the closing lines still name its records on the host.
    /// </summary>
    private LegEntry KeepHostLine(PlacedLeg leg, LegEntry line, string runDirectory, string commandName)
    {
        var file = new LegRecords(runDirectory, leg.Name).HostLedger;

        try
        {
            _fileSystem.CreateDirectory(Path.GetDirectoryName(file)!);
            _fileSystem.WriteAllTextAtomic(
                file,
                LedgerReport.From([line], durationWarningFactor: 0).ToJson(cancelled: false, unfinished: [], runDirectory: line.RunDirectory, run: line.HostRunId),
                CancellationToken.None);

            return line with { HostLedger = file };
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            _output.Warn(commandName, $"{leg.Name}: the line {leg.Host.Host} answered for it could not be kept in '{file}': {ReportText.Sentence(ex.Message)}");

            return line;
        }
    }

    /// <summary>Holds the isolation the leg's work runs inside until the answer is disposed; nothing where it has none.</summary>
    private IDisposable? Inside(LegStart start) => start.Held?.ForProcess is { } isolation ? PhaseIsolation.Enter(isolation, _windows) : null;

    /// <summary>
    /// <paramref name="line"/>, the line of a leg another machine ran, with the log of the phase it did not pass brought
    /// back to this machine (<see cref="LegEntry.LogBroughtBack"/>), and of each shard of its tests that did not pass
    /// (<see cref="Testing.Shards.LegShard.LogBroughtBack"/>), and of the whole command they were held to
    /// (<see cref="Testing.Shards.LegWhole.LogBroughtBack"/>): read through the host's copy of the leg's tree, where
    /// the host's run keeps its records, a piece at a time (<see cref="ISyncService.BringBackAsync"/>), and kept in this
    /// run's records as a local leg keeps its own - so the whole of what that phase printed, which the line's digest and
    /// last lines stand for, is one read away here. The line as it was where it holds no such phase, or its host listed no
    /// log of it; and where the log could not be brought back - the host stopped answering, the run was stopped - the
    /// leg's progress says why, and its line keeps its last lines for a reader to start from.
    /// </summary>
    private async Task<LegEntry> BroughtBackAsync(PlacedLeg leg, LegEntry line, string runDirectory, LegLedger ledger, CancellationToken cancellationToken)
    {
        var brought = line with { LogBroughtBack = await LogBroughtBackAsync(leg, line, line.TailPhase, runDirectory, ledger, cancellationToken).ConfigureAwait(false) ?? line.LogBroughtBack };

        // What an unwitnessed build's directory holds, for whoever chooses the file that witnesses it, comes as a log does.
        if (line.Lacks == BuildLacks.Undeclared)
        {
            _ = await LogBroughtBackAsync(leg, line, BuildOutputsList.Phase, runDirectory, ledger, cancellationToken).ConfigureAwait(false);
        }

        if (line.Shards is not { } shards)
        {
            return brought;
        }

        var ran = new List<LegShard>();

        foreach (var shard in shards.Ran)
        {
            ran.Add(shard with
            {
                LogBroughtBack = shard.Phase == line.TailPhase
                    ? brought.LogBroughtBack
                    : await LogBroughtBackAsync(leg, line, shard.Phase, runDirectory, ledger, cancellationToken).ConfigureAwait(false),
            });
        }

        var whole = shards.Whole is { } proof
            ? proof with
            {
                LogBroughtBack = proof.Phase == line.TailPhase
                    ? brought.LogBroughtBack
                    : await LogBroughtBackAsync(leg, line, proof.Phase, runDirectory, ledger, cancellationToken).ConfigureAwait(false),
            }
            : null;

        return brought with { Shards = shards with { Ran = ran, Whole = whole } };
    }

    /// <summary>
    /// The log of <paramref name="failing"/>, a phase of the leg <paramref name="line"/> is of, brought back as
    /// <see cref="BroughtBackAsync"/> says - read again whole on the schedule where its ssh host is lost under it
    /// (<see cref="StageAsync{T}"/>); <see langword="null"/> where there is none to bring back, or it could not be. Where it
    /// could not be, the leg's progress says where the log stays on the host, and the leg's verdict is its host's, and stands.
    /// </summary>
    private async Task<string?> LogBroughtBackAsync(
        PlacedLeg leg,
        LegEntry line,
        string? failing,
        string runDirectory,
        LegLedger ledger,
        CancellationToken cancellationToken)
    {
        if (failing is not { } phase
            || line.HostRunId is not { } hostRun
            || !(line.Logs ?? []).Any(log => log.Phase == PhaseLogs.NameFor(phase)))
        {
            return null;
        }

        var here = new LegRecords(runDirectory, leg.Name).PhaseLog(PhaseLogs.NameFor(phase));
        var there = LegRecords.PhaseLogInTree(hostRun, leg.Name, PhaseLogs.NameFor(phase));

        // Where the log stays on the host when it is not brought back, as the host's run named it - its home written as ~.
        var stays = $"it stays on {leg.Host.Host} as '{line.Logs!.First(log => log.Phase == PhaseLogs.NameFor(phase)).File}', and its last lines on its line";

        try
        {
            // One transport for every try, so each waits for the request the one before it lost to end on the host.
            await using var transport = _transportFactory.For(leg.Host);

            await StageAsync(
                    ledger,
                    leg,
                    HostOutageStage.BringBack,
                    new HostWork($"the read of its log of {phase} from {leg.Host.Host}"),
                    [leg.Name],
                    async token =>
                    {
                        await LeftOnHosts.BringLogAsync(_syncService, _fileSystem, transport, leg.HostTreeRoot, there, here, token).ConfigureAwait(false);
                        return here;
                    },
                    cancellationToken)
                .ConfigureAwait(false);

            return here;
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            ledger.Transition(leg.Name, $"its log of {phase} could not be brought back from {leg.Host.Host}: {ex.Message.TrimEnd('.')}; {stays}");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The leg's verdict is in hand, and a stop asked for while its log crosses takes nothing of it.
            ledger.Transition(leg.Name, $"its log of {phase} was not brought back from {leg.Host.Host}: the run was stopped first; {stays}");
        }

        return null;
    }

    /// <summary>
    /// The programs <paramref name="leg"/> starts that the PATH its developer environment set up does
    /// not hold, said as one reason with what the run records for it, or <see langword="null"/> where
    /// it holds them all.
    /// </summary>
    /// <remarks>
    /// The survey could not require them: that PATH exists only once the environment is set up, here,
    /// now. So they are looked for then, before anything of the leg starts, and one that is missing is
    /// a tool missing, named, as the survey names one it can see - never a program failing to start
    /// halfway through a build. Visual Studio carries cl and link, and CMake and Ninja only where its
    /// CMake component is installed. A declared tool is held to its minimum version as the survey holds
    /// one, in the copy that PATH names: the one the leg starts, a CMake Visual Studio carries older than
    /// the configuration needs among them.
    /// </remarks>
    private async Task<(string Reason, LegVerdict Verdict)?> MissingInDeveloperEnvironmentAsync(
        HarnessConfig config,
        PlacedLeg leg,
        LegWorkload workload,
        string name,
        DeveloperEnvironmentSetup setUp,
        CancellationToken cancellationToken)
    {
        var programs = LegPrograms.InDeveloperEnvironment(config, leg.Leg, workload, leg.HostSettings);
        var found = await _programFloors
            .HoldOnAsync(
                PathSearch.For(PhaseEnvironment.Layered(leg.HostSettings.Env, setUp.Environment), leg.Host.ProgramDirectories),
                programs,
                ToolFloor.Of(config.Tools),
                cancellationToken)
            .ConfigureAwait(false);

        return LegPlacement.MissingPrograms(
            programs,
            found.GetValueOrDefault,
            $"the PATH developer environment '{name}' sets up",
            LegPlacement.FloorRemedy(config, leg.Name, leg.Leg, leg.Host.Os));
    }

    /// <summary>
    /// Sets up, on this machine, the developer environment <paramref name="name"/> that
    /// <paramref name="leg"/> starts its work in.
    /// </summary>
    /// <remarks>
    /// Here, on the machine that runs the leg, and never on the one that placed it: what Visual
    /// Studio sets up is that machine's own paths. The survey asked this machine about the same
    /// environment, through <see cref="LegPrograms.DeveloperEnvironmentOf"/>, and the leg was placed
    /// here because it found an instance, so that instance is the one set up.
    /// </remarks>
    private async Task<DeveloperEnvironmentSetup> SetUpDeveloperEnvironmentAsync(
        string name,
        PlacedLeg leg,
        LegLedger ledger,
        CancellationToken cancellationToken)
    {
        ledger.Transition(leg.Name, $"setting up developer environment '{name}'");

        return await _developerEnvironments
            .SetUpAsync(name, leg.Host.DeveloperEnvironments[name], leg.Variant.Processor, leg.HostSettings.Env, cancellationToken)
            .ConfigureAwait(false);
    }

    private LegRunResult Report(
        string commandName,
        HarnessContext context,
        LegLedger ledger,
        LegExecution execution,
        RunId runId,
        string runDirectory,
        IReadOnlyList<PlacedLeg> placed,
        string? mutationRecord = null)
    {
        var report = ledger.Build(context.Config.Defaults.DurationWarningFactor);

        // One code and one line, whichever form the ledger is shown in. Deciding them per form
        // is how the JSON form came to report a failing run with an empty line: a host is always
        // asked for JSON, so every failure on another machine read as `FAIL - ` and nothing else.
        var exitCode = report.ExitCodeGiven(execution.Cancelled, execution.Unfinished);

        // One leg says itself in the line the run ends on; several stand in a table, where they are compared.
        string Told(string path) => AsOpened(context.Layout.RepositoryRoot, path);
        var closing = report.Closing(execution.Cancelled, execution.Unfinished, report.Lines is [var one] ? HostOf(one.Leg, placed) : null, runDirectory, Told);
        IReadOnlyList<string> details = closing is not null
            ? report.RenderAlone(Told)
            : [.. report.Render(Told), .. Logs(runDirectory, report, placed, Told), .. LeftUnfinished(execution.Unfinished)];

        return new LegRunResult(
            commandName,
            runId,
            runDirectory,
            report,
            exitCode,
            report.Summarize(execution.Cancelled, execution.Unfinished),
            execution.Cancelled,
            execution.Unfinished,
            details,
            Stopped: false,
            mutationRecord)
        {
            Closing = closing,

            // A refusal the run's legs met at a lock another run holds is waited out, not put right: where that is what
            // its code says, a caller that can try again knows to.
            Cause = report.CauseGiven(execution.Cancelled, execution.Unfinished),
        };
    }
}
