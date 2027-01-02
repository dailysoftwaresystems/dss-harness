using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>The exit codes of a session of a run, this command family's own.</summary>
public static class FlowExit
{
    /// <summary>
    /// A question waits: a step's, or the budget's at its reserve. The run's family's own code, which a wrapper that
    /// retries 21 would otherwise loop on an unanswered question.
    /// </summary>
    public const int Paused = 1;
}

/// <summary>One question a session answered: the answer, who gave it, and what the engine did with it.</summary>
/// <param name="Question">The question's id.</param>
/// <param name="Answer">The answer given.</param>
/// <param name="By">Who gave it: <c>person</c>, <c>configuration</c> or <c>input</c>.</param>
/// <param name="Through">How a person gave it - <c>answer-orchestrator</c> or <c>front-end</c>; where the configuration says so, for the configuration's; null for every other.</param>
/// <param name="Did">What the engine did with it; null where it has not applied it yet.</param>
public sealed record FlowAnswered(string Question, string Answer, string? By, string? Through, string? Did);

/// <summary>One handoff a safe pause left: the step that handed off, who wrote it, and its file.</summary>
/// <param name="Instance">The step instance that handed off, by its id, as the run's records name it.</param>
/// <param name="By">Who wrote it: <c>agent</c> or <c>engine</c>.</param>
/// <param name="File">The handoff's file, in the step's own directory; null where a link stands on the way to its agent's place.</param>
/// <param name="Spelling">The step instance's whole spelling, as every document and line names it (<see cref="FlowInstanceTree.Spelt"/>).</param>
/// <param name="Behind">The refusal of the link that stands on the way to its agent's place, nothing looked at through it (<see cref="OrchestratorLayout.InstanceNamed"/>); null where none does.</param>
public sealed record FlowHandoffNamed(string Instance, string By, string? File, string Spelling, string? Behind = null);

/// <summary>One record a run's command wrote or took, by what it is and where it lands.</summary>
/// <param name="What">What it is, as the document's <c>records</c> member names it: <c>state</c>, <c>status</c>, <c>report</c>, <c>stop</c> and the rest.</param>
/// <param name="Path">Where it is.</param>
public sealed record FlowRecordPath(string What, string Path)
{
    /// <summary>
    /// The line that names it, as every command's text names a record - a session's end, a command's end over a run, an
    /// analysis's records: the one spelling of it.
    /// </summary>
    public string Line => $"{What}: {Path}";
}

/// <summary>
/// What one command of a run ended with, as the run's front end reads it and <c>--json</c> answers it - a session's
/// end, a pause or a stop asked of an engine, an answer handed to one: its status, its questions, what it answered, what
/// it left open for a person, what it spent, and every record it wrote or took by its path.
/// </summary>
/// <param name="Status">How the run stands: <c>Done</c>, <c>Failed</c>, <c>Paused</c>, <c>Stopped</c> or <c>Running</c>; null where the command did not reach a run's state.</param>
/// <param name="Run">The run's name; null where no run was reached.</param>
/// <param name="Summary">The command's end in words.</param>
/// <param name="Questions">The questions the run leaves open, in the order raised, each with its answers and its recommendation.</param>
/// <param name="Answered">The questions this command answered, each with who answered and what the engine did.</param>
/// <param name="PassedOver">The instances whose failures the run passed over, in the order they ended.</param>
/// <param name="Handoffs">The handoffs a safe pause wrote, each by its step, who wrote it and its file.</param>
/// <param name="LeftForAPerson">What is left for a person, tied to no step's name: each pull request the run opened or found open, to merge, the paths its folds changed that git ignores, never committed, each question still open with its recommendation, and what each of the run's loops left.</param>
/// <param name="Spent">What the run has spent of its budget: usd, tokens and minutes, and why the dollars are not known past usd where a part's cost could not be counted; null where the command did not reach a run's state.</param>
/// <param name="ExitCode">The command's exit code.</param>
/// <param name="Records">Every record the command wrote or took, by what it is and where it is.</param>
/// <param name="Named">
/// The whole of each list the command's line names part of (<see cref="Output.Names.Line"/>), by the list's name - the
/// line says <c>all in --json named.&lt;list&gt;</c>: the staged paths a start is refused over among them; null where
/// its line names none.
/// </param>
/// <param name="Session">
/// The end of the session the command began, where the command's own end is not that session's: <c>answer-orchestrator</c>'s
/// answer refused by the run as that session's start weighed it, the command's refusal, whatever the session went on to do
/// - its line and its own code, kept beside the command's; null where the command's end is its session's, or it began none.
/// </param>
public sealed record FlowRunResult(
    string? Status,
    string? Run,
    string Summary,
    IReadOnlyList<FlowQuestionEntry> Questions,
    IReadOnlyList<FlowAnswered> Answered,
    IReadOnlyList<string> PassedOver,
    IReadOnlyList<FlowHandoffNamed> Handoffs,
    IReadOnlyList<string> LeftForAPerson,
    FlowBudgetRecord? Spent,
    int ExitCode,
    IReadOnlyList<FlowRecordPath> Records,
    IReadOnlyDictionary<string, IReadOnlyList<string>>? Named = null,
    FlowSessionSaid? Session = null)
{
    /// <summary>Where a line of a run's command says a list it names part of is whole: the member <paramref name="list"/> of the document's <c>named</c>.</summary>
    /// <param name="list">The list's name, as <see cref="Named"/> keys it.</param>
    public static string WholeIn(string list) => $"--json named.{list}";

    /// <summary>Each older issue that holds a step of the run as it stands (<see cref="FlowBlocker.Holding"/>); null where the command read none of the run's steps.</summary>
    public IReadOnlyList<FlowBlocker>? Blocking { get; init; }

    /// <summary>Each older issue the run is fixing at once because it is critical, that holds no step (<see cref="FlowBlocker.Critical"/>); null where the command read none of the run's steps.</summary>
    public IReadOnlyList<FlowBlocker>? Critical { get; init; }

    /// <summary>What the end of the run took away of what nothing uses any more, and what it left; null where the session's end took nothing away, as a pause's.</summary>
    public Space.LeftoversTaken? Freed { get; init; }

    /// <summary>A command of a run that reached no run's state: its code and its line, and nothing else.</summary>
    /// <param name="exitCode">The code it exits with.</param>
    /// <param name="summary">The line it ends on.</param>
    public static FlowRunResult Empty(int exitCode, string summary) => new(null, null, summary, [], [], [], [], [], null, exitCode, []);

    /// <summary>The lines that name each record, as the command's text names them.</summary>
    public IEnumerable<string> RecordLines => Records.Select(record => record.Line);
}

/// <summary>A fix plan a question of a run was answered with, as every reader of the run names it.</summary>
/// <param name="Question">The question, by its id.</param>
/// <param name="Kind">The question's kind.</param>
/// <param name="File">The plan's file, its whole path.</param>
public sealed record FlowPlanNamed(string Question, string Kind, string File)
{
    /// <summary>It as a person reads it.</summary>
    public string Said => $"fix plan made for question {Question} ({Kind}): {File}";

    /// <summary>It as every document holds it.</summary>
    public JsonObject ToJson() => new() { ["question"] = Question, ["kind"] = Kind, ["plan"] = File };
}

/// <summary>What the two ask commands answer from: the facts as a person reads them, and what of them a document types.</summary>
/// <param name="Text">The facts as text.</param>
/// <param name="Blocking">Each older issue that holds a step of the run (<see cref="FlowBlocker.Holding"/>); null where no run was read.</param>
/// <param name="Critical">Each older issue the run is fixing at once because it is critical (<see cref="FlowBlocker.Critical"/>); null where no run was read.</param>
/// <param name="Plans">Each fix plan of the run (<see cref="FlowReports.PlansOf"/>); null where no run was read.</param>
public sealed record FlowAskedFacts(string Text, IReadOnlyList<FlowBlocker>? Blocking = null, IReadOnlyList<FlowBlocker>? Critical = null, IReadOnlyList<FlowPlanNamed>? Plans = null);

/// <summary>A session's own end, where the command that began it ends otherwise (<see cref="FlowRunResult.Session"/>): its line and its code.</summary>
/// <param name="Summary">The session's end in words, as it would have been the command's line.</param>
/// <param name="ExitCode">The code the session ended with, as it would have been the command's.</param>
public sealed record FlowSessionSaid(string Summary, int ExitCode)
{
    /// <summary>The session's end as the command's text says it: its line, then its code.</summary>
    public string Said => $"{Summary} (exit {ExitCode.ToString(CultureInfo.InvariantCulture)})";
}

/// <summary>
/// The report of a session, <c>report.md</c> and <c>report.json</c>, written by the engine at the end of every
/// session - done, failed, paused or stopped, and once more where it stayed to record after a pause - from the run's
/// records: each step with its state, visit and attempts, the reason of each step that was skipped, not run or passed
/// over, each failure a handler took, what each loop left, each handoff with who wrote it and its file, every question
/// with its problem, the recommendation it was shown with, and each answer it was given - who gave it, what the engine
/// did, and whether a later one replaced it - what the run has spent of its budget, and what is left for a person. No
/// step type writes it, so no failed step can stand in front of it. The <c>--json</c> document of each command of a run
/// is shaped here too (<see cref="Document"/>), so the report, a session's answer and a stopped command's answer hold
/// one shape.
/// </summary>
public static class FlowReports
{
    /// <summary>The member of a command's document that names every record it wrote or took, by what it is (<see cref="FlowRecordPath.What"/>).</summary>
    public const string RecordsMember = "records";

    /// <summary>
    /// Writes the report of a session, markdown and one JSON document beside it: the markdown first and the JSON last, so
    /// the machine record is never newer than its markdown - where the markdown cannot be written neither is new, and where
    /// the JSON cannot be written after it the markdown says this session's end while the JSON says the one before.
    /// </summary>
    /// <param name="fileSystem">Writes the two files, atomically.</param>
    /// <param name="source">The run's records as the session left them, and the thresholds every report of the run is computed by - read by the one place that reads them for every report of a run.</param>
    /// <param name="summary">The session in words.</param>
    /// <param name="exitCode">The session's exit code.</param>
    /// <param name="endedAt">When the session ended.</param>
    /// <returns>What is left for a person, the report's last section, one line each.</returns>
    public static IReadOnlyList<string> Write(IFileSystem fileSystem, FlowRunReportSource source, string summary, int exitCode, DateTimeOffset endedAt)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(summary);

        // The report of the run is built by its one owner from the records alone; this, the session's end, writes it
        // with the session's own members - its line, its code, when it ended and the handoffs it holds - and, in
        // report.md, its questions, updates, handoffs and what is left for a person said in full - the detail a person
        // reads - after the sections every form of the report holds.
        var (layout, flow, questions, updates) = (source.Layout, source.Flow, source.Questions, source.Updates);
        var report = FlowRunReport.Of(source);
        var left = LeftForAPerson(layout, flow, questions, source.EngineOrNone, updates);
        var handoffs = HandoffsOf(fileSystem, layout, flow);

        report["session"] = new JsonObject
        {
            ["summary"] = summary,
            ["exitCode"] = exitCode,
            ["endedAt"] = FlowTimeConverter.Written(endedAt),
            ["handoffs"] = new JsonArray([.. handoffs.Select(HandoffOf)]),
        };

        // The markdown first, the machine record last: the machine record never newer than its markdown.
        fileSystem.WriteAllTextAtomic(layout.ReportFile, MarkdownOf(report, layout, flow, questions, handoffs, summary, exitCode, left, updates) + "\n", CancellationToken.None);
        JsonStateFile.Write(fileSystem, layout.ReportJsonFile, report, CancellationToken.None);

        return left;
    }

    /// <summary>
    /// Each test a leg of <paramref name="flow"/> left out as it ran inside an isolation, with every leg that did: what the run owes to one outside, whatever it ended with. The
    /// one owner of it, for the run's last line, its report and the pull request it opens.
    /// </summary>
    /// <param name="flow">The run.</param>
    internal static IReadOnlyList<(string Test, IReadOnlyList<string> Legs)> NotRunIsolated(FlowFile flow)
        => [.. flow.Steps
            .SelectMany(step => step.Measure?.Attempts ?? [])
            .SelectMany(attempt => attempt.Legs ?? [])
            .SelectMany(leg => (leg.NotRunIsolated ?? []).Select(test => (Test: test, leg.Leg)))
            .GroupBy(unrun => unrun.Test, unrun => unrun.Leg, StringComparer.Ordinal)
            .Select(unrun => (unrun.Key, (IReadOnlyList<string>)[.. unrun.Distinct(StringComparer.Ordinal)]))];

    /// <summary><paramref name="summary"/>, a session's end, with how many tests the run did not run for the isolation it works in: whoever reads that line alone reads that something is owed.</summary>
    /// <param name="summary">How the session ended.</param>
    /// <param name="flow">The run.</param>
    internal static string WithNotRun(string summary, FlowFile flow)
        => NotRunIsolated(flow) is { Count: > 0 } unrun
            ? $"{summary.TrimEnd('.')}; not run, and owed to a run outside its isolation: {ReportText.Counted(unrun.Count, "test")}"
            : summary;

    /// <summary>
    /// What the pull request a run opens says of those tests, in no more than <paramref name="room"/> characters, for a forge refuses a longer text whole: how many they
    /// are, always, as many of them as there is room for, and where the rest stand. Null where the run left none out.
    /// </summary>
    /// <param name="flow">The run.</param>
    /// <param name="room">How many characters it may take.</param>
    internal static string? NotRunInPullRequest(FlowFile flow, int room)
    {
        if (NotRunIsolated(flow) is not { Count: > 0 } unrun)
        {
            return null;
        }

        var head = "## Tests that were not run\n\n"
            + $"{ReportText.Counted(unrun.Count, "test")} needed an isolation of its own, and the run worked inside one. Nothing here proves them; a run outside, as CI's is, has to:\n\n";
        var lines = unrun.Select(each => $"- {ReportText.AsCode(each.Test)} ({string.Join(", ", each.Legs.Select(ReportText.AsCode))})\n").ToList();

        if (head.Length + lines.Sum(line => (long)line.Length) <= room)
        {
            return head + string.Concat(lines);
        }

        string Rest(int count) => $"\nAnd {ReportText.Counted(count, "test")} more, each in the run's own report ({OrchestratorLayout.ReportFileName}).\n";

        // The longest it gets: every test left to the report.
        var left = room - head.Length - Rest(unrun.Count).Length;
        var told = lines.TakeWhile(line => (left -= line.Length) >= 0).ToList();

        return head + string.Concat(told) + Rest(unrun.Count - told.Count);
    }

    /// <summary>
    /// The <c>--json</c> document of a command of a run - a session, a pause, a stop, an answer handed over, and the
    /// same command stopped before it reached a run (<paramref name="result"/> empty): its code and its line, the end of the
    /// session it began where that is not the command's own (<see cref="FlowRunResult.Session"/>), then the run's own
    /// members, every one written whether or not it holds anything, so a script reads one shape whatever happened.
    /// </summary>
    /// <param name="result">What the command ended with.</param>
    public static string Document(FlowRunResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        var records = new JsonObject();

        foreach (var record in result.Records)
        {
            records[record.What] = record.Path;
        }

        // Every list the line names part of, whole: never cut to what the line could name.
        var named = new JsonObject();

        foreach (var (list, items) in result.Named ?? new Dictionary<string, IReadOnlyList<string>>())
        {
            named[list] = new JsonArray([.. items.Select(item => JsonValue.Create(item))]);
        }

        return ReportJson.Stopped(
            result.ExitCode,
            result.Summary,
            new JsonObject
            {
                ["session"] = result.Session is { } session
                    ? new JsonObject { ["summary"] = session.Summary, ["exitCode"] = session.ExitCode }
                    : null,
                ["run"] = result.Run,
                ["status"] = result.Status,
                ["blocking"] = result.Blocking is { } blocking ? new JsonArray([.. blocking.Select(blocker => blocker.ToJson())]) : null,
                ["critical"] = result.Critical is { } critical ? new JsonArray([.. critical.Select(issue => issue.ToJson())]) : null,
                ["questions"] = new JsonArray([.. result.Questions.Select(question => QuestionOf(question, question.Plan is { } plan ? result.Records.FirstOrDefault(record => record.What == plan)?.Path : null))]),
                ["answered"] = new JsonArray([.. result.Answered.Select(answered => new JsonObject
                {
                    ["question"] = answered.Question,
                    ["answer"] = answered.Answer,
                    ["by"] = answered.By,
                    ["through"] = answered.Through,
                    ["did"] = answered.Did,
                })]),
                ["passedOver"] = new JsonArray([.. result.PassedOver.Select(id => JsonValue.Create(id))]),
                ["handoffs"] = new JsonArray([.. result.Handoffs.Select(HandoffOf)]),
                ["freed"] = result.Freed?.ToJson(),
                ["leftForAPerson"] = new JsonArray([.. result.LeftForAPerson.Select(line => JsonValue.Create(line))]),
                ["spent"] = result.Spent is { } spent ? SpentOf(spent) : null,
                [RecordsMember] = records,
                ["named"] = named,
            });
    }

    /// <summary>
    /// What a run of an agent a person calls on a run's records cost, as every exit of the commands that run one says it
    /// - the reporter's answer and the analyst's analysis alike: its dollars as far as they were counted, finer than a cent
    /// where they are small, at least that and why where a turn's cost could not be counted, and an unknown amount where no
    /// turn was reported; the model that served it and the tokens its turns used, each where it is known; and that it is
    /// the person's, never the run's - or that it cost nothing, where no model was asked.
    /// </summary>
    /// <param name="what">What the run gave: <c>answer</c>, <c>analysis</c>.</param>
    /// <param name="model">The model that served it; null where none was resolved.</param>
    /// <param name="spent">What its turns spent and the tokens they used; null where no turn was reported.</param>
    internal static string CostSaid(string what, string? model, (FlowDollars Dollars, long Tokens)? spent)
    {
        if (spent is null && model is not { Length: > 0 })
        {
            return $"This {what} cost nothing: no model worded it.";
        }

        var named = string.Join(
            ", ",
            new[] { model is { Length: > 0 } ? model : null, spent is { Tokens: var tokens } ? $"{tokens.ToString(CultureInfo.InvariantCulture)} tokens" : null }.OfType<string>());

        return $"This {what} cost {spent?.Dollars.Said(format: "0.####") ?? "an unknown amount"}{(named.Length > 0 ? $" ({named})" : string.Empty)}. It is not counted in the run's budget.";
    }

    /// <summary>
    /// The <c>--json</c> document of the two ask commands - <c>ask-orchestrator-status</c> and <c>ask-orchestrator</c> -
    /// with the facts and the answer apart, so a caller that wants no model's words reads the facts alone: the facts as
    /// text, with each issue that blocks the work, each critical one being fixed and each fix plan typed beside them, the answer where a model worded them and why not where none did, what the answer cost - only where a run of
    /// its reporter was made, as the analysis's document says its cost (<see cref="FlowAskedCost.Ran"/>) - and where the
    /// call's own record is.
    /// </summary>
    /// <param name="facts">The engine's facts.</param>
    /// <param name="answer">The reporter's answer; null where none worded them.</param>
    /// <param name="whyNot">Why no model worded them; null where one did.</param>
    /// <param name="cost">What the reporter's run cost, as its one reader says it; null where no reporter was asked.</param>
    /// <param name="record">Where the call's own record is, under the run's <c>asks/</c>.</param>
    public static JsonObject AskDocument(FlowAskedFacts facts, string? answer, string? whyNot, FlowAskedCost? cost, string record)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(record);

        return new JsonObject
        {
            ["facts"] = facts.Text,
            ["blocking"] = facts.Blocking is { } blocking ? new JsonArray([.. blocking.Select(blocker => blocker.ToJson())]) : null,
            ["critical"] = facts.Critical is { } critical ? new JsonArray([.. critical.Select(issue => issue.ToJson())]) : null,
            ["plans"] = facts.Plans is { } plans ? new JsonArray([.. plans.Select(plan => plan.ToJson())]) : null,
            ["worded"] = answer is not null,
            ["answer"] = answer,
            ["whyNot"] = whyNot,
            ["cost"] = cost is not { Ran: true } made
                ? null
                : WithUncounted(
                    new JsonObject
                    {
                        ["model"] = made.Model,
                        ["usd"] = made.Usd,
                        ["tokens"] = made.Tokens,
                    },
                    made.Uncounted),
            ["record"] = record,
        };
    }

    /// <summary>
    /// <paramref name="spent"/> with why its dollars are not known past its <c>usd</c>, where a part's cost could not be
    /// counted - the one way every document says it, as <c>flow.json</c> does - and as it is where every part's was.
    /// </summary>
    /// <param name="spent">What a document says was spent.</param>
    /// <param name="uncounted">Why a part's cost could not be counted; null where every part's was.</param>
    private static JsonObject WithUncounted(JsonObject spent, string? uncounted)
    {
        if (uncounted is not null)
        {
            spent["uncounted"] = uncounted;
        }

        return spent;
    }

    /// <summary>
    /// The ask document a stopped-early answer holds: the same members, holding nothing but the code it exits with and
    /// the line it ends on - the shape every answer of the two commands keeps.
    /// </summary>
    /// <param name="exitCode">The code the command exits with.</param>
    /// <param name="summary">The line it ends on.</param>
    public static string AskStopped(int exitCode, string summary)
        => ReportJson.Stopped(exitCode, summary, AskDocument(new FlowAskedFacts(string.Empty), null, null, null, string.Empty));

    /// <summary>
    /// The report document a stopped-early read holds: the same members, holding nothing but the code it exits with
    /// and the line it ends on - the shape every answer of the read keeps.
    /// </summary>
    /// <param name="exitCode">The code the command exits with.</param>
    /// <param name="summary">The line the command ends on.</param>
    public static string ReportStopped(int exitCode, string summary)
        => ReportJson.Stopped(exitCode, summary, new JsonObject { ["report"] = null });

    /// <summary>
    /// The <c>--json</c> document of <c>read-orchestrator-report</c> that answered: the code and the line, then the report
    /// whole - the shape its stopped answer keeps (<see cref="ReportStopped"/>), the report there null.
    /// </summary>
    /// <param name="summary">The line the command ends on.</param>
    /// <param name="report">The report.</param>
    public static string ReportDocument(string summary, JsonObject report)
        => ReportJson.Stopped(0, summary, new JsonObject { ["report"] = report });

    /// <summary>
    /// The <c>--json</c> document of <c>analyze-orchestrator-report</c>: the analysis apart from what it cost and
    /// where it is kept - the report it read named by its hash, what the analyst's run spent (the person's, never the
    /// run's) and the analysis's own directory.
    /// </summary>
    /// <param name="exitCode">The code the command exits with.</param>
    /// <param name="summary">The line the command ends on.</param>
    /// <param name="analysis">The analysis.</param>
    /// <param name="reportHash">The hash of the report it read.</param>
    /// <param name="analysed">What the analyst's run answered and spent.</param>
    /// <param name="directory">Where the analysis is kept, under the run's <c>analysis/</c>; empty where it could not be.</param>
    public static string AnalysisDocument(int exitCode, string summary, FlowAnalysis analysis, string reportHash, FlowAnalysed analysed, string directory)
        => ReportJson.Stopped(exitCode, summary, AnalysisObject(analysis, reportHash, analysed, directory));

    /// <summary>
    /// The <c>--json</c> document of an <c>analyze-orchestrator-report</c> that gave no analysis: its code and its line,
    /// the analysis null, and - where an analyst's run was made - the hash of the report it read, what the run cost and
    /// the directory its records are kept in, so a script reads what the refusal spent and where.
    /// </summary>
    /// <param name="exitCode">The code the command exits with.</param>
    /// <param name="summary">The line the command ends on.</param>
    /// <param name="reportHash">The hash of the report the analyst read.</param>
    /// <param name="analysed">What the analyst's run answered and spent.</param>
    /// <param name="directory">Where the analysis's records are kept; empty where none was written.</param>
    public static string AnalysisRefused(int exitCode, string summary, string reportHash, FlowAnalysed analysed, string directory)
        => ReportJson.Stopped(exitCode, summary, AnalysisObject(null, reportHash, analysed, directory));

    /// <summary>
    /// The analysis document's own members, held apart from the stopped wrapper: no cost where no analyst was asked
    /// (<paramref name="analysed"/> null, a command stopped before it) or its run reported none.
    /// </summary>
    private static JsonObject AnalysisObject(FlowAnalysis? analysis, string reportHash, FlowAnalysed? analysed, string directory)
    {
        return new JsonObject
        {
            ["analysis"] = analysis?.Document(),
            ["reportHash"] = reportHash,
            ["cost"] = analysed?.Cost is not { Ran: true } cost
                ? null
                : WithUncounted(
                    new JsonObject
                    {
                        ["model"] = cost.Model,
                        ["usd"] = cost.Usd,
                        ["tokens"] = cost.Tokens,
                    },
                    cost.Uncounted),
            ["record"] = directory,
        };
    }

    /// <summary>
    /// The analysis document a stopped-early analyse holds: the same members, holding nothing but the code it exits
    /// with and the line it ends on - the analysis null, as a refused one's is - the shape every answer of the analyse keeps.
    /// </summary>
    /// <param name="exitCode">The code the command exits with.</param>
    /// <param name="summary">The line the command ends on.</param>
    public static string AnalysisStopped(int exitCode, string summary)
        => ReportJson.Stopped(exitCode, summary, AnalysisObject(null, string.Empty, analysed: null, string.Empty));

    /// <summary>Every handoff a run's steps hold, each by its step, who wrote it and its file in the step's own directory.</summary>
    /// <param name="fileSystem">Tells which directory is each step's.</param>
    /// <param name="layout">The run's layout.</param>
    /// <param name="flow">The run's state whole.</param>
    public static IReadOnlyList<FlowHandoffNamed> HandoffsOf(IFileSystem fileSystem, OrchestratorLayout layout, FlowFile flow)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(flow);

        var ids = FlowInstanceTree.Of(flow);

        return
        [
            .. flow.Steps
                .Where(step => step.Handoff is not null)
                .Select(step => (Step: step, Named: layout.InstanceNamed(fileSystem, step.Instance, step.Agent)))
                .Select(named => new FlowHandoffNamed(
                    named.Step.Instance,
                    named.Step.Handoff!.By,
                    named.Named.Directory is { } directory ? Path.Combine(directory, OrchestratorLayout.HandoffFileName) : null,
                    ids.Spelt(named.Step.Instance),
                    named.Named.Behind)),
        ];
    }

    /// <summary>
    /// What is left for a person, tied to no step's name: each older issue that still stops a step or is critical, and each
    /// whose fix was given up and that is there still (<see cref="FlowGivenUp"/>); what each workaround chosen leaves unsolved, and each
    /// fix plan made, but of an older issue the run has solved since (<see cref="FlowStepRecord.SolvedSince"/>); each pull request a <c>pull-request</c> step opened or found
    /// open, by its address, which the run did not merge and will not; the paths its folds changed that git ignores, as
    /// its <c>commit</c> steps answered them (<c>ignored</c>) and none of them took since, which the run never commits;
    /// each question still open, with its recommendation and the next step it takes by the one rule of it over what the
    /// run's engine is doing (<see cref="FlowAnswerRules.NextStepOf"/>) - its answer, taken now while a live engine's
    /// advisor seeks the recommendation, or, where the recommendation is still owed, the pause's advice, the resume, or the
    /// resume once a stopping engine has gone, which seeks it first; each plan update that waits or was
    /// refused, so what became of a change a person asked for is never lost; the tests the run's legs did not run, for each starts an isolation of its own
    /// and those legs ran inside one (<see cref="FlowStepLeg.NotRunIsolated"/>); and what each of the run's loops left.
    /// </summary>
    /// <param name="layout">The run's layout.</param>
    /// <param name="flow">The run's state whole.</param>
    /// <param name="questions">The run's questions and answers.</param>
    /// <param name="engine">What the run's engine is doing: none for the report a session's end writes, for that session is leaving the run.</param>
    /// <param name="updates">The run's plan updates.</param>
    public static IReadOnlyList<string> LeftForAPerson(OrchestratorLayout layout, FlowFile flow, FlowQuestionsFile? questions, FlowEngineState engine, FlowUpdatesFile? updates = null)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(flow);
        ArgumentNullException.ThrowIfNull(engine);

        var left = new List<string>();
        var ids = FlowInstanceTree.Of(flow, updates);
        left.AddRange(FlowBlocker.Holding(flow, ids).Concat(FlowBlocker.Critical(flow)).Select(issue => issue.Whole()));
        left.AddRange(FlowGivenUp.Said(flow, questions, ids));

        // A submodule's before the main repository's, as they are merged; one whose remote has no pull requests by its branch.
        foreach (var part in flow.Steps
            .Where(step => step.Type == "pull-request")
            .SelectMany(step => step.Output?["submodules"] as JsonArray ?? [])
            .OfType<JsonObject>()
            .Select(part => (Path: (string?)part["path"], Branch: (string?)part["branch"], Url: (string?)part["url"]))
            .Distinct())
        {
            left.Add($"{(part.Url is { } address ? $"pull request {address}" : $"branch '{part.Branch}'")} of submodule '{part.Path}' is open: merge it before the main repository's, which records its commit");
        }

        foreach (var url in flow.Steps
            .Where(step => step.Type == "pull-request")
            .Select(step => step.Output?["url"])
            .OfType<JsonValue>()
            .Where(url => url.GetValueKind() == JsonValueKind.String)
            .Select(url => url.GetValue<string>())
            .Distinct(StringComparer.Ordinal))
        {
            left.Add($"pull request {url} is open: the run did not merge it and will not - merging it is a person's");
        }

        var commits = flow.Steps.Where(step => step.Type == "commit").ToList();
        var taken = commits.SelectMany(step => TextsOf(step.Output?["paths"])).ToHashSet(StringComparer.Ordinal);
        List<string> ignored = [.. commits.SelectMany(step => TextsOf(step.Output?["ignored"])).Distinct(StringComparer.Ordinal).Where(path => !taken.Contains(path))];

        if (ignored.Count > 0)
        {
            left.Add(
                $"{ReportText.Counted(ignored.Count, "path")} folded, ignored by git, never committed: {Names.Line([.. ignored.Select(path => $"'{path}'")], "the ignored of each commit step's record")} - "
                + "the run commits no path git ignores, and committing one, or leaving it out, is a person's");
        }

        // By what was left out, once: every leg of the run inside an isolation leaves the same out, and none of them ran it, whatever each came to.
        foreach (var (test, legs) in NotRunIsolated(flow))
        {
            left.Add(
                $"tests '{test}' were not run on {string.Join(", ", legs.Select(leg => $"'{leg}'"))}: each needs an isolation of its own, and the system makes none inside the one the "
                + "run's legs work in - they are owed to a run outside it, as CI's is, and no leg that passed says anything of them");
        }

        foreach (var question in questions?.Open ?? [])
        {
            left.Add(
                $"question {question.Id} ({question.Kind}) is open: {string.Concat(question.IdeasSaid.Take(1).Select(said => $"{said}; {(question.AskedAgain ? "asked again: " : string.Empty)}"))}{question.ProblemShown?.Happened ?? question.Kind}; {(question.Recommendation ?? FlowRecommendation.NotSought).Said()} - "
                + FlowAnswerRules.NextStepSaid(FlowAnswerRules.NextStepOf(question, engine), layout.Name, question.Id));
        }

        // Solved all the same since, for a step it stopped or as critical: what was chosen of it leaves nothing. The engine's word of it, kept in the triage's record.
        var solved = flow.Steps.Where(step => step.SolvedSince == true).Select(step => step.Instance).ToHashSet(StringComparer.Ordinal);
        var standing = (questions?.Questions ?? []).Where(question => question.Kind != FlowQuestions.OlderIssue || question.RaisedBy?.Step is not { } triage || !solved.Contains(triage)).ToList();

        foreach (var (question, chosen) in standing.SelectMany(question => question.Answers.Where(answer => answer is { Leaves: not null, ReplacedAt: null }).Select(answer => (question, answer))))
        {
            left.Add($"a workaround was chosen for question {question.Id} ({question.Kind}), and leaves unsolved: {chosen.Leaves}");
        }

        foreach (var planned in standing.Where(question => question.Plan is not null))
        {
            left.Add($"the fix plan question {planned.Id} was answered with is made, no code changed for it: {PlanOf(planned, layout)}");
        }

        foreach (var update in updates?.Updates.Where(update => update.State is FlowUpdateStates.Refused or FlowUpdateStates.Queued or FlowUpdateStates.UnderWay) ?? [])
        {
            left.Add(update.State switch
            {
                FlowUpdateStates.Queued => $"plan update {update.Id} ({RaisedSaidOf(ids, update)}) is recorded and waits for the run to be gone on with",
                FlowUpdateStates.UnderWay => $"plan update {update.Id} ({RaisedSaidOf(ids, update)}) is under way: {update.HoldSaid(ids)}",
                _ => $"plan update {update.Id} ({RaisedSaidOf(ids, update)}) was refused: {update.Why}",
            });
        }

        foreach (var step in flow.Steps.Where(step => step.Leftover is not null))
        {
            left.Add($"loop {ids.Spelt(step.Instance)} left: {FlowValue.Of(step.Leftover!.Copy()).AsTemplateText()}");
        }

        return left;
    }

    /// <summary>The texts a step's output holds in a list - a commit's paths or ignored paths - in order; none where it holds none.</summary>
    private static IEnumerable<string> TextsOf(JsonNode? list)
        => list is JsonArray texts
            ? texts.OfType<JsonValue>().Where(text => text.GetValueKind() == JsonValueKind.String).Select(text => text.GetValue<string>())
            : [];

    /// <summary>A value of a record as text; "none" where it is none - a report line never shows a null. A number is its own text.</summary>
    private static string TextOf(JsonNode? node)
        => node switch
        {
            JsonValue value when value.TryGetValue<string>(out var text) && text.Length > 0 => text,
            null => "none",
            _ => node.ToWords(),
        };

    /// <summary>What a run spent, as the documents hold it: its dollars as far as they were counted, and why the rest is not known where a part's cost could not be.</summary>
    /// <summary>What the run has spent of its budget, as every document says it.</summary>
    internal static JsonObject SpentOf(FlowBudgetRecord spent) => WithUncounted(
        new JsonObject
        {
            ["usd"] = spent.Usd,
            ["tokens"] = spent.Tokens,
            ["minutes"] = spent.Minutes,
        },
        spent.Uncounted);

    /// <summary>One handoff, as the documents hold it: where its step is behind a link, that link's refusal too.</summary>
    private static JsonObject HandoffOf(FlowHandoffNamed handoff)
    {
        var node = new JsonObject
        {
            ["instance"] = handoff.Spelling,
            ["by"] = handoff.By,
            ["file"] = handoff.File,
        };

        if (handoff.Behind is { } behind)
        {
            node["behind"] = behind;
        }

        return node;
    }

    /// <summary>
    /// One plan update as the report's JSON document holds it: what raised it, word for word, and where it stands - every
    /// instance it names by its spelling (<paramref name="ids"/>), as every answer of the run names one; what a told
    /// piece's <c>for</c> names, as the planning step gave it.
    /// </summary>
    /// <param name="update">The update's entry.</param>
    /// <param name="ids">The run's instances, which spell what the update names (<see cref="FlowInstanceTree.Of"/>).</param>
    internal static JsonObject UpdateOf(FlowUpdateEntry update, FlowInstanceTree ids)
    {
        string? Spelt(string? id) => id is null ? null : ids.Spelt(id);

        return new()
        {
            ["id"] = update.Id,
            ["cause"] = update.Cause,
            ["state"] = update.State,
            ["takenAt"] = FlowTimeConverter.Written(update.TakenAt),
            ["amendment"] = update.Amendment,
            ["through"] = update.Through,
            ["question"] = update.Question,
            ["fromAnswer"] = update.FromAnswer,
            ["toAnswer"] = update.ToAnswer,
            ["text"] = update.Text,
            ["idea"] = update.Idea,
            ["because"] = update.Because,
            ["check"] = Spelt(update.Check),
            ["problems"] = update.Problems is { Count: > 0 } found ? new JsonArray([.. found.Select(problem => (JsonNode?)problem)]) : null,
            ["step"] = Spelt(update.Step),
            ["then"] = update.Then,
            ["why"] = update.Why,
            ["pieces"] = update.ThePieces.Count == 0 ? null : new JsonArray([.. update.ThePieces.Select(piece => PieceOf(piece, ids))]),
            ["told"] = update.Told is { Count: > 0 } told ? new JsonArray([.. told.Select(one => new JsonObject
            {
                ["who"] = ids.Spelt(one.Who),
                ["what"] = one.What,
                ["how"] = one.How,
            })]) : null,
            ["notConcerned"] = update.NotConcerned is { Count: > 0 } concerned ? new JsonArray([.. concerned.Select(one => (JsonNode?)ids.Spelt(one))]) : null,
            ["notDelivered"] = update.NotDelivered is { Count: > 0 } not ? new JsonArray([.. not.Select(one => new JsonObject
            {
                ["for"] = one.For,
                ["why"] = one.Why,
            })]) : null,
            ["addedIteration"] = Spelt(update.AddedIteration),
            ["askedAtBound"] = Spelt(update.AskedAtBound),
            ["addedWithdrawnBy"] = update.AddedWithdrawnBy,
            ["disagreement"] = update.Disagreement is { } held ? new JsonObject
            {
                ["item"] = held.Item,
                ["instance"] = held.Instance,
                ["question"] = held.Question,
                ["idea"] = held.Idea,
                ["against"] = held.Against,
                ["verdict"] = held.Verdict,
                ["why"] = held.Why,
                ["shown"] = held.Shown is { Count: > 0 } shown ? new JsonArray([.. shown.Select(place => (JsonNode?)place)]) : null,
                ["keepDays"] = held.KeepDays,
                ["mineDays"] = held.MineDays,
            } : null,
            ["checkedAgain"] = Spelt(update.CheckedAgain),
        };
    }

    /// <summary>One piece of a plan update as the report's JSON document holds it: its kind, its work item, and where it stands, each instance by its spelling.</summary>
    private static JsonObject PieceOf(FlowUpdatePiece piece, FlowInstanceTree ids) => new()
    {
        ["kind"] = piece.Kind,
        ["item"] = piece.ItemName(),
        ["for"] = piece.For,
        ["placed"] = piece.Placed is { } placed ? ids.Spelt(placed) : null,
        ["owedTo"] = piece.OwedTo,
        ["carriedBy"] = piece.CarriedBy is { } carried ? ids.Spelt(carried) : null,
        ["again"] = piece.Again is { } again ? ids.Spelt(again) : null,
        ["ended"] = piece.Ended,
        ["withdrawal"] = piece.Withdrawal,
    };

    /// <summary>
    /// What raised a plan update, as the report - its updates, and what it leaves a person - and <c>list-orchestrator</c> say
    /// it: the answer a person changed, with what it was and is; the check that opens a round, by its spelling; or a
    /// person's amendment of the request.
    /// </summary>
    /// <param name="ids">The run's instances, which hold the check an update names (<see cref="FlowInstanceTree.Of"/>).</param>
    /// <param name="update">The update.</param>
    internal static string RaisedSaidOf(FlowInstanceTree ids, FlowUpdateEntry update) => update.Cause switch
    {
        FlowUpdateCauses.ChangedAnswer => $"changed answer of {update.Question}, '{update.FromAnswer}' to '{update.ToAnswer}'",
        FlowUpdateCauses.PlanCheck => $"plan check of {(update.Check is { } check ? ids.Spelt(check) : null)}",
        _ => "amendment",
    };

    /// <summary>
    /// That an iteration or a round an update added was taken back before it opened, as the report and
    /// <c>list-orchestrator</c> say it: a later update's withdrawal left the update owing nothing, so it is never made.
    /// </summary>
    /// <param name="ids">The run's instances, which hold what the update added (<see cref="FlowInstanceTree.Of"/>).</param>
    /// <param name="iteration">The iteration's id, as the update's entry holds it.</param>
    /// <param name="update">The update that added it.</param>
    /// <param name="by">The update that took it back.</param>
    internal static string TakenBackSaidOf(FlowInstanceTree ids, string iteration, string update, string by)
        => $"{IterationSaidOf(ids, iteration)} was added for update {update}, and taken back by update {by} before it opened: nothing was owed it any more";

    /// <summary>
    /// That a check that opens a round was drawn again for an update, as the report and <c>list-orchestrator</c> say it,
    /// the check named by its spelling: the work updates owe its round, which it had joined, changed before the round
    /// opened.
    /// </summary>
    /// <param name="ids">The run's instances, which spell the check.</param>
    /// <param name="check">The visit of the check, as the update's entry names it.</param>
    /// <param name="update">The update that changed the work it joined.</param>
    internal static string CheckedAgainSaidOf(FlowInstanceTree ids, string check, string update)
        => $"'{ids.Spelt(check)}' is drawn again for update {update}: the work updates owe its round, which it had joined, changed before the round opened";

    /// <summary>What a run says where a stay kept the list <paramref name="check"/> made, its round taking what updates owe it now on that list.</summary>
    /// <param name="ids">The run's instances.</param>
    /// <param name="check">The check's visit, by its id.</param>
    internal static string KeptItsListSaidOf(FlowInstanceTree ids, string check)
        => $"'{ids.Spelt(check)}' is not drawn again: a stay kept the list it made, and its round takes the work updates owe it now on that list";

    /// <summary>
    /// That a loop's bound was asked for the work an update owes it, as the report and <c>list-orchestrator</c> say it,
    /// the loop named by its spelling: the run had been given every iteration <c>amend.maxAddedIterations</c> allows, and
    /// the answer to the bound's question decides whether the loop runs on to carry the work.
    /// </summary>
    /// <param name="ids">The run's instances, which spell the loop.</param>
    /// <param name="loop">The loop's instance, as the update's entry names it.</param>
    /// <param name="update">The update's id.</param>
    internal static string AskedAtBoundSaidOf(FlowInstanceTree ids, string loop, string update)
        => $"'{ids.Spelt(loop)}' asked at its bound for the work update {update} owes it: the run had been given every iteration amend.maxAddedIterations allows";

    /// <summary>
    /// An iteration or a round an update added, as the report says it - <c>round 3 of 'rounds'</c> - as the run's
    /// instances hold it (<see cref="FlowInstanceTree"/>): an iteration of a loop names the loop's visit by its spelling and
    /// the iteration (<c>rounds#3</c>), a round added to a work-item group with no loop around it is the group's visit that
    /// runs it (<c>build.items+2</c>, round 2 of <c>build.items</c>), and anything else is named by its spelling.
    /// </summary>
    /// <param name="ids">The run's instances, which hold what the update added (<see cref="FlowInstanceTree.Of"/>).</param>
    /// <param name="iteration">The iteration's id, as the update's entry holds it.</param>
    internal static string IterationSaidOf(FlowInstanceTree ids, string iteration)
    {
        ArgumentNullException.ThrowIfNull(ids);

        if (ids.IterationOf(iteration) is { } round)
        {
            return $"round {round.ToString(CultureInfo.InvariantCulture)} of '{ids.Spelt(ids.LoopOf(iteration)!)}'";
        }

        var (scope, name, visit) = ids.MemberOf(iteration);

        return ids.LoopOf(iteration) is null && visit > 1
            ? $"round {visit.ToString(CultureInfo.InvariantCulture)} of '{(scope.Length == 0 ? name : $"{ids.Spelt(scope)}.{name}")}'"
            : $"'{ids.Spelt(iteration)}'";
    }

    /// <summary>The path of the fix plan <paramref name="question"/> was answered with, whole; null where none was made. The one place a reader of a run's questions says it by.</summary>
    /// <param name="question">The question.</param>
    /// <param name="layout">The run's layout.</param>
    public static string? PlanOf(FlowQuestionEntry question, OrchestratorLayout layout)
    {
        ArgumentNullException.ThrowIfNull(question);
        ArgumentNullException.ThrowIfNull(layout);
        return question.Plan is { } plan ? layout.FixPlanFile(plan) : null;
    }

    /// <summary>Each fix plan the run's questions were answered with, in the order the questions were raised; none where none was made.</summary>
    /// <param name="questions">The run's questions; null where it holds none.</param>
    /// <param name="layout">The run's layout.</param>
    public static IReadOnlyList<FlowPlanNamed> PlansOf(FlowQuestionsFile? questions, OrchestratorLayout layout)
        => [.. (questions?.Questions ?? []).Select(question => PlanOf(question, layout) is { } file ? new FlowPlanNamed(question.Id, question.Kind, file) : null).OfType<FlowPlanNamed>()];

    /// <summary>One question as the documents hold it: its problem, its options, its recommendation and every answer it was given.</summary>
    /// <param name="question">The question.</param>
    /// <param name="plan">The path of the plan it was answered with; null for none.</param>
    private static JsonObject QuestionOf(FlowQuestionEntry question, string? plan) => new()
    {
        ["id"] = question.Id,
        ["state"] = question.State,
        ["kind"] = question.Kind,
        ["type"] = question.Type ?? FlowQuestions.How,
        ["problem"] = question.ProblemShown?.Happened,
        ["questions"] = new JsonArray([.. (question.Questions ?? []).Select(asked => new JsonObject
        {
            ["question"] = asked.Question,
            ["problem"] = asked.Problem,
            ["type"] = asked.Type ?? FlowQuestions.How,
            ["options"] = new JsonArray([.. (asked.Options ?? []).Select(option => (JsonNode?)option)]),
            ["recommended"] = asked.Recommended,
            ["why"] = asked.Why,
            ["days"] = asked.Estimated,
            ["workaround"] = asked.Workaround is { } quick ? new JsonObject { ["does"] = quick.Does, ["days"] = quick.Days, ["leaves"] = quick.Leaves } : null,
        })]),
        ["options"] = new JsonArray([.. question.Options.Select(option => new JsonObject
        {
            ["answer"] = option.Answer,
            ["does"] = option.Does,
            ["text"] = option.Text,
            ["textOptional"] = option.TextOptional,
            ["days"] = option.Days,
            ["workaround"] = option.Leaves is not null,
            ["leaves"] = option.Leaves,
        })]),
        ["plan"] = plan,
        ["blocks"] = question.Blocks?.ToJson(),
        ["recommendation"] = question.Recommendation is { } recommendation
            ? new JsonObject
            {
                ["state"] = recommendation.State,
                ["answer"] = recommendation.Answer,
                ["text"] = recommendation.Text,
                ["why"] = recommendation.Why,
                ["days"] = recommendation.Days,
                ["by"] = recommendation.By,
            }
            : null,
        ["ideas"] = new JsonArray([.. (question.Ideas ?? []).Select(idea => new JsonObject
        {
            ["words"] = idea.Words,
            ["changes"] = idea.Changes,
            ["at"] = FlowTimeConverter.Written(idea.At),
            ["state"] = idea.State,
            ["why"] = idea.Why,
            ["shown"] = idea.Shown is { } shown ? new JsonArray([.. shown.Select(place => (JsonNode?)place)]) : null,
            ["answer"] = idea.Answer,
            ["text"] = idea.Text,
            ["through"] = idea.Through,
            ["advice"] = idea.Advice,
        })]),
        ["askings"] = new JsonArray([.. (question.Askings ?? []).Select(asking => WithUncounted(
            new JsonObject
            {
                ["advice"] = asking.Advice,
                ["idea"] = asking.Idea,
                ["usd"] = asking.Usd,
                ["tokens"] = asking.Tokens,
            },
            asking.Uncounted))]),
        ["answers"] = new JsonArray([.. question.Answers.Select(answer => new JsonObject
        {
            ["answer"] = answer.Shown,
            ["carriedOutAs"] = answer.Answer,
            ["text"] = answer.Text,
            ["idea"] = answer.Idea,
            ["because"] = answer.Because,
            ["leaves"] = answer.Leaves,
            ["by"] = answer.By?.Who,
            ["through"] = answer.By?.Through,
            ["where"] = answer.By?.Where,
            ["did"] = answer.Did,
            ["replacedAt"] = answer.ReplacedAt is { } replaced ? FlowTimeConverter.Written(replaced) : null,
        })]),
    };

    /// <summary>The report as a person reads it: the run's report - the sections every form holds - with the session's own words at its head, and its questions, its plan updates, its handoffs and what is left for a person said in full.</summary>
    private static string MarkdownOf(JsonNode report, OrchestratorLayout layout, FlowFile flow, FlowQuestionsFile? questions, IReadOnlyList<FlowHandoffNamed> handoffs, string summary, int exitCode, IReadOnlyList<string> left, FlowUpdatesFile? updates = null)
    {
        var text = new List<string>
        {
            $"# Run '{flow.Run}' - {flow.Definition}",
            $"{summary} (exit {exitCode.ToString(CultureInfo.InvariantCulture)})",
        };

        FlowRunReport.MarkdownCore(report, text, updatesAndLeft: false);

        if (handoffs.Count > 0)
        {
            text.Add(string.Empty);
            text.Add("## Handoffs");
            text.AddRange(handoffs.Select(handoff => $"- {handoff.Spelling}, written by the {handoff.By}: {handoff.File ?? $"not looked at: {handoff.Behind}"}"));
        }

        if (questions?.Questions.Count > 0)
        {
            text.Add(string.Empty);
            text.Add("## Questions");

            foreach (var question in questions.Questions)
            {
                text.Add($"- {question.Id} ({question.Kind}, {question.State}): {question.ProblemShown?.Happened ?? question.Kind}");
                text.Add($"  - {(question.Recommendation ?? FlowRecommendation.NotSought).Said()}");
                text.AddRange((question.Ideas ?? []).Where(idea => idea.State != FlowIdea.Taken).Select(idea => $"  - {idea.Said()}"));

                foreach (var answer in question.Answers)
                {
                    var replaced = answer.ReplacedAt is { } at ? $" (replaced at {FlowTimeConverter.Written(at)})" : string.Empty;
                    var did = answer.Did is { } done ? $"; {done}" : string.Empty;
                    var update = answer.Update is { } named ? $"; {named}" : string.Empty;
                    text.Add($"  - {QuestionsText.AnswerOf(answer)}{did}{update}{replaced}");
                }

                if (PlanOf(question, layout) is { } plan)
                {
                    text.Add($"  - fix plan: {plan}");
                }
            }
        }

        if (updates?.Updates.Count > 0)
        {
            text.Add(string.Empty);
            text.Add("## Plan updates");

            // Every instance an update names is said by its whole spelling, the run's instances - and what the updates
            // link - read once.
            var ids = FlowInstanceTree.Of(flow, updates);

            foreach (var update in updates.Updates)
            {
                var why = update.Why is { } held ? $" - {held}" : string.Empty;
                var step = update.State == FlowUpdateStates.UnderWay && update.Step is { } planning ? $" by '{ids.Spelt(planning)}'" : string.Empty;

                var said = update.Problems is { Count: > 0 } found ? $"\n  > {string.Join("\n  > ", found)}"
                    : update.Amendment is { } amendment ? $"\n  > {amendment.Replace("\n", "\n  > ")}"
                    : string.Empty;

                text.Add($"- {update.Id} ({RaisedSaidOf(ids, update)}), taken at {FlowTimeConverter.Written(update.TakenAt)}: {update.State}{step}{why}{said}");

                if (update.Disagreement is { } disagreement)
                {
                    text.Add($"  - {disagreement.Said()}");
                }

                foreach (var piece in update.ThePieces.Where(piece => piece.Kind != FlowUpdatePieceKinds.Told))
                {
                    // Each piece that carries work out: where it was carried out, and how that ended - or that no
                    // instance carried it, where it needed none.
                    var where = piece.CarriedBy is { } carried ? $"carried out by '{ids.Spelt(carried)}'"
                        : piece.Again is { } again ? $"visited again in '{ids.Spelt(again)}'"
                        : piece.Placed is { } placed ? $"placed in '{ids.Spelt(placed)}'"
                        : piece is { Withdrawal: true, OwedTo: { } from } ? $"taken out of the work items of {from}"
                        : piece.OwedTo is { } owed ? $"owed to {owed}"
                        : "carried by no instance";
                    text.Add($"  - {piece.Kind} '{piece.ItemName()}': {where}{(piece.Ended is { } ended ? $", {ended}" : ", still under way")}");
                }

                if (update.AddedIteration is { } added)
                {
                    text.Add(update.AddedWithdrawnBy is { } by ? $"  - {TakenBackSaidOf(ids, added, update.Id, by)}" : $"  - {IterationSaidOf(ids, added)} was added for update {update.Id}");
                }

                if (update.AskedAtBound is { } asked)
                {
                    text.Add($"  - {AskedAtBoundSaidOf(ids, asked, update.Id)}");
                }

                if (update.CheckedAgain is { } drawnAgain)
                {
                    text.Add($"  - {CheckedAgainSaidOf(ids, drawnAgain, update.Id)}");
                }

                foreach (var one in update.Told ?? [])
                {
                    text.Add($"  - told '{ids.Spelt(one.Who)}' {one.What}, {one.How}");
                }

                if (update.NotConcerned is { Count: > 0 } concerned)
                {
                    text.Add($"  - not concerned: {string.Join(", ", concerned.Select(id => $"'{ids.Spelt(id)}'"))}");
                }

                foreach (var not in update.NotDelivered ?? [])
                {
                    text.Add($"  - not delivered: {not.Why}");
                }
            }
        }

        if (left.Count > 0)
        {
            text.Add(string.Empty);
            text.Add("## What is left for a person");
            text.AddRange(left.Select(line => $"- {line}"));
        }

        return string.Join("\n", text);
    }
}
