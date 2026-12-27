using System.Globalization;
using System.Text.Json.Nodes;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Output;
using DssHarness.Core.Results;

using DssHarness.Core.Execution;
using DssHarness.Core.Json;

namespace DssHarness.Core.Agents.SideTasks;

/// <summary>
/// What the two side-task commands answer: the listing of <c>list-side-tasks</c>, the one document of a one-shot
/// <c>run-side-task --json</c>, and the stopped form each answers where it stops before its turn. The records are named on
/// every exit, in text and in the document - the side-task's own directory once it was claimed, and where it was not, a
/// line saying none were written.
/// </summary>
public static class SideTaskReports
{
    /// <summary>The side-tasks' listing, each newest first: its name, when it began and last spoke, its model, its turns and cost, whether it is open now.</summary>
    /// <param name="root">The repository's <c>.side-tasks/</c> directory, named on every exit.</param>
    /// <param name="tasks">The side-tasks, newest began first.</param>
    /// <param name="json">Whether the answer is a document.</param>
    /// <param name="unread">Those that could not be read, each named with why and the way on, the listing ending in their code (<see cref="ListedUnread"/>); null for none.</param>
    /// <param name="underWay">
    /// What the run under way of each open side-task has spent, by its name: no record holds it before the run ends, so it is
    /// said with what the record does, as the cost so far. Null for none.
    /// </param>
    public static CommandOutcome List(
        string root,
        IReadOnlyList<(SideTaskLayout Layout, SideTaskRecord Record, bool Open)> tasks,
        bool json,
        IReadOnlyList<ListedUnread>? unread = null,
        IReadOnlyDictionary<string, FlowDollars>? underWay = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentNullException.ThrowIfNull(tasks);

        var untold = unread ?? [];
        var code = ListedUnread.CodeOf(untold);
        var summary = ListedUnread.Said($"{ReportText.Counted(tasks.Count, "side-task")} listed", untold, "side-task");

        if (json)
        {
            var listed = new JsonArray();

            foreach (var (_, record, open) in tasks)
            {
                var soFar = SoFar(record, underWay);

                listed.Add(new JsonObject
                {
                    ["name"] = record.Name,
                    ["began"] = record.Began.ToString("O", CultureInfo.InvariantCulture),
                    ["lastSpoke"] = record.LastSpoke?.ToString("O", CultureInfo.InvariantCulture),
                    ["model"] = record.Turns is [_, ..] turns ? turns[^1].Model : null,
                    ["turns"] = record.Turns.Count,
                    ["costUsd"] = record.InAll?.Cost?.Usd is { } cost ? Math.Round(cost, 4) : null,
                    ["costSoFar"] = soFar is { } so ? new JsonObject { ["usd"] = Math.Round(so.Counted, 4), ["atLeast"] = so.Uncounted is not null, ["uncounted"] = so.Uncounted } : null,
                    ["open"] = open,
                    ["records"] = new SideTaskLayout(root, record.Name).Directory,
                });
            }

            return new CommandOutcome(code, summary, [$"Records: {root}"])
            {
                Data = [ListedUnread.Into(new JsonObject { ["sideTasks"] = listed, ["exitCode"] = code, ["summary"] = summary }, untold).ToText(ReportJson.Options)],
                Quiet = true,
            };
        }

        if (tasks.Count == 0 && untold.Count == 0)
        {
            return CommandOutcome.Ok("no side-task of this repository", [$"Records: {root}"]);
        }

        var lines = new List<string>();

        foreach (var (_, record, open) in tasks)
        {
            var model = record.Turns is [_, ..] turns ? turns[^1].Model : "no model yet";
            var cost = SoFar(record, underWay) is { } soFar ? $"{soFar.Said(format: "0.####")} so far"
                : record.InAll?.Cost?.Usd is { } usd ? string.Create(CultureInfo.InvariantCulture, $"{usd:0.####} USD")
                : "no cost said";
            lines.Add($"{record.Name}  {record.Began.LocalDateTime:yyyy-MM-dd HH:mm} - {(record.LastSpoke?.LocalDateTime.ToString("yyyy-MM-dd HH:mm") ?? "never spoke")}  {model}  {ReportText.Counted(record.Turns.Count, "turn")}, {cost}{(open ? ", open now" : string.Empty)}");
        }

        return new CommandOutcome(code, summary, [.. lines, .. untold.Select(one => one.Line), $"Records: {root}"]) { Quiet = true };
    }

    /// <summary>What <paramref name="record"/>'s side-task has cost so far: what its record holds, and what the run under way has spent; null where <paramref name="underWay"/> holds none of it.</summary>
    private static FlowDollars? SoFar(SideTaskRecord record, IReadOnlyDictionary<string, FlowDollars>? underWay)
    {
        if (underWay?.TryGetValue(record.Name, out var spent) != true)
        {
            return null;
        }

        var before = record.InAll?.Cost?.Usd;
        return new FlowDollars((double)(before ?? 0), record.InAll is null || before is not null ? null : "what its ended turns cost was not said").Plus(spent);
    }

    /// <summary>
    /// The one document of a one-shot side-task: the exit code and the line the command ends on, then the task and its
    /// records, how the turn stood, what served it, what it used and cost, its turns and calls, its denials, what its
    /// launches left and its final text - the members of <see cref="Empty"/>, filled.
    /// </summary>
    /// <param name="exitCode">The exit code the command answers.</param>
    /// <param name="summary">The line the command ends on.</param>
    /// <param name="task">The side-task's name.</param>
    /// <param name="records">The side-task's records.</param>
    /// <param name="result">How the turn ended, with what every try of it did and used.</param>
    /// <param name="seen">What the tries were seen to do: their denials, as they were said, and everything their launches left, what a line of a wait told among it.</param>
    /// <param name="turn">The last try's own record, which names its client and provider.</param>
    internal static string One(int exitCode, string summary, string task, string records, AgentRunResult result, Working.SeenTurn seen, SideTaskTurn turn)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(seen);
        ArgumentNullException.ThrowIfNull(turn);

        return ReportJson.Stopped(exitCode, summary, Members(task, records, result.Status, result, seen, turn, result.FinalText));
    }

    /// <summary>
    /// The document of a one shot a refusal of its turn's ended: the refusal's code and line, no status and no final text, for
    /// no ending of the turn's was read - and what its tries did, summed as every turn's are.
    /// </summary>
    /// <param name="exitCode">The refusal's exit code.</param>
    /// <param name="summary">The line the command ends on.</param>
    /// <param name="task">The side-task's name.</param>
    /// <param name="records">The side-task's records.</param>
    /// <param name="did">What the turn's tries did and used, the refused one's launches among them; null where none began.</param>
    /// <param name="seen">What the tries were seen to do, the refused one among them.</param>
    internal static string Refused(int exitCode, string summary, string task, string records, AgentRunResult? did, Working.SeenTurn seen)
    {
        ArgumentNullException.ThrowIfNull(seen);

        return ReportJson.Stopped(exitCode, summary, Members(task, records, status: null, did, seen, turn: null, finalText: null));
    }

    /// <summary>
    /// The stopped form of <c>run-side-task</c>'s document, where it stops before its turn has a result: the exit code and
    /// the line first, then the members of <see cref="Empty"/> - the task and its records named where the side-task was
    /// claimed and they were written, null where none were.
    /// </summary>
    /// <param name="exitCode">The exit code the command stops with.</param>
    /// <param name="summary">The line the command stops on.</param>
    /// <param name="task">The side-task's name, where it was claimed; null where it was not.</param>
    /// <param name="records">The side-task's records, where they were written; null where none were.</param>
    public static string Stopped(int exitCode, string summary, string? task = null, string? records = null)
        => ReportJson.Stopped(exitCode, summary, Empty(task, records));

    /// <summary>
    /// The members of <c>run-side-task</c>'s document holding nothing but the task and its records: the one shape its one
    /// document fills and its stopped form leaves empty.
    /// </summary>
    /// <param name="task">The side-task's name; null where none was claimed.</param>
    /// <param name="records">The side-task's records; null where none were written.</param>
    public static JsonObject Empty(string? task = null, string? records = null)
        => Members(task, records, status: null, result: null, seen: null, turn: null, finalText: null);

    /// <summary>The members of <c>run-side-task</c>'s document, in their order, from what the side-task holds.</summary>
    private static JsonObject Members(string? task, string? records, AgentRunStatus? status, AgentRunResult? result, Working.SeenTurn? seen, SideTaskTurn? turn, string? finalText)
        => new()
        {
            ["task"] = task,
            ["records"] = records,
            ["status"] = status?.ToString(),
            ["client"] = turn?.Client,
            ["provider"] = turn?.Provider,
            ["model"] = result?.EndedOn,
            ["served"] = new JsonArray([.. (result?.Served ?? []).Select(one => (JsonNode?)one.Model)]),
            ["usage"] = result?.Usage is { } usage ? Usage(usage.Total) : null,
            ["cost"] = result?.Usage?.Cost?.Usd is { } cost ? Math.Round(cost, 4) : null,
            ["turns"] = result?.Turns ?? 0,
            ["toolCalls"] = result?.ToolCalls ?? 0,
            ["filesWritten"] = new JsonArray([.. (result?.Written ?? []).Select(file => (JsonNode?)file)]),
            ["webRequests"] = result?.WebRequests ?? 0,
            ["denials"] = new JsonArray([.. (seen?.Denials ?? []).Select(denial => (JsonNode?)denial)]),
            ["left"] = seen?.Left,
            ["finalText"] = finalText,
            ["handoff"] = result?.Handoff?.Answer,
        };

    /// <summary>
    /// The stopped form of the listing's document, where it stops before it listed anything: the same members, the
    /// listing empty.
    /// </summary>
    /// <param name="exitCode">The exit code the command stops with.</param>
    /// <param name="summary">The line the command stops on.</param>
    public static string ListStopped(int exitCode, string summary)
        => new JsonObject
        {
            ["exitCode"] = exitCode,
            ["summary"] = summary,
            ["sideTasks"] = new JsonArray(),
        }.ToText(ReportJson.Options);

    /// <summary>What a turn used, as the document says it.</summary>
    private static JsonObject Usage(AgentUsage usage)
        => new()
        {
            ["inputTokens"] = usage.InputTokens,
            ["outputTokens"] = usage.OutputTokens,
            ["cacheReadTokens"] = usage.CacheReadTokens,
            ["cacheWriteTokens"] = usage.CacheWriteTokens,
            ["cacheWrite1hTokens"] = usage.CacheWrite1hTokens,
            ["searches"] = usage.Searches,
        };
}
