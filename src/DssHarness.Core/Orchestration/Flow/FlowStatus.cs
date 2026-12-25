using System.Globalization;
using System.Text.Json.Nodes;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Walks;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The engine's facts about a run at a moment: computed from the run's records
/// and never guessed - how the run stands, what is running, what it waits for, what is done, what is left at least and
/// at most, and when it may finish as a range from this run's own times. Pure: it reads nothing, holds nothing and
/// changes nothing; the records are read by the same store methods <c>list-orchestrator</c> reads and handed to it,
/// with the moment they were read. The keys row an agent is given beside them (<see cref="Keys"/>) alone looks at the
/// disk: which directory each step is kept in, as the one owner of where a step is kept finds it.
/// </summary>
/// <remarks>
/// <para>
/// What is left counts at least what keeps the run from done, by the engine's own rule of it
/// (<see cref="FlowInstance.IsUnended"/>): the instances that exist and have not ended - a stopped one among them, which
/// runs again at the resume - and what an ending owes the session that goes on, each failure owed and each raise an ending
/// still owes, named - a raise by the visit the resume raises (<see cref="FlowInstance.RaisesOwed"/>), never beside the
/// visit it made; and at most those and everything the run may still make by the engine's own bounds and rules, whose one
/// owner is <see cref="FlowComing"/>: what it counts, and what it names as held by no number. Where all of it is counted, it is
/// held to the caps on the run's instances (<see cref="FlowInstanceCaps"/>) - its own, and that of a use that declares one for
/// its steps, each by the room it leaves what it governs - and the facts say which bounds gave the number. Where a part is held
/// by no number, the facts give no most and say why, each reason once: the room a cap leaves is no measure of what will come.
/// They say too that a question open at a bound can be answered with more past it.
/// </para>
/// <para>
/// The estimate rests on this run alone: of each step of the definition that works, the shortest and the longest time
/// an instance of it took to end <c>Done</c> - a group's own span is its members' time, and is never counted beside
/// them. Its lower end lays the instances that are left along what depends on what, as the engine orders them - so work
/// that runs side by side is counted once - each at its step's shortest time, and a step in progress with what is left
/// of that; its upper end sums every instance that is left and everything the run may still make, each at its longest,
/// one after another - a handler an ending owes a raise among them, as the instance the resume raises. A step none of
/// whose instances has ended <c>Done</c> has no time to go by: its instances are counted and named, and are in neither
/// end; so is a failure owed to the session that goes on, which its handlers, its policy or the recovery decide. It leaves
/// out, and says that it does, the time a person takes to answer and a wait for room - a claim, the run to be quiet, a
/// counter of its limits - as the admission that wrote the wait classes it (<see cref="FlowWaits"/>). Where nothing has
/// ended, where nothing is left - nothing keeps the run from done - or where the run has ended - done or failed, for a
/// stopped run goes on at its resume - there is no estimate, and the facts say which.
/// </para>
/// </remarks>
public static class FlowStatus
{
    /// <summary>The width of a row's label, as the facts line their rows up under one another: a row's first line begins with its label padded to it, each line after with as many spaces.</summary>
    internal const int LabelWidth = 10;

    /// <summary>
    /// The label of the row an agent that reads the run's records is given each step's directory in (<see cref="Keys"/>): the
    /// one place a key stands in what an agent is given, never in what a person is shown.
    /// </summary>
    public const string KeysLabel = "keys";

    /// <summary>
    /// The facts of the run, one line each: a header naming the moment they were read, then - before anything else, where an
    /// older issue holds a step - that it blocks the work, which step and why (<see cref="FlowBlocker"/>), and a row for what
    /// is running, what it waits for, each fix plan made with its file (<see cref="FlowReports.PlansOf"/>) where there is one,
    /// what is done, what is left and when it may finish.
    /// </summary>
    /// <param name="placed">The run's state whole, beside the workflow the run began with, frozen as it ran: its loops' and handlers' bounds.</param>
    /// <param name="questions">The run's questions and answers; null where it holds none.</param>
    /// <param name="updates">The run's plan updates; null where it holds none.</param>
    /// <param name="engine">What the run's engine is doing, as its owner says it.</param>
    /// <param name="asOf">The moment the records were read: the facts' own stamp.</param>
    /// <param name="running">What each step running is doing, as its own records say it (<see cref="FlowStepStates"/>), said under it; null where only the run's own records are asked.</param>
    /// <param name="notes">The run's notes to its work items' agents, each with what became of it; null where none was read.</param>
    public static IReadOnlyList<string> Facts(
        FlowPlaced placed,
        FlowQuestionsFile? questions,
        FlowUpdatesFile? updates,
        FlowEngineState engine,
        DateTimeOffset asOf,
        IReadOnlyList<FlowStepState>? running = null,
        IReadOnlyList<FlowNoteFate>? notes = null)
    {
        ArgumentNullException.ThrowIfNull(placed);
        ArgumentNullException.ThrowIfNull(engine);

        var flow = placed.Flow;
        var rows = new List<(string Label, IReadOnlyList<string> Lines)>
        {
            // A row with no line is not said.
            ("blocks", [.. FlowBlocker.Holding(flow, FlowInstanceTree.Of(flow)).Select(blocker => blocker.Whole())]),
            ("critical", [.. FlowBlocker.Critical(flow).Select(critical => critical.Whole())]),
            ("running", Running(flow, engine, asOf, running ?? [])),
            ("waits", Waits(flow, questions, updates, engine)),
            ("notes", FlowNoteFate.Standing(notes, flow)),
            ("plans", [.. FlowReports.PlansOf(questions, placed.Layout).Select(plan => plan.Said)]),
            ("done", Done(placed)),
            ("left", Left(placed, questions, updates)),
            ("estimate", Estimate(placed, questions, updates, engine, asOf)),
        };

        return [Header(flow, engine, asOf), .. Rows(rows)];
    }

    /// <summary>
    /// The row an agent that reads the run's records is given beside what it is asked over - the reporter after the facts,
    /// the analyst beside the report - and never what a person is shown: the facts a person reads, kept and answered in
    /// <c>--json</c>, hold no key. Each step by the path of the directory its records are kept in, from the
    /// run's own directory (<c>agents/a1/steps/&lt;key&gt;</c>), so nothing is looked for to find it, as the one owner of where
    /// a step is kept finds it (<see cref="OrchestratorLayout.InstanceDirectory"/>, inside the agent its record names), with
    /// its whole spelling after it, made in the one walk of the run's instances (<see cref="FlowInstanceTree.Of"/>,
    /// <see cref="FlowInstanceTree.Said"/>) - whatever release began the run: a step this build keeps, or is still to make,
    /// by its key (<see cref="OrchestratorLayout.StepDirectoryName"/>) - a step of a run this build began, whose own record
    /// keeps its link alone, never its spelling, and one this build makes in a run an earlier release began, by the key
    /// of its spelling; a step an earlier release kept by the dotted directory that release made, an item's brackets
    /// written <c>@</c> (<see cref="FlowInstanceId.DirectoryOf"/>); and where a record links nothing the run holds, its key
    /// as its name too. So every directory the row names is the one the step's records are in. Empty where the run holds
    /// no step; a step behind a link on the way to its agent's place by its key, said as behind one, nothing looked at through it
    /// (<see cref="OrchestratorLayout.InstanceNamed"/>). Linear in what it says: four looks at the disk a step at most - two
    /// at its agent's place, where it names one, and two at its own directory.
    /// </summary>
    /// <param name="flow">The run's state.</param>
    /// <param name="layout">The run's own places.</param>
    /// <param name="fileSystem">Tells which of a step's directories is there.</param>
    public static IReadOnlyList<string> Keys(FlowFile flow, OrchestratorLayout layout, FileSystem.IFileSystem fileSystem)
    {
        ArgumentNullException.ThrowIfNull(flow);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(fileSystem);

        var ids = FlowInstanceTree.Of(flow);

        return Rows([(KeysLabel, [.. flow.Steps.Select(step => layout.InstanceNamed(fileSystem, step.Instance, step.Agent) is { Directory: { } directory }
            ? $"{PathContainment.Forward(Path.GetRelativePath(layout.Directory, directory))} {ids.Said(step.Instance)}"
            : $"{OrchestratorLayout.StepDirectoryName(step.Instance)} {ids.Said(step.Instance)} (behind a link on the way to its agent's place, nothing looked at)")])]);
    }

    /// <summary>The header: the run, the workflow, the moment, how the run stands and for how long, the pause where one holds it, and its engine.</summary>
    private static string Header(FlowFile flow, FlowEngineState engine, DateTimeOffset asOf)
    {
        var ended = HasEnded(flow.Status);
        return $"run '{flow.Run}' (workflow '{flow.Definition}'), as of {Clock(asOf)}: {flow.Status.ToLower(CultureInfo.InvariantCulture)}, "
            + (SpanOf(flow, engine, asOf) is { } span ? (ended ? "ran for " : "for ") + Span(span) : TimeUntold)
            + (flow.Pause is { } pause ? $"; paused by a safe pause ({pause.Cause}) since {Clock(pause.At)}" : string.Empty)
            + $"; {engine.Said}";
    }

    /// <summary>
    /// How long a run has run, by the clock: to <paramref name="asOf"/> where it goes on, to its last step's finish once it
    /// ended (<see cref="HasEnded"/>); null where that is not told, for its engine ended without recording it
    /// (<see cref="IsCutOff(FlowFile, FlowEngineState)"/>).
    /// </summary>
    /// <param name="flow">The run's state.</param>
    /// <param name="engine">What its engine is doing.</param>
    /// <param name="asOf">The moment the state was read.</param>
    internal static TimeSpan? SpanOf(FlowFile flow, FlowEngineState engine, DateTimeOffset asOf)
        => IsCutOff(flow, engine) ? null
            : HasEnded(flow.Status)
                ? Since(flow.StartedAt, flow.Steps.Select(step => step.FinishedAt).OfType<DateTimeOffset>().DefaultIfEmpty(flow.StartedAt).Max())
                : Since(flow.StartedAt, asOf);

    /// <summary>How long a step has run, or ran, by the clock; null where it has not started, or that is not told (<see cref="IsCutOff(FlowFile, FlowStepRecord, FlowEngineState)"/>).</summary>
    /// <param name="flow">The run's state.</param>
    /// <param name="step">The step's record.</param>
    /// <param name="engine">What the run's engine is doing.</param>
    /// <param name="asOf">The moment the run's state was read.</param>
    internal static TimeSpan? SpanOf(FlowFile flow, FlowStepRecord step, FlowEngineState engine, DateTimeOffset asOf)
        => step.StartedAt is { } began && !IsCutOff(flow, step, engine) ? Since(began, step.FinishedAt ?? asOf) : null;

    /// <summary>What stands in place of how long a run or a step has run, where its engine ended without recording how it did.</summary>
    internal const string TimeUntold = "for how long untold, its engine having ended without recording it";

    /// <summary>Why what a run whose engine has gone would tell by its going on is untold.</summary>
    internal const string RunCutOff = "its engine ended without recording how the run did";

    /// <summary>Whether the run's record says it runs and no engine runs it: its engine's process ended before it recorded how the run did.</summary>
    /// <param name="flow">The run's state.</param>
    /// <param name="engine">What its engine is doing.</param>
    internal static bool IsCutOff(FlowFile flow, FlowEngineState engine) => flow.Status == nameof(FlowRunStatus.Running) && !Stands(engine);

    /// <summary>
    /// Whether the step's record says it runs and no engine runs it. A group is cut off only where its run is
    /// (<see cref="IsCutOff(FlowFile, FlowEngineState)"/>): a pause and a stop in order leave each group open, for the
    /// resume to go on in, so it runs by its record though its engine ended with everything recorded.
    /// </summary>
    /// <param name="flow">The run's state.</param>
    /// <param name="step">The step's record.</param>
    /// <param name="engine">What the run's engine is doing.</param>
    internal static bool IsCutOff(FlowFile flow, FlowStepRecord step, FlowEngineState engine)
        => step is { State: nameof(FlowInstanceState.Running), FinishedAt: null } && (step.Group ? IsCutOff(flow, engine) : !Stands(engine));

    /// <summary>Whether an engine of the run stands, whatever it is doing.</summary>
    internal static bool Stands(FlowEngineState engine) => engine.State is not (FlowEngineState.None or FlowEngineState.Gone);

    /// <summary>The time from <paramref name="began"/> to <paramref name="to"/> by the clock, which may have been set back between: none then, never less.</summary>
    internal static TimeSpan Since(DateTimeOffset began, DateTimeOffset to) => to > began ? to - began : TimeSpan.Zero;

    /// <summary>Whether <paramref name="step"/> is a step at work now, never a group, whose members work.</summary>
    internal static bool IsRunning(FlowStepRecord step) => !step.Group && step.State == nameof(FlowInstanceState.Running);

    /// <summary>
    /// Whether <paramref name="step"/> runs, or waits - on what it depends on, a claim, room, its machine, the answer to a
    /// question it asked, or, done though it is, the fix of an issue that stopped it: what a client that follows a run looks for. Never a group, whose members do.
    /// </summary>
    internal static bool IsUnderWay(FlowStepRecord step)
        => IsRunning(step) || (!step.Group && ((IsLeft(step) && step.State == nameof(FlowInstanceState.Paused)) || Waits(step)));

    /// <summary>Whether <paramref name="step"/> waits by its record: one that has not started, or one an issue stopped, which ended done and waits for that to be settled before anything goes on past it.</summary>
    private static bool Waits(FlowStepRecord step)
        => step.WaitsOn is { Count: > 0 } && (IsLeft(step) || step.State == nameof(FlowInstanceState.Done));

    /// <summary>
    /// Whether the open agent <paramref name="step"/> made is paused by its record: an older issue stopped its work, its fix was given
    /// up, or it gave its seat up, so it is none of the agents <c>maxOpenAgents</c> counts (<see cref="FlowInstance.PausedFor"/>).
    /// </summary>
    internal static bool IsPaused(FlowStepRecord step) => step is { Type: "create-agent", State: nameof(FlowInstanceState.Done), WaitsOn.Count: > 0 };

    /// <summary>
    /// What <paramref name="step"/> waits for by its record, as each view of one step says it - of one that made an agent, whose own
    /// work is over, that the agent is paused; null where it waits for nothing.
    /// </summary>
    /// <param name="step">The step's record.</param>
    internal static string? WaitsSaid(FlowStepRecord step)
        => step.WaitsOn is { Count: > 0 } waits ? $"{(IsPaused(step) ? "its agent is paused and " : string.Empty)}waits for {string.Join(", ", waits)}" : null;

    /// <summary>
    /// The open agents of a run that its orchestrator's limit of open agents does not count, as its records say: those that are
    /// paused (<see cref="IsPaused"/>), and those of a use that counts its own (<see cref="FlowStepRecord.OwnPool"/>), each in one of
    /// the two. The one reading of it, for the listing and for whoever makes an agent by hand.
    /// </summary>
    /// <param name="flow">The run's state; null where the orchestrator holds none.</param>
    /// <param name="open">The orchestrator's open agents.</param>
    internal static (IReadOnlyList<string> Paused, IReadOnlyList<string> OwnPool) CountsBeside(FlowFile? flow, IReadOnlyList<string> open)
    {
        var steps = (flow?.Steps ?? []).Where(step => step.Made is not null).ToList();
        var there = open.ToHashSet(StringComparer.Ordinal);
        List<string> paused = [.. steps.Where(IsPaused).Select(step => step.Made!).Where(there.Contains).Distinct(StringComparer.Ordinal)];
        var resting = paused.ToHashSet(StringComparer.Ordinal);
        return (paused, [.. steps.Where(step => step.OwnPool == true).Select(step => step.Made!).Where(agent => there.Contains(agent) && !resting.Contains(agent)).Distinct(StringComparer.Ordinal)]);
    }

    /// <summary>
    /// What is running: each step instance in progress, its type, its agent, a reason step's model, its attempt, and for how
    /// long - and under each what its own records say it is doing, where <paramref name="states"/> holds it.
    /// </summary>
    private static IReadOnlyList<string> Running(FlowFile flow, FlowEngineState engine, DateTimeOffset asOf, IReadOnlyList<FlowStepState> states)
    {
        var running = flow.Steps.Where(IsRunning).ToList();

        if (running.Count == 0)
        {
            return ["nothing is running"];
        }

        // Each step is said by its whole spelling, the run's instances read once.
        var items = FlowItems.Of(flow);
        var ids = items.Ids;

        // How a person looks at one work item is said once, with the name of one at work.
        var item = running.Select(step => items.ItemOf(step.Instance)).OfType<string>().FirstOrDefault();
        string[] look = item is not null && FlowNamedItems.Of(flow, items).All.FirstOrDefault(named => named.Item == item) is { } at ? [ItemViewReports.HowToLook(flow.Run, at)] : [];

        var doing = states.ToDictionary(state => state.Kept.Step.Instance, StringComparer.Ordinal);

        return [.. running.SelectMany(step => (IEnumerable<string>)[$"{ids.Spelt(step.Instance)} ({step.Type ?? "step"}{(step.Agent is { } agent ? $", agent '{agent}'" : string.Empty)}{(step.Model is { } model ? $", model {model}" : string.Empty)}, "
            + $"attempt {step.Attempt.ToString(CultureInfo.InvariantCulture)}) {(IsCutOff(flow, step, engine) ? TimeUntold : $"for {Span(SpanOf(flow, step, engine, asOf) ?? TimeSpan.Zero)}")}", .. doing.TryGetValue(step.Instance, out var state) ? OrchestratorStateReports.Doing(state, asOf, "  ") : []]), .. look];
    }

    /// <summary>
    /// What the run waits for: each open question with since when and the next step it takes, by the one rule of it over
    /// what the engine is doing (<see cref="FlowAnswerRules.NextStepOf"/>), in the one wording of it - its answer; its
    /// answer taken now, ending the asking, while a live engine's advisor seeks its recommendation; or, where it still owes
    /// the recommendation it is answered with, who seeks it - the pause once complete, the resume, or the resume once a
    /// stopping engine has gone - with <c>abort</c> taken now - a plan update under way or queued, each instance that waits
    /// on another or on a claim or room, and a <c>ci-wait</c> with the commit it watches.
    /// </summary>
    private static IReadOnlyList<string> Waits(FlowFile flow, FlowQuestionsFile? questions, FlowUpdatesFile? updates, FlowEngineState engine)
    {
        var waits = new List<string>();

        // Each step is said by its whole spelling, the run's instances - and what its plan updates link - read once.
        var ids = FlowInstanceTree.Of(flow, updates);

        foreach (var question in questions?.Open ?? [])
        {
            waits.Add($"question {question.Id} ({question.Kind}) since {Clock(question.RaisedAt)}: {string.Concat(question.IdeasSaid.Take(1).Select(said => $"{said}; "))}"
                + FlowAnswerRules.NextStepSaid(FlowAnswerRules.NextStepOf(question, engine), flow.Run, question.Id, OrchestrationReports.Line));
        }

        foreach (var question in (questions?.Questions ?? []).Where(question => question.State == "answered"))
        {
            waits.AddRange((question.Ideas ?? []).Where(idea => idea.State == FlowIdea.Waiting).Select(idea =>
                $"question {question.Id} ({question.Kind}): {idea.Said()}; {OrchestrationReports.Line(FlowService.ResumeCommand, [flow.Run])} has it weighed where no engine runs the run"));
        }

        foreach (var update in updates?.Updates ?? [])
        {
            if (update.State == FlowUpdateStates.UnderWay)
            {
                waits.Add($"plan update {update.Id} under way: {update.HoldSaid(ids)}");
            }
            else if (update.State == FlowUpdateStates.Queued)
            {
                waits.Add($"plan update {update.Id} is recorded and waits for the run to be gone on with");
            }
        }

        foreach (var step in flow.Steps.Where(Waits))
        {
            waits.Add(IsPaused(step)
                ? $"agent '{step.Made}' ({ids.Spelt(step.Instance)}) is paused and holds no seat of maxOpenAgents: it waits for {string.Join(", ", step.WaitsOn)}"
                : $"{ids.Spelt(step.Instance)} waits for {string.Join(", ", step.WaitsOn)}");
        }

        var pushed = flow.Steps
            .Where(step => step.Type == "push" && step.Output?["sha"] is JsonValue { } value && value.TryGetValue<string>(out var sha) && sha is { Length: > 0 })
            .Select(step => step.Output!["sha"]!.GetValue<string>())
            .LastOrDefault();

        foreach (var watch in flow.Steps.Where(step => !step.Group && step.State == nameof(FlowInstanceState.Running) && step.Type == "ci-wait"))
        {
            waits.Add($"{ids.Spelt(watch.Instance)} is reading the checks of {(pushed is { } commit ? $"commit {commit}" : "the commit the run last pushed, which no push step of this run has named yet")}");
        }

        return waits.Count == 0 ? ["nothing"] : waits;
    }

    /// <summary>
    /// What is done: the instances that ended, each as it did - done, skipped, failed, never run, or ended for a plan update,
    /// what none ended as left out - so with the instances left they are every instance of the run, what is owed being
    /// counted among what is left beside its own instance; the failures a handler took, the
    /// failures passed over, and what was spent of the budget.
    /// </summary>
    private static IReadOnlyList<string> Done(FlowPlaced placed)
    {
        var flow = placed.Flow;
        var ended = flow.Steps.Where(IsEnded).CountBy(step => StateOf(step)!.Value).ToDictionary();
        var handled = flow.Steps.Count(step => step.HandledBy is not null);
        var passedOver = flow.Steps.Count(step => step.Failure == "passedOver");
        var budget = placed.Definition.Budget?.Usd;

        return
        [
            $"{Count(ended.GetValueOrDefault(FlowInstanceState.Done), "step instance")} done"
                + As(FlowInstanceState.Skipped, "skipped")
                + As(FlowInstanceState.Failed, "failed")
                + As(FlowInstanceState.NotRun, "never run")
                + As(FlowInstanceState.Stopped, "ended for a plan update")
                + (handled > 0 ? $", {Count(handled, "failure")} a handler took" : string.Empty)
                + (passedOver > 0 ? $", {Count(passedOver, "failure")} passed over" : string.Empty)
                + $"; {flow.Spent.Dollars.Said(budget)}, {flow.Spent.Tokens.ToString(CultureInfo.InvariantCulture)} tokens spent",
        ];

        string As(FlowInstanceState state, string said)
            => ended.TryGetValue(state, out var many) ? $", {many.ToString(CultureInfo.InvariantCulture)} {said}" : string.Empty;
    }

    /// <summary>The bounds that gave the most that may be left, as the facts say them: the engine's own, and each cap on the run's instances that leaves less room than may come (<see cref="FlowComing.Within"/>).</summary>
    private static string Bounds(IReadOnlyList<FlowInstanceCaps.Cap> met)
    {
        List<string> said =
        [
            "the engine's bounds",
            .. met.Select(cap => cap.Use is { } use
                ? $"the bound of at most {cap.Most.ToString(CultureInfo.InvariantCulture)} instances of the workflow '{use.Step.Use!.Name}' used at '{use.Place.Path}'"
                : $"the run's own bound of at most {cap.Most.ToString(CultureInfo.InvariantCulture)} instances"),
        ];

        return ReportText.Listed(said, "and");
    }

    /// <summary>
    /// What is left, at least - what keeps the run from done, a failure owed to the session that goes on and a handler an
    /// ending owes a raise named among it - and at most, with the bound that gave it, where a number holds what may still
    /// come; where none does, what it is that no number holds, and no most: the caps alone on the run's instances say nothing
    /// of what this run will make. Then what may still come named: a question open at a bound, whose answer can grant more
    /// past it, a piece of a plan update not carried out to an end, and an iteration an update owes its loop and has not been
    /// given.
    /// </summary>
    private static IReadOnlyList<string> Left(FlowPlaced placed, FlowQuestionsFile? questions, FlowUpdatesFile? updates)
    {
        var flow = placed.Flow;
        var left = flow.Steps.Where(IsLeft).ToList();
        var (failures, raises, ids) = Owed(placed, updates);
        var coming = new FlowComing(placed, ids, left, raises, questions, updates);
        // What is left at least is what keeps the run from done, by the engine's own rule of it: each instance left, and
        // what an ending owes the session that goes on - a failure owed, and each handler owed its raise.
        var least = left.Count + failures.Count + raises.Count;

        // A question open at a bound is a person's to answer, and its more grants past the bound, which no record holds yet.
        var asking = (questions?.Open ?? []).Where(question => FlowGrants.Granting.Contains(question.Kind, StringComparer.Ordinal)).ToList();
        var line = $"at least {Count(least, "step instance")}{(coming.Unbounded.Count == 0 ? $", {Most()}" : string.Empty)}";

        if (failures.Count > 0)
        {
            line += $"; {FailuresOwed(failures.Count)}{Named([.. failures.Select(step => ids.Spelt(step.Instance))], placed.Flow.Run)}";
        }

        if (raises.Count > 0)
        {
            // Each named by the visit the resume raises, never beside the visit a raise made, which is among what is left.
            line += $"; {Count(raises.Count, "handler")} an ending owes a raise{Named([.. raises.Select(step => ids.Spelt(step.Instance))], placed.Flow.Run)}";
        }

        if (coming.Unbounded.Count > 0)
        {
            line += $"; no number holds what may still come: {string.Join("; ", coming.Unbounded)}";
        }

        foreach (var (kind, where, times) in coming.GivenBeforehand)
        {
            line += $"; {kind} is answered more by {where}, at most {ReportText.Times(times)} more at a bound{(coming.Unbounded.Count == 0 ? ", counted" : string.Empty)}";
        }

        foreach (var open in asking)
        {
            line += $"; question {open.Id} ({open.Kind}) can be answered with more past its bound";
        }

        var pieces = (updates?.Updates ?? [])
            .Where(update => update.State == FlowUpdateStates.Done)
            .SelectMany(update => update.ThePieces.Where(piece => piece.Kind != FlowUpdatePieceKinds.Told && piece.Ended is null).Select(piece => (update.Id, piece)))
            .ToList();

        if (pieces.Count > 0)
        {
            line += $"; {Count(pieces.Count, "piece")} of plan updates not carried out to an end yet";
        }

        var made = flow.Steps.Select(step => step.Instance).ToHashSet(StringComparer.Ordinal);

        foreach (var owed in (updates?.Updates ?? []).Where(update => update.StandingIteration is { } added && !made.Contains(added)))
        {
            line += $"; update {owed.Id} added {FlowReports.IterationSaidOf(ids, owed.StandingIteration!)}, and it is not made yet";
        }

        return [line];

        // What may come by its bounds, held to the caps on the run's instances, each by the room it leaves what it governs: the
        // run's own, and that of a use that declares one for its steps.
        string Most()
        {
            var caps = new FlowInstanceCaps(placed.Definition);
            var held = new FlowInstanceCaps.Count(caps);

            // What an ending owes a raise is counted among what is left, and takes its room as what the records hold does.
            foreach (var step in Work.Each(flow.Steps).Concat(raises))
            {
                held.Add(placed.Tree.PlaceOf(step), 1);
            }

            var (more, met) = coming.Within(caps, held);

            return $"at most {Count(least + more, "step instance")} ({(coming.Count == 0 && asking.Count == 0 ? "nothing more can come" : Bounds(met))})";
        }
    }

    /// <summary>
    /// When the run may finish, as a range from this run's own times - or why there is none. Only the steps that work
    /// are timed: a group's own record spans its members' work, which is counted in its members.
    /// </summary>
    private static IReadOnlyList<string> Estimate(FlowPlaced placed, FlowQuestionsFile? questions, FlowUpdatesFile? updates, FlowEngineState engine, DateTimeOffset asOf)
    {
        var flow = placed.Flow;

        if (HasEnded(flow.Status))
        {
            return ["none: the run has ended"];
        }

        // Nothing goes on, so nothing has an end to come: neither the run's nor that of a step a pause left running.
        if (IsCutOff(flow, engine) || flow.Steps.Any(step => IsCutOff(flow, step, engine)))
        {
            return [$"untold: {RunCutOff}; {OrchestrationReports.Line(FlowService.ResumeCommand, flow.Run)} goes on with it"];
        }

        var left = flow.Steps.Where(IsLeft).ToList();
        var (failures, raises, ids) = Owed(placed, updates);

        // Nothing is left only where nothing keeps the run from done, by the engine's own rule of it: a failure owed to the
        // session that goes on, or a handler owed its raise, is left as an instance that has not ended is.
        if (left.Count == 0 && failures.Count == 0 && raises.Count == 0)
        {
            return ["none: nothing is left"];
        }

        var times = TimesOf(placed);

        if (times.Count == 0)
        {
            return ["none: no step instance has ended Done in this run yet, so there is no time of its own to go by"];
        }

        // A step none of whose instances has ended Done has no time to go by: its instances are counted and named, and
        // are in neither end. A handler owed its raise is the instance the session that goes on raises, timed by its step.
        var working = left.Where(step => !step.Group).Concat(raises).Select(step => (Record: step, Place: placed.Tree.PlaceOf(step))).ToList();
        // A step that ended an instance Done is measured whatever its time: the records keep times to the second, so one
        // that ended within the second it began took no time they can tell, and still ended Done.
        var measured = working.Where(step => step.Place is { } place && times.ContainsKey(place)).Select(step => new Measured(step.Record, step.Place!)).ToList();
        var named = working
            .Where(step => step.Place is not { } place || !times.ContainsKey(place))
            .DistinctBy(step => (step.Place, step.Place is null ? step.Record.Step : null))
            .Select(step => step.Place?.Path ?? step.Record.Step)
            .ToList();

        // A failure owed is decided by its handlers, its policy or the recovery as the session that goes on begins, and no
        // time of this run says what that makes: it is named, and in neither end.
        if (measured.Count == 0 && failures.Count > 0)
        {
            return [ReportText.ClauseAfter(
                $"none: what is left has no time of this run to go by - {FailuresOwed(failures.Count)}{Named([.. failures.Select(step => ids.Spelt(step.Instance))], placed.Flow.Run)}",
                named.Count > 0 ? $"step instances of steps that have ended no instance Done in this run{Named(named, placed.Flow.Run)}" : null)];
        }

        if (measured.Count == 0 && named.Count > 0)
        {
            // The groups left are counted among what is left, and no step they hold is timed by them.
            var groups = left.Count(step => step.Group);
            var which = groups == 0 ? "every step instance that is left"
                : $"{groups.ToString(CultureInfo.InvariantCulture)} of the {Count(left.Count + raises.Count, "step instance")} left {(groups == 1 ? "is a group, which ends with its" : "are groups, which end with their")} members, and every other";

            return [$"none: {which} is of a step that has ended no instance Done in this run{Named(named, placed.Flow.Run)}"];
        }

        var done = flow.Steps.Count(step => step.State == nameof(FlowInstanceState.Done));
        var coming = new FlowComing(placed, ids, left, raises, questions, updates);
        var least = measured.Count == 0 ? TimeSpan.Zero : ChainOf(placed, ids, measured, times, asOf);
        var line = $"between {Span(least)} and {Span(AllOf(coming, measured, times, asOf))} more, "
            + $"from the {Count(done, "step instance")} that ended Done in this run";

        if (coming.Unbounded.Count > 0)
        {
            line += "; what no numeric bound holds is not in the estimate";
        }

        if (failures.Count > 0)
        {
            line += $"; {FailuresOwed(failures.Count)}, {(failures.Count == 1 ? "is" : "are")} not in the estimate{Named([.. failures.Select(step => ids.Spelt(step.Instance))], placed.Flow.Run)}";
        }

        if (named.Count > 0)
        {
            line += named.Count == 1
                ? $"; 1 step of what is left has not run to an end in this run and is not in the estimate{Named(named, placed.Flow.Run)}"
                : $"; {named.Count.ToString(CultureInfo.InvariantCulture)} steps of what is left have not run to an end in this run and are not in the estimate{Named(named, placed.Flow.Run)}";
        }

        var open = (questions?.Open ?? []).Select(question => question.Id).ToList();

        if (open.Count > 0)
        {
            line += $"; not counting the time a person takes to answer {string.Join(", ", open)}";
        }

        // A wait for room - a claim, the run to be quiet, a counter of the run's limits, not yet weighed - as the admission that wrote it
        // classes its own words (FlowWaits): only the run's pace ends it, and no step's time says how long it lasts.
        if (flow.Steps.Any(step => IsLeft(step) && step.WaitsOn?.Any(FlowWaits.ForRoom) == true))
        {
            line += "; not counting a wait for a claim, for the run to be quiet, for room under its limits or for the admission walk to weigh a step";
        }

        return [line];
    }

    /// <summary>
    /// One instance the estimate times: its record, and the declared step it is of, whose times of this run it goes by.
    /// </summary>
    internal sealed record Measured(FlowStepRecord Record, FlowScope.Placed Place);

    /// <summary>
    /// The shortest and the longest time instances of each step of the definition that works took to end Done in this
    /// run, by the declared step its record names (<see cref="FlowPlaced.PlaceOf"/>) - never the one its
    /// id spells, for a step of the recovery taken inside a group is declared at <c>recover.&lt;step&gt;</c> though its id
    /// nests where the failure was taken - a group's own span left out, for its members' times are its time.
    /// </summary>
    private static Dictionary<FlowScope.Placed, (TimeSpan Shortest, TimeSpan Longest)> TimesOf(FlowPlaced placed)
    {
        var times = new Dictionary<FlowScope.Placed, (TimeSpan Shortest, TimeSpan Longest)>(ReferenceEqualityComparer.Instance);

        foreach (var step in placed.Flow.Steps.Where(step => !step.Group && step.State == nameof(FlowInstanceState.Done) && step.StartedAt is not null && step.FinishedAt is not null))
        {
            var place = placed.PlaceOf(step);
            var took = step.FinishedAt!.Value - step.StartedAt!.Value;

            if (took < TimeSpan.Zero)
            {
                took = TimeSpan.Zero;
            }

            times[place] = times.TryGetValue(place, out var held)
                ? (TimeSpan.FromTicks(Math.Min(held.Shortest.Ticks, took.Ticks)), TimeSpan.FromTicks(Math.Max(held.Longest.Ticks, took.Ticks)))
                : (took, took);
        }

        return times;
    }

    /// <summary>
    /// The estimate's lower end: the longest chain of the instances that are left and measured, each at its step's shortest
    /// time, and a step in progress with what is left of that time, and with nothing where it has already run longer. Laid as
    /// the engine orders two instances: the visits of one member of a scope one after another, the iterations of a
    /// <c>repeat</c> one after another, the items of a <c>forEach</c> beside each other, and the members of a scope beside
    /// each other but for what each waits for there (<see cref="FlowGraph.WaitsBeside"/>), which ends with all that is in it
    /// before the other starts, its recovery's steps too. Each instance is laid once, and each wait read once for the scope
    /// it is in, from the deepest out and on no thread's stack (<see cref="Memo{TKey, TAnswer}"/>): linear in what is left
    /// and what it waits for. The declarations draw no ring; what a damaged one drew would count nothing, as would the waits
    /// in a scope the state holds no record of, for a lower bound is kept by understating.
    /// </summary>
    internal static TimeSpan ChainOf(
        FlowPlaced placed,
        FlowInstanceTree ids,
        IReadOnlyList<Measured> measured,
        IReadOnlyDictionary<FlowScope.Placed, (TimeSpan Shortest, TimeSpan Longest)> times,
        DateTimeOffset asOf)
    {
        var left = measured.ToDictionary(step => step.Record.Instance, step => LeftOf(step, times, shortest: true, asOf), StringComparer.Ordinal);
        var held = ids.HeldAround(left.Keys);
        var visits = held.SelectMany(around => around.Select(id => (Scope: around.Key, Id: id))).ToLookup(one => (one.Scope, ids.MemberOf(one.Id).Name), one => one.Id);

        // Where the steps of each scope are declared, as the scope's own record holds it, never as its id spells it: a
        // recovery stands where the failure was taken.
        var places = new Dictionary<string, FlowScope.Placed?>(StringComparer.Ordinal) { [string.Empty] = null };

        foreach (var scope in placed.Flow.Steps.Where(step => step.Group && held.Contains(step.Instance)))
        {
            places[scope.Instance] = placed.PlaceOf(scope);
        }

        // The chain of an instance, or - where a name is given - the one that ends with that member of the scope the instance is.
        return new Memo<(string Instance, string? Member), TimeSpan>(LaidOver, Laid, static _ => TimeSpan.Zero).Of((string.Empty, null));

        IEnumerable<(string Instance, string? Member)> LaidOver((string Instance, string? Member) chain)
            => chain.Member is { } name ? visits[(chain.Instance, name)].Select(Whole).Concat(WaitedBeside(chain.Instance, name).Select(waited => (chain.Instance, (string?)waited.Name)))
                : held[chain.Instance].FirstOrDefault() is { } first && ids.LoopOf(first) is not null ? held[chain.Instance].Select(Whole)
                : held[chain.Instance].Select(id => (chain.Instance, (string?)ids.MemberOf(id).Name)).Distinct();

        // Those that follow one another added up - a member's visits, a repeat's iterations - and the longest of the rest.
        TimeSpan Laid((string Instance, string? Member) chain, IReadOnlyList<TimeSpan> chains)
        {
            var following = chain.Member is { } name ? visits[(chain.Instance, name)].Count()
                : held[chain.Instance].FirstOrDefault() is { } first && ids.IterationOf(first) is not null ? chains.Count
                : 0;

            return chains.Take(following).Aggregate(
                chain.Member is null ? left.GetValueOrDefault(chain.Instance) : TimeSpan.Zero,
                static (all, one) => all + one) + chains.Skip(following).DefaultIfEmpty().Max();
        }

        IEnumerable<FlowScope.Placed> WaitedBeside(string scope, string name)
            => places.TryGetValue(scope, out var place) && placed.Tree.Member(name, place) is { } member ? FlowGraph.WaitsBeside(placed.Tree, member) : [];

        static (string Instance, string? Member) Whole(string id) => (id, null);
    }

    /// <summary>
    /// The estimate's upper end: every instance that is left and measured at its step's longest time, one after another,
    /// and everything the run may still make, each unit at the longest one of it takes (<see cref="FlowComing.LongestOf"/>)
    /// as many times as it may come - a unit with no time to go by adds nothing.
    /// </summary>
    private static TimeSpan AllOf(
        FlowComing coming,
        IReadOnlyList<Measured> measured,
        IReadOnlyDictionary<FlowScope.Placed, (TimeSpan Shortest, TimeSpan Longest)> times,
        DateTimeOffset asOf)
    {
        var all = measured.Aggregate(0L, (whole, step) => FlowComing.Add(whole, LeftOf(step, times, shortest: false, asOf).Ticks));

        foreach (var unit in coming.Units)
        {
            all = FlowComing.Add(all, FlowComing.Times(unit.Times, coming.LongestOf(unit, times)));
        }

        return TimeSpan.FromTicks(Math.Min(all, TimeSpan.MaxValue.Ticks));
    }

    /// <summary>What one instance adds to an end of the estimate: its step's shortest or longest time, less what it has already run where it is in progress, and never below naught.</summary>
    private static TimeSpan LeftOf(Measured step, IReadOnlyDictionary<FlowScope.Placed, (TimeSpan Shortest, TimeSpan Longest)> times, bool shortest, DateTimeOffset asOf)
    {
        var whole = shortest ? times[step.Place].Shortest : times[step.Place].Longest;

        return step.Record.State == nameof(FlowInstanceState.Running) && step.Record.StartedAt is { } began
            ? TimeSpan.FromTicks(Math.Max(0, whole.Ticks - (asOf - began).Ticks))
            : whole;
    }

    /// <summary>A count as the facts say it: the noun pluralized where the count is not one.</summary>
    private static string Count(long count, string noun)
        => $"{count.ToString(CultureInfo.InvariantCulture)} {noun}{(count == 1 ? string.Empty : "s")}";

    /// <summary>A moment as the facts stamp one: UTC, to the second.</summary>
    private static string Clock(DateTimeOffset moment)
        => moment.ToUniversalTime().ToString("HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    /// <summary>A duration as the facts write it: the ledger's own wording, whole seconds, and <c>0s</c> where it is shorter than a second.</summary>
    internal static string Span(TimeSpan span)
        => LedgerReport.FormatDuration(span) is { Length: > 0 } said ? said : "0s";

    /// <summary>
    /// The steps named, where the facts name them, each by its declaration path: every one the line has room for, and for
    /// the rest how many there are and that the run's listing of its steps names every one (<see cref="Names.Line"/>) - none
    /// is left out of the facts for how many there are.
    /// </summary>
    private static string Named(IReadOnlyList<string> paths, string run)
        => $": {Names.Line(paths, $"'dssharness list-orchestrator {run} --steps'")}";

    /// <summary>
    /// Whether the run's status is one it has ended in: done or failed. A stopped run goes on at its resume, and so is
    /// not ended.
    /// </summary>
    internal static bool HasEnded(string status)
        => status is nameof(FlowRunStatus.Done) or nameof(FlowRunStatus.Failed);

    /// <summary>
    /// Whether <paramref name="step"/> has not ended - not started, in flight, paused, or stopped by a pause or a stop, which
    /// runs it again at the resume; never a visit a plan update ended, its work done again or taken back in the instance
    /// visited in its place - by the engine's own rule of what is left of a run (<see cref="FlowInstance.IsLeft"/>), read of
    /// the step's record. The one rule what is left, what waits and what is done read.
    /// </summary>
    private static bool IsLeft(FlowStepRecord step)
        => StateOf(step) is { } state && FlowInstance.IsLeft(state, step.EndedFor);

    /// <summary>
    /// What an ending owes the session that goes on, as the run's records hold it, by the engine's own rule of what keeps a
    /// run from done (<see cref="FlowInstance.IsUnended"/>, <see cref="FlowInstance.RaisesOwed"/>) - the rest of it,
    /// each instance left, is <see cref="IsLeft"/>'s: each instance that ended with its failure owed, which its handlers,
    /// its policy or the recovery decide, in the order the records hold them; and each raise an ending still owes, as the
    /// instance the resume raises - its id the next visit of the handler beside its source, its step the handler's
    /// declaration, not started - never one whose visit the ending raised is in the records, which is counted as itself. With
    /// them the tree of the run's instances each raise is named in, the one tree that reads it: no record links a visit the
    /// resume has still to make.
    /// </summary>
    private static (IReadOnlyList<FlowStepRecord> Failures, IReadOnlyList<FlowStepRecord> Raises, FlowInstanceTree Ids) Owed(FlowPlaced placed, FlowUpdatesFile? updates)
    {
        var flow = placed.Flow;
        var ids = FlowInstanceTree.Of(flow, updates);
        var failures = new List<FlowStepRecord>();
        var raises = new List<FlowStepRecord>();

        // The records of each scope's members by name, as the engine holds a scope's visits: which visit of a handler an
        // ending raised, and how many visits of it the scope holds.
        var members = flow.Steps.ToLookup(step => MemberKey(step.Instance));

        foreach (var step in flow.Steps)
        {
            if (StateOf(step) is { } state && !FlowInstance.IsLeft(state, step.EndedFor) && FlowInstance.IsUnended(state, step.EndedFor, step.FailureOf()))
            {
                failures.Add(step);
            }

            if (step.Handlers is not { Count: > 0 } handlers)
            {
                continue;
            }

            var source = placed.PlaceOf(step);
            var beside = MemberKey(step.Instance).Scope;
            var standing = StateOf(step) ?? FlowInstanceState.NotStarted;

            // A visit raised for this ending is one raised for the attempt the source is in, as the raise's own record names
            // it (FlowPlaced holds no record of a handler's visit that names none).
            foreach (var (raised, id) in FlowInstance.RaisesOwed(
                ids,
                step.Instance,
                standing,
                handlers,
                handler => members[(beside, handler)].Any(visit => string.Equals(visit.RaisedBy, step.Instance, StringComparison.Ordinal)
                    && visit.RaisedByAttempt == step.Attempt),
                handler => members[(beside, handler)].Select(visit => ids.VisitOf(visit.Instance)).DefaultIfEmpty(0).Max()))
            {
                // Declared beside its source, whatever scope the source's visit stands in, whose record names its own declaration:
                // a step of the recovery is declared in it, and stands in the scope the failure was taken in, so the path its id
                // spells is no declaration's.
                var handler = placed.Tree.Member(raised, source.Parent);

                raises.Add(new FlowStepRecord(
                    id,
                    handler?.Name ?? ids.PathOf(id),
                    Group: false,
                    nameof(FlowInstanceState.NotStarted),
                    Attempt: 1,
                    Visit: ids.VisitOf(id),
                    Answers: [],
                    WaitsOn: [])
                {
                    Place = handler?.Index,
                });
            }
        }

        return (failures, raises, ids);

        (string Scope, string Name) MemberKey(string instance)
        {
            var (scope, name, _) = ids.MemberOf(instance);
            return (scope, name);
        }
    }

    /// <summary>The failures owed to the session that goes on, counted, as the facts say them.</summary>
    private static string FailuresOwed(int count)
        => $"{Count(count, "failure")} owed to the session that goes on, which {(count == 1 ? "its" : "their")} handlers, {(count == 1 ? "its" : "their")} policy or the recovery decide";

    /// <summary>Whether <paramref name="step"/> has ended: done, failed, skipped, never run, or a visit a plan update ended - every state that is not left (<see cref="IsLeft"/>).</summary>
    private static bool IsEnded(FlowStepRecord step)
        => StateOf(step) is { } state && !FlowInstance.IsLeft(state, step.EndedFor);

    /// <summary>The state <paramref name="step"/>'s record names, by the one strict reader of the engine's names (<see cref="FlowRecordNames"/>); null where it names none.</summary>
    private static FlowInstanceState? StateOf(FlowStepRecord step)
        => FlowRecordNames.Is<FlowInstanceState>(step.State) ? FlowRecordNames.Of<FlowInstanceState>(step.State) : null;

    /// <summary>The rows under the header: each label once, its lines under it, the rest indented to the label's width.</summary>
    private static IReadOnlyList<string> Rows(IReadOnlyList<(string Label, IReadOnlyList<string> Lines)> rows)
    {
        var lines = new List<string>();

        foreach (var (label, held) in rows)
        {
            for (var at = 0; at < held.Count; at++)
            {
                lines.Add(at == 0 ? $"{label.PadRight(LabelWidth)}{held[at]}" : $"{new string(' ', LabelWidth)}{held[at]}");
            }
        }

        return lines;
    }
}
