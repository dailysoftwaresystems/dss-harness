using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Runs;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>A run's state, as <c>read-orchestrator-state</c> read it.</summary>
/// <param name="Layout">The run's layout.</param>
/// <param name="Flow">The run's state.</param>
/// <param name="Engine">What its engine is doing.</param>
/// <param name="AsOf">The moment the state was read.</param>
/// <param name="Ids">The run's instances.</param>
/// <param name="Plan">Its plan; null where it keeps none, as one an earlier release began.</param>
/// <param name="Steps">What each step asked for is doing; empty where a record is read raw instead.</param>
/// <param name="Raw">The record read as written; null where the state was asked for.</param>
public sealed record OrchestratorState(
    OrchestratorLayout Layout,
    FlowFile Flow,
    FlowEngineState Engine,
    DateTimeOffset AsOf,
    FlowInstanceTree Ids,
    WorkflowPlan? Plan,
    IReadOnlyList<FlowStepState> Steps,
    OrchestratorStateRaw? Raw = null)
{
    /// <summary>The one work item asked for; null where the run was.</summary>
    public ItemReport? Item { get; init; }

    /// <summary>What the end of the run freed of what nothing used any more, as it kept it (<see cref="Space.LeftoversTaken.ToJson"/>); null where the run has not ended, or none was kept.</summary>
    public JsonObject? Freed { get; init; }

    /// <summary>Whether the run's own state was asked, rather than a record of it or one of its work items.</summary>
    public bool OfTheRun => Raw is null && Item is null;
}

/// <summary>A record of a run read raw, as <c>read-orchestrator-state --raw</c> read it.</summary>
/// <param name="Name">What was asked for, one of <see cref="OrchestratorStateService.RawNames"/>.</param>
/// <param name="File">The file it was read from.</param>
/// <param name="Lines">Its lines as the file holds them, those left out by <c>--steps</c> apart.</param>
/// <param name="Next">Where the next reading of a log goes on from; null for a record written whole, which is read whole.</param>
public sealed record OrchestratorStateRaw(string Name, string File, IReadOnlyList<string> Lines, string? Next)
{
    /// <summary>Whether a log held a line past what was read, as <c>--lines</c> leaves it.</summary>
    public bool More { get; init; }

    /// <summary>The same lines as a person reads them; null where they are read as the file holds them.</summary>
    public IReadOnlyList<string>? Text { get; init; }
}

/// <summary>What <c>read-orchestrator-state</c> answers, as text and as its JSON document, one build of each part.</summary>
public static class OrchestratorStateReports
{
    /// <summary>What a time read from a run's records is measured by: its records keep moments, never the monotonic clock.</summary>
    public const string Clock = "wall";

    private const string ByTheClock = "by the clock";

    private const string NoPlan = $"the run keeps no {OrchestratorLayout.WorkflowPlanFileName}: no pass of this build's engine has written one";

    /// <summary>The state as text, a line each, a message of more lines indented under its first.</summary>
    /// <param name="state">The state.</param>
    /// <param name="shown">How a path is told to whoever reads it.</param>
    public static IReadOnlyList<string> Lines(OrchestratorState state, Func<string, string> shown)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(shown);

        var flow = state.Flow;
        var lines = new List<string>
        {
            $"run '{flow.Run}' (workflow '{flow.Definition}'): {flow.Status.ToLower(CultureInfo.InvariantCulture)}, {(FlowStatus.SpanOf(flow, state.Engine, state.AsOf) is { } ran ? $"{(FlowStatus.HasEnded(flow.Status) ? "ran for" : "for")} {FlowStatus.Span(ran)} ({ByTheClock})" : FlowStatus.TimeUntold)}; {state.Engine.Said}",
            state.Plan is { } plan ? $"plan: {ReportText.Counted(plan.Steps.Count, "step")}{Counts(plan)}" : $"plan: untold ({NoPlan})",
        };

        foreach (var step in state.Steps)
        {
            var record = step.Kept.Step;

            lines.Add($"step {state.Ids.Spelt(record.Instance)}: {record.State.ToLower(CultureInfo.InvariantCulture)}"
                + (step.For is { } span ? $" for {FlowStatus.Span(span)} ({ByTheClock})" : step.CutOff ? $" {FlowStatus.TimeUntold}" : string.Empty)
                + $", {record.Type ?? (record.Group ? "group" : "step")}, visit {Number(record.Visit)}, attempt {Number(record.Attempt)}"
                + (record.Agent is { } agent ? $", agent {agent}" : string.Empty)
                + (step.Kept.Behind is { } behind ? $"; nothing looked at: {behind}" : string.Empty));
            lines.AddRange(Doing(step, state.AsOf, "  ", shown));
        }

        if (state.Steps.Count == 0)
        {
            lines.Add("no step asked for runs or waits");
        }

        lines.AddRange((state.Freed?["said"] as JsonArray ?? []).OfType<JsonValue>().Select(line => line.TryGetValue<string>(out var said) ? said : line.ToText()));
        lines.Add($"records: {shown(state.Layout.Directory)} ({string.Join(", ", RecordsOf(state.Layout).Select(record => Path.GetFileName(record.File)))})");

        return lines;
    }

    /// <summary>
    /// What a step is doing, as the lines under its own say it: what it waits for, what it said last, whole, its calls in
    /// flight and the legs each runs, how long legs of its calls were held back by their machine, the legs it runs itself, which of its output, handoff and notes it keeps, and what is
    /// not told, with why.
    /// </summary>
    /// <param name="step">The step.</param>
    /// <param name="asOf">The moment the run's state was read.</param>
    /// <param name="indent">What each line begins with.</param>
    /// <param name="shown">How a path is told to whoever reads it; as it is where none is given.</param>
    internal static IEnumerable<string> Doing(FlowStepState step, DateTimeOffset asOf, string indent, Func<string, string>? shown = null)
    {
        ArgumentNullException.ThrowIfNull(step);

        shown ??= path => path;
        var record = step.Kept.Step;

        if (FlowStatus.WaitsSaid(record) is { } waits)
        {
            yield return $"{indent}{waits}{(!step.CutOff && record.Measure?.WaitingSince is { } since ? $", for {FlowStatus.Span(FlowStatus.Since(since, asOf))} ({ByTheClock})" : string.Empty)}";
        }

        if (step.Last is { } last)
        {
            var ago = last.At is { } at ? $" ({FlowStatus.Span(FlowStatus.Since(at, asOf))} ago, {ByTheClock})" : string.Empty;
            var said = last.Text.TrimEnd().ReplaceLineEndings("\n").Split('\n');

            yield return $"{indent}last{ago}: {said[0]}";

            foreach (var more in said.Skip(1))
            {
                yield return $"{indent}  {more}";
            }
        }

        foreach (var call in step.Calls)
        {
            yield return $"{indent}now: {call.Call.Tool} for {FlowStatus.Span(call.For)} ({ByTheClock}){(call.Legs is null && call.Progress is { } progress ? $": {progress.Said()}" : string.Empty)}{(call.Untold is { } why ? $"; its legs untold: {why}" : string.Empty)}";

            foreach (var line in call.Legs is { } legs ? RunStateReports.Lines(legs, shown, indent + "  ") : [])
            {
                yield return line;
            }
        }

        if (step.Waited is { } waited)
        {
            yield return $"{indent}waited to be let start: legs of {ReportText.Counted(waited.Calls, "call")}, for {FlowStatus.Span(waited.For)} ({LegWaits.Said(waited.By.Select(each => (LegWaits.Named(each.Stage), each.For.TotalSeconds)))}; {ByTheClock})";
        }

        foreach (var line in step.Legs is { } own ? RunStateReports.Lines(own, shown, indent) : [])
        {
            yield return line;
        }

        if (step.Keeps.Count > 0)
        {
            yield return $"{indent}keeps {string.Join(", ", step.Keeps.Select(kept => $"{kept.Raw} ({ReportText.Counted(kept.Bytes, "byte")})"))}";
        }

        // How long one cut off ran is told untold on its own line, which every caller writes above these.
        foreach (var (of, why) in step.Untold.Where(one => !step.CutOff || one.Of is not ["seconds"]))
        {
            yield return $"{indent}{ReportText.Listed(of, "and")} untold: {why}";
        }
    }

    /// <summary>The state, or the record read raw, as the command's <c>--json</c> document: of a record read raw, or of one work item, no plan and no steps.</summary>
    /// <param name="summary">The line the command ends on.</param>
    /// <param name="state">The state.</param>
    /// <param name="shown">How a path is told to whoever reads it.</param>
    public static string Document(string summary, OrchestratorState state, Func<string, string> shown)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(shown);

        var flow = state.Flow;

        return ReportJson.Stopped(0, summary, new JsonObject
        {
            ["run"] = flow.Run,
            ["definition"] = flow.Definition,
            ["status"] = flow.Status,
            ["engine"] = OrchestrationReports.EngineNode(state.Engine),
            ["startedAt"] = FlowTimeConverter.Written(flow.StartedAt),
            ["seconds"] = FlowStatus.SpanOf(flow, state.Engine, state.AsOf) is { } ran ? Seconds(ran) : null,
            ["clock"] = Clock,
            ["records"] = new JsonObject(RecordsOf(state.Layout).Select(record => KeyValuePair.Create(record.Name, (JsonNode?)shown(record.File)))),
            ["plan"] = state.Plan is { } plan ? new JsonArray([.. plan.Steps.Select(step => JsonDepth.ToNode(step, JsonStateFile.LineOptions))]) : null,
            ["steps"] = state.OfTheRun ? new JsonArray([.. state.Steps.Select(step => StepNode(step, state, shown))]) : null,
            ["untold"] = Untold(
            [
                .. FlowStatus.IsCutOff(flow, state.Engine) ? [new FlowStepUntold(["seconds"], FlowStatus.RunCutOff)] : Array.Empty<FlowStepUntold>(),
                .. state is { OfTheRun: true, Plan: null } ? [new FlowStepUntold(["plan"], NoPlan)] : Array.Empty<FlowStepUntold>(),
            ]),
            ["raw"] = state.Raw is { } raw ? RawNode(raw, shown) : null,
            ["item"] = state.Item is { } item ? ItemViewReports.Node(item) : null,
            ["freed"] = state.Freed,
        });
    }

    /// <summary>The document the command answers with where it read nothing: its own members, holding nothing, after the code it exits with and the line it ends on.</summary>
    /// <param name="exitCode">The code the command exits with.</param>
    /// <param name="summary">The line it ends on.</param>
    public static string Stopped(int exitCode, string summary)
        => ReportJson.Stopped(exitCode, summary, new JsonObject
        {
            ["run"] = null,
            ["definition"] = null,
            ["status"] = null,
            ["engine"] = null,
            ["startedAt"] = null,
            ["seconds"] = null,
            ["clock"] = Clock,
            ["records"] = null,
            ["plan"] = null,
            ["steps"] = null,
            ["untold"] = new JsonArray(),
            ["raw"] = null,
            ["item"] = null,
            ["freed"] = null,
        });

    /// <summary>The run's own records the command reads: its state, and each other by the name <c>--raw</c> gives it by.</summary>
    /// <param name="layout">The run's layout.</param>
    private static IReadOnlyList<(string Name, string File)> RecordsOf(OrchestratorLayout layout)
        =>
        [
            ("state", layout.FlowFile),
            ("steps", layout.StepsFile),
            ("plan", layout.WorkflowPlanFile),
            ("status", layout.WorkflowStatusFile),
            ("events", layout.EventsFile),
        ];

    /// <summary>A record read raw: a log's lines, each a record given as one, with where to read on from - or, of a record written whole, the JSON or the text it is.</summary>
    private static JsonObject RawNode(OrchestratorStateRaw raw, Func<string, string> shown) => new()
    {
        ["name"] = raw.Name,
        ["file"] = shown(raw.File),
        ["lines"] = raw.Next is null ? null : new JsonArray([.. raw.Lines.Select(JsonDepth.NodeOrText)]),
        ["next"] = raw.Next,
        ["more"] = raw.More,
        ["document"] = raw.Next is null ? JsonDepth.NodeOrText(string.Join('\n', raw.Lines)) : null,
    };

    private static JsonObject StepNode(FlowStepState step, OrchestratorState state, Func<string, string> shown)
    {
        var record = step.Kept.Step;
        var node = OrchestrationReports.StepNode(step.Kept, state.Ids);

        node["type"] = record.Type;
        node["group"] = record.Group;
        node["startedAt"] = Moment(record.StartedAt);
        node["finishedAt"] = Moment(record.FinishedAt);
        node["seconds"] = step.For is { } span ? Seconds(span) : null;
        node["clock"] = Clock;
        node["waitingOn"] = record.WaitsOn is { Count: > 0 } waits ? new JsonArray([.. waits.Select(wait => (JsonNode?)wait)]) : null;
        node["waitingSince"] = Moment(record.Measure?.WaitingSince);
        node["last"] = step.Last is { } last ? new JsonObject { ["text"] = last.Text, ["at"] = Moment(last.At), ["from"] = last.From } : null;
        node["calls"] = new JsonArray([.. step.Calls.Select(call => new JsonObject
        {
            ["tool"] = call.Call.Tool,
            ["id"] = call.Call.Id,
            ["since"] = Moment(call.Call.Since),
            ["seconds"] = Seconds(call.For),
            ["clock"] = Clock,
            ["progress"] = call.Progress is { } progress ? ProgressNode(progress) : null,
            ["legs"] = call.Legs is { } legs ? RunStateReports.Node(legs, shown) : null,
            ["untold"] = Untold(call.Untold is { } why ? [new FlowStepUntold(["legs"], why)] : []),
        })]);
        node["waited"] = step.Waited is { } waited
            ? new JsonObject
            {
                ["seconds"] = Seconds(waited.For),
                ["clock"] = Clock,
                ["by"] = new JsonArray([.. waited.By.Select(each => (JsonNode)LegWaits.Node(each.Stage, Seconds(each.For)))]),
                ["calls"] = waited.Calls,
            }
            : null;
        node["legs"] = step.Legs is { } own ? RunStateReports.Node(own, shown) : null;
        node["keeps"] = new JsonArray([.. step.Keeps.Select(kept => new JsonObject { ["raw"] = kept.Raw, ["file"] = shown(kept.File), ["bytes"] = kept.Bytes })]);
        node["untold"] = Untold(step.Untold);

        return node;
    }

    /// <summary>A call's progress as every document gives it: the event itself.</summary>
    /// <param name="progress">The newest state of it.</param>
    internal static JsonNode? ProgressNode(ToolCallProgressed progress) => JsonDepth.ToNode<AgentEvent>(progress, JsonStateFile.LineOptions);

    /// <summary>What is not told, each with why, in the one form a run's state says it in (<see cref="RunStateReports"/>): what it is of, and the reason.</summary>
    private static JsonArray Untold(IReadOnlyList<FlowStepUntold> untold)
        => [.. untold.Select(one => new JsonObject { ["of"] = new JsonArray([.. one.Of.Select(name => (JsonNode?)name)]), ["why"] = one.Why })];

    /// <summary>How many steps of the plan show each status that one shows, in the order a client is told the statuses.</summary>
    private static string Counts(WorkflowPlan plan)
    {
        var shown = plan.Steps.CountBy(step => step.Status, StringComparer.Ordinal).ToDictionary(StringComparer.Ordinal);
        var said = WorkflowPlanStep.StepStatuses.Where(shown.ContainsKey).Select(status => $"{Number(shown[status])} {status}").ToList();

        return said.Count == 0 ? string.Empty : $" - {string.Join(", ", said)}";
    }

    private static string? Moment(DateTimeOffset? at) => at is { } moment ? FlowTimeConverter.Written(moment) : null;

    private static long Seconds(TimeSpan span) => (long)span.TotalSeconds;

    private static string Number(int count) => count.ToString(CultureInfo.InvariantCulture);
}
