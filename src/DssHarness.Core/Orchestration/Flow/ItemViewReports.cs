using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Output;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>What one read of a work item answers.</summary>
/// <param name="View">The item.</param>
public sealed record ItemReport(ItemView View)
{
    /// <summary>A part of its transcript; null where it was not asked.</summary>
    public ItemTranscriptPart? Transcript { get; init; }

    /// <summary>The files it changed; null where they were not asked, or it has not begun.</summary>
    public ItemCode? Code { get; init; }

    /// <summary>A part of their diff; null where it was not asked, or it has not begun.</summary>
    public ItemDiffPart? Diff { get; init; }
}

/// <summary>What a look at one work item says, as text and as the member <c>item</c> of <c>read-orchestrator-state</c>'s document, one build of each part.</summary>
public static class ItemViewReports
{
    /// <summary>The command that shows the transcript of <paramref name="item"/>.</summary>
    internal static string TranscriptCommand(string run, FlowNamedItem item) => $"{Command(run, item)} --transcript";

    private static string Command(string run, FlowNamedItem item) => $"{OrchestratorStateService.CommandName} {run} --item \"{item.Asked}\"";

    /// <summary>How a person looks at one work item as it is done.</summary>
    internal static string HowToLook(string run, FlowNamedItem item) => $"one work item as it is done: {TranscriptCommand(run, item)} --follow; its code so far: {Command(run, item)} --diff";

    /// <summary>How a person looks at any work item of a run that starts, none of which is named yet.</summary>
    internal static string HowToLook(string run) => $"one work item as it is done: {OrchestratorStateService.CommandName} {run} --item <name> --transcript --follow; what the run is doing: {FlowService.AskStatusCommand} {run}";

    /// <summary>How a person has the item done another way.</summary>
    private static string Disagree(string run, FlowNamedItem item)
        => $"to have it done another way: {FlowService.AmendCommand} {run} \"<what to do instead>\" --item \"{item.Asked}\"";

    /// <summary>The line a look ends on.</summary>
    /// <param name="run">The run's name.</param>
    /// <param name="report">What was read.</param>
    internal static string Said(string run, ItemReport report)
    {
        var named = report.View.Named;

        return report switch
        {
            { Transcript: { } part } => part.Next is null
                ? $"work item '{named.Name}' has not begun, so nothing was said of it yet"
                : $"{Things(part.Told.Count)} of what was said of work item '{named.Name}'; '--from {part.Next}' reads on after {(part.More ? "them, for there is more" : "what was read")}",
            { Diff: { } diff } => $"{ReportText.Counted(diff.Lines.Count, "line")} of the diff of work item '{named.Name}'{(diff.More ? $", of more: '--from {diff.Next}' reads on" : string.Empty)}",
            _ => $"work item '{named.Name}' of run '{run}'",
        };
    }

    private static string Things(int count) => count == 0 ? "nothing more" : ReportText.Counted(count, "part");

    /// <summary>What was read, as text: every line of the three views as a terminal is given it (<see cref="ReportText.Visible"/>).</summary>
    /// <param name="state">The run's state the item was read beside.</param>
    /// <param name="report">What was read.</param>
    internal static IReadOnlyList<string> Lines(OrchestratorState state, ItemReport report) => [.. LinesOf(state, report).Select(ReportText.Visible)];

    private static IReadOnlyList<string> LinesOf(OrchestratorState state, ItemReport report)
    {
        var view = report.View;
        var run = state.Flow.Run;

        if (report.Transcript is { } part)
        {
            return [.. TranscriptOf(part.Told), Disagree(run, view.Named)];
        }

        if (report.Diff is { } diff)
        {
            return [.. diff.Lines, .. report.Code!.Dropped.Select(Dropped), .. report.Code.Doubts.Select(Doubted), Disagree(run, view.Named)];
        }

        var lines = new List<string>
        {
            $"work item '{view.Named.Name}'{(view.Named.Spelling == view.Named.Name ? string.Empty : $" ({view.Named.Spelling})")} of run '{run}': {StateSaid(view.State)}; the run is {state.Flow.Status.ToLower(CultureInfo.InvariantCulture)}, {state.Engine.Said}",
            "planned:",
        };

        lines.AddRange(Planned(view.Named.Planned));
        lines.Add(view.Steps.Count == 0 ? "steps: none yet" : "steps:");

        // One that ended and never began has nothing to say of itself: such ones are named together.
        var passed = view.Steps.Where(step => !ItemViewReader.HasBegun(step.Record) && ItemViewReader.HasEnded(step.Record)).ToList();

        lines.AddRange(view.Steps.Except(passed).Select(step => $"  {step.Spelling}: {step.Record.State.ToLower(CultureInfo.InvariantCulture)}"
            + (step.Record is { StartedAt: { } began, FinishedAt: { } finished } ? $" after {FlowStatus.Span(FlowStatus.Since(began, finished))}" : string.Empty)
            + $", {step.Record.Type ?? "step"}"
            + (step.Record.Agent is { } agent ? $", agent {agent}{(step.Writes ? ", which writes its code" : string.Empty)}" : string.Empty)
            + (FlowStatus.WaitsSaid(step.Record) is { } waits ? $", {waits}" : string.Empty)));

        if (passed.Count > 0)
        {
            lines.Add($"  never begun: {string.Join(", ", passed.Select(step => $"{step.Spelling} ({step.Record.State.ToLower(CultureInfo.InvariantCulture)})"))}");
        }

        if (report.Code is not { Files.Count: > 0 } code)
        {
            lines.Add(report.Code is { Doubts.Count: > 0 } ? "changed: untold" : report.Code is { Dropped.Count: > 0 } ? "changed: nothing that is kept" : "changed: nothing yet");
        }
        else
        {
            lines.Add($"changed: {ReportText.Counted(code.Files.Count, "file")}");
            lines.AddRange(code.Files.Select(file => $"  {file.Change} {ReportText.Printable(file.Path)} ({(file.Fold is { } fold ? $"in the main tree, by {fold}" : $"in the worktree of agent {file.Agent}")})"));
        }

        lines.AddRange((report.Code?.Dropped ?? []).Select(Dropped));
        lines.AddRange((report.Code?.Doubts ?? []).Select(Doubted));
        lines.Add($"what its agents say: {TranscriptCommand(run, view.Named)}{(view.Ended ? string.Empty : " --follow")}");
        lines.Add($"its code: {Command(run, view.Named)} --diff");
        lines.Add(Disagree(run, view.Named));

        return lines;
    }

    private static string StateSaid(string? state) => state is null ? "planned, not begun" : state.ToLower(CultureInfo.InvariantCulture);

    private static string Dropped(string agent) => $"  dropped: agent '{agent}' was deleted, and what of its work was not folded went with it";

    private static string Doubted(ItemDoubt doubt) => $"  not told{(doubt.Path is { } path ? $" of {ReportText.Printable(path)}" : string.Empty)}: {doubt.Why}";

    /// <summary>What an item was planned to do, member by member, as its plan names them: whatever a workflow plans an item by is said.</summary>
    private static IEnumerable<string> Planned(JsonNode? planned)
    {
        if (planned is not JsonObject members)
        {
            return planned is null ? ["  untold: its record holds none"] : Under($"  {Text(planned)}", "    ");
        }

        return Members(members, "  ");
    }

    /// <summary>An object's members as a person reads them, a line each and those that hold nothing left out, a list an entry a line, whatever stands deeper as its JSON.</summary>
    private static IEnumerable<string> Members(JsonObject members, string indent)
    {
        return members.Where(member => !Empty(member.Value)).SelectMany(member => member.Value is JsonArray list
            ? [$"{indent}{member.Key}:", .. list.SelectMany(one => Under($"{indent}  - {Text(one)}", $"{indent}    "))]
            : Under($"{indent}{member.Key}: {Text(member.Value)}", $"{indent}  "));

        static bool Empty(JsonNode? value) => value is null or JsonArray { Count: 0 } || (value is JsonValue held && held.TryGetValue<string>(out var text) && text.Length == 0);
    }

    private static string Text(JsonNode? value) => value is JsonValue held && held.TryGetValue<string>(out var text) ? text : value?.ToText(JsonStateFile.LineOptions) ?? "null";

    /// <summary>What a transcript tells as it is followed, as a terminal is given it (<see cref="ReportText.Visible"/>).</summary>
    /// <param name="told">What it tells.</param>
    internal static IEnumerable<string> Transcript(IEnumerable<ItemTold> told) => TranscriptOf(told).Select(ReportText.Visible);

    /// <summary>What a transcript tells, each thing under the step it is of, a text of more lines indented under its first.</summary>
    private static IEnumerable<string> TranscriptOf(IEnumerable<ItemTold> told)
        => told.SelectMany(one => one.Kind == ItemToldKind.Step
            ? [string.Empty, $"{one.Step} ({one.Text})"]
            : one.Kind == ItemToldKind.Said && ItemTranscript.AnswerOf(one.Text) is { } answer ? ["  answered:", .. Members(answer, "    ")]
            : Under($"  {Marked(one)}", "    "));

    private static string Marked(ItemTold one) => one.Kind switch
    {
        ItemToldKind.Asked => $"told: {one.Text}",
        ItemToldKind.Thinking => $"thinking: {one.Text}",
        ItemToldKind.Call => $"call: {one.Text}",
        ItemToldKind.Edit => $"edit: {one.Text}",
        ItemToldKind.Progress => $"now: {one.Text}",
        ItemToldKind.Note => $"note: {one.Text}",
        ItemToldKind.Ended => $"ended: {one.Text}",
        _ => one.Text,
    };

    /// <summary><paramref name="text"/> as lines, each after its first behind <paramref name="indent"/>.</summary>
    private static IEnumerable<string> Under(string text, string indent)
        => text.TrimEnd().ReplaceLineEndings("\n").Split('\n').Select((line, at) => at == 0 || line.Length == 0 ? line : indent + line);

    /// <summary>The line a following begins with.</summary>
    internal static string Following(string run, FlowNamedItem item, string? state)
        => $"following work item '{item.Name}' of run '{run}' ({StateSaid(state)}) until it ends; {Disagree(run, item)}";

    /// <summary>Why a following ends before its item did, no engine working on the run any more.</summary>
    internal static string LeftBehind(FlowState run, FlowNamedItem item)
        => (run.Status switch
        {
            nameof(FlowRunStatus.Running) => $"no engine works on run '{run.Run}' any more, and it did not record how the run did",
            var status => $"run '{run.Run}' is {status.ToLower(CultureInfo.InvariantCulture)}",
        }) + $", and work item '{item.Name}' has not ended";

    /// <summary>The member <c>item</c>.</summary>
    /// <param name="report">What was read.</param>
    internal static JsonObject Node(ItemReport report)
    {
        var view = report.View;

        return new JsonObject
        {
            ["name"] = view.Named.Name,
            ["instance"] = view.Named.Item is null ? null : view.Named.Spelling,
            ["state"] = view.State,
            ["ended"] = view.Ended,
            ["folded"] = view.Folded,
            ["planned"] = view.Named.Planned?.Copy(),
            ["agents"] = new JsonArray([.. view.Agents.Select(agent => (JsonNode?)agent)]),
            ["steps"] = new JsonArray([.. view.Steps.Select(step => new JsonObject
            {
                ["instance"] = step.Spelling,
                ["type"] = step.Record.Type,
                ["state"] = step.Record.State,
                ["visit"] = step.Record.Visit,
                ["attempt"] = step.Record.Attempt,
                ["agent"] = step.Record.Agent,
                ["writes"] = step.Writes,
                ["startedAt"] = Moment(step.Record.StartedAt),
                ["finishedAt"] = Moment(step.Record.FinishedAt),
            })]),
            ["files"] = report.Code is { } code
                ? new JsonArray([.. code.Files.Select(file => new JsonObject { ["path"] = file.Path, ["change"] = file.Change, ["agent"] = file.Agent, ["fold"] = file.Fold })])
                : null,
            ["dropped"] = new JsonArray([.. (report.Code?.Dropped ?? []).Select(agent => (JsonNode?)agent)]),
            ["untold"] = new JsonArray([.. (report.Code?.Doubts ?? []).Select(doubt => new JsonObject { ["path"] = doubt.Path, ["why"] = doubt.Why })]),
            ["transcript"] = report.Transcript is { } part
                ? new JsonObject { ["told"] = new JsonArray([.. part.Told.Select(ToldNode)]), ["next"] = part.Next, ["more"] = part.More }
                : null,
            ["diff"] = report.Diff is { } diff
                ? new JsonObject { ["file"] = diff.File, ["lines"] = new JsonArray([.. diff.Lines.Select(line => (JsonNode?)line)]), ["next"] = diff.Next, ["more"] = diff.More }
                : null,
        };
    }

    private static JsonObject ToldNode(ItemTold one) => new()
    {
        ["kind"] = JsonNamingPolicy.CamelCase.ConvertName(one.Kind.ToString()),
        ["step"] = one.Step,
        ["at"] = one.At is { } at ? FlowTimeConverter.Written(at) : null,
        ["text"] = one.Text,
        ["call"] = one.Call is { } call
            ? new JsonObject
            {
                ["id"] = call.Id,
                ["tool"] = one.Tool,
                ["ok"] = call.Ok,
                ["seconds"] = call.Duration.TotalSeconds,
                ["input"] = JsonDepth.NodeOrText(call.Input),
                ["result"] = call.Result,
                ["paths"] = new JsonArray([.. one.Paths.Select(path => (JsonNode?)path)]),
            }
            : null,
        ["progress"] = one.Progress is { } progress ? OrchestratorStateReports.ProgressNode(progress) : null,
    };

    private static string? Moment(DateTimeOffset? at) => at is { } moment ? FlowTimeConverter.Written(moment) : null;
}
