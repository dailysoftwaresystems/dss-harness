using System.Globalization;
using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Execution;
using DssHarness.Core.Json;
using DssHarness.Core.Output;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The thresholds a report's signals are computed by, every one a key of <c>defaults.report</c> in
/// <c>config.json</c> and shipped with these values: a queue wait counts where it holds more than this share of the
/// step's own time, a cache share counts where it holds less under it on an attempt of more than one turn whose input tokens reach beyond
/// it, a graph page count names a step whose read of one answer reaches past it, and the lists the signals name are
/// bounded by the count.
/// </summary>
/// <param name="Top">How many of the slowest, the most expensive and the most retried steps the signals name.</param>
/// <param name="QueueSharePercent">The share of a step's own time a queue wait must pass to be a signal, in percent.</param>
/// <param name="CacheSharePercent">The share of an attempt's input tokens - those written to the cache among them - read from the cache under which it is a signal, in percent.</param>
/// <param name="CacheInputTokens">The input tokens an attempt must reach before its cache share is a signal.</param>
/// <param name="GraphPageDepth">The page a step's read of one graph answer must stay within; a deeper one is a signal, for a query that wide asks too much.</param>
public sealed record FlowReportThresholds(
    int Top = 5,
    double QueueSharePercent = 10,
    double CacheSharePercent = 30,
    long CacheInputTokens = 50_000,
    int GraphPageDepth = 3)
{
    /// <summary>
    /// The least <c>top</c> may be - in <c>defaults.report</c>, in <c>--top</c>, and in an agent's <c>harness_read</c> of the
    /// report, whose schema says it: the first of a list is 1.
    /// </summary>
    public const int LeastTop = 1;

    /// <summary>
    /// Each key of <c>defaults.report</c>, with its shipped value and the values it takes, as help says them - read from
    /// this record's own defaults and <see cref="Problem"/>'s bounds, never written twice.
    /// </summary>
    public static IReadOnlyList<(string Key, string Default, string Takes)> Keys { get; } =
    [
        ("top", new FlowReportThresholds().Top.ToString(CultureInfo.InvariantCulture), $"a count from {LeastTop.ToString(CultureInfo.InvariantCulture)}"),
        ("queueSharePercent", new FlowReportThresholds().QueueSharePercent.ToString(CultureInfo.InvariantCulture), "a percent from 0 to 100"),
        ("cacheSharePercent", new FlowReportThresholds().CacheSharePercent.ToString(CultureInfo.InvariantCulture), "a percent from 0 to 100"),
        ("cacheInputTokens", new FlowReportThresholds().CacheInputTokens.ToString(CultureInfo.InvariantCulture), "a count of tokens from 0"),
        ("graphPageDepth", new FlowReportThresholds().GraphPageDepth.ToString(CultureInfo.InvariantCulture), "a count of pages from 1"),
    ];

    /// <summary>What is wrong with these thresholds; null when nothing is.</summary>
    public string? Problem()
        => Top < LeastTop ? $"top is {Top.ToString(CultureInfo.InvariantCulture)}, and the first is {LeastTop.ToString(CultureInfo.InvariantCulture)}"
            : QueueSharePercent is < 0 or > 100 || double.IsNaN(QueueSharePercent) ? $"a queue share of {QueueSharePercent.ToString(CultureInfo.InvariantCulture)}%"
            : CacheSharePercent is < 0 or > 100 || double.IsNaN(CacheSharePercent) ? $"a cache share of {CacheSharePercent.ToString(CultureInfo.InvariantCulture)}%"
            : CacheInputTokens < 0 ? $"a cache token bound of {CacheInputTokens.ToString(CultureInfo.InvariantCulture)}"
            : GraphPageDepth < 1 ? $"a graph page depth of {GraphPageDepth.ToString(CultureInfo.InvariantCulture)}, and the first page is 1"
            : null;

    /// <summary>
    /// The thresholds a run's report is computed by - the one owner every report reads them from, the session's end, the
    /// read verb and the analysis alike: the configuration's <c>defaults.report</c>, each key it leaves out at its shipped
    /// value, with the count <c>--top</c> asks for in place of its <c>top</c> where one is given.
    /// </summary>
    /// <param name="config">The repository's configuration.</param>
    /// <param name="top">The count <c>--top</c> asked for; null where none was.</param>
    public static FlowReportThresholds Of(Configuration.HarnessConfig config, int? top = null)
    {
        ArgumentNullException.ThrowIfNull(config);

        var configured = config.Defaults.Report ?? new FlowReportThresholds();
        return top is { } count ? configured with { Top = count } : configured;
    }
}

/// <summary>
/// The records a report is built from, and nothing else: the run's state, its questions and answers, its
/// plan updates, its events, the closure ledgers of its item agents, the issues it owed a later round and the
/// definition it ran - all read from the run's own directory, never asked of a model or a host - with what its engine is
/// doing as the reader read them, and how the reader asked for it.
/// </summary>
/// <param name="Layout">The run's own paths, where its records and its handoffs are.</param>
/// <param name="Flow">The run's state whole, <c>flow.json</c> and <c>steps.jsonl</c>.</param>
/// <param name="Questions">The run's questions and answers; null where the run holds none.</param>
/// <param name="Updates">The run's plan updates; null where the run holds none.</param>
/// <param name="Events">The run's events, in the order they were written.</param>
/// <param name="Ledgers">Each item agent's closure ledger, by its agent; empty where the run holds none.</param>
/// <param name="Definition">The definition the run ran, frozen as it began; null where it cannot be read - the report then names no critical path, and says why, as it does where a step's record names none of its steps (<see cref="FlowPlaced"/>).</param>
/// <param name="Thresholds">The thresholds its signals are computed by (<see cref="FlowReportThresholds.Of"/>).</param>
/// <param name="EventsSetAside">
/// What the events file's reader set aside, in its own words (<see cref="FlowEventLog.Read"/>): a torn last line - a writer
/// killed mid-line - or the lines from the first that holds a NUL on, what a power loss left of a pass; null where the file
/// was read whole.
/// </param>
/// <param name="By">What the dollars are grouped by: <c>model</c> (where null), <c>provider</c>, <c>step</c>, <c>agent</c> or <c>type</c>.</param>
/// <param name="Steps">The instances whose rows alone the steps table keeps; null for every one.</param>
/// <param name="NextRound">The issues the run owed a later round, <c>next-round.jsonl</c>, each with the item that settled it; null where the run owed none.</param>
/// <param name="DefinitionWhy">Why the definition was not read, where the file is there and does not read or could not be read at all, by which (<see cref="StoreUnread"/>); null where it reads or is not there.</param>
/// <param name="Engine">
/// What the run's engine is doing as the report is asked for (<see cref="OrchestratorService.EngineOf(OrchestrationStore, FlowRunOwner, OrchestratorLayout)"/>),
/// which the next step of each open question is named by (<see cref="FlowAnswerRules.NextStepOf"/>): the read and the
/// analysis read it as they read the records; none for the report a session's end writes, for that session is leaving
/// the run - and none where it is left out.
/// </param>
/// <param name="Affected">The run's record of affected tests, <c>affected-tests.jsonl</c>; null where the run keeps none, or it does not read.</param>
/// <param name="AffectedUnread">The file the record of affected tests stands in, with why it was not read, where it is there and does not read or could not be read at all, by which (<see cref="StoreUnread"/>); null where it reads or is not there.</param>
/// <param name="Proofs">Each test step's proof of who broke its red tests (<c>proof.json</c>), in the order the run made the steps; null where none was read.</param>
/// <param name="ProofsUnread">Each proof that is there and was not read - it does not read, or could not be read at all - with why, by which (<see cref="StoreUnread"/>); null where none is.</param>
/// <param name="LedgersUnread">Each item agent whose closure ledger was not read, a link standing at its place, with the link's refusal: nothing looked at through it; null where none is.</param>
/// <param name="ProofsBehind">Each test step behind a link on the way to its agent's place, by its instance, with the link's refusal: whether it kept a proof was not looked at; null where none is.</param>
public sealed record FlowRunReportSource(
    OrchestratorLayout Layout,
    FlowFile Flow,
    FlowQuestionsFile? Questions = null,
    FlowUpdatesFile? Updates = null,
    IReadOnlyList<FlowEvent>? Events = null,
    IReadOnlyList<(string Agent, FlowClosureLedgerFile Ledger)>? Ledgers = null,
    WorkflowDefinition? Definition = null,
    FlowReportThresholds? Thresholds = null,
    string? EventsSetAside = null,
    string? By = null,
    IReadOnlySet<string>? Steps = null,
    FlowNextRoundFile? NextRound = null,
    StoreUnread? DefinitionWhy = null,
    FlowEngineState? Engine = null,
    FlowAffectedTestsFile? Affected = null,
    (string File, StoreUnread Why)? AffectedUnread = null,
    IReadOnlyList<FlowProof>? Proofs = null,
    IReadOnlyList<(string File, StoreUnread Why)>? ProofsUnread = null,
    IReadOnlyList<(string Agent, string Why)>? LedgersUnread = null,
    IReadOnlyList<(string Instance, string Why)>? ProofsBehind = null)
{
    /// <summary>The run's notes to its work items' agents, each with what became of it (<see cref="FlowNoteFate.Of"/>); null where none was read.</summary>
    public IReadOnlyList<FlowNoteFate>? Notes { get; init; }

    /// <summary>What the run's engine is doing, none where the source names none.</summary>
    public FlowEngineState EngineOrNone => Engine ?? FlowEngineState.NoEngine;
}

/// <summary>
/// The report of a run, built from its records alone (<see cref="FlowRunReport.Of"/>): what the run was and how it
/// stands, what it spent, one row per step with its waits and its run, the chain of steps a faster run must shorten,
/// what ended each attempt of a step that ran more than one, every failed attempt, every attempt's answer kept nowhere in the run's record of affected tests - or what it would keep,
/// where its runner did not end within the drain's bound - every question a person
/// answered, what its reviews converged to and the deterministic flags a reader starts from. The same records give the same bytes, the run's engine doing the same (each open question's next
/// step reads it, <see cref="FlowRunReportSource.Engine"/>) - the steps in the order the run made them, every row of
/// a list with an id of its own (<c>id</c>: a step's and a link's its instance, an attempt's and an answer kept
/// nowhere's <c>&lt;instance&gt;@&lt;attempt&gt;</c>, a signal's <c>&lt;kind&gt;#&lt;n&gt;</c>, a question's its own, a dollars
/// group's its name, a convergence row's its list, the item, step or agent that said it and what it is of), every number in one fixed form, times as the
/// records keep them - and the report never says now: a run still going is said so at the time of its last record,
/// marked partial. Every form - text, JSON, Markdown - holds every section. No step type writes it and no model words it; the session's end writes it
/// (<see cref="FlowReports.Write"/>) and <c>read-orchestrator-report</c> answers it.
/// </summary>
public static partial class FlowRunReport
{
    /// <summary>The report's own schema: what a reader of its document, the analyst among them, reads it by.</summary>
    public const int Schema = 2;

    /// <summary>What the dollars may be grouped by, the model's first.</summary>
    public static IReadOnlyList<string> Groupings { get; } = ["model", "provider", "step", "agent", "type"];

    /// <summary>The report of <paramref name="source"/>'s run, from its records and nothing else.</summary>
    /// <param name="source">The run's records.</param>
    public static JsonObject Of(FlowRunReportSource source)
    {
        ArgumentNullException.ThrowIfNull(source);

        var thresholds = source.Thresholds ?? new FlowReportThresholds();
        var steps = source.Flow.Steps;
        var at = LastRecordOf(source);
        var partial = source.Flow.Status is "Running";
        var notes = new JsonArray();

        // Every row names its step by its whole spelling, as every answer of the run does: the run's instances - and what
        // its plan updates link - read once.
        var ids = FlowInstanceTree.Of(source.Flow, source.Updates);

        if (source.EventsSetAside is { } setAside)
        {
            notes.Add($"'{source.Layout.EventsFile}' was not read whole: {setAside}; the report is as of the event before it");
        }

        // A record not read is said as the store tells it: one that does not read, or one this process could not read at all.
        if (source.Definition is null)
        {
            notes.Add(source.DefinitionWhy is { } why
                ? $"'{source.Layout.DefinitionFile}' {why.How}: {why.Why} - so the report names no critical path: the steps' dependencies are the definition's"
                : $"'{source.Layout.DefinitionFile}' is not there, so the report names no critical path: the steps' dependencies are the definition's");
        }

        var (placed, misplaced) = source.Definition is { } definition ? FlowPlaced.OrWhy(source.Flow, definition, source.Layout) : default;

        if (misplaced is not null)
        {
            notes.Add($"{misplaced} - so the report names no critical path: the steps' dependencies are the definition's");
        }

        if (source.AffectedUnread is { } unread)
        {
            notes.Add($"'{unread.File}' {unread.Why.How}: {unread.Why.Why} - so the report says nothing of the tests the run's work items affected");
        }

        foreach (var (file, why) in source.ProofsUnread ?? [])
        {
            notes.Add($"'{file}' {why.How}: {why.Why} - so the report says nothing of who broke the red tests it proved");
        }

        // Once for each link, the steps behind it named: whether one kept a proof was not looked at, and is never said to be.
        foreach (var behind in (source.ProofsBehind ?? []).GroupBy(step => step.Why, StringComparer.Ordinal))
        {
            notes.Add($"whether {string.Join(", ", behind.Select(step => $"'{ids.Spelt(step.Instance)}'"))} kept a {OrchestratorLayout.ProofFileName} was not looked at: {behind.Key} - so the report says nothing of who broke the red tests of {(behind.Count() == 1 ? "that step" : "those steps")}");
        }

        foreach (var (agent, why) in source.LedgersUnread ?? [])
        {
            notes.Add($"the closure ledger of agent '{agent}' was not read: {why} - so the report's convergence and its reopened-twice signal leave its item out");
        }

        if (GraphPartial(steps, ids) is { Count: > 0 } partialGraphs)
        {
            notes.Add($"the codebase graph figures of {string.Join(", ", partialGraphs.Select(step => $"'{step}'"))} are partial - not every graph record of theirs was read, as each step's own graph says - so the run's graph totals are partial too");
        }

        return new JsonObject
        {
            ["schema"] = Schema,
            ["run"] = source.Flow.Run,
            ["definition"] = source.Flow.Definition,
            ["status"] = source.Flow.Status,
            ["partial"] = partial,
            ["at"] = at is { } when ? FlowTimeConverter.Written(when) : null,
            ["notes"] = notes,
            ["blocking"] = new JsonArray([.. FlowBlocker.Holding(source.Flow, ids).Select(blocker => blocker.ToJson())]),
            ["critical"] = new JsonArray([.. FlowBlocker.Critical(source.Flow).Select(critical => critical.ToJson())]),
            ["smallRequest"] = SmallRequestOf(steps, ids),
            ["testsChanged"] = new JsonArray([.. FlowClosureRecords.TestsChangedOf(ClosingOf(source)).Select(test => (JsonNode)new JsonObject { ["item"] = test.Item, ["said"] = test.Said })]),
            ["smallMends"] = new JsonArray([.. SmallMendsOf(steps, ids)]),
            ["theRun"] = TheRun(source, at),
            ["totals"] = Totals(source),
            ["steps"] = new JsonArray([.. steps.Where(step => source.Steps is null || source.Steps.Contains(step.Instance)).Select(step => RowOf(step, source.Questions, ids, at))]),
            ["conversations"] = new JsonArray([.. ConversationsOf(steps, ids)]),
            ["criticalPath"] = placed is null ? [] : CriticalPathOf(placed, ids, at),
            ["attempts"] = new JsonArray([.. AttemptsOf(steps, ids)]),
            ["shards"] = new JsonArray([.. ShardsOf(steps, ids)]),
            ["errors"] = new JsonArray([.. ErrorsOf(source)]),
            ["keptNowhere"] = new JsonArray([.. KeptNowhereOf(source)]),
            ["people"] = new JsonArray([.. PeopleOf(source, at)]),
            ["convergence"] = ConvergenceOf(source, ids, notes),
            ["affectedTests"] = AffectedOf(source.Affected, steps),
            ["whoBrokeIt"] = WhoBrokeItOf(source.Proofs, ids),
            ["signals"] = new JsonArray([.. Numbered(SignalsOf(source, steps, thresholds, at)).Select(signal => new JsonObject
            {
                ["id"] = signal.Id,
                ["kind"] = signal.Kind,
                ["steps"] = new JsonArray([.. signal.Steps.Select(id => JsonValue.Create(id))]),
                ["said"] = signal.Said,
            })]),
            ["updates"] = source.Updates is null ? [] : new JsonArray([.. source.Updates.Updates.Select(update => FlowReports.UpdateOf(update, ids))]),
            ["agentNotes"] = AgentNotesOf(source.Notes, ids),
            ["leftForAPerson"] = new JsonArray([.. LeftForAPerson(source).Select(line => JsonValue.Create(line))]),
        };
    }

    /// <summary>The report as text for a terminal: every section, the tables aligned, one line per row.</summary>
    /// <param name="report">The report's document, as <see cref="Of"/> answers it.</param>
    public static string Text(JsonNode report)
    {
        ArgumentNullException.ThrowIfNull(report);

        var lines = new List<string>
        {
            $"run {report["run"]!.GetValue<string>()} of {report["definition"]!.GetValue<string>()}: {report["status"]!.GetValue<string>()}"
                + (report["partial"]!.GetValue<bool>() ? $" (still going, at its last record {report["at"]?.GetValue<string>()})" : string.Empty),
        };

        foreach (var section in Sections(report))
        {
            lines.Add(string.Empty);

            if (section.Table is { } table)
            {
                lines.Add($"{section.Title}:");
                lines.Add(Table(table.Head, table.Rows));
                continue;
            }

            lines.Add($"{section.Title}:");
            lines.AddRange(section.Lines.Select(line => $"  {line}"));
        }

        return string.Join("\n", lines);
    }

    /// <summary>The report as Markdown, for a pull request, a ticket or the clipboard.</summary>
    /// <param name="report">The report's document, as <see cref="Of"/> answers it.</param>
    public static string Markdown(JsonNode report)
    {
        ArgumentNullException.ThrowIfNull(report);

        var lines = new List<string>
        {
            $"# Run '{report["run"]!.GetValue<string>()}' - {report["definition"]!.GetValue<string>()}",
            string.Empty,
            $"{report["status"]!.GetValue<string>()}"
                + (report["partial"]!.GetValue<bool>() ? ", still going - said at the time of its last record" : string.Empty)
                + $", at {report["at"]?.GetValue<string>()}",
        };

        MarkdownCore(report, lines);
        return string.Join("\n", lines);
    }

    /// <summary>
    /// Every section of the report into <paramref name="lines"/> as Markdown, each a heading with its rows: the one
    /// rendering the read verb's Markdown and the session's own <c>report.md</c> share.
    /// </summary>
    /// <param name="report">The report's document, as <see cref="Of"/> answers it.</param>
    /// <param name="lines">The lines so far, appended to.</param>
    /// <param name="updatesAndLeft">Whether the plan updates and what is left for a person are said here; the session's own report says both in full itself.</param>
    internal static void MarkdownCore(JsonNode report, List<string> lines, bool updatesAndLeft = true)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(lines);

        foreach (var section in Sections(report, updatesAndLeft))
        {
            lines.Add(string.Empty);
            lines.Add($"## {char.ToUpperInvariant(section.Title[0])}{section.Title[1..]}");
            lines.Add(string.Empty);

            if (section.Table is { } table)
            {
                lines.Add($"| {string.Join(" | ", table.Head)} |");
                lines.Add($"|{string.Concat(table.Head.Select(_ => "---|"))}");
                lines.AddRange(table.Rows.Select(row => $"| {string.Join(" | ", row.Select(cell => cell.Replace("|", "\\|", StringComparison.Ordinal)))} |"));
                continue;
            }

            lines.AddRange(section.Lines.Select(line => $"- {line}"));
        }
    }

    /// <summary>One section of a rendered report: its title, and its lines or its table.</summary>
    private sealed record Section(string Title, IReadOnlyList<string> Lines, (IReadOnlyList<string> Head, IReadOnlyList<string[]> Rows)? Table = null);

    /// <summary>The report's sections as every rendering says them, in order, an empty one left out.</summary>
    /// <param name="report">The report's document.</param>
    /// <param name="updatesAndLeft">Whether the plan updates and what is left for a person are among them.</param>
    private static IEnumerable<Section> Sections(JsonNode report, bool updatesAndLeft = true)
    {
        if (report["notes"] is JsonArray { Count: > 0 } notes)
        {
            yield return new("notes", [.. notes.Select(note => note!.GetValue<string>())]);
        }

        if (report["blocking"] is JsonArray { Count: > 0 } blocking)
        {
            yield return new("blocking the work", [.. blocking.Select(held => FlowBlocker.FromJson(held!).Whole())]);
        }

        if (report["critical"] is JsonArray { Count: > 0 } fixedNow)
        {
            yield return new("critical, and fixed at once", [.. fixedNow.Select(held => FlowBlocker.FromJson(held!).Whole())]);
        }

        if (report["smallRequest"] is JsonObject request)
        {
            var larger = request["larger"] is JsonArray { Count: > 0 } told ? $"it proved larger, nothing of it was kept, and it was planned: {string.Join("; ", told.Select(why => why!.GetValue<string>()))}"
                : request["built"]!.GetValue<bool>() ? "built by the agent that judged it, with no plan" : "not built yet";
            yield return new("judged a small request", [$"why: {request["why"]!.GetValue<string>()}", $"its one owner: {request["owner"]!.GetValue<string>()}", larger]);
        }

        if (report["testsChanged"] is JsonArray { Count: > 0 } loosened)
        {
            yield return new("tests that were there and were taken out, skipped or loosened", [.. loosened.Select(test => $"{test!["item"]!.GetValue<string>()}: {test["said"]!.GetValue<string>()}")]);
        }

        if (report["smallMends"] is JsonArray { Count: > 0 } mends)
        {
            yield return new("small mends of older problems, made unasked", [.. mends.Select(mend => $"{string.Join("; ", mend!["issues"]!.AsArray().Select(issue => issue!.GetValue<string>()))}: {(mend["mended"]!.GetValue<bool>() ? "mended" : "not mended yet")}, {UsdOf(mend["usd"]!.GetValue<double>())} with what found them")]);
        }

        yield return new("the run", [.. ((JsonObject)report["theRun"]!).Where(member => member.Value is not null).Select(member => $"{member.Key}: {SaidAs(member.Key, member.Value)}")]);

        var totals = (JsonObject)report["totals"]!;
        var totalsSaid = new List<string>();

        foreach (var (key, value) in totals.Where(member => member.Value is not null))
        {
            switch (value)
            {
                case JsonObject tokens when key == "tokens":
                    totalsSaid.Add($"tokens: {string.Join(", ", tokens.Where(kind => kind.Value is not null).Select(kind => $"{Said(kind.Value)} {kind.Key}"))}");
                    break;

                case JsonObject dollars when key == "dollarsBy":
                    totalsSaid.Add($"dollars by {dollars["key"]!.GetValue<string>()}:");
                    totalsSaid.AddRange(dollars["groups"]!.AsArray().Select(group => $"  {group!["group"]!.GetValue<string>()}: {UsdOf(group["usd"]!.GetValue<double>())}, {TokensOf(group["tokens"]!.AsValue())}"));
                    break;

                case JsonObject graph when key == "graph":
                    totalsSaid.Add($"graph: {GraphSaid(graph)}");
                    break;

                // Said with the dollars it is of, below.
                case JsonValue when key == "uncounted":
                    break;

                case JsonValue usd when key == "usd":
                    totalsSaid.Add($"usd: {DollarsSaid(usd.GetValue<double>(), totals["uncounted"]?.GetValue<string>())}");
                    break;

                default:
                    totalsSaid.Add($"{key}: {SaidAs(key, value)}");
                    break;
            }
        }

        yield return new("totals", totalsSaid);

        string[] head = ["step", "type", "state", "tries", "waited", "ran", "model", "tokens", "usd", "exit", "error", "handler", "skipped"];
        yield return new("steps", [], (head, [.. report["steps"]!.AsArray().Select(step => head.Select(column => CellOf(step!, column)).ToArray())]));

        if (report["steps"]!.AsArray().Where(step => step!["checkedIn"] is not null).ToList() is [_, ..] together)
        {
            yield return new("issues checked in another's visit", [.. together.Select(step => $"{step!["step"]!.GetValue<string>()}: in the visit of {step["checkedIn"]!.GetValue<string>()}, whose cost is its own")]);
        }

        if (report["conversations"] is JsonArray held && held.Where(attempt => attempt!["conversations"]!.AsArray().Count > 1).ToList() is [_, ..] several)
        {
            yield return new("attempts that took more than one conversation", [.. several.Select(attempt => ConversationsSaid(attempt!))]);
        }

        if (report["criticalPath"] is JsonArray { Count: > 0 } critical)
        {
            yield return new("critical path (what a faster run must shorten)", [.. critical.Select(link => $"{link!["step"]!.GetValue<string>()}: {SecondsSaid(link["seconds"]!.GetValue<double>())}" + (link["waited"] is { } waited ? $", waited {waited.GetValue<string>()}" : string.Empty))]);
        }

        if (report["attempts"] is JsonArray { Count: > 0 } attempts)
        {
            yield return new("attempts of the steps that ran more than once", [.. attempts.Select(attempt => AttemptSaid(attempt!))]);
        }

        if (report["shards"] is JsonArray { Count: > 0 } sharded)
        {
            yield return new("shards", [.. sharded.Select(leg => ShardsSaid(leg!))]);
        }

        if (report["errors"] is JsonArray { Count: > 0 } errors)
        {
            yield return new("errors", [.. errors.Select(error => ErrorSaid(error!))]);
        }

        if (report["keptNowhere"] is JsonArray { Count: > 0 } nowhere)
        {
            yield return new("kept nowhere", [.. nowhere.Select(said => $"{said!["id"]!.GetValue<string>()}: {said["said"]!.GetValue<string>()}")]);
        }

        if (report["people"] is JsonArray { Count: > 0 } people)
        {
            yield return new("questions people were asked", [.. people.Select(person => Said(person))]);
        }

        var convergence = (JsonObject)report["convergence"]!;
        var converged = new List<string>();
        converged.AddRange((convergence["loopsLeft"]?.AsArray() ?? []).Select(loop => $"{loop!["step"]!.GetValue<string>()} left {loop["left"]?.GetValue<string>()}"));
        converged.AddRange((convergence["classesClosed"]?.AsArray() ?? []).Select(closed => $"'{Said(closed!["class"])}': {Said(closed["claim"])}"));
        converged.AddRange((convergence["items"]?.AsArray() ?? []).Select(item => $"item {FlowClosureItem.In(item).Said()}"));
        converged.AddRange((convergence["classesReopened"]?.AsArray() ?? []).Select(reopened => $"'{Said(reopened!["class"])}', reopened {ReportText.Times(Whole(reopened["reopens"]))}"));
        converged.AddRange((convergence["hotspots"]?.AsArray() ?? []).Select(hotspot => $"'{Said(hotspot!["class"])}' home '{Said(hotspot["path"])}', touched {ReportText.Times(Whole(hotspot["touches"]))}"));
        converged.AddRange((convergence["nextRound"]?.AsArray() ?? []).Select(issue => $"issue {Said(issue!["said"])}"));

        if (converged.Count > 0)
        {
            yield return new("convergence", converged);
        }

        if (report["affectedTests"] is JsonObject affected)
        {
            var told = new List<string>();

            foreach (var entry in affected["entries"]!.AsArray())
            {
                told.Add(entry!["said"]!.GetValue<string>());
                told.AddRange(entry["missed"]!.AsArray().Select(unit => $"the graph missed '{unit!["unit"]!.GetValue<string>()}' of '{entry["id"]!.GetValue<string>()}': {FlowTestNames.Said(unit["by"]!.GetValue<string>())}, no change chose it, and it failed"));
                told.AddRange(entry["unrun"]!.AsArray().Select(unit => $"not run '{unit!["unit"]!.GetValue<string>()}' of '{entry["id"]!.GetValue<string>()}': {FlowTestNames.Said(unit["by"]!.GetValue<string>())}, and no test step of the item and no gate ran it since"));
                told.AddRange(entry["besides"]!.AsArray().Select(unit => $"run besides '{unit!["unit"]!.GetValue<string>()}' of '{entry["id"]!.GetValue<string>()}': {FlowTestNames.Said(unit["by"]!.GetValue<string>())}, no change chose it, and no run named it red"));
            }

            var all = affected["totals"]!;
            told.Add(
                $"in all, {Said(all["entries"])} entr(ies): unit(s) chosen for the changes {Said(all["changes"])}, "
                + $"named {Said(all["named"])}, listed under a filter as a person wrote it {Said(all["filter"])}; leg(s) run whole {Said(all["wholeLegs"])}; change(s) that reach no test {Said(all["untested"])}; "
                + $"unit(s) named and run nowhere {Said(all["nowhere"])}; unit(s) the graph missed {ByNamer(all["missed"]!)}; unit(s) run besides {ByNamer(all["besides"]!)}");

            if (all["listed"]!.GetValue<int>() is > 0 and var listed)
            {
                var ran = all["ran"]!.GetValue<int>();

                told.Add(
                    $"ran {ran.ToString(CultureInfo.InvariantCulture)} of {ReportText.Counted(listed, "listed unit")} ({PercentOf(100.0 * ran / listed)})"
                    + (all["wholeSeconds"] is { } whole
                        ? $": {SecondsSaid(all["ranSeconds"]!.GetValue<double>())} of an estimated {SecondsSaid(whole.GetValue<double>())}, each unit left out taken as long as its leg's that ran" : string.Empty)
                    + (all["unestimated"]!.GetValue<int>() is > 0 and var unestimated ? $"; how long {ReportText.Counted(unestimated, "choice")} of none would have taken is not told, for no unit of the leg was timed" : string.Empty));
            }

            if (all["untimed"]!.GetValue<int>() is > 0 and var untimed)
            {
                told.Add($"{ReportText.Counted(untimed, "choice")} of units whose tests no step timed, so whether they ran is not told, and they are counted in none of what ran");
            }

            yield return new("affected tests", told);
        }

        if (report["whoBrokeIt"] is JsonObject proved)
        {
            var told = new List<string>();

            told.AddRange(proved["tests"]!.AsArray().Select(test
                => $"{test!["id"]!.GetValue<string>()}: {test["said"]!.GetValue<string>()} - owner {test["owner"]?.GetValue<string>() ?? "not known"}; runs: {RunsSaid(test["runs"]!)}"));
            told.AddRange(proved["proofs"]!.AsArray().Select(proof
                => $"{proof!["id"]!.GetValue<string>()}: {VerdictsSaid(proof)}; {Said(proof["runs"])} run(s), {Said(proof["views"])} view(s) of a copy"
                    + (proof["ended"]!.GetValue<bool>() ? string.Empty : "; cut off before it ended, so it names no owner")));

            var all = proved["totals"]!;
            told.Add($"in all, {Said(all["tests"])} red test(s): {VerdictsSaid(all)}; {Said(all["runs"])} run(s), {Said(all["views"])} view(s) of a copy");
            yield return new("who broke it", told);
        }

        if (report["signals"] is JsonArray { Count: > 0 } signals)
        {
            yield return new("signals", [.. signals.Select(signal => $"{signal!["id"]!.GetValue<string>()}: {signal["said"]!.GetValue<string>()}")]);
        }

        if (report["agentNotes"] is JsonArray { Count: > 0 } noted)
        {
            yield return new("notes to agents", [.. LinesOfNotes(noted)]);
        }

        if (!updatesAndLeft)
        {
            yield break;
        }

        if (report["updates"] is JsonArray { Count: > 0 } updates)
        {
            yield return new("plan updates", [.. updates.Select(update => Said(update))]);
        }

        if (report["leftForAPerson"] is JsonArray { Count: > 0 } left)
        {
            yield return new("what is left for a person", [.. left.Select(line => line!.GetValue<string>())]);
        }
    }

    /// <summary>The units <paramref name="named"/>, each with who named it.</summary>
    private static JsonArray NamedBy(IEnumerable<Testing.Affected.AffectedNamed> named)
        => new([.. named.Select(one => (JsonNode)new JsonObject { ["unit"] = one.Unit, ["by"] = one.By })]);

    /// <summary>How many of <paramref name="named"/> each check named: apart, for what the audit of a plan names is no fault of a change that was built.</summary>
    private static JsonObject CountedBy(IEnumerable<Testing.Affected.AffectedNamed> named)
    {
        var counts = named.CountBy(one => one.By, StringComparer.Ordinal).ToDictionary(StringComparer.Ordinal);
        return new([.. Testing.Affected.AffectedNamers.Checks.Select(by => KeyValuePair.Create(by, (JsonNode?)JsonValue.Create(counts.GetValueOrDefault(by))))]);
    }

    /// <summary>The counts of <see cref="CountedBy"/>, as a reader is told them.</summary>
    private static string ByNamer(JsonNode counts)
        => $"{Said(counts[Testing.Affected.AffectedNamers.Review])} by a review, {Said(counts[Testing.Affected.AffectedNamers.SelfAudit])} by the self-audit and {Said(counts[Testing.Affected.AffectedNamers.PlanAudit])} by the audit of a plan";

    /// <summary>
    /// What the run's record of affected tests holds (<see cref="FlowAffectedTestsFile"/>): each entry as it reads
    /// (<see cref="FlowAffectedTests.Told"/>), each of its legs' choice counted by what chose each unit, the units named and
    /// run nowhere, those named with no run after (<see cref="FlowAffectedTests.Unrun"/>) among them, what the graph missed (<see cref="FlowAffectedTests.Missed"/>) and what ran besides what it chose (<see cref="FlowAffectedTests.Besides"/>); and the run's totals of each. None
    /// where the run keeps no record, or one of no entry. And what the choice saved, of each leg and in all: how many of the
    /// units it listed ran, how long its tests worked - each shard's time added, as the last attempt of the step whose choice
    /// its legs are measured it - and how long all it listed would have, an estimate: each unit left out taken as long as a unit of
    /// that leg did, over all that the run timed. Of the run's records alone, never of what a machine remembers of its tests' times, so
    /// the report of one run reads alike whenever it is read. A choice whose tests no attempt timed - its build failed, or it was
    /// stopped before them - is counted by itself and in none of that; a leg that listed nothing nowhere. Of a step visited again, the
    /// newest visit's units alone (<see cref="Testing.Affected.AffectedLeg.Run"/>), whose time it is.
    /// </summary>
    /// <param name="affected">The run's record of affected tests; null where it keeps none.</param>
    /// <param name="steps">The run's steps, whose measures time its legs.</param>
    private static JsonObject? AffectedOf(FlowAffectedTestsFile? affected, IReadOnlyList<FlowStepRecord> steps)
    {
        if (affected is not { Entries: [_, ..] entries })
        {
            return null;
        }

        static int Chosen(Testing.Affected.AffectedLeg leg, string source) => leg.Units.Count(unit => unit.Source == source);

        var legs = entries.SelectMany(entry => entry.Legs ?? []).ToList();
        var timed = steps.Where(step => step.Measure?.Attempts is { Count: > 0 }).ToDictionary(
            step => step.Instance,
            step => (step.Measure!.Attempts![^1].Legs ?? []).GroupBy(leg => leg.Leg, StringComparer.Ordinal).ToDictionary(leg => leg.Key, leg => TestSecondsOf(leg.Last()), StringComparer.Ordinal),
            StringComparer.Ordinal);

        // Of each choice of a leg that was listed: how many of its units ran, and how long. One of units no step timed ran none that is known, nor does one its newest visit still owes: that visit's time is not of what earlier ones chose.
        var listed = entries.SelectMany(entry => (entry.Legs ?? []).Where(leg => leg.Listed > 0).Select(leg => (
            Leg: leg,
            Ran: leg.Run,
            Seconds: leg.Owed ? null : leg.Run == 0 ? 0 : timed.GetValueOrDefault(entry.ChosenBy ?? entry.By)?.GetValueOrDefault(leg.Leg)))).ToList();
        var runs = listed.Where(run => run.Seconds is not null).Select(run => (run.Leg, run.Ran, Seconds: run.Seconds!.Value)).ToList();
        var unitSeconds = runs.Where(run => run.Ran > 0).GroupBy(run => run.Leg.Leg, StringComparer.Ordinal)
            .ToDictionary(leg => leg.Key, leg => leg.Sum(run => run.Seconds) / leg.Sum(run => run.Ran), StringComparer.Ordinal);
        var told = runs.ToDictionary<(Testing.Affected.AffectedLeg Leg, int Ran, double Seconds), Testing.Affected.AffectedLeg, (int Units, (double Ran, double Whole)? Time)>(
            run => run.Leg,
            run => (run.Ran, unitSeconds.TryGetValue(run.Leg.Leg, out var each) ? (run.Seconds, run.Seconds + (each * (run.Leg.Listed - run.Ran))) : null),
            ReferenceEqualityComparer.Instance);
        var known = told.Values.Select(one => one.Time).OfType<(double Ran, double Whole)>().ToList();

        static double? TestSecondsOf(FlowStepLeg leg)
            => leg.Shards is { Count: > 0 } shards ? shards.Sum(shard => shard.Seconds) : leg.Phases?.LastOrDefault(phase => phase.Phase == Testing.TestService.DefaultPhaseName)?.Seconds;

        return new JsonObject
        {
            ["entries"] = new JsonArray([.. entries.Select(entry => (JsonNode)new JsonObject
            {
                ["id"] = entry.KeySaid,
                ["said"] = entry.Told(),
                ["legs"] = new JsonArray([.. (entry.Legs ?? []).Select(leg => (JsonNode)new JsonObject
                {
                    ["id"] = leg.Leg,
                    ["listed"] = leg.Listed,
                    ["ran"] = told.TryGetValue(leg, out var one) ? one.Units : null,
                    ["ranSeconds"] = told.GetValueOrDefault(leg).Time is { } time ? Seconds(time.Ran) : null,
                    ["wholeSeconds"] = told.GetValueOrDefault(leg).Time is { } all ? Seconds(all.Whole) : null,
                    ["changes"] = Chosen(leg, Testing.Affected.AffectedSources.Changes),
                    ["named"] = Chosen(leg, Testing.Affected.AffectedSources.Named),
                    ["filter"] = Chosen(leg, Testing.Affected.AffectedSources.Filter),
                    ["whole"] = leg.WholeBecause,
                })]),
                ["untested"] = entry.Untested.Count,
                ["nowhere"] = new JsonArray([.. entry.Nowhere.Concat(entry.Unrun.Select(named => named.Unit)).Distinct(StringComparer.Ordinal).Select(unit => JsonValue.Create(unit))]),
                ["unrun"] = NamedBy(entry.Unrun),
                ["missed"] = NamedBy(entry.Missed),
                ["besides"] = NamedBy(entry.Besides),
            })]),
            ["totals"] = new JsonObject
            {
                ["entries"] = entries.Count,
                ["changes"] = legs.Sum(leg => Chosen(leg, Testing.Affected.AffectedSources.Changes)),
                ["named"] = legs.Sum(leg => Chosen(leg, Testing.Affected.AffectedSources.Named)),
                ["filter"] = legs.Sum(leg => Chosen(leg, Testing.Affected.AffectedSources.Filter)),
                ["wholeLegs"] = legs.Count(leg => leg.Whole),
                ["untested"] = entries.Sum(entry => entry.Untested.Count),
                ["nowhere"] = entries.Sum(entry => entry.Nowhere.Concat(entry.Unrun.Select(named => named.Unit)).Distinct(StringComparer.Ordinal).Count()),
                ["missed"] = CountedBy(entries.SelectMany(entry => entry.Missed)),
                ["besides"] = CountedBy(entries.SelectMany(entry => entry.Besides)),
                ["listed"] = runs.Sum(run => run.Leg.Listed),
                ["ran"] = runs.Sum(run => run.Ran),
                ["ranSeconds"] = known.Count > 0 ? Seconds(known.Sum(time => time.Ran)) : null,
                ["wholeSeconds"] = known.Count > 0 ? Seconds(known.Sum(time => time.Whole)) : null,
                ["unestimated"] = runs.Count - known.Count,
                ["untimed"] = listed.Count - runs.Count,
            },
        };
    }

    /// <summary>
    /// Who broke each red test the run's test steps proved (<see cref="FlowProof"/>, <see cref="RedProof"/>): each red test
    /// with its verdict, its owner or none, what the run's red results say of it (<see cref="FlowProofTest.Said"/>) and how
    /// it came out in each run of its proof; each proof with how many red tests each verdict holds, its runs and the views
    /// of a copy it made, and whether it ended; and the run's totals of each. None where no step's proof was read.
    /// </summary>
    /// <param name="proofs">Each test step's proof, in the order the run made the steps; null where none was read.</param>
    /// <param name="ids">The run's instances, which each step and work item is named by the spelling of.</param>
    private static JsonObject? WhoBrokeItOf(IReadOnlyList<FlowProof>? proofs, FlowInstanceTree ids)
    {
        if (proofs is not [_, ..])
        {
            return null;
        }

        string IdOf(FlowProof proof) => $"{ids.Said(proof.Step)}@{proof.Attempt.ToString(CultureInfo.InvariantCulture)}";

        static JsonObject Counted(IReadOnlyList<FlowProof> each, JsonObject into)
        {
            var counted = each.Select(proof => proof.Counted).ToList();

            foreach (var verdict in FlowProofVerdicts.All)
            {
                into[verdict] = counted.Sum(count => count[verdict]);
            }

            into["runs"] = each.Sum(proof => proof.Runs.Count);
            into["views"] = each.Sum(proof => proof.Views.Count);
            return into;
        }

        return new JsonObject
        {
            ["tests"] = new JsonArray([.. proofs.SelectMany(proof => proof.Legs.SelectMany(leg => leg.Tests.Select(test => (JsonNode)new JsonObject
            {
                ["id"] = $"{IdOf(proof)}/{leg.Leg}/{test.Test}",
                ["step"] = ids.Said(proof.Step),
                ["leg"] = leg.Leg,
                ["test"] = test.Test,
                ["unit"] = test.Unit,
                ["verdict"] = test.Verdict,
                ["owner"] = test.Owner is { } owner ? ids.Said(owner) : null,
                ["combinedOnly"] = test.CombinedOnly,
                ["selectedBy"] = new JsonArray([.. test.Evidence.Select(reach => (JsonNode?)JsonValue.Create(ids.Said(reach.Item)))]),
                ["runs"] = new JsonObject
                {
                    ["with"] = test.Runs.With,
                    ["again"] = test.Runs.Again,
                    ["without"] = test.Runs.Without,
                    ["withoutAgain"] = test.Runs.WithoutAgain,
                },
                ["said"] = test.Said(proof.ItemSaid),
            })))]),
            ["proofs"] = new JsonArray([.. proofs.Select(proof => (JsonNode)Counted([proof], new JsonObject { ["id"] = IdOf(proof), ["ended"] = proof.Ended }))]),
            ["totals"] = Counted(proofs, new JsonObject { ["tests"] = proofs.Sum(proof => proof.Legs.Sum(leg => leg.Tests.Count)) }),
        };
    }

    /// <summary>How many red tests each verdict holds, as a report's line says them.</summary>
    private static string VerdictsSaid(JsonNode counted) => string.Join(", ", FlowProofVerdicts.All.Select(verdict => $"{Said(counted[verdict])} {verdict}"));

    /// <summary>How a red test came out in each run of its proof, as a report's line says it: its own run, then each run made, those not made left out.</summary>
    private static string RunsSaid(JsonNode runs)
        => string.Join(
            ", ",
            new[] { ("its run", "with"), ("again in its tree", "again"), ("without the item's changes", "without"), ("once more there", "withoutAgain") }
                .Where(run => runs[run.Item2] is not null)
                .Select(run => $"{run.Item1} {runs[run.Item2]!.GetValue<string>()}"));

    /// <summary>One aligned table over <paramref name="head"/> and <paramref name="rows"/>, its columns padded to their widest.</summary>
    private static string Table(IReadOnlyList<string> head, IReadOnlyList<string[]> rows)
    {
        var widths = head.Select((_, at) => Math.Max(head[at].Length, rows.Count == 0 ? 0 : rows.Max(row => row[at].Length))).ToList();
        return string.Join("\n", [string.Join("  ", head.Select((cell, at) => cell.PadRight(widths[at]))).TrimEnd(), .. rows.Select(row => string.Join("  ", row.Select((cell, at) => cell.PadRight(widths[at]))).TrimEnd())]);
    }

    /// <summary>One failed attempt said as a person reads it: its id, how it ended and why, what threw, its first error, and what handled the step.</summary>
    private static string ErrorSaid(JsonNode error)
        => $"{error["id"]!.GetValue<string>()}"
            + (error["exit"] is { } exit ? $", exit {Said(exit)}" : string.Empty)
            + (error["cause"] is { } cause ? $" ({cause.GetValue<string>()})" : string.Empty)
            + (error["error"] is { } said ? $": {said.GetValue<string>()}" : string.Empty)
            + (error["exception"] is JsonObject thrown ? $"; threw {thrown["type"]?.GetValue<string>()}: {thrown["message"]?.GetValue<string>()}" : string.Empty)
            + (error["firstError"] is JsonObject first ? $"; first error {Said(first)}" : string.Empty)
            + (error["handledBy"] is { } by ? $" (handled by {by.GetValue<string>()})" : string.Empty)
            + (error["question"] is { } asked ? $", asked as {asked.GetValue<string>()}" : string.Empty);

    /// <summary>How the member <paramref name="key"/> is said: a cost in dollars with its currency, a time in seconds with one decimal, anything else as it is.</summary>
    private static string SaidAs(string key, JsonNode? node)
        => node is JsonValue value && value.TryGetValue<double>(out var number)
            ? key == "usd" ? UsdOf(number)
                : key.EndsWith("Seconds", StringComparison.Ordinal) ? SecondsSaid(number)
                : Said(node)
            : Said(node);

    /// <summary>
    /// A count the document keeps as the text of a whole number (<see cref="Of"/>), as the number it is: a class's reopens,
    /// a home's touches.
    /// </summary>
    private static int Whole(JsonNode? node) => int.Parse(node!.GetValue<string>(), NumberStyles.None, CultureInfo.InvariantCulture);

    /// <summary>
    /// How a value of the document is said as one line of text, whatever it holds: an object as its members, each by its
    /// name and its value, a member that holds nothing - null or an empty list - left out, so no name is said without one.
    /// </summary>
    private static string Said(JsonNode? node)
        => node switch
        {
            null => "-",
            JsonValue value when value.TryGetValue<string>(out var text) => text,
            JsonValue value when value.TryGetValue<long>(out var whole) => whole.ToString(CultureInfo.InvariantCulture),
            JsonValue value when value.TryGetValue<double>(out var number) => number.ToString("0.0###", CultureInfo.InvariantCulture),
            JsonValue value => value.ToText(ReportJson.Options),
            JsonArray array => string.Join("; ", array.Select(Said)),
            JsonObject budget when budget.ContainsKey("usd") && budget.ContainsKey("tokens") && budget.ContainsKey("minutes") => BudgetSaid(budget),
            JsonObject members => string.Join("; ", members.Where(member => member.Value is not (null or JsonArray { Count: 0 })).Select(member => $"{member.Key} {SaidAs(member.Key, member.Value)}")),
            _ => node.ToText(ReportJson.Options),
        };

    /// <summary>A sum of dollars said as <see cref="FlowDollars.Said"/> says one: at least the sum, and why the rest is not known, where a part's could not be counted.</summary>
    private static string DollarsSaid(double usd, string? uncounted)
        => uncounted is null ? UsdOf(usd) : $"at least {UsdOf(usd)} (the rest is not known: {uncounted})";

    /// <summary>A cell of the steps table. A cost that is not all of the step's says so: at least what was counted, or that it is not known where nothing was; why is said with the run's. An error's lines are said whole among the errors, its first here.</summary>
    private static string CellOf(JsonNode step, string column)
        => column == "usd" && step["uncounted"] is not null
            ? step["usd"]?.GetValue<double>() is > 0 and var counted ? $"at least {UsdOf(counted)}" : "not known"
            : column == "error" ? SaidAs(column, step[column]).Split('\n')[0].TrimEnd('\r')
            : SaidAs(column, step[column]);

    /// <summary>The run's budget said as a person reads it: the dollars as <see cref="FlowDollars"/> says them, with the tokens and the minutes.</summary>
    private static string BudgetSaid(JsonObject budget)
        => DollarsSaid(budget["usd"]!.GetValue<double>(), budget["uncounted"]?.GetValue<string>())
            + $", {TokensOf(budget["tokens"]!.AsValue())}, {MinutesOf(budget["minutes"]!.GetValue<double>())} of reasoning";

    /// <summary>When the run's records were last written: its last event's time, else its newest step's end, else its start.</summary>
    private static DateTimeOffset? LastRecordOf(FlowRunReportSource source)
    {
        if (source.Events is { Count: > 0 } events && events[^1].At is { } last)
        {
            return last;
        }

        var ends = source.Flow.Steps.Where(step => step.FinishedAt is not null).Select(step => step.FinishedAt!.Value).ToList();

        return ends.Count > 0 ? ends.Max() : source.Flow.StartedAt;
    }

    /// <summary>The kinds of event that record a session's beginning: its own, or one taken up by the engine that drove the session before.</summary>
    private static readonly string[] SessionStarts = [FlowEvent.KindOf(FlowChangeKind.SessionBegan), FlowEvent.KindOf(FlowChangeKind.Resumed)];

    /// <summary>
    /// The run's own section: its sessions, its times, its budget. Its active time is the union of every attempt's runs -
    /// the time at least one step's work ran; its pause is the time between its sessions (<see cref="PausedSecondsOf"/>);
    /// its wait for a person is each question's (<see cref="PersonWaitOf"/>), summed.
    /// </summary>
    private static JsonObject TheRun(FlowRunReportSource source, DateTimeOffset? at)
    {
        var events = source.Events ?? [];
        var began = events.FirstOrDefault(@event => @event.Kind == FlowEvent.KindOf(FlowChangeKind.SessionBegan))?.At ?? source.Flow.StartedAt;
        var sessions = events.Count(@event => SessionStarts.Contains(@event.Kind, StringComparer.Ordinal));
        var wall = at is { } end && end > began ? Seconds((end - began).TotalSeconds) : null;
        var paused = PausedSecondsOf(events);

        var person = (source.Questions?.Questions ?? []).Sum(question => PersonWaitOf(question, at)?.TotalSeconds ?? 0);

        return new JsonObject
        {
            ["request"] = source.Flow.Inputs.Count == 0 ? null : string.Join(", ", source.Flow.Inputs.Select(input => $"{input.Key}={input.Value}")),
            ["sessions"] = sessions,
            ["beganAt"] = FlowTimeConverter.Written(began),
            ["wallSeconds"] = wall,
            ["activeSeconds"] = ActiveSecondsOf(source.Flow.Steps, at),
            ["pausedSeconds"] = paused > 0 ? Seconds(paused) : null,
            ["waitingForAPersonSeconds"] = person > 0 ? Seconds(person) : null,
            ["budget"] = SpentOf(source.Flow.Spent with { Usd = Math.Round(source.Flow.Spent.Usd, 4, MidpointRounding.AwayFromZero) }),
        };
    }

    /// <summary>
    /// The time between a run's sessions, in seconds, read from its events alone - the one reading of where a session ends
    /// and the next begins: from a session's end - its last record, its <c>sessionEnded</c>, or where a crash ended it and
    /// left none, its last event - to the next session's own first event, whatever its kind, by the session each event names
    /// (<see cref="FlowEvent.Session"/>). A session records its beginning only once its start goes on, and what that start
    /// took up is written before it - a stopped step made a new attempt, the handoff it is given, a stop it applies, each
    /// held and stamped as the hold is made - as is an answer it took as it began; and what is written after a session's
    /// end and before the next session's - an answer the session's last poll takes, an entry of the inbox weighed - is the
    /// session's that ended, and ends no pause. So the time between two sessions falls before the next one's first event,
    /// never before the record of its beginning, nor at what was written between.
    /// </summary>
    /// <param name="events">The run's events, in the order written.</param>
    private static double PausedSecondsOf(IReadOnlyList<FlowEvent> events)
    {
        var ended = FlowEvent.KindOf(FlowChangeKind.SessionEnded);
        var paused = 0.0;
        DateTimeOffset? endedAt = null;

        for (var index = 0; index < events.Count; index++)
        {
            var @event = events[index];

            // The first event of a session follows the one before's end - its last record, or where a crash ended it, its last
            // event - whatever was written between the two.
            if (index > 0 && events[index - 1].Session != @event.Session)
            {
                paused += Math.Max(0, (@event.At - (endedAt ?? events[index - 1].At)).TotalSeconds);
                endedAt = null;
            }

            if (string.Equals(@event.Kind, ended, StringComparison.Ordinal))
            {
                endedAt = @event.At;
            }
        }

        return paused;
    }

    /// <summary>
    /// The time <paramref name="question"/> waited for a person: from when it was raised to its first answer, or - still
    /// open - to the run's last record; null where it waited nothing. The one rule the run's total, each question's row
    /// and the longest wait's signal read.
    /// </summary>
    private static TimeSpan? PersonWaitOf(FlowQuestionEntry question, DateTimeOffset? at)
        => (question.Answers.Count > 0 ? question.Answers[0].At : at) is { } ended && ended > question.RaisedAt ? ended - question.RaisedAt : null;

    /// <summary>
    /// The union of every attempt's runs - the time at least one step's work ran - in seconds; a run still open counted to
    /// the run's last record, and a step whose measure keeps no runs by its own start and end; null where none ran.
    /// </summary>
    private static double? ActiveSecondsOf(IReadOnlyList<FlowStepRecord> steps, DateTimeOffset? at)
    {
        var spans = steps
            .Where(step => !step.Group)
            .SelectMany(step => step.Measure?.Attempts?.SelectMany(attempt => attempt.Runs ?? []).ToList() is { Count: > 0 } runs
                ? runs.Select(run => (Began: run.StartedAt, Ended: run.FinishedAt ?? at ?? run.StartedAt))
                : step.StartedAt is { } began && step.FinishedAt is { } ended ? [(Began: began, Ended: ended)] : [])
            .Where(span => span.Ended > span.Began)
            .OrderBy(span => span.Began)
            .ToList();

        if (spans.Count == 0)
        {
            return null;
        }

        var total = 0.0;
        var (from, to) = spans[0];

        foreach (var span in spans.Skip(1))
        {
            if (span.Began > to)
            {
                total += (to - from).TotalSeconds;
                (from, to) = span;
            }
            else if (span.Ended > to)
            {
                to = span.Ended;
            }
        }

        return Seconds(total + (to - from).TotalSeconds);
    }

    /// <summary>What the run spent and did, summed over its steps, with its dollars grouped as the reader asked.</summary>
    private static JsonObject Totals(FlowRunReportSource source)
    {
        var steps = source.Flow.Steps;
        var attempts = steps.SelectMany(step => step.Measure?.Attempts ?? []).ToList();
        var tokens = attempts.Where(attempt => attempt.Tokens is not null).Select(attempt => attempt.Tokens!).ToList();
        var input = tokens.Sum(InputOf);
        var cacheRead = tokens.Sum(use => use.CacheReadTokens);

        // An advice is recorded with its tokens of every kind together, so they stand beside the kinds and never among them.
        var advised = steps.Select(step => step.Measure?.Advice?.Tokens).Append(source.Flow.Spent.Advice?.Tokens).OfType<long>().ToList();
        var ids = FlowInstanceTree.Of(source.Flow);

        return new JsonObject
        {
            ["tokens"] = tokens.Count == 0 && advised.Count == 0 ? null : new JsonObject
            {
                ["input"] = tokens.Sum(use => use.InputTokens),
                ["output"] = tokens.Sum(use => use.OutputTokens),
                ["cacheRead"] = cacheRead,
                ["cacheWrite"] = tokens.Sum(use => use.CacheWriteTokens),
                ["cacheWrite1h"] = tokens.Sum(use => use.CacheWrite1hTokens),
                ["searches"] = tokens.Sum(use => use.Searches),
                ["advice"] = advised.Count > 0 ? advised.Sum() : null,
            },
            ["cacheSharePercent"] = input > 0 ? ShareOf(cacheRead, input) : null,
            ["dollarsBy"] = DollarsBy(steps, ids, source.Flow.Spent.Advice, source.By ?? Groupings[0]),
            // Summed by the one fold of the run's spend the resume makes too: each measure's spend, the run's own advice and
            // what a build that kept no measures recorded, exactly, rounded once, then written to four places.
            ["usd"] = Math.Round(
                FlowBudgetSpent.Summed(steps.Select(step => step.Measure), source.Flow.Spent.Advice, FlowBudgetSpent.UnmeasuredOf(source.Flow)).Dollars.Counted,
                4,
                MidpointRounding.AwayFromZero),
            ["uncounted"] = source.Flow.Spent.Uncounted,
            ["agents"] = steps.Where(step => step.Agent is { Length: > 0 }).Select(step => step.Agent!).Distinct(StringComparer.Ordinal).Count(),
            // A group runs nothing of its own: the steps in it do. What it did not run or failed by is said by them too, and by
            // itself only where none of them says it.
            ["stepsRun"] = steps.Count(step => !step.Group && step.State == nameof(FlowInstanceState.Done)),
            ["stepsSkipped"] = OfTheirOwn(steps, ids, step => step.SkippedBecause is not null || step.NotRunBecause is not null),
            ["stepsFailed"] = OfTheirOwn(steps, ids, step => step.State == nameof(FlowInstanceState.Failed)),
            ["retries"] = Math.Max(0, attempts.Count - steps.Count(step => step.Measure?.Attempts is { Count: > 0 })),
            ["fallbacks"] = attempts.Count(attempt => attempt.FallbackFrom is not null),
            ["graph"] = GraphOf(steps, ids),
        };
    }

    /// <summary>
    /// How many instances <paramref name="befell"/> says it of by themselves: every step, and a group in which no instance
    /// says it - one skipped before a step of it was made, one whose items could not be read. A group that failed with a step
    /// of it is that step's failure, counted once. Each scope is walked up to once, so it is linear in the instances.
    /// </summary>
    private static int OfTheirOwn(IReadOnlyList<FlowStepRecord> steps, FlowInstanceTree ids, Func<FlowStepRecord, bool> befell)
    {
        var met = steps.Where(befell).ToList();
        var around = new HashSet<string>(StringComparer.Ordinal);

        foreach (var step in met)
        {
            for (var at = step.Instance; ids.Reads(at) && ids.LinkOf(at).Parent is { } scope && around.Add(scope); at = scope)
            {
            }
        }

        return met.Count(step => !step.Group || !around.Contains(step.Instance));
    }

    /// <summary>
    /// What the run's reasoning cost, grouped by <paramref name="by"/>: each part of each attempt by the model that served
    /// it, a model's parts at each price summed together (<see cref="FlowStepAttempt.Parts"/>; an attempt a build kept no parts for as one part of its own model), each
    /// step's advice by the advisor's model, and the advice on the run's own question by its model, under the run's own
    /// name where the dollars are grouped by step (<see cref="FlowQuestions.RunsOwn"/>) - every dollar the totals count,
    /// once, in one group.
    /// </summary>
    /// <param name="steps">The run's steps.</param>
    /// <param name="ids">The run's instances, which spell each step as the group by step names it.</param>
    /// <param name="runsOwn">What the advisor spent on the run's own question; null where nothing was.</param>
    /// <param name="by">What the dollars are grouped by, one of <see cref="Groupings"/>.</param>
    private static JsonObject DollarsBy(IReadOnlyList<FlowStepRecord> steps, FlowInstanceTree ids, FlowStepAdvice? runsOwn, string by)
    {
        var parts = steps.SelectMany(step =>
            (step.Measure?.Attempts ?? []).SelectMany(attempt => attempt.Parts is { Count: > 0 } kept
                ? kept.Select(part => (Instance: step.Instance, step.Agent, step.Type, Model: part.Model, Provider: part.Provider, Usd: part.Usd ?? 0, Tokens: part.Tokens?.AllTokens ?? 0))
                : [(Instance: step.Instance, step.Agent, step.Type, attempt.Model, attempt.Provider, Usd: attempt.Usd ?? 0, Tokens: attempt.Tokens?.AllTokens ?? 0)])
            .Concat(step.Measure?.Advice is { } advice ? [(Instance: step.Instance, step.Agent, step.Type, advice.Model, Provider: (string?)null, Usd: advice.Usd ?? 0, Tokens: advice.Tokens ?? 0)] : []))
            .Concat(runsOwn is { } own ? [(Instance: FlowQuestions.RunsOwn, Agent: (string?)null, Type: (string?)null, own.Model, Provider: (string?)null, Usd: own.Usd ?? 0, Tokens: own.Tokens ?? 0)] : []);

        return new JsonObject
        {
            ["key"] = by,
            ["groups"] = new JsonArray([.. parts
                .Where(part => part.Usd > 0 || part.Tokens > 0)
                .GroupBy(part => by switch
                {
                    "step" => part.Instance == FlowQuestions.RunsOwn ? part.Instance : ids.Spelt(part.Instance),
                    "agent" => part.Agent ?? "-",
                    "provider" => part.Provider ?? "-",
                    "type" => part.Type ?? "-",
                    _ => part.Model ?? "-",
                })
                .OrderBy(group => group.Key, StringComparer.Ordinal)
                .Select(group => (JsonNode)new JsonObject
                {
                    ["id"] = group.Key,
                    ["group"] = group.Key,
                    ["usd"] = Math.Round(group.Aggregate(default(ExactSum), (sum, part) => sum + ExactSum.Of(part.Usd)).Rounded, 4, MidpointRounding.AwayFromZero),
                    ["tokens"] = group.Sum(part => part.Tokens),
                })]),
        };
    }

    /// <summary>
    /// The steps whose codebase graph figures are partial - gathered from records not all read, each naming them
    /// (<see cref="FlowStepGraph"/>'s <c>partial</c>) - in order, by their spellings: what makes the run's graph totals
    /// partial, as its notes and its totals say. None where every step's are whole.
    /// </summary>
    /// <param name="steps">The run's step records.</param>
    /// <param name="ids">The run's instances, which spell each.</param>
    private static IReadOnlyList<string> GraphPartial(IReadOnlyList<FlowStepRecord> steps, FlowInstanceTree ids)
        => [.. steps.Where(step => step.Graph?["partial"] is JsonArray { Count: > 0 }).Select(step => ids.Spelt(step.Instance))];

    /// <summary>
    /// The run's own figures of its codebase graph, as the report's JSON document holds them: what every reason step's
    /// graph gave and saved, summed - the steps' own figures are on their steps - and, where a step's are partial, which
    /// (<c>partial</c>, <see cref="GraphPartial"/>), so a sum of partial figures is never said whole. Null where no step
    /// was given a graph.
    /// </summary>
    /// <param name="steps">The run's step records.</param>
    /// <param name="ids">The run's instances, which spell each.</param>
    private static JsonObject? GraphOf(IReadOnlyList<FlowStepRecord> steps, FlowInstanceTree ids)
    {
        var served = steps.Where(step => step.Graph is not null).ToList();
        var partial = GraphPartial(served, ids);

        return served.Count == 0
            ? null
            : new JsonObject
            {
                ["steps"] = served.Count,
                ["partial"] = partial.Count > 0 ? new JsonArray([.. partial.Select(instance => (JsonNode)JsonValue.Create(instance))]) : null,
                ["packTokens"] = served.Sum(step => step.Graph?["pack"]?["tokens"]?.GetValue<int>() ?? 0),
                ["pulled"] = new JsonObject
                {
                    ["map"] = new JsonObject
                    {
                        ["pages"] = served.Sum(step => step.Graph?["pulled"]?["map"]?["pages"]?.GetValue<int>() ?? 0),
                        ["tokens"] = served.Sum(step => step.Graph?["pulled"]?["map"]?["tokens"]?.GetValue<int>() ?? 0),
                    },
                    ["pack"] = new JsonObject
                    {
                        ["pages"] = served.Sum(step => step.Graph?["pulled"]?["pack"]?["pages"]?.GetValue<int>() ?? 0),
                        ["tokens"] = served.Sum(step => step.Graph?["pulled"]?["pack"]?["tokens"]?.GetValue<int>() ?? 0),
                        ["nodes"] = served.Sum(step => step.Graph?["pulled"]?["pack"]?["nodes"]?.GetValue<int>() ?? 0),
                        ["used"] = served.Sum(step => step.Graph?["pulled"]?["pack"]?["used"]?.GetValue<int>() ?? 0),
                    },
                },
                ["calls"] = served.Sum(step => step.Graph?["calls"]?.GetValue<int>() ?? 0),
                ["servedTokens"] = served.Sum(step => step.Graph?["servedTokens"]?.GetValue<int>() ?? 0),
                ["bodies"] = served.Sum(step => step.Graph?["bodies"]?.GetValue<int>() ?? 0),
                ["textHits"] = served.Sum(step => step.Graph?["textHits"]?.GetValue<int>() ?? 0),
                ["edits"] = new JsonObject
                {
                    ["made"] = served.Sum(step => step.Graph?["edits"]?["made"]?.GetValue<int>() ?? 0),
                    ["refused"] = served.Sum(step => step.Graph?["edits"]?["refused"]?.GetValue<int>() ?? 0),
                },
                ["wholeFileReads"] = new JsonObject
                {
                    ["count"] = served.Sum(step => step.Graph?["wholeFileReads"]?["count"]?.GetValue<int>() ?? 0),
                    ["tokens"] = served.Sum(step => step.Graph?["wholeFileReads"]?["tokens"]?.GetValue<int>() ?? 0),
                },
                ["outlinedReads"] = new JsonObject
                {
                    ["count"] = served.Sum(step => step.Graph?["outlinedReads"]?["count"]?.GetValue<int>() ?? 0),
                    ["tokens"] = served.Sum(step => step.Graph?["outlinedReads"]?["tokens"]?.GetValue<int>() ?? 0),
                    ["outlineTokens"] = served.Sum(step => step.Graph?["outlinedReads"]?["outlineTokens"]?.GetValue<int>() ?? 0),
                },
                ["escapes"] = new JsonObject
                {
                    ["count"] = served.Sum(step => step.Graph?["escapes"]?["count"]?.GetValue<int>() ?? 0),
                    ["tokens"] = served.Sum(step => step.Graph?["escapes"]?["tokens"]?.GetValue<int>() ?? 0),
                    ["lowConfidence"] = served.Sum(step => step.Graph?["escapes"]?["lowConfidence"]?.GetValue<int>() ?? 0),
                    ["stated"] = served.Sum(step => step.Graph?["escapes"]?["stated"]?.GetValue<int>() ?? 0),
                },
            };
    }

    /// <summary>One row of the steps table, its id the instance's whole spelling (<paramref name="ids"/>): the instance's own numbers, said shortly, with how it ended or why it did not run.</summary>
    private static JsonObject RowOf(FlowStepRecord step, FlowQuestionsFile? questions, FlowInstanceTree ids, DateTimeOffset? at)
    {
        var measure = step.Measure;

        return new JsonObject
        {
            ["id"] = ids.Spelt(step.Instance),
            ["step"] = ids.Spelt(step.Instance),
            ["type"] = step.Type,
            ["state"] = step.State,
            ["tries"] = measure?.Attempts is { Count: > 1 } count ? count.Count : null,
            ["waited"] = WaitsSaid(measure?.Waited ?? []),
            ["ran"] = IsMeasured(step) ? SecondsOf(RanOf(step, at)) : null,
            ["model"] = measure?.Attempts is { Count: > 0 } attempts ? attempts[^1].Model : null,
            // With its advice's, as its dollars are and as the budget counts both.
            ["tokens"] = measure?.Totals?.Tokens is not null || measure?.Advice?.Tokens is not null ? measure!.Spent.Tokens : null,
            ["usd"] = measure?.Totals?.Usd is not null || measure?.Advice?.Usd is not null ? Math.Round(measure!.Spent.Dollars.Counted, 4, MidpointRounding.AwayFromZero) : null,
            ["uncounted"] = measure?.Spent.Dollars.Uncounted,
            ["exit"] = step.Exit,
            ["error"] = step.Error,
            ["handler"] = step.HandledBy,
            ["checkedIn"] = step.CheckedIn is { } visit ? ids.Spelt(visit) : null,
            ["skipped"] = step.SkippedBecause ?? step.NotRunBecause ?? (step.Failure == "passedOver" ? "passed over" : null),
            ["graph"] = step.Graph?.Copy(),
            ["pausedOn"] = step.Question is { } waiting && questions is not null && questions.Of(waiting) is { State: "open" } ? waiting : null,
        };
    }

    /// <summary>
    /// The chain of <c>dependsOn</c> whose times add to the most a faster run must shorten, step by step with what each
    /// waited for: the longest road through the run's ended instances, each weighed by its own work - its runs and its
    /// waits for room, never a person's wait or a pause. An instance is read through the run's instances
    /// (<see cref="FlowInstanceTree"/>) and the declaration its record says it is of, and linked from the instances in its own
    /// scope its declaration names - the latest visit of each that ended before it began, a group named read as every
    /// instance inside that visit - from what its group was linked from where nothing in its scope comes before it, from the
    /// iteration before its own in a <c>repeat</c>, from the instance whose ending raised it, and - a visit after the first -
    /// from what ended last in its scope before it, which sent it back. A group is read through two nodes of its own: one that
    /// comes after its own ended steps and the node of each group inside it that holds one, and one that comes before its
    /// steps, linked from what the group itself is linked from - so what comes before a group is found once for all its steps,
    /// and each link of the run's tree is read once however deep it nests. The road is walked once in the order of those links,
    /// each link read once, so the walk is linear in the run's instances and links. Ties read one way, in the order the run made
    /// its instances - a group's by the instance its own road ends at - so the road is the same whichever way the run names
    /// them. Empty where nothing ended.
    /// </summary>
    internal static JsonArray CriticalPathOf(FlowPlaced placed, FlowInstanceTree ids, DateTimeOffset? at)
    {
        // What a group's two nodes are named by after its instance's id - what comes after all inside it, and what comes before
        // its steps: a space is in no instance id, so neither is ever taken for one.
        const string GroupMark = " *";
        const string OpeningMark = " ^";
        var path = new JsonArray();
        var records = new Dictionary<string, FlowStepRecord>(StringComparer.Ordinal);

        // Each instance's place among the run's, in the order it made them, which every tie reads; what it holds no record of
        // stands after every one it does.
        var made = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var step in placed.Flow.Steps.Where(step => ids.Reads(step.Instance)))
        {
            records[step.Instance] = step;
            _ = made.TryAdd(step.Instance, made.Count);
        }

        var leaves = records.Values.Where(step => !step.Group && step.StartedAt is not null && step.FinishedAt is not null).ToDictionary(step => step.Instance, StringComparer.Ordinal);

        // Each scope's ended members, and each step's in its scope (a newline is in no instance id), in the order they ended -
        // every one indexed once. An iteration or an item is no member of the scope its loop's visit stands in: the visit
        // is, and what comes after the loop comes after every instance inside that visit, though its last item ended in the
        // same second.
        var ended = new Dictionary<string, List<FlowStepRecord>>(StringComparer.Ordinal);
        var endedByName = new Dictionary<string, List<FlowStepRecord>>(StringComparer.Ordinal);

        foreach (var step in records.Values.Where(step => step.FinishedAt is not null && ids.LoopOf(step.Instance) is null))
        {
            var (scope, name, _) = ids.MemberOf(step.Instance);

            foreach (var (index, key) in new[] { (ended, scope), (endedByName, $"{scope}\n{name}") })
            {
                if (!index.TryGetValue(key, out var list))
                {
                    index[key] = list = [];
                }

                list.Add(step);
            }
        }

        foreach (var list in ended.Values.Concat(endedByName.Values))
        {
            list.Sort((one, other) => one.FinishedAt!.Value.CompareTo(other.FinishedAt!.Value) is var by and not 0 ? by : made[one.Instance].CompareTo(made[other.Instance]));
        }

        // Each group instance's ended steps and the groups inside it that hold one.
        var inside = ids.HeldAround(leaves.Keys);

        // The links: each leaf from what came before it, a group's leaves read through one node of its own, and what came before
        // the group through another, each made once. In the order the steps began, so a group whose record says no start - an
        // iteration or an item an earlier release kept none of - opened as the first of its steps did.
        var before = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var groupNodes = new HashSet<string>(StringComparer.Ordinal);
        var openings = new HashSet<string>(StringComparer.Ordinal);

        foreach (var leaf in leaves.Values.OrderBy(leaf => leaf.StartedAt!.Value))
        {
            Link(leaf);
        }

        // The longest road ending at each node, walked in the order of the links (Kahn's): a node is weighed once all it
        // comes after are; a cycle a damaged record could leave is never walked.
        var after = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var waiting = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var (node, predecessors) in before)
        {
            waiting[node] = predecessors.Count;

            foreach (var predecessor in Work.Each(predecessors))
            {
                if (!after.TryGetValue(predecessor, out var next))
                {
                    after[predecessor] = next = [];
                }

                next.Add(node);
            }
        }

        // Each node's longest road: its weight, the node it comes from, and the instance it ends at - a group's ties read by
        // that one, as though its node came after every ended step inside it. What comes before a group is no link of a road:
        // what its node comes from is read in its place, by each step first in the group, as its own.
        var ready = new Queue<string>(before.Keys.Where(node => waiting[node] == 0));
        var best = new Dictionary<string, (double Weight, string? From, string? Leaf)>(StringComparer.Ordinal);

        while (ready.TryDequeue(out var node))
        {
            var group = groupNodes.Contains(node);
            var from = Work.Each(before[node])
                .Select(id => openings.Contains(id) ? best[id].From : id)
                .OfType<string>()
                .OrderByDescending(id => best[id].Weight)
                .ThenBy(id => MadeAt(group ? best[id].Leaf : id))
                .FirstOrDefault();

            best[node] = leaves.TryGetValue(node, out var own)
                ? ((from is null ? 0 : best[from].Weight) + WeightOf(own, at), from, node)
                : (from is null ? 0 : best[from].Weight, from, from is null ? null : best[from].Leaf);

            foreach (var next in after.GetValueOrDefault(node) ?? [])
            {
                if (--waiting[next] == 0)
                {
                    ready.Enqueue(next);
                }
            }
        }

        var weighed = best.Where(pair => leaves.ContainsKey(pair.Key)).ToList();

        if (weighed.Count == 0)
        {
            return path;
        }

        var chain = new List<string>();

        for (var node = weighed.OrderByDescending(pair => pair.Value.Weight).ThenBy(pair => MadeAt(pair.Key)).First().Key; node is not null; node = best[node].From)
        {
            if (leaves.ContainsKey(node))
            {
                chain.Add(node);
            }
        }

        chain.Reverse();

        foreach (var instance in chain)
        {
            var measure = leaves[instance].Measure;

            path.Add(new JsonObject
            {
                ["id"] = ids.Spelt(instance),
                ["step"] = ids.Spelt(instance),
                ["seconds"] = Seconds(RanOf(leaves[instance], at)),
                ["waited"] = WaitsSaid((measure?.Waited ?? []).OrderByDescending(wait => wait.Seconds).ThenBy(wait => wait.Cause, StringComparer.Ordinal)),
            });
        }

        return path;

        // Where a node stands among the run's instances, in the order it made them: a group's node where its group does, and no
        // node before every one.
        int MadeAt(string? node)
            => node is null ? -1
                : made.GetValueOrDefault(groupNodes.Contains(node) ? node[..^GroupMark.Length] : node, int.MaxValue);

        // Links <leaf> from the instances - and the group nodes - that come before it, as its record, its declaration and its
        // scope say. The first of its scope is preceded by what precedes the scope's own instance: the scope's node, linked the
        // same way the first time a step asks, and so on out, in a loop however deep the scopes nest, to the first one linked.
        void Link(FlowStepRecord leaf)
        {
            var (node, instance, began) = (leaf.Instance, leaf.Instance, leaf.StartedAt!.Value);

            while (true)
            {
                Work.Step();

                var (scope, _, visit) = ids.MemberOf(instance);
                var record = records.GetValueOrDefault(instance);
                var links = new List<string?>();

                // The instance whose ending raised it - a handler's source, the step whose failure a recovery took.
                if (record?.RaisedBy is { } raiser && records.TryGetValue(raiser, out var raised) && raised.FinishedAt <= began)
                {
                    links.Add(NodeOf(raiser));
                }

                // A visit after the first was sent back to: what ended last in its own scope before it began sent it.
                if (record is not null && visit > 1 && LastEndedIn(ended.GetValueOrDefault(scope), began, except: instance) is { } sender)
                {
                    links.Add(NodeOf(sender));
                }

                var found = false;

                // Its declaration as its record holds it, never as its id spells it: a step of a recovery stands where the failure
                // was taken.
                foreach (var dependency in Work.Each(record is null ? [] : placed.PlaceOf(record).Step.DependsOn ?? []))
                {
                    if (LastEndedIn(endedByName.GetValueOrDefault($"{scope}\n{dependency}"), began) is { } named)
                    {
                        found = true;
                        links.Add(NodeOf(named));
                    }
                }

                var opening = scope + OpeningMark;
                var first = !found && scope.Length > 0;

                before[node] = [.. links.Append(first ? opening : null).OfType<string>().Distinct(StringComparer.Ordinal)];

                if (!first || !openings.Add(opening))
                {
                    return;
                }

                // What comes before the scope: the iteration before its own in a repeat, or what its group was linked from.
                if (ids.IterationOf(scope) is > 1 and var iteration)
                {
                    before[opening] = [GroupNode(ids.WithIteration(scope, iteration - 1))];
                    return;
                }

                (node, instance) = (opening, ids.LoopOf(scope) ?? scope);
                began = records.GetValueOrDefault(instance)?.StartedAt is { } opened && opened < began ? opened : began;
            }
        }

        // An ended instance as a node of the road: a leaf as itself, a group as the node its leaves all come before; null
        // for one that never started, which no road runs through.
        string? NodeOf(string instance)
            => records[instance].Group ? GroupNode(instance) : leaves.ContainsKey(instance) ? instance : null;

        // The node every ended leaf inside <group> comes before - through its own ended steps and the node of each group
        // inside it that holds one - made once with every node inside it.
        string GroupNode(string group)
        {
            var unmade = new Stack<string>([group]);

            while (unmade.TryPop(out var next))
            {
                if (groupNodes.Add(next + GroupMark))
                {
                    var held = inside[next];
                    before[next + GroupMark] = [.. Work.Each(held).Select(child => leaves.ContainsKey(child) ? child : child + GroupMark)];

                    foreach (var child in held.Where(child => !leaves.ContainsKey(child)))
                    {
                        unmade.Push(child);
                    }
                }
            }

            return group + GroupMark;
        }

        // The instance of <list> - in the order they ended - other than <except> that ended last at or before <began>:
        // a step's latest visit, or what sent a visit back.
        static string? LastEndedIn(List<FlowStepRecord>? list, DateTimeOffset began, string? except = null)
        {
            if (list is null)
            {
                return null;
            }

            // The first that ended after <began>, by halves; every one before it ended at or before.
            var (low, high) = (0, list.Count);

            while (low < high)
            {
                var middle = (low + high) / 2;
                (low, high) = list[middle].FinishedAt <= began ? (middle + 1, high) : (low, middle);
            }

            return low > 0 && list[low - 1].Instance == except ? (low > 1 ? list[low - 2].Instance : null)
                : low > 0 ? list[low - 1].Instance
                : null;
        }
    }

    /// <summary>
    /// What the critical path weighs an ended instance by: the time it ran (<see cref="RanOf"/>) and its waits for room - the
    /// run's and the machine's pace - never a person's wait or a pause. Its wall time, where nothing measured what it ran
    /// (<see cref="IsMeasured"/>), holds its waits already.
    /// </summary>
    private static double WeightOf(FlowStepRecord step, DateTimeOffset? at)
        => RanOf(step, at) + (IsMeasured(step) ? (step.Measure!.Waited ?? []).Where(wait => FlowWaits.ForRoom(wait.Cause)).Sum(wait => wait.Seconds) : 0);

    /// <summary>Whether the instance's measure keeps the runs of an attempt.</summary>
    private static bool HasRuns(FlowStepRecord step) => step.Measure?.Attempts?.Any(attempt => attempt.Runs is { Count: > 0 }) == true;

    /// <summary>Whether the instance's measure holds the time it ran: summed, or by its runs.</summary>
    private static bool IsMeasured(FlowStepRecord step) => step.Measure?.Ran is not null || HasRuns(step);

    /// <summary>
    /// The time an instance ran, the one number every figure of the report says of it - its row, the critical path, the slowest steps - with no wait in it,
    /// for room or for a person. Where nothing measured it (<see cref="IsMeasured"/>) it is its wall time, waits and all, which its row
    /// leaves out and the slowest steps say as what it is; and none where it has not ended either. Its
    /// runs are what its measure says they took (<see cref="FlowStepMeasure.Ran"/>, the one owner of a step's run time,
    /// the seconds the engine counted as each closed - a record says the runs' times to the second), and its open run what
    /// it would take closed at <paramref name="at"/> (<see cref="FlowStepAttempt.Closing"/>), never the runs' times summed
    /// again. One look at the attempt that may be running: a step runs one attempt at a time, its last.
    /// </summary>
    private static double RanOf(FlowStepRecord step, DateTimeOffset? at)
        => HasRuns(step) ? (step.Measure!.Ran ?? 0) + (at is { } now ? step.Measure.Attempts![^1].Closing(now) ?? 0 : 0)
            : step.Measure?.Ran ?? (step.StartedAt is { } began && step.FinishedAt is { } ended && ended > began ? (ended - began).TotalSeconds : 0);

    /// <summary>
    /// Every attempt of each step that ran more than one, in order, each with its own id
    /// (<c>&lt;instance&gt;@&lt;attempt&gt;</c>): how it ended and why - the engine's process ended, a stop, a failure - with its
    /// code, how long it ran, the model that served it and what it spent, so why a step ran again is read in the report and
    /// looked for in no record. An agent's attempt no turn's usage was reported of says that its spend is not known, for the
    /// run's totals hold none of it. A step that ran one attempt has its row alone.
    /// </summary>
    private static IEnumerable<JsonObject> AttemptsOf(IReadOnlyList<FlowStepRecord> steps, FlowInstanceTree ids)
        => steps
            .Where(step => step.Measure?.Attempts is { Count: > 1 })
            .SelectMany(step => step.Measure!.Attempts!.Select(attempt => new JsonObject
            {
                ["id"] = $"{ids.Spelt(step.Instance)}@{attempt.N.ToString(CultureInfo.InvariantCulture)}",
                ["step"] = ids.Spelt(step.Instance),
                ["attempt"] = attempt.N,
                ["ended"] = attempt.Outcome,
                ["why"] = attempt.Error ?? attempt.Cause,
                ["exit"] = attempt.Exit,
                ["ranSeconds"] = attempt.Ran is { } ran ? Seconds(ran) : null,
                ["model"] = attempt.Model,
                ["tokens"] = attempt.Tokens?.AllTokens,
                ["usd"] = attempt.Usd is { } usd ? Math.Round(usd, 4, MidpointRounding.AwayFromZero) : null,
                ["uncounted"] = attempt.Uncounted ?? (attempt is { Model: not null, Tokens: null, HasEnded: true } ? NoUsage : null),
            }));

    /// <summary>
    /// Each leg whose tests an attempt of a step ran in shards, with its own id (<c>&lt;instance&gt;@&lt;attempt&gt;/&lt;leg&gt;</c>): how many its tests were dealt to, each that ran - how long, what it came to, how many units it was
    /// dealt - and which was the slowest and which the fastest, the first of those alike. So a leg one shard holds up, or one red shard of many, is read in the report. A leg that was not split has none.
    /// </summary>
    private static IEnumerable<JsonObject> ShardsOf(IReadOnlyList<FlowStepRecord> steps, FlowInstanceTree ids)
        => steps.SelectMany(step => (step.Measure?.Attempts ?? []).SelectMany(attempt => (attempt.Legs ?? []).Where(leg => leg.Shards is { Count: > 0 }).Select(leg => new JsonObject
        {
            ["id"] = $"{ids.Spelt(step.Instance)}@{attempt.N.ToString(CultureInfo.InvariantCulture)}/{leg.Leg}",
            ["step"] = ids.Spelt(step.Instance),
            ["attempt"] = attempt.N,
            ["leg"] = leg.Leg,
            ["count"] = leg.Shards![0].Count,
            ["slowest"] = leg.Shards.MaxBy(shard => shard.Seconds)!.Index,
            ["fastest"] = leg.Shards.MinBy(shard => shard.Seconds)!.Index,
            ["shards"] = new JsonArray([.. leg.Shards.Select(shard => (JsonNode)new JsonObject
            {
                ["index"] = shard.Index,
                ["seconds"] = Seconds(shard.Seconds),
                ["verdict"] = shard.Verdict,
                ["units"] = shard.Units,
            })]),
        })));

    /// <summary>One leg's shards as a person reads them: how many, the slowest and the fastest with their times, and each that did not pass.</summary>
    private static string ShardsSaid(JsonNode leg)
    {
        var shards = leg["shards"]!.AsArray();
        var count = leg["count"]!.GetValue<int>();
        var failed = shards.Where(shard => shard!["verdict"]!.GetValue<string>() != Execution.Verdicts.Display(Execution.LegVerdict.Passed)).Select(shard => $"{Named(shard!["index"]!.GetValue<int>())} {shard["verdict"]!.GetValue<string>()}").ToList();

        return $"{leg["id"]!.GetValue<string>()}: {ReportText.Counted(count, "shard")}"
            + (shards.Count == count ? string.Empty : $", {shards.Count.ToString(CultureInfo.InvariantCulture)} of them run")
            + (shards.Count == 1 ? $", {TimeOf("slowest")}" : $"; slowest {TimeOf("slowest")}, fastest {TimeOf("fastest")}")
            + (failed.Count == 0 ? string.Empty : $"; {string.Join(", ", failed)}");

        string Named(int index) => $"{index.ToString(CultureInfo.InvariantCulture)}/{count.ToString(CultureInfo.InvariantCulture)}";

        string TimeOf(string which)
        {
            var index = leg[which]!.GetValue<int>();
            var shard = shards.First(shard => shard!["index"]!.GetValue<int>() == index)!;

            return $"{Named(index)} {SecondsSaid(shard["seconds"]!.GetValue<double>())} of {ReportText.Counted(shard["units"]!.GetValue<int>(), "unit")}";
        }
    }

    /// <summary>What an agent's attempt that ended with no turn's usage reported says of its spend.</summary>
    private const string NoUsage = "no turn of it was reported whole, so what it spent is not known";

    /// <summary>How an attempt ended, as a report's words say it: its outcome and why, where its record says why; still open, where it holds no outcome.</summary>
    /// <param name="outcome">The attempt's outcome, as its record names it.</param>
    /// <param name="why">Why it ended so; null where its record says nothing.</param>
    private static string EndedSaid(string? outcome, string? why)
        => (outcome is null ? "has not ended" : $"ended {outcome.ToLowerInvariant()}") + (why is null ? string.Empty : $" ({why})");

    /// <summary>One attempt of a step that ran more than one, said as a person reads it: its id, how it ended and why, how long it ran and what it spent.</summary>
    private static string AttemptSaid(JsonNode attempt)
        => $"{attempt["id"]!.GetValue<string>()} {EndedSaid(attempt["ended"]?.GetValue<string>(), attempt["why"]?.GetValue<string>())}"
            + (attempt["exit"] is { } exit ? $", exit {Said(exit)}" : string.Empty)
            + (attempt["ranSeconds"] is { } ran ? $", ran {SecondsSaid(ran.GetValue<double>())}" : string.Empty)
            + (attempt["model"] is { } model ? $", on {model.GetValue<string>()}" : string.Empty)
            + (attempt["tokens"] is JsonValue tokens ? $", {TokensOf(tokens)}" : string.Empty)
            + (attempt["usd"] is { } usd ? $", {UsdOf(usd.GetValue<double>())}" : string.Empty)
            + (attempt["uncounted"] is { } uncounted ? $"; {uncounted.GetValue<string>()}" : string.Empty);

    /// <summary>
    /// The run's codebase graph figures said as a person reads them: each count with what it counts, by the report's one
    /// table of units (<see cref="Units"/>), its tokens beside it, and what is nought left out, so a graph no step asked
    /// anything of is said as that alone.
    /// </summary>
    /// <param name="graph">The totals' graph (<see cref="GraphOf"/>).</param>
    private static string GraphSaid(JsonObject graph)
    {
        var said = new List<string>();

        // The figure at a path below the graph, and that figure said in its unit; null where it is nought.
        JsonValue? At(string path) => path.Split('.').Aggregate((JsonNode?)graph, (node, name) => node?[name]) as JsonValue;
        string? In(string path) => At(path) is { } value && value.GetValue<int>() > 0 ? SaidIn(UnitOf($"totals.graph.{path}")!, value, path) : null;

        // A count with, in brackets, what more there is to say of it.
        void Add(string? count, params string?[] more)
        {
            if (count is not null)
            {
                said.Add(more.OfType<string>().ToList() is { Count: > 0 } held ? $"{count} ({string.Join(", ", held)})" : count);
            }
        }

        Add(In("packTokens") is { } packs ? $"{packs} of packs handed" : null);
        Add(In("pulled.map.pages"), In("pulled.map.tokens"));
        Add(In("pulled.pack.pages"), In("pulled.pack.tokens"), In("pulled.pack.nodes"), In("pulled.pack.used"));
        Add(In("calls"), In("servedTokens") is { } served ? $"{served} served" : null, In("bodies"), In("textHits"));
        Add(In("edits.made"));
        Add(In("edits.refused"));
        Add(In("wholeFileReads.count"), In("wholeFileReads.tokens"));
        Add(In("outlinedReads.count"), In("outlinedReads.tokens"), In("outlinedReads.outlineTokens") is { } outlines ? $"{outlines} of outlines" : null);
        Add(In("escapes.count"), In("escapes.tokens"), In("escapes.lowConfidence"), In("escapes.stated"));

        return $"{Said(graph["steps"])} {(graph["steps"]!.GetValue<int>() == 1 ? "step" : "steps")} given a graph: "
            + (said.Count > 0 ? string.Join(", ", said) : "none asked it anything")
            + (graph["partial"] is JsonArray { Count: > 0 } partial ? $"; partial: {string.Join(", ", partial.Select(Said))}" : string.Empty);
    }

    /// <summary>
    /// Every attempt that failed, each with its own id (<c>&lt;instance&gt;@&lt;attempt&gt;</c>): its code, why it ended, its
    /// error, the exception it threw where one did - its type, message, stack and causes as the attempt keeps them - the
    /// first error its digests read as it ended, what handled the step, and the question its ending raised - each the
    /// attempt's own, as its entry keeps it, never the step's last attempt's or its newest question.
    /// </summary>
    private static IEnumerable<JsonObject> ErrorsOf(FlowRunReportSource source)
        => ErrorsOf(source.Flow.Steps, FlowInstanceTree.Of(source.Flow));

    /// <summary>Every failed attempt of <paramref name="steps"/>, each named by its step's spelling (<paramref name="ids"/>).</summary>
    private static IEnumerable<JsonObject> ErrorsOf(IReadOnlyList<FlowStepRecord> steps, FlowInstanceTree ids)
        => steps
            .SelectMany(step => (step.Measure?.Attempts ?? []).Where(attempt => attempt.Outcome == nameof(FlowInstanceState.Failed))
                .Select(attempt => (step, attempt)))
            .Select(failed => new JsonObject
            {
                ["id"] = $"{ids.Spelt(failed.step.Instance)}@{failed.attempt.N.ToString(CultureInfo.InvariantCulture)}",
                ["step"] = ids.Spelt(failed.step.Instance),
                ["attempt"] = failed.attempt.N,
                ["exit"] = failed.attempt.Exit,
                ["cause"] = failed.attempt.Cause,
                ["error"] = failed.attempt.Error ?? failed.step.Error,
                ["exception"] = failed.attempt.Exception is { } thrown ? JsonDepth.ToNode(thrown, FileSystem.JsonStateFile.Options) : null,
                ["firstError"] = failed.attempt.FirstError?.Copy(),
                ["handledBy"] = failed.step.HandledBy,
                ["question"] = failed.attempt.Question,
            });

    /// <summary>
    /// Every attempt that answered what is kept nowhere in the run's record of affected tests - its result, where the entry
    /// it kept its units in was taken out while it ran or the key holds another owner's units since; the units its check
    /// named, where the engine's own ending stood in the place of their refusal - or whose runner did not end within the
    /// drain's bound of a stop or of its time limit, what its answer would keep (<see cref="FlowStepRun.AnswerKeeps"/>), for
    /// no answer came - each with its own id
    /// (<c>&lt;instance&gt;@&lt;attempt&gt;</c>) and what and why, as its entry keeps it (<see cref="FlowStepAttempt.KeptNowhere"/>):
    /// each the attempt's own, however it ended, never the step's last attempt's.
    /// </summary>
    private static IEnumerable<JsonObject> KeptNowhereOf(FlowRunReportSource source)
        => KeptNowhereOf(source.Flow.Steps, FlowInstanceTree.Of(source.Flow));

    /// <summary>Every attempt of <paramref name="steps"/> that answered what is kept nowhere, each named by its step's spelling (<paramref name="ids"/>).</summary>
    private static IEnumerable<JsonObject> KeptNowhereOf(IReadOnlyList<FlowStepRecord> steps, FlowInstanceTree ids)
        => steps
            .SelectMany(step => (step.Measure?.Attempts ?? []).Where(attempt => attempt.KeptNowhere is not null).Select(attempt => new JsonObject
            {
                ["id"] = $"{ids.Spelt(step.Instance)}@{attempt.N.ToString(CultureInfo.InvariantCulture)}",
                ["step"] = ids.Spelt(step.Instance),
                ["attempt"] = attempt.N,
                ["said"] = attempt.KeptNowhere,
            }));

    /// <summary>Every question a person was asked: when, how long it waited (<see cref="PersonWaitOf"/>), the recommendation it was shown, and its first answer.</summary>
    private static IEnumerable<JsonObject> PeopleOf(FlowRunReportSource source, DateTimeOffset? at)
        => (source.Questions?.Questions ?? [])
            .OrderBy(question => question.Id, StringComparer.Ordinal)
            .Select(question =>
            {
                var answer = question.Answers.Count > 0 ? question.Answers[0] : null;

                return new JsonObject
                {
                    ["id"] = question.Id,
                    ["question"] = question.Id,
                    ["kind"] = question.Kind,
                    ["type"] = question.Type ?? FlowQuestions.How,
                    ["askedAt"] = FlowTimeConverter.Written(question.RaisedAt),
                    ["waitedSeconds"] = PersonWaitOf(question, at) is { } waited ? Seconds(waited.TotalSeconds) : null,
                    ["answered"] = answer?.Shown,
                    ["plan"] = FlowReports.PlanOf(question, source.Layout),
                    ["by"] = answer is { } saidBy ? QuestionsText.Who(saidBy.By) : null,
                    ["recommendation"] = question.Recommendation is { } recommended ? $"{recommended.State}: {recommended.Why}" : null,
                };
            });

    /// <summary>
    /// What the run's reviews converged to: its loops' leftovers, the classes its work closed, each item's counts, the
    /// classes its reviews reopened, its hotspots and the issues it carried to a later round - each row with an id of its
    /// own, one across the section: its list, the item, step or agent that said it, and what it is of
    /// (<c>hotspots:&lt;item&gt;:&lt;class&gt;:&lt;path&gt;</c>), an item's class among its counts the item's and its class
    /// (<c>items:&lt;item&gt;:&lt;class&gt;</c>).
    /// </summary>
    /// <param name="source">The run's records.</param>
    /// <param name="ids">The run's instances.</param>
    /// <param name="notes">The report's notes, which a count left out of an item's counts joins.</param>
    private static JsonObject ConvergenceOf(FlowRunReportSource source, FlowInstanceTree ids, JsonArray notes)
    {
        var convergence = new JsonObject();

        var leftovers = source.Flow.Steps.Where(step => step.Leftover is not null).ToList();

        if (leftovers.Count > 0)
        {
            convergence["loopsLeft"] = new JsonArray([.. leftovers.Select(step => new JsonObject
            {
                ["id"] = $"loopsLeft:{ids.Spelt(step.Instance)}",
                ["step"] = ids.Spelt(step.Instance),
                ["left"] = FlowValue.Of(step.Leftover!.Copy()).AsTemplateText(),
            })]);
        }

        // What the run's items closed, so a repository can see whether its rounds converge: each class's claim as its
        // item's newest class-closure check judged the record, by the one owner the run's words say it by too.
        var closing = ClosingOf(source);
        var closed = FlowClosureRecords.ClaimsOf(closing);

        if (closed.Count > 0)
        {
            convergence["classesClosed"] = new JsonArray([.. closed.Select(@class => new JsonObject
            {
                ["id"] = $"classesClosed:{@class.Item}:{@class.Class}",
                ["item"] = @class.Item,
                ["class"] = @class.Class,
                ["claim"] = @class.Claim,
            })]);
        }

        // What each item's work did to its classes, by the same owner and in the same words as the run's {run.counts}: a class's
        // cells pinned that do not read, whoever wrote the check's output, left out of its item's counts and said in the
        // report's notes.
        var (items, uncounted) = FlowClosureRecords.ItemsOf(closing, Making);

        foreach (var note in uncounted)
        {
            notes.Add(note);
        }

        if (items.Count > 0)
        {
            convergence["items"] = new JsonArray([.. items.Select(item =>
            {
                var row = item.ToJson();
                row.Insert(0, "id", $"items:{item.Item}");

                foreach (var (@class, written) in item.Classes.Zip(row["classes"]!.AsArray().OfType<JsonObject>()))
                {
                    written.Insert(0, "id", $"items:{item.Item}:{@class.Class}");
                }

                return row;
            })]);
        }

        // The classes the reviews reopened, by each item's ledger - the one count of them, read by the signals too - in
        // the order of their agents and classes, whatever order the ledgers' files are listed in.
        var reopened = (source.Ledgers ?? [])
            .SelectMany(ledger => ledger.Ledger.Classes.Select(entry => (ledger.Agent, entry.Class, Reopens: entry.Reopens.ToString(CultureInfo.InvariantCulture))))
            .OrderBy(entry => entry.Agent, StringComparer.Ordinal)
            .ThenBy(entry => entry.Class, StringComparer.Ordinal)
            .ToList();

        if (reopened.Count > 0)
        {
            convergence["classesReopened"] = new JsonArray([.. reopened.Select(@class => new JsonObject
            {
                ["id"] = $"classesReopened:{@class.Agent}:{@class.Class}",
                ["agent"] = @class.Agent,
                ["class"] = @class.Class,
                ["reopens"] = @class.Reopens,
            })]);
        }

        var hotspots = FlowClosureRecords.HotspotsOf(closing, Making);

        if (hotspots.Count > 0)
        {
            convergence["hotspots"] = new JsonArray([.. hotspots.Select(hotspot => new JsonObject
            {
                ["id"] = $"hotspots:{hotspot.Item}:{hotspot.Hotspot.Class}:{hotspot.Hotspot.Path}",
                ["item"] = hotspot.Item,
                ["class"] = hotspot.Hotspot.Class,
                ["path"] = hotspot.Hotspot.Path,
                ["touches"] = hotspot.Hotspot.Touches.ToString(CultureInfo.InvariantCulture),
            })]);
        }

        // Each issue the run carried to a later round, as its list of them says what became of it: fixed there by the work
        // item that settled it, taken up before it by a triage of the same issue, or left owed.
        if (source.NextRound is { Issues.Count: > 0 } next)
        {
            var triages = source.Flow.Steps.Where(step => step.Issue is not null).Select(step => step.Instance).ToHashSet(StringComparer.Ordinal);
            convergence["nextRound"] = new JsonArray([.. next.Issues.Select(issue => (JsonNode?)new JsonObject
            {
                ["id"] = $"nextRound:{issue.Id}",
                ["issue"] = issue.Id,
                ["said"] = issue.Said(ids, byATriage: issue.SettledBy is { } settler && triages.Contains(settler)),
                ["settledBy"] = issue.SettledBy is { } settled ? ids.Said(settled) : null,
            })]);
        }

        return convergence;
    }

    /// <summary>What the report is, as the refusal of a count below none its closure records hold says it is not made.</summary>
    private const string Making = "the run's report";

    /// <summary>The run's steps as the one owner of what its closure checks and routings say gathers them (<see cref="FlowClosureRecords"/>).</summary>
    private static IReadOnlyList<FlowClosureRecords.Step> ClosingOf(FlowRunReportSource source)
    {
        var items = FlowItems.Of(source.Flow);

        return [.. source.Flow.Steps.Select(step
            => new FlowClosureRecords.Step(items.Ids.Said(step.Instance), items.Ids.Said(items.KnownItemOf(step.Instance)), step.Group ? null : step.Type, step.State == nameof(FlowInstanceState.Done), step.Output))];
    }

    /// <summary>Each signal with its id: its kind and its place among that kind's signals, from 1.</summary>
    private static IEnumerable<(string Id, string Kind, IReadOnlyList<string> Steps, string Said)> Numbered(IEnumerable<FlowReportSignal> signals)
    {
        var counted = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var signal in signals)
        {
            var n = counted[signal.Kind] = counted.GetValueOrDefault(signal.Kind) + 1;
            yield return ($"{signal.Kind}#{n.ToString(CultureInfo.InvariantCulture)}", signal.Kind, signal.Steps, signal.Said);
        }
    }

    /// <summary>The deterministic flags a reader starts from, each naming its steps and its numbers.</summary>
    private static IEnumerable<FlowReportSignal> SignalsOf(FlowRunReportSource source, IReadOnlyList<FlowStepRecord> steps, FlowReportThresholds thresholds, DateTimeOffset? at)
    {
        // Each signal names its step by its whole spelling, and steps that tie are read in the order of their spellings.
        var ids = FlowInstanceTree.Of(source.Flow);

        foreach (var slow in steps.Where(step => !step.Group).Select(step => (Step: step, Ran: RanOf(step, at))).OrderByDescending(step => step.Ran).ThenBy(step => ids.Spelt(step.Step.Instance), StringComparer.Ordinal).Take(thresholds.Top).Where(step => Seconds(step.Ran) > 0))
        {
            yield return new("slowestStep", [ids.Spelt(slow.Step.Instance)], $"{ids.Spelt(slow.Step.Instance)} took {SecondsSaid(slow.Ran)} {(IsMeasured(slow.Step) ? "of run time" : "from its start to its end, its waits in it: its run time was not measured")}");
        }

        // The time a wait is a share of, its waits inside it: a step's wall time where its records hold both ends, else what its measure sums.
        var whole = steps.Where(step => !step.Group).Select(step => (Step: step, Whole: step.StartedAt is { } began && step.FinishedAt is { } ended && ended > began
            ? (ended - began).TotalSeconds
            : (step.Measure?.Ran ?? 0) + (step.Measure?.Waited?.Sum(wait => wait.Seconds) ?? 0) + (step.Measure?.Paused ?? 0))).ToList();

        foreach (var dear in steps.OrderByDescending(CostOf).ThenBy(step => ids.Spelt(step.Instance), StringComparer.Ordinal).Take(thresholds.Top).Where(step => CostOf(step) > 0))
        {
            yield return new("mostExpensiveStep", [ids.Spelt(dear.Instance)], $"{ids.Spelt(dear.Instance)} cost {UsdOf(CostOf(dear))}");
        }

        foreach (var retried in steps.Where(step => step.Measure?.Attempts is { Count: > 1 }).OrderByDescending(step => step.Measure!.Attempts!.Count).ThenBy(step => ids.Spelt(step.Instance), StringComparer.Ordinal).Take(thresholds.Top))
        {
            // What ended each attempt before its last, so why the step ran again is read here and looked for in no record.
            var attempts = retried.Measure!.Attempts!;
            var ended = string.Join("; ", attempts.Take(attempts.Count - 1).Select(attempt => $"attempt {attempt.N.ToString(CultureInfo.InvariantCulture)} {EndedSaid(attempt.Outcome, attempt.Error ?? attempt.Cause)}"));
            yield return new("retriedStep", [ids.Spelt(retried.Instance)], $"{ids.Spelt(retried.Instance)} ran {attempts.Count.ToString(CultureInfo.InvariantCulture)} attempts: {ended}");
        }

        foreach (var grown in MoreThanOneConversation(steps, ids))
        {
            yield return grown;
        }

        foreach (var moved in steps.SelectMany(step => (step.Measure?.Attempts ?? []).Where(attempt => attempt.FallbackFrom is not null).Select(attempt => (step, attempt))).OrderBy(moved => ids.Spelt(moved.step.Instance), StringComparer.Ordinal).ThenBy(moved => moved.attempt.N))
        {
            yield return new("fallback", [ids.Spelt(moved.step.Instance)], $"{ids.Spelt(moved.step.Instance)} attempt {moved.attempt.N.ToString(CultureInfo.InvariantCulture)} moved from {moved.attempt.FallbackFrom} to {moved.attempt.Model}: {moved.attempt.FallbackReason}");
        }

        var longestPerson = (source.Questions?.Questions ?? [])
            .Select(question => (question, Waited: PersonWaitOf(question, at)))
            .Where(waited => waited.Waited is not null)
            .OrderByDescending(waited => waited.Waited!.Value)
            .ThenBy(waited => waited.question.Id, StringComparer.Ordinal)
            .FirstOrDefault();

        if (longestPerson.question is { } person)
        {
            yield return new("longestWaitForAPerson", [person.Id], $"{person.Id} waited {SecondsSaid(longestPerson.Waited!.Value.TotalSeconds)} for its answer");
        }

        // A step waits for room before it starts too, so the time a wait is a share of runs from when the step was ready: its
        // waits are inside it, and none is over the whole. A wait said as 0.0 s cost nothing a change would have paid for.
        var fromReady = whole
            .Select(step => (step.Step, Whole: step.Step.Measure?.ReadyAt is { } ready && step.Step.FinishedAt is { } ended ? Math.Max(step.Whole, (ended - ready).TotalSeconds) : step.Whole))
            .Where(step => step.Whole > 0 && (step.Step.Measure?.Waited ?? []).Any(wait => FlowWaits.ForRoom(wait.Cause) && IsSaid(wait) && wait.Seconds / step.Whole * 100 > thresholds.QueueSharePercent))
            .OrderBy(step => ids.Spelt(step.Step.Instance), StringComparer.Ordinal);

        foreach (var queued in fromReady)
        {
            var waits = WaitsSaid(queued.Step.Measure!.Waited!.Where(wait => FlowWaits.ForRoom(wait.Cause)));
            yield return new("queueWait", [ids.Spelt(queued.Step.Instance)], $"{ids.Spelt(queued.Step.Instance)} waited {waits}, over {thresholds.QueueSharePercent.ToString(CultureInfo.InvariantCulture)}% of its {SecondsSaid(queued.Whole)}");
        }

        // An attempt of one turn had nothing in the cache to read yet.
        foreach (var cold in steps.SelectMany(step => (step.Measure?.Attempts ?? []).Select(attempt => (step, attempt)))
                     .Where(attempt => attempt.attempt is { Turns: not 1, Tokens: { } tokens } && InputOf(tokens) > thresholds.CacheInputTokens && ShareOf(tokens.CacheReadTokens, InputOf(tokens)) < thresholds.CacheSharePercent)
                     .OrderBy(attempt => ids.Spelt(attempt.step.Instance), StringComparer.Ordinal)
                     .ThenBy(attempt => attempt.attempt.N))
        {
            var tokens = cold.attempt.Tokens!;
            yield return new("cacheShare", [ids.Spelt(cold.step.Instance)], $"{ids.Spelt(cold.step.Instance)} attempt {cold.attempt.N.ToString(CultureInfo.InvariantCulture)} read {PercentOf(ShareOf(tokens.CacheReadTokens, InputOf(tokens)))} of its input from the cache ({tokens.CacheReadTokens.ToString(CultureInfo.InvariantCulture)} of {InputOf(tokens).ToString(CultureInfo.InvariantCulture)} tokens)");
        }

        // A step that read past the depth of one graph answer: its query was too wide, the pages it walked saying so.
        // The step's deepest is the deepest of its attempts, each attempt's own measure naming its own.
        foreach (var wide in steps
                     .Select(step => (step, Deep: (step.Measure?.Attempts ?? []).Select(attempt => attempt.GraphPages?.Deepest).OfType<FlowStepGraphAsk>().OrderByDescending(ask => ask.Page).ThenBy(ask => ask.Op, StringComparer.Ordinal).FirstOrDefault()))
                     .Where(step => step.Deep?.Page > thresholds.GraphPageDepth)
                     .OrderBy(step => ids.Spelt(step.step.Instance), StringComparer.Ordinal))
        {
            var asked = (wide.step.Measure?.Attempts ?? []).Sum(attempt => attempt.GraphPages?.Asked ?? 0);
            yield return new(
                "wideGraphQuery",
                [ids.Spelt(wide.step.Instance)],
                $"{ids.Spelt(wide.step.Instance)} read to page {wide.Deep!.Page.ToString(CultureInfo.InvariantCulture)} of one graph answer ('{wide.Deep.Op}'), past {thresholds.GraphPageDepth.ToString(CultureInfo.InvariantCulture)}, asking {ReportText.Counted(wide.Deep.Asked, "page")} of it and {ReportText.Counted(asked, "page")} in all past the first");
        }

        foreach (var unread in steps.SelectMany(step => (step.Measure?.Attempts ?? []).SelectMany(attempt => (attempt.Legs ?? []).Where(leg => leg.Unparsed > 0).Select(leg => (step, attempt, leg))))
                     .OrderBy(unread => ids.Spelt(unread.step.Instance), StringComparer.Ordinal)
                     .ThenBy(unread => unread.attempt.N)
                     .ThenBy(unread => unread.leg.Leg, StringComparer.Ordinal))
        {
            yield return new("unparsedOutput", [ids.Spelt(unread.step.Instance)], $"{ids.Spelt(unread.step.Instance)} attempt {unread.attempt.N.ToString(CultureInfo.InvariantCulture)}: leg '{unread.leg.Leg}' printed {unread.leg.Unparsed!.Value.ToString(CultureInfo.InvariantCulture)} line(s) that look like errors and no parser read");
        }

        if ((source.Questions?.Questions ?? []).Any(question => question.Kind == "loopBound"))
        {
            yield return new("reviewAtItsBound", [], "a loop reached its bound and asked");
        }

        foreach (var twice in (source.Ledgers ?? [])
                     .SelectMany(ledger => ledger.Ledger.Classes.Where(@class => FlowClosureReopens.AsksItsHomeAudit(@class.Reopens)).Select(@class => (ledger.Agent, @class)))
                     .OrderBy(twice => twice.Agent, StringComparer.Ordinal)
                     .ThenBy(twice => twice.@class.Class, StringComparer.Ordinal))
        {
            yield return new("classReopenedTwice", [], $"'{twice.@class.Class}' of agent '{twice.Agent}' was reopened {ReportText.Times(twice.@class.Reopens)}");
        }

        foreach (var hotspot in steps.Where(step => step.Type == FlowClosureRecords.CheckType && step.Output?["hotspots"] is JsonArray { Count: > 0 }))
        {
            yield return new("hotspot", [ids.Spelt(hotspot.Instance)], $"{ids.Spelt(hotspot.Instance)} named {hotspot.Output!["hotspots"]!.AsArray().Count.ToString(CultureInfo.InvariantCulture)} hotspot(s)");
        }

        foreach (var owed in steps.SelectMany(step => (step.Measure?.Attempts ?? []).Where(attempt => attempt.SpendOwed == true).Select(attempt => (step, attempt)))
                     .OrderBy(owed => ids.Spelt(owed.step.Instance), StringComparer.Ordinal)
                     .ThenBy(owed => owed.attempt.N))
        {
            yield return new(
                "spendOwed",
                [ids.Spelt(owed.step.Instance)],
                $"{ids.Spelt(owed.step.Instance)} attempt {owed.attempt.N.ToString(CultureInfo.InvariantCulture)}: what it spent after its stop may be missing: it is counted as its runner ends, or as the run is resumed");
        }

        if (source.Flow.Spent.Uncounted is { } uncounted)
        {
            yield return new("uncountedSpend", [], $"the run's dollars are not known past {UsdOf(source.Flow.Spent.Usd)}: {uncounted}");
        }

        static double CostOf(FlowStepRecord step) => step.Measure?.Spent.Dollars.Counted ?? 0;
    }

    /// <summary>What is left for a person, as the session's end answers it - one line each.</summary>
    private static IReadOnlyList<string> LeftForAPerson(FlowRunReportSource source)
        => FlowReports.LeftForAPerson(source.Layout, source.Flow, source.Questions, source.EngineOrNone, source.Updates).ToList();

    /// <summary>What the run has spent of its budget, as every document says it.</summary>
    private static JsonObject SpentOf(FlowBudgetRecord spent)
        => FlowReports.SpentOf(spent);

    /// <summary>Seconds rounded to one decimal - the one form every duration in a report's numbers takes.</summary>
    private static double? Seconds(double seconds)
        => Math.Round(seconds, 1, MidpointRounding.AwayFromZero);

    /// <summary>Every token of a use's input, however it was charged: sent afresh, written to the cache, and read from it.</summary>
    private static long InputOf(AgentUsage use) => use.InputTokens + use.CacheReadTokens + use.CacheWriteTokens + use.CacheWrite1hTokens;

    /// <summary>Seconds said with one decimal, rounded as the report's numbers are, the one form every duration in a report's words takes.</summary>
    private static string SecondsOf(double seconds)
        => Math.Round(seconds, 1, MidpointRounding.AwayFromZero).ToString("0.0", CultureInfo.InvariantCulture);

    /// <summary>Seconds said with one decimal and their unit, as every duration in a report's sentences is: <c>412.3 s</c>.</summary>
    private static string SecondsSaid(double seconds)
        => $"{SecondsOf(seconds)} s";

    /// <summary>Minutes said with one decimal and their unit, as the budget's reasoning is: <c>90.0 minutes</c>.</summary>
    private static string MinutesOf(double minutes)
        => $"{minutes.ToString("0.0", CultureInfo.InvariantCulture)} minutes";

    /// <summary>A share said with one decimal and its sign, as a cache share is: <c>28.0%</c>.</summary>
    private static string PercentOf(double share)
        => $"{share.ToString("0.0", CultureInfo.InvariantCulture)}%";

    /// <summary>A count of tokens said as the count is and the word, as the budget's and a dollars group's are: <c>180000 tokens</c>.</summary>
    private static string TokensOf(JsonValue tokens)
        => $"{Said(tokens)} tokens";

    /// <summary>
    /// One wait as every row says it: its seconds on its cause and - where the cause is the machine's queue - the class
    /// of the queue and each tenant it waited behind, so a reader can tell its own run's units from another
    /// repository's.
    /// </summary>
    private static string WaitSaid(FlowStepWait wait)
        => $"{SecondsSaid(wait.Seconds)} on {wait.Cause}"
            + (wait.Ahead is { Count: > 0 } ahead
                ? $" ({string.Join(", ", ahead.Select(standing => $"{QueueReports.NameOf(standing.Class)}, behind {string.Join(", ", standing.Tenants.Select(tenant => $"'{tenant}'"))}"))})"
                : string.Empty);

    /// <summary>Whether <paramref name="wait"/> is long enough to be said: one that rounds to 0.0 s says nothing.</summary>
    private static bool IsSaid(FlowStepWait wait) => Seconds(wait.Seconds) > 0;

    /// <summary>The waits long enough to be said (<see cref="IsSaid"/>), each as <see cref="WaitSaid"/> says it; null where none is.</summary>
    private static string? WaitsSaid(IEnumerable<FlowStepWait> waits)
        => string.Join(", ", waits.Where(IsSaid).Select(WaitSaid)) is { Length: > 0 } said ? said : null;

    /// <summary>Dollars said with four decimals and the currency, the one form every cost in a report's words takes.</summary>
    private static string UsdOf(double usd)
        => $"{usd.ToString("0.0000", CultureInfo.InvariantCulture)} USD";

    /// <summary>A share said with one decimal, in percent.</summary>
    private static double ShareOf(long part, long whole)
        => Math.Round(part * 100.0 / whole, 1, MidpointRounding.AwayFromZero);
}

/// <summary>One deterministic flag a report's reader starts from, naming its steps and its numbers.</summary>
/// <param name="Kind">Which flag it is, as the report's <c>signals</c> hold it.</param>
/// <param name="Steps">The instances it names; empty where it names none.</param>
/// <param name="Said">The flag in words, with its numbers.</param>
public sealed record FlowReportSignal(string Kind, IReadOnlyList<string> Steps, string Said);
