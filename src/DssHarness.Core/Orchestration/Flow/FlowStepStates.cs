using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>What a step said last, and where that is read from.</summary>
/// <param name="Text">Its words, whole, masked as their record holds them.</param>
/// <param name="At">When it said them; null where the record does not say.</param>
/// <param name="From">The record they are read from: one of <see cref="Stream"/>, <see cref="Event"/> and <see cref="Record"/>.</param>
public sealed record FlowStepLast(string Text, DateTimeOffset? At, string From)
{
    /// <summary>The step's stored stream: the last message its agent wrote.</summary>
    public const string Stream = "stream";

    /// <summary>The run's events: the newest that tells of the step in words.</summary>
    public const string Event = "event";

    /// <summary>The step's own record: the error it ended with.</summary>
    public const string Record = "record";
}

/// <summary>A tool call of a step's agent that has not been answered yet.</summary>
/// <param name="Call">The call.</param>
/// <param name="For">How long it has been in flight, by the clock.</param>
/// <param name="Legs">The state of the legs' run a leg tool's call made; null where it made none, or it is not told.</param>
/// <param name="Untold">Why the legs' run of a leg tool's call is not told; null where it is, and of every other tool's.</param>
public sealed record FlowStepCall(AgentOpenCall Call, TimeSpan For, RunState? Legs, string? Untold)
{
    /// <summary>How far the call is, the newest state of it as the call's progress tells it; null where it told none.</summary>
    public ToolCallProgressed? Progress { get; init; }
}

/// <summary>How long legs that calls of a step's agent ran were held back by their machine, by the clock (<see cref="LegWaits"/>).</summary>
/// <param name="For">How long one leg of them or more was held back; a moment several were counts once.</param>
/// <param name="By">The same by what was waited on: two of them may cover one moment, where one leg waited on the one and another on the other.</param>
/// <param name="Calls">How many calls had a leg held back.</param>
public sealed record FlowStepWaited(TimeSpan For, IReadOnlyList<(AdmissionStage Stage, TimeSpan For)> By, int Calls);

/// <summary>One of the three files that hold what a step came to, as a step's state says it keeps it.</summary>
/// <param name="Raw">The name <c>read-orchestrator-state --raw</c> gives it by.</param>
/// <param name="File">The file.</param>
/// <param name="Bytes">How long it is.</param>
public sealed record FlowStepKeeps(string Raw, string File, long Bytes);

/// <summary>What of a step's state is not told, and why.</summary>
/// <param name="Of">What is not told, by its members in the state's <c>--json</c>.</param>
/// <param name="Why">Why, a sentence.</param>
public sealed record FlowStepUntold(IReadOnlyList<string> Of, string Why);

/// <summary>What one step instance of a run is doing, or what it came to, read from the run's records (<see cref="FlowStepStates"/>).</summary>
public sealed record FlowStepState
{
    /// <summary>The step's record, with where it is kept.</summary>
    public required FlowRunStepKept Kept { get; init; }

    /// <summary>How long it has run, or ran, by the clock; null where it has not started, or that is not told (<see cref="CutOff"/>).</summary>
    public TimeSpan? For { get; init; }

    /// <summary>Whether its engine ended without recording how it did: its record says it runs, and nothing runs it.</summary>
    public bool CutOff { get; init; }

    /// <summary>What it said last; null where it said nothing, <see cref="Untold"/> saying so of a step that runs.</summary>
    public FlowStepLast? Last { get; init; }

    /// <summary>The calls of its agent in flight, in the order made; none where no agent works it, none is, or nothing runs it any more (<see cref="CutOff"/>).</summary>
    public IReadOnlyList<FlowStepCall> Calls { get; init; } = [];

    /// <summary>How long legs its agent's calls ran were held back by their machine, a wait still going on apart; null where none was, or it is not told.</summary>
    public FlowStepWaited? Waited { get; init; }

    /// <summary>The state of the run of its own legs; null where it runs none, or it is not told.</summary>
    public RunState? Legs { get; init; }

    /// <summary>Which of its output, its handoff and its notes it keeps.</summary>
    public IReadOnlyList<FlowStepKeeps> Keeps { get; init; } = [];

    /// <summary>What of the step is not told, and why.</summary>
    public IReadOnlyList<FlowStepUntold> Untold { get; init; } = [];
}

/// <summary>
/// What a run's steps are doing, read from the run's records alone and never guessed: the one digest of a step, which
/// <c>read-orchestrator-state</c> answers and the facts of <c>ask-orchestrator-status</c> say. An agent's step by its stored
/// stream - the last message of the newest attempt and the calls in flight; a step or a call that runs legs by the run its
/// ledger names (<see cref="RunStates"/>); any other by the newest event that tells of it in words. Writes nothing. A record
/// of a step's own that does not read is said untold, with why, and hides no other step; the run's own are its caller's to
/// refuse by. A record an attempt before left in the step's directory is never told as the current one's: its stream is read
/// by the attempt its runs name (<see cref="AgentAttempt.Of"/>), its ledger by the one rule of whose it is
/// (<see cref="FlowStepLedgers"/>). And a step its record says runs, where no engine does, is told as cut off: no call of it in
/// flight, and how long it ran untold, for nothing recorded when it ended. Linear in the records of the steps asked for: each read once, and the run's events once, where a step needs them.
/// </summary>
/// <param name="fileSystem">Reads the steps' records.</param>
/// <param name="store">Reads the run's events and the steps' stored streams.</param>
/// <param name="runs">Reads the runs of the steps' legs.</param>
public sealed class FlowStepStates(IFileSystem fileSystem, OrchestrationStore store, RunStates runs)
{
    /// <summary>The three files that hold what a step came to, each by the name <c>--raw</c> gives it by, in the order they are said.</summary>
    internal static IReadOnlyList<(string Raw, string File)> CameTo { get; } =
    [
        ("output", OrchestratorLayout.StepOutputFileName),
        ("handoff", OrchestratorLayout.HandoffFileName),
        ("notes", OrchestratorLayout.StepNotesFileName),
    ];

    /// <summary>The state of each step of <paramref name="flow"/> that <paramref name="wanted"/> takes, in the run's order.</summary>
    /// <param name="layout">The run's layout.</param>
    /// <param name="flow">The run's state.</param>
    /// <param name="engine">What the run's engine is doing.</param>
    /// <param name="wanted">Takes the steps asked for.</param>
    /// <param name="asOf">The moment the run's state was read.</param>
    /// <exception cref="HarnessException">The run's events do not read, or could not be read.</exception>
    public IReadOnlyList<FlowStepState> Of(OrchestratorLayout layout, FlowFile flow, FlowEngineState engine, Func<FlowStepRecord, bool> wanted, DateTimeOffset asOf)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(flow);
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(wanted);

        var told = new Lazy<IReadOnlyDictionary<(string Instance, int Attempt), FlowEvent>>(() => NewestTold(layout));

        return [.. Work.Each(flow.Steps).Where(wanted).Select(step => Of(FlowRunStepKept.Of(step, layout.InstanceNamed(fileSystem, step.Instance, step.Agent)), flow, engine, told, asOf))];
    }

    /// <summary>The newest event that tells of each attempt of each instance in words, the run's events read once.</summary>
    private Dictionary<(string Instance, int Attempt), FlowEvent> NewestTold(OrchestratorLayout layout)
    {
        var newest = new Dictionary<(string Instance, int Attempt), FlowEvent>();

        foreach (var @event in Work.Each(store.ReadEvents(layout).Events))
        {
            if (@event is { Instance: { } instance, Attempt: { } attempt, Detail.Length: > 0 })
            {
                newest[(instance, attempt)] = @event;
            }
        }

        return newest;
    }

    private FlowStepState Of(FlowRunStepKept kept, FlowFile flow, FlowEngineState engine, Lazy<IReadOnlyDictionary<(string Instance, int Attempt), FlowEvent>> told, DateTimeOffset asOf)
    {
        var step = kept.Step;
        var untold = new List<FlowStepUntold>();
        var cutOff = FlowStatus.IsCutOff(flow, step, engine);
        var state = new FlowStepState { Kept = kept, CutOff = cutOff, For = FlowStatus.SpanOf(flow, step, engine, asOf) };

        if (cutOff)
        {
            untold.Add(new FlowStepUntold(["seconds"], "its engine ended without recording how the step did"));
        }

        if (kept.Directory is { } directory)
        {
            state = state with { Keeps = Told(() => KeepsIn(directory), untold, "keeps") ?? [] };

            if (Told(() => fileSystem.IsFileOrUnlooked(Path.Combine(directory, StoredStream.FileName)) ? AgentAttempt.Of(store.ReadStepStream(directory), step.Attempt) : null, untold, "last", "calls") is [RunStarted, ..] attempt)
            {
                var waited = WaitedIn(directory, attempt, untold);

                return Silent(state with
                {
                    Waited = waited,
                    Last = AgentStreamAccount.LastMessages(attempt, 1) is [var said] ? new FlowStepLast(said.Text, said.At, FlowStepLast.Stream) : null,
                    Calls = FlowStatus.IsRunning(step) && !cutOff ? [.. AgentStreamCalls.Open(attempt).Select(call => CallOf(directory, call, asOf))] : [],
                    Untold = untold,
                });
            }

            var (legs, why) = LegsIn(directory, step);
            state = state with { Legs = legs };

            if (why is not null)
            {
                untold.Add(new FlowStepUntold(["legs"], why));
            }
        }

        // What a step that failed says is why; of any other, the newest event of its attempt that says it in words.
        var last = step is { FinishedAt: not null, Error: { } error } ? new FlowStepLast(error, step.FinishedAt, FlowStepLast.Record)
            : told.Value.TryGetValue((step.Instance, step.Attempt), out var newest) ? new FlowStepLast(newest.Detail!, newest.At, FlowStepLast.Event)
            : null;

        return Silent(state with { Last = last, Untold = untold });
    }

    /// <summary>
    /// <paramref name="state"/>, one of a step that runs and tells of nothing it said - no message, no event, no legs of its own,
    /// and nothing already said to have kept it from being told - told to have said nothing yet; a group's members say what it does.
    /// </summary>
    private static FlowStepState Silent(FlowStepState state)
        => state is { Last: null, Legs: null, Kept.Step.Group: false } && FlowStatus.IsRunning(state.Kept.Step) && !state.CutOff && state.Untold.Count == 0
            ? state with { Untold = [new FlowStepUntold(["last"], "it has said nothing yet")] }
            : state;

    /// <summary>
    /// How long the legs of <paramref name="attempt"/>'s calls, answered or in flight, were held back by their machine, each
    /// call's read once from the run its ledger names; what of it does not read is added to <paramref name="untold"/>.
    /// </summary>
    private FlowStepWaited? WaitedIn(string directory, IReadOnlyList<AgentEvent> attempt, List<FlowStepUntold> untold)
    {
        var stretches = new List<(AdmissionStage Stage, DateTimeOffset From, DateTimeOffset To)>();
        var calls = 0;

        foreach (var (tool, id) in AgentStreamCalls.Answered(attempt).Select(call => (call.Tool, call.Id))
            .Concat(AgentStreamCalls.Open(attempt).Select(call => (call.Tool, call.Id)))
            .Where(call => AgentLegCalls.IsOne(call.Tool)))
        {
            Work.Step();

            var lines = Told(
                () => FlowStepLedgers.Read(fileSystem, AgentLegCalls.RecordsOf(directory, tool, id), step: null)?.RunDirectory is { } run ? RunLog.Read(fileSystem, run).Lines : null,
                untold,
                "waited");

            // A record's first line says when its run began; every other tells seconds from it.
            if (lines is [{ At: { } began }, ..] && LegWaits.Of(lines) is { Count: > 0 } spans)
            {
                calls++;
                stretches.AddRange(spans.Select(span => (span.Stage, began.AddSeconds(span.From), began.AddSeconds(span.To))));
            }
        }

        return calls == 0 ? null : new FlowStepWaited(
            LegWaits.Covered(stretches.Select(one => (one.From, one.To))),
            [.. stretches.GroupBy(one => one.Stage).OrderBy(each => each.Key).Select(each => (each.Key, LegWaits.Covered(each.Select(one => (one.From, one.To)))))],
            calls);
    }

    /// <summary>A call in flight, with the run of its legs where the tool runs legs (<see cref="AgentLegCalls.IsOne"/>).</summary>
    private FlowStepCall CallOf(string directory, AgentOpenCall call, DateTimeOffset asOf)
    {
        var (legs, why) = AgentLegCalls.IsOne(call.Tool) ? LegsIn(AgentLegCalls.RecordsOf(directory, call.Tool, call.Id)) : (null, null);

        return new FlowStepCall(
            call,
            FlowStatus.Since(call.Since, asOf),
            legs,
            legs is null && why is null && AgentLegCalls.IsOne(call.Tool) ? "its legs' run has not begun, or the call runs none" : why)
        {
            Progress = CallProgressFile.Read(fileSystem, directory, call.Id),
        };
    }

    /// <summary>The state of the run the ledger kept in <paramref name="records"/> names; neither where no ledger is there, or it names no run.</summary>
    /// <param name="records">Where the ledger is kept.</param>
    /// <param name="step">The step whose every attempt keeps its ledger there; null for a call's own folder.</param>
    private (RunState? Legs, string? Untold) LegsIn(string records, FlowStepRecord? step = null)
    {
        var untold = new List<FlowStepUntold>();
        var legs = Told(() => FlowStepLedgers.Read(fileSystem, records, step)?.RunDirectory is { } run ? runs.Read(run) : null, untold, "legs");

        return (legs, untold.FirstOrDefault()?.Why);
    }

    /// <summary>Which of the three files of what it came to a step keeps in <paramref name="directory"/>, and how long each is.</summary>
    /// <param name="directory">The step's own directory.</param>
    internal IReadOnlyList<FlowStepKeeps> KeepsIn(string directory)
        => [.. CameTo
            .Select(each => (each.Raw, File: Path.Combine(directory, each.File)))
            .Where(each => fileSystem.IsFileOrUnlooked(each.File))
            .Select(each => new FlowStepKeeps(each.Raw, each.File, fileSystem.StandingOf(each.File)?.Length ?? 0))];

    /// <summary>
    /// What <paramref name="read"/> reads of a step's own records; null where it cannot, why added to <paramref name="untold"/>
    /// in the words of its refusal or of the file's failure - so one step's record hides no other step.
    /// </summary>
    /// <param name="read">Reads it.</param>
    /// <param name="untold">What of the step is not told.</param>
    /// <param name="of">What it tells, by its members in the state's <c>--json</c>.</param>
    private static T? Told<T>(Func<T?> read, List<FlowStepUntold> untold, params string[] of)
        where T : class
    {
        try
        {
            return read();
        }
        catch (Exception unread) when (KnownCauses.Answerable(unread) || KnownCauses.FileFailure(unread))
        {
            untold.Add(new FlowStepUntold(of, unread.Message));
            return null;
        }
    }
}
