using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Output;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Affected;
using ChangeAsked = DssHarness.Core.Testing.Affected.AffectedChange;

namespace DssHarness.Tests;

/// <summary>
/// The report of a run, built from its records alone: the same records give the same bytes - text, JSON and Markdown,
/// whatever order the records' files are listed in - the steps in the run's order, the critical path is the chain of
/// steps a faster run must shorten, each signal fires on what it names and is silent below its threshold, and a run
/// still going is said so at the time of its last record, marked partial.
/// </summary>
public sealed class FlowRunReportTests
{
    /// <summary>The fixed time every record of these tests began at.</summary>
    private static readonly DateTimeOffset Began = new(2026, 11, 22, 12, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// The same records give the same bytes, in every form, and the order the item agents' ledgers are listed in changes
    /// nothing; the steps are in the run's order - the instance order of <c>flow.json</c> - so a run whose instances are
    /// listed otherwise is reported in its own order.
    /// </summary>
    [Fact]
    public void TheSameRecords_GiveTheSameBytes_InEveryForm_WhateverOrderTheirFilesAreListedIn()
    {
        var source = Source();

        var first = FlowRunReport.Of(source);
        var again = FlowRunReport.Of(source with { Ledgers = [.. source.Ledgers!.Reverse()] });

        var json = first.ToJsonString(ReportJson.Options);
        Assert.Equal(json, again.ToJsonString(ReportJson.Options));
        Assert.Equal(FlowRunReport.Text(first), FlowRunReport.Text(again));
        Assert.Equal(FlowRunReport.Markdown(first), FlowRunReport.Markdown(again));

        // And a second read of the same records changes nothing.
        Assert.Equal(json, FlowRunReport.Of(source).ToJsonString(ReportJson.Options));

        Assert.Equal(["a", "b", "c"], first["steps"]!.AsArray().Select(step => step!["step"]!.GetValue<string>()));
        Assert.Equal(
            ["c", "b", "a"],
            FlowRunReport.Of(source with { Flow = source.Flow with { Steps = [.. source.Flow.Steps.Reverse()] } })["steps"]!.AsArray().Select(step => step!["step"]!.GetValue<string>()));
    }

    /// <summary>
    /// The critical path is the chain of <c>dependsOn</c> whose times add to the run's active time: the longest road
    /// through the run's instances by each one's wall time, each link with what the step waited for.
    /// </summary>
    [Fact]
    public void TheCriticalPath_IsTheLongestRoadThroughTheRun_ByEachStepsWallTime()
    {
        var report = FlowRunReport.Of(Source());

        var path = report["criticalPath"]!.AsArray();

        Assert.Equal(["a", "b", "c"], path.Select(link => link!["step"]!.GetValue<string>()));
        Assert.Equal([10.0, 30.0, 10.0], path.Select(link => link!["seconds"]!.GetValue<double>()));
        Assert.Equal("12.5 s on the machine's queue (heavy, behind 'local/src/them'), 5.0 s on the run to be quiet", path[1]!["waited"]!.GetValue<string>());
    }

    /// <summary>
    /// The critical path reads each instance as its declaration, through a <c>forEach</c>, a <c>repeat</c> and a visit
    /// again: a step in an item is linked from the latest visit of what it depends on in that item, the first step of an
    /// item from what its group depends on, a visit after the first from what sent it back, the first step of an
    /// iteration from the iteration before it, and a step that depends on a group from every instance inside it.
    /// </summary>
    [Fact]
    public void TheCriticalPath_ReadsEachInstanceAsItsDeclaration_ThroughAForEachARepeatAndAVisitAgain()
    {
        var definition = WorkflowFileParser.Parse(
            "workflows/flow/flow.yml",
            """
            name: flow
            steps:
              - name: plan
                type: orient
              - name: items
                forEach: plan.list
                dependsOn: [plan]
                steps:
                  - name: build
                    type: orient
                  - name: check
                    type: orient
                    dependsOn: [build]
              - name: fix
                dependsOn: [items]
                repeat:
                  until: gate.ok
                  maxIterations: 3
                steps:
                  - name: change
                    type: orient
                  - name: gate
                    type: orient
                    dependsOn: [change]
              - name: ship
                type: orient
                dependsOn: [fix]
            """);
        FlowStepRecord Ran(string instance, int from, int to, bool group = false)
            => new(instance, FlowInstanceId.PathOf(instance), group, "Done", 1, FlowInstanceId.VisitOf(instance), [], [], Type: group ? null : "orient", StartedAt: Began.AddSeconds(from), FinishedAt: Began.AddSeconds(to));

        var source = Source() with
        {
            Definition = definition,
            Flow = Source().Flow with
            {
                Steps =
                [
                    Ran("plan", 0, 10),
                    Ran("items", 10, 60, group: true),
                    Ran("items[0].build", 10, 20),
                    Ran("items[0].check", 20, 25),
                    Ran("items[0].build+2", 25, 40),
                    Ran("items[0].check+2", 40, 60),
                    Ran("items[1].build", 10, 30),
                    Ran("items[1].check", 30, 35),
                    Ran("fix", 70, 130, group: true),
                    Ran("fix#1.change", 70, 80),
                    Ran("fix#1.gate", 80, 90),
                    Ran("fix#2.change", 90, 100),
                    Ran("fix#2.gate", 100, 130),
                    Ran("ship", 130, 135),
                ],
            },
        };

        var path = FlowRunReport.Of(source)["criticalPath"]!.AsArray();

        Assert.Equal(
            ["plan", "items[0].build", "items[0].check", "items[0].build+2", "items[0].check+2", "fix#1.change", "fix#1.gate", "fix#2.change", "fix#2.gate", "ship"],
            path.Select(link => link!["step"]!.GetValue<string>()));
        Assert.Equal(125.0, path.Sum(link => link!["seconds"]!.GetValue<double>()));
    }

    /// <summary>
    /// The run's own times are its records': its pause the time between its sessions, its active time the union of every
    /// attempt's runs - two steps running at once counted once, a step whose measure keeps no runs by its own start and
    /// end - and its wait for a person each question's to its first answer, or to the run's last record where it is still
    /// open; each question's row and the longest wait's signal read the same rule.
    /// </summary>
    [Fact]
    public void TheRunsTimes_AreItsPausesBetweenSessions_ItsRunsUnion_AndEachQuestionsWaitToItsFirstAnswer()
    {
        FlowStepRecord Ran(string name, (int From, int To)[] runs, int from, int to)
            => Step(name, "orient", "Done", Began.AddSeconds(from), Began.AddSeconds(to), measure: runs.Length == 0 ? null : new FlowStepMeasure(Attempts: [new FlowStepAttempt(1, Outcome: "Done", Runs: [.. runs.Select(run => new FlowStepSpan(Began.AddSeconds(run.From), Began.AddSeconds(run.To)))])]));

        var source = Source() with
        {
            Flow = Source().Flow with
            {
                Steps =
                [
                    Ran("a", [(0, 50)], 0, 50),
                    Ran("b", [(30, 80), (1000, 1050)], 30, 1050),
                    Ran("c", [], 1060, 1070),
                ],
            },
            Events =
            [
                new(1, Began, FlowEvent.KindOf(FlowChangeKind.SessionBegan)),
                new(2, Began.AddSeconds(100), FlowEvent.KindOf(FlowChangeKind.SessionEnded), Detail: "paused"),
                new(3, Began.AddSeconds(1000), FlowEvent.KindOf(FlowChangeKind.Resumed)),
                new(4, Began.AddSeconds(1100), FlowEvent.KindOf(FlowChangeKind.SessionEnded), Detail: "done"),
            ],
            Questions = new FlowQuestionsFile(1, "r1", Began,
            [
                new FlowQuestionEntry("q1", "answered", "failure", Began.AddSeconds(10), [], [new FlowQuestionOption("retry", "runs it again")],
                    [new FlowAnswerRecord("retry", Began.AddSeconds(40), By: new FlowAnswerBy("person")), new FlowAnswerRecord("retry", Began.AddSeconds(500), By: new FlowAnswerBy("person"))]),
                new FlowQuestionEntry("q2", "open", "failure", Began.AddSeconds(1090), [], [new FlowQuestionOption("retry", "runs it again")], []),
            ]),
        };

        var report = FlowRunReport.Of(source);
        var run = report["theRun"]!;

        Assert.Equal(
            (2, 1100.0, 140.0, 900.0, 40.0),
            (run["sessions"]!.GetValue<int>(), run["wallSeconds"]!.GetValue<double>(), run["activeSeconds"]!.GetValue<double>(), run["pausedSeconds"]!.GetValue<double>(), run["waitingForAPersonSeconds"]!.GetValue<double>()));
        Assert.Equal([30.0, 10.0], report["people"]!.AsArray().Select(person => person!["waitedSeconds"]!.GetValue<double>()));
        Assert.Equal(
            "q1 waited 30.0 s for its answer",
            report["signals"]!.AsArray().Single(signal => signal!["kind"]!.GetValue<string>() == "longestWaitForAPerson")!["said"]!.GetValue<string>());

        // The critical path weighs each step by its runs, never the pause its span held: b began before a ended, so
        // nothing comes before it, and it weighs its two runs.
        Assert.Equal(
            [("b", 100.0), ("c", 10.0)],
            report["criticalPath"]!.AsArray().Select(link => (link!["step"]!.GetValue<string>(), link["seconds"]!.GetValue<double>())));
    }

    /// <summary>
    /// The run's pause is the time from a session's last record to the next session's first event, whatever its kind: a
    /// resume's start writes what it takes up - a stopped step made a new attempt, the handoff it is given, a stop it applies,
    /// an answer it takes - before it records that it began, every write it held stamped as the hold is made, so the time
    /// between the sessions falls before that first write, never before the record of the session's beginning.
    /// </summary>
    /// <param name="first">The kind of the resumed session's first event.</param>
    [Theory]
    [InlineData(FlowChangeKind.Step)]
    [InlineData(FlowChangeKind.Handoff)]
    [InlineData(FlowChangeKind.StopApplied)]
    [InlineData(FlowChangeKind.Answer)]
    public void TheRunsPause_RunsToTheNextSessionsFirstEvent_WhateverItsKind(FlowChangeKind first)
    {
        var source = Source() with
        {
            Events =
            [
                new(1, Began, FlowEvent.KindOf(FlowChangeKind.SessionBegan)),
                new(2, Began.AddSeconds(100), FlowEvent.KindOf(FlowChangeKind.SessionEnded), Detail: "paused"),
                new(3, Began.AddSeconds(1000), FlowEvent.KindOf(first), Instance: "a"),
                new(4, Began.AddSeconds(1000), FlowEvent.KindOf(FlowChangeKind.Step), Instance: "a"),
                new(5, Began.AddSeconds(1000), FlowEvent.KindOf(FlowChangeKind.SessionBegan), Detail: "taken up from a run state holding 3 steps"),
                new(6, Began.AddSeconds(1100), FlowEvent.KindOf(FlowChangeKind.SessionEnded), Detail: "done"),
            ],
        };

        var run = FlowRunReport.Of(source)["theRun"]!;

        Assert.Equal((2, 900.0), (run["sessions"]!.GetValue<int>(), run["pausedSeconds"]!.GetValue<double>()));
    }

    /// <summary>
    /// A session a crash ended wrote no last record, so where it stopped and the next began is told only by the next
    /// session's record of its beginning: the time before that record is counted as the run's pause, as it always was, and
    /// nothing before a session's first event is taken for one.
    /// </summary>
    [Fact]
    public void TheRunsPause_AfterASessionACrashEnded_RunsToTheNextSessionsRecordOfItsBeginning()
    {
        var source = Source() with
        {
            Events =
            [
                new(1, Began, FlowEvent.KindOf(FlowChangeKind.SessionBegan)),
                new(2, Began.AddSeconds(100), FlowEvent.KindOf(FlowChangeKind.Step), Instance: "a"),
                new(3, Began.AddSeconds(1000), FlowEvent.KindOf(FlowChangeKind.SessionBegan)),
                new(4, Began.AddSeconds(1100), FlowEvent.KindOf(FlowChangeKind.SessionEnded), Detail: "done"),
            ],
        };

        var run = FlowRunReport.Of(source)["theRun"]!;

        Assert.Equal((2, 900.0), (run["sessions"]!.GetValue<int>(), run["pausedSeconds"]!.GetValue<double>()));
    }

    /// <summary>
    /// After a crash, which leaves no last record, the run's pause runs from the crashed session's last event to the next
    /// session's own first event, whatever its kind, by the session each event names: a resume's start writes what it takes
    /// up - a stopped step made a new attempt, the handoff it is given - before it records that it began, so the time between
    /// the two falls before that first write, never before the record of the beginning.
    /// </summary>
    /// <param name="first">The kind of the resumed session's first event.</param>
    [Theory]
    [InlineData(FlowChangeKind.Step)]
    [InlineData(FlowChangeKind.Handoff)]
    public void TheRunsPause_AfterACrash_RunsFromTheCrashedSessionsLastEvent_ToTheNextSessionsFirst(FlowChangeKind first)
    {
        var source = Source() with
        {
            Events =
            [
                new(1, Began, FlowEvent.KindOf(FlowChangeKind.SessionBegan), Session: 1),
                new(2, Began.AddSeconds(100), FlowEvent.KindOf(FlowChangeKind.Step), Instance: "a", Session: 1),
                new(3, Began.AddSeconds(1000), FlowEvent.KindOf(first), Instance: "a", Session: 2),
                new(4, Began.AddSeconds(1000), FlowEvent.KindOf(FlowChangeKind.Step), Instance: "a", Session: 2),
                new(5, Began.AddSeconds(1000), FlowEvent.KindOf(FlowChangeKind.SessionBegan), Detail: "taken up from a run state holding 3 steps", Session: 2),
                new(6, Began.AddSeconds(1100), FlowEvent.KindOf(FlowChangeKind.SessionEnded), Detail: "done", Session: 2),
            ],
        };

        var run = FlowRunReport.Of(source)["theRun"]!;

        Assert.Equal((2, 900.0), (run["sessions"]!.GetValue<int>(), run["pausedSeconds"]!.GetValue<double>()));
    }

    /// <summary>
    /// What is written after a session's end and before the next session's - an answer the session's last poll takes, an
    /// inbox entry weighed - is the ended session's, and ends no pause: the run's pause runs from the session's last record
    /// to the next session's own first event.
    /// </summary>
    [Fact]
    public void TheRunsPause_RunsFromASessionsEnd_OverWhatIsWrittenBeforeTheNextSession()
    {
        var source = Source() with
        {
            Events =
            [
                new(1, Began, FlowEvent.KindOf(FlowChangeKind.SessionBegan), Session: 1),
                new(2, Began.AddSeconds(100), FlowEvent.KindOf(FlowChangeKind.SessionEnded), Detail: "paused", Session: 1),
                new(3, Began.AddSeconds(101), FlowEvent.KindOf(FlowChangeKind.Answer), Detail: "'q1' answered 'go' by a person", Session: 1),
                new(4, Began.AddSeconds(1000), FlowEvent.KindOf(FlowChangeKind.Step), Instance: "a", Session: 2),
                new(5, Began.AddSeconds(1000), FlowEvent.KindOf(FlowChangeKind.SessionBegan), Session: 2),
                new(6, Began.AddSeconds(1100), FlowEvent.KindOf(FlowChangeKind.SessionEnded), Detail: "done", Session: 2),
            ],
        };

        var run = FlowRunReport.Of(source)["theRun"]!;

        Assert.Equal((2, 900.0), (run["sessions"]!.GetValue<int>(), run["pausedSeconds"]!.GetValue<double>()));
    }

    /// <summary>
    /// An older build's events name no session and are read as that build's were - the pause from a session's last record
    /// to the next event, and after a crash to the next session's record of its beginning - and one of this build's that
    /// follows them begins a session of its own: the pause runs from the older session's last event to it.
    /// </summary>
    /// <param name="thenThisBuild">Whether the second session is this build's, its events naming it; else the older build's too.</param>
    /// <param name="paused">The run's pause.</param>
    [Theory]
    [InlineData(false, 1.0)]
    [InlineData(true, 900.0)]
    public void TheRunsPause_OfEventsThatNameNoSession_IsReadAsTheirBuildReadIt(bool thenThisBuild, double paused)
    {
        var source = Source() with
        {
            Events =
            [
                new(1, Began, FlowEvent.KindOf(FlowChangeKind.SessionBegan)),
                new(2, Began.AddSeconds(100), FlowEvent.KindOf(FlowChangeKind.SessionEnded), Detail: "paused"),
                new(3, Began.AddSeconds(101), FlowEvent.KindOf(FlowChangeKind.Answer), Detail: "'q1' answered 'go' by a person"),
                new(4, Began.AddSeconds(1000), FlowEvent.KindOf(FlowChangeKind.Step), Instance: "a", Session: thenThisBuild ? 2 : null),
                new(5, Began.AddSeconds(1000), FlowEvent.KindOf(FlowChangeKind.SessionBegan), Session: thenThisBuild ? 2 : null),
                new(6, Began.AddSeconds(1100), FlowEvent.KindOf(FlowChangeKind.SessionEnded), Detail: "done", Session: thenThisBuild ? 2 : null),
            ],
        };

        var run = FlowRunReport.Of(source)["theRun"]!;

        Assert.Equal((2, paused), (run["sessions"]!.GetValue<int>(), run["pausedSeconds"]!.GetValue<double>()));
    }

    /// <summary>
    /// Each signal fires on what it names - the slowest steps, the most expensive, the most retried, every fallback,
    /// the longest wait for a person, a queue wait past its share of a step's time, a cache share under its bound,
    /// a step that read past the depth of one graph answer, output a digest held unread, a review at its bound, a class
    /// reopened twice, a hotspot, spend that could not be counted - each with an id of its own and naming its steps and
    /// its numbers, and each threshold-bound one is silent below its threshold.
    /// </summary>
    [Fact]
    public void EachSignal_FiresOnWhatItNames_AndIsSilentBelowItsThreshold()
    {
        var signals = FlowRunReport.Of(Source())["signals"]!.AsArray();

        Assert.Equal(
            [
                "slowestStep#1", "slowestStep#2", "slowestStep#3", "mostExpensiveStep#1", "mostExpensiveStep#2", "retriedStep#1", "fallback#1",
                "longestWaitForAPerson#1", "queueWait#1", "cacheShare#1", "wideGraphQuery#1", "unparsedOutput#1", "reviewAtItsBound#1", "classReopenedTwice#1",
                "classReopenedTwice#2", "hotspot#1", "uncountedSpend#1",
            ],
            signals.Select(signal => signal!["id"]!.GetValue<string>()));
        Assert.Equal(
            [
                "c attempt 1: leg 'linux' printed 4 line(s) that look like errors and no parser read",
                "'c-rate' of agent 'item-1' was reopened 2 times",
                "'c-frame' of agent 'item-2' was reopened 2 times",
            ],
            signals.Where(signal => signal!["kind"]!.GetValue<string>() is "unparsedOutput" or "classReopenedTwice").Select(signal => signal!["said"]!.GetValue<string>()));

        // The step's deepest is the deepest of its attempts with its numbers said; a step whose deepest reach is at
        // the depth itself - b asked page 3 of one answer - is no signal.
        Assert.Equal(
            "a read to page 4 of one graph answer ('find'), past 3, asking 2 page(s) of it and 2 page(s) in all past the first",
            signals.Single(signal => signal!["kind"]!.GetValue<string>() == "wideGraphQuery")!["said"]!.GetValue<string>());

        // The same run under thresholds nothing reaches: only the signals no threshold holds back remain.
        var quiet = FlowRunReport.Of(Source() with
        {
            Thresholds = new FlowReportThresholds(Top: 1, QueueSharePercent: 90, CacheSharePercent: 100, CacheInputTokens: 10_000_000, GraphPageDepth: 100),
        })["signals"]!.AsArray().Select(signal => signal!["kind"]!.GetValue<string>()).ToList();

        Assert.Equal(["slowestStep", "mostExpensiveStep", "retriedStep", "fallback", "longestWaitForAPerson", "unparsedOutput", "reviewAtItsBound", "classReopenedTwice", "classReopenedTwice", "hotspot", "uncountedSpend"], quiet);
    }

    /// <summary>
    /// A signal that names no step - a review at its bound, a class reopened twice, spend that could not be counted - is
    /// said by its id and its words in every form, its steps an empty list in the document and no word of the text; and a
    /// member of a row that holds an empty list is said as nothing, as a null one is, so no name is said without a value.
    /// </summary>
    [Fact]
    public void ASignalThatNamesNoStep_IsSaidByItsIdAndItsWords_InEveryForm()
    {
        var report = FlowRunReport.Of(Source());
        string[] said =
        [
            "reviewAtItsBound#1: a loop reached its bound and asked",
            "classReopenedTwice#1: 'c-rate' of agent 'item-1' was reopened 2 times",
            "classReopenedTwice#2: 'c-frame' of agent 'item-2' was reopened 2 times",
            "uncountedSpend#1: the run's dollars are not known past 0.0300 USD: no provider lists 'model-z'",
        ];

        Assert.Equal(
            ["[]", "[]", "[]", "[]"],
            report["signals"]!.AsArray().Where(signal => signal!["kind"]!.GetValue<string>() is "reviewAtItsBound" or "classReopenedTwice" or "uncountedSpend").Select(signal => signal!["steps"]!.ToJsonString()));

        var text = FlowRunReport.Text(report).Split('\n');
        var markdown = FlowRunReport.Markdown(report).Split('\n');

        Assert.Equal([.. said.Select(line => $"  {line}")], text.Where(line => said.Any(one => line.EndsWith(one, StringComparison.Ordinal))));
        Assert.Equal([.. said.Select(line => $"- {line}")], markdown.Where(line => said.Any(one => line.EndsWith(one, StringComparison.Ordinal))));

        // A question's row with a member holding an empty list is said without it, in every form that says the row.
        report["people"]![0]!.AsObject().Insert(3, "options", new JsonArray());
        var person = "q1; question q1; kind failure; askedAt";

        Assert.Contains(FlowRunReport.Text(report).Split('\n'), line => line.StartsWith($"  id {person}", StringComparison.Ordinal));
        Assert.Contains(FlowRunReport.Markdown(report).Split('\n'), line => line.StartsWith($"- id {person}", StringComparison.Ordinal));
        Assert.DoesNotContain(FlowRunReport.Text(report).Split('\n'), line => line.Contains(" ;", StringComparison.Ordinal));
        Assert.DoesNotContain(FlowRunReport.Markdown(report).Split('\n'), line => line.Contains(" ;", StringComparison.Ordinal));
    }

    /// <summary>
    /// Every failed attempt is an error row of its own (<c>&lt;instance&gt;@&lt;attempt&gt;</c>): its code, why it
    /// ended, its error, the exception it threw whole - type, message, stack and causes, and what the bounds cut of each -
    /// the first error its digests read, what handled it and the question its ending raised, each read from the attempt's
    /// own entry: an attempt before the last keeps its own first error, an attempt that raised no question names none, and
    /// the question one raised is named once it is answered and the step asks none; every form says them.
    /// </summary>
    [Fact]
    public void EachFailedAttempt_IsAnErrorRow_WithItsCauseItsExceptionAndItsDigestsFirstError()
    {
        var thrown = new ExceptionRecord("InvalidOperationException", "the node has a parent", [new StackFrame("at Rows.Keep()", File: "src/Rows.cs", Line: 12, InTree: true)], []);
        var source = Source();
        var failed = source.Flow.Steps[2] with
        {
            HandledBy = "fix",
            Question = null,
            Measure = new FlowStepMeasure(Attempts:
            [
                new FlowStepAttempt(1, Outcome: "Failed", Exit: 20, Error: "it did not build", FirstError: JsonNode.Parse("""{"code":"CS1002","file":"src/a.cs","line":3}""")!.AsObject()),
                new FlowStepAttempt(2, Outcome: "Failed", Exit: 70, Error: "it threw", Cause: "LockHeld", Exception: thrown, FirstError: JsonNode.Parse("""{"code":"CS0103","file":"src/b.cs","line":7}""")!.AsObject(), Question: "q1"),
            ]),
            Output = null,
        };

        var report = FlowRunReport.Of(source with { Flow = source.Flow with { Steps = [source.Flow.Steps[0], source.Flow.Steps[1], failed] } });
        var errors = report["errors"]!.AsArray();

        Assert.Equal(["b@1", "c@1", "c@2"], errors.Select(error => error!["id"]!.GetValue<string>()));
        Assert.True(
            JsonNode.DeepEquals(
                JsonNode.Parse("""
                    {
                      "id": "c@1",
                      "step": "c",
                      "attempt": 1,
                      "exit": 20,
                      "cause": null,
                      "error": "it did not build",
                      "exception": null,
                      "firstError": {"code": "CS1002", "file": "src/a.cs", "line": 3},
                      "handledBy": "fix",
                      "question": null
                    }
                    """),
                errors[1]),
            errors[1]!.ToJsonString());
        Assert.True(
            JsonNode.DeepEquals(
                JsonNode.Parse("""
                    {
                      "id": "c@2",
                      "step": "c",
                      "attempt": 2,
                      "exit": 70,
                      "cause": "LockHeld",
                      "error": "it threw",
                      "exception": {"type": "InvalidOperationException", "message": "the node has a parent", "stack": [{"text": "at Rows.Keep()", "file": "src/Rows.cs", "line": 12, "kind": "call", "inTree": true}], "causedBy": [], "stackCut": 0, "causesCut": 0},
                      "firstError": {"code": "CS0103", "file": "src/b.cs", "line": 7},
                      "handledBy": "fix",
                      "question": "q1"
                    }
                    """),
                errors[2]),
            errors[2]!.ToJsonString());

        const string First = "c@1, exit 20: it did not build; first error code CS1002; file src/a.cs; line 3 (handled by fix)";
        const string Second = "c@2, exit 70 (LockHeld): it threw; threw InvalidOperationException: the node has a parent; first error code CS0103; file src/b.cs; line 7 (handled by fix), asked as q1";
        Assert.Contains($"  {First}", FlowRunReport.Text(report).Split('\n'));
        Assert.Contains($"  {Second}", FlowRunReport.Text(report).Split('\n'));
        Assert.Contains($"- {First}", FlowRunReport.Markdown(report).Split('\n'));
        Assert.Contains($"- {Second}", FlowRunReport.Markdown(report).Split('\n'));
    }

    /// <summary>
    /// Every row of every list the report holds has an id of its own, one within its section, by which a reader - the
    /// analyst among them - names it: a step's and a link's its instance, a question's its own, a dollars group's its
    /// name, a failed attempt's and a signal's their own.
    /// </summary>
    [Fact]
    public void EveryRowOfAList_HoldsAnIdOfItsOwn_OneWithinItsSection()
    {
        var report = FlowRunReport.Of(Source());

        string[] IdsOf(JsonNode section) => [.. section.AsArray().Select(row => row!["id"]!.GetValue<string>())];

        Assert.Equal(["a", "b", "c"], IdsOf(report["steps"]!));
        Assert.Equal(["a", "b", "c"], IdsOf(report["criticalPath"]!));
        Assert.Equal(["b@1", "c@1"], IdsOf(report["errors"]!));
        Assert.Equal(["q1", "q2"], IdsOf(report["people"]!));
        Assert.Equal(["model-x", "model-y"], IdsOf(report["totals"]!["dollarsBy"]!["groups"]!));
        Assert.Equal(IdsOf(report["signals"]!).Length, IdsOf(report["signals"]!).Distinct(StringComparer.Ordinal).Count());
    }

    /// <summary>
    /// The run's record of affected tests is a section of its own, alike in every form: each entry as it reads, each of
    /// its legs' choice counted by what chose each unit, each unit a check named of which a leg's runner lists a unit no
    /// change and no doubt chose - what the graph missed, said only where every leg chose, and never of a name its runner
    /// lists nothing for, which ran nowhere - the units named and run nowhere, and the run's totals of each. A run that
    /// keeps no record says nothing of it, and one whose record does not read says so in its notes, never refusing the
    /// whole report.
    /// </summary>
    [Fact]
    public void TheAffectedTests_AreToldEntryByEntry_WithWhatTheGraphMissed_AndTheRunsTotals()
    {
        var chose = new AffectedLeg(
            "wsl",
            3,
            [
                new AffectedUnit("A.1", AffectedSources.Changes, ["t:A"], [new ChangeAsked("src/a.cs")], []),
                new AffectedUnit("B.1", AffectedSources.Doubt, [], [], []),
                new AffectedUnit("Check.1", AffectedSources.Named, [], [], []),
            ],
            [new AffectedDoubt(AffectedDoubtKinds.Match, string.Empty, "the runner listed a unit that no test the codebase graph knows is held by") { Units = ["B.1"] }],
            false,
            [])
        {
            NamedUnits = [new AffectedNamedUnits("Check.1", ["Check.1"]), new AffectedNamedUnits("Gone", [])],
        };
        var whole = new AffectedLeg("native", 0, [], [], true, []) { WholeBecause = "noGraph: the run graphs no codebase" };
        var untested = new AffectedUntested(new ChangeAsked("docs/a.md"), [new AffectedStep("md:docs/a.md", "a.md", "was changed")]);
        var a = new FlowAffectedTests("items[0]", [], "items[0].verify", Began)
        {
            Item = "items[0]",
            Name = "a",
            Named = [new AffectedNamed("Check.1", AffectedNamers.Check), new AffectedNamed("Gone", AffectedNamers.Check), new AffectedNamed("Plan.1", AffectedNamers.Plan)],
            Legs = [chose],
            Untested = [untested],
            Nowhere = ["Gone"],
        };
        var b = new FlowAffectedTests("items[1]", [], "items[1].verify", Began) { Item = "items[1]", Name = "b", Named = [new AffectedNamed("Other.1", AffectedNamers.Check)], Legs = [chose with { Units = [] }, whole] };
        var step = new FlowAffectedTests("verify", ["Plan.1"], "verify", Began);
        var source = Source() with { Affected = new FlowAffectedTestsFile(FlowAffectedTestsFile.CurrentSchema, "r1", Began, [a, b, step]) };

        var report = FlowRunReport.Of(source);
        var affected = report["affectedTests"]!;

        Assert.Equal(["items[0]", "items[1]", "verify"], affected["entries"]!.AsArray().Select(entry => entry!["id"]!.GetValue<string>()));
        Assert.Equal([a.Told(), b.Told(), step.Told()], affected["entries"]!.AsArray().Select(entry => entry!["said"]!.GetValue<string>()));
        Assert.Equal(
            """[{"id":"wsl","listed":3,"changes":1,"doubt":1,"named":1,"whole":null}]""",
            affected["entries"]![0]!["legs"]!.ToJsonString());
        Assert.Equal(["Check.1"], affected["entries"]![0]!["missed"]!.AsArray().Select(unit => unit!.GetValue<string>()));
        Assert.Empty(affected["entries"]![1]!["missed"]!.AsArray());
        Assert.Equal(
            """{"entries":3,"changes":1,"doubt":1,"named":1,"wholeLegs":1,"untested":1,"nowhere":1,"missed":1}""",
            affected["totals"]!.ToJsonString());

        string[] lines =
        [
            a.Told(),
            "the graph missed 'Check.1' of 'items[0]': a check named it, and a unit a leg's runner lists for it was chosen for no change and no doubt",
            b.Told(),
            step.Told(),
            "in all, 3 entr(ies): unit(s) chosen for the changes 1, for a doubt 1, named 1; leg(s) run whole 1; change(s) that reach no test 1; unit(s) named and run nowhere 1; unit(s) the graph missed 1",
        ];

        Assert.Contains($"affected tests:\n{string.Join("\n", lines.Select(line => $"  {line}"))}\n", FlowRunReport.Text(report), StringComparison.Ordinal);
        Assert.Contains($"## Affected tests\n\n{string.Join("\n", lines.Select(line => $"- {line}"))}\n", FlowRunReport.Markdown(report), StringComparison.Ordinal);

        Assert.Null(FlowRunReport.Of(Source())["affectedTests"]);
        Assert.DoesNotContain("affected tests", FlowRunReport.Text(FlowRunReport.Of(Source())), StringComparison.Ordinal);

        var unread = FlowRunReport.Of(source with { Affected = null, AffectedWhy = "its schema is 3, and this build reads 1 and 2" });

        Assert.Contains(
            $"'{source.Layout.AffectedTestsFile}' does not read: its schema is 3, and this build reads 1 and 2 - so the report says nothing of the tests the run's work items affected",
            unread["notes"]!.AsArray().Select(note => note!.GetValue<string>()));
    }

    /// <summary>A run still going is said so at the time of its last record, marked partial.</summary>
    [Fact]
    public void ARunStillGoing_IsSaidSoAtItsLastRecord_MarkedPartial()
    {
        var report = FlowRunReport.Of(Source() with { Flow = Source().Flow with { Status = "Running" } });

        Assert.True(report["partial"]!.GetValue<bool>());
        Assert.Equal(FlowTimeConverter.Written(Began.AddSeconds(100)), report["at"]!.GetValue<string>());
    }

    /// <summary>
    /// The report's notes say what its records could not give it: an events file not read whole, in its reader's own
    /// words - a torn last line, and apart from it the lines a power loss left from the first that holds a NUL on - the
    /// report as of the event before it; and a definition that is not there, or is there and does not read with why said,
    /// so no critical path is named.
    /// </summary>
    [Fact]
    public void TheNotes_SayAnEventsFileNotReadWhole_AndADefinitionThatIsNotThereOrDoesNotRead()
    {
        var source = Source();
        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;
        var torn = temp.Combine("torn.jsonl");
        var cut = temp.Combine("cut.jsonl");

        foreach (var file in new[] { torn, cut })
        {
            using var log = FlowEventLog.Open(files, file);
            _ = log.Append(Began, FlowChangeKind.SessionBegan);
        }

        File.AppendAllText(torn, """{"seq": 2, "at""");
        File.WriteAllBytes(cut, [.. File.ReadAllBytes(cut), .. new byte[5], .. System.Text.Encoding.UTF8.GetBytes("2}\n")]);

        Assert.Empty(FlowRunReport.Of(source)["notes"]!.AsArray());
        Assert.Equal(
            [
                $$"""'{{source.Layout.EventsFile}}' was not read whole: the log's last line has no newline and was set aside: '{"seq": 2, "at'; the report is as of the event before it""",
                $"'{source.Layout.DefinitionFile}' is not there, so the report names no critical path: the steps' dependencies are the definition's",
            ],
            FlowRunReport.Of(source with { EventsSetAside = FlowEventLog.Read(files, torn).Torn, Definition = null })["notes"]!.AsArray().Select(note => note!.GetValue<string>()));
        Assert.Equal(
            [$"'{source.Layout.EventsFile}' was not read whole: the log's lines from the one after event 1 on hold a NUL, what a power loss left of a pass never put on the disk, and were set aside: ''; the report is as of the event before it"],
            FlowRunReport.Of(source with { EventsSetAside = FlowEventLog.Read(files, cut).Torn })["notes"]!.AsArray().Select(note => note!.GetValue<string>()));
        Assert.Equal(
            [$"'{source.Layout.DefinitionFile}' does not read: it holds null - so the report names no critical path: the steps' dependencies are the definition's"],
            FlowRunReport.Of(source with { Definition = null, DefinitionWhy = "it holds null" })["notes"]!.AsArray().Select(note => note!.GetValue<string>()));
    }

    /// <summary>
    /// A definition that does not read is a note in the report, never a refusal of the whole read: the verb answers exit
    /// 0 with the report and its note saying why the file does not read - and no critical path - in text, Markdown and
    /// the one JSON document; the analysis, which needs the definition, is refused naming why it does not read.
    /// </summary>
    [Fact]
    public async Task ADefinitionThatDoesNotRead_IsANoteInTheReport_NeverARefusalOfTheWholeRead()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var layout = OrchestratorLayout.Of(new HarnessLayout(kit.Main, kit.Main), "o1");
        kit.Harness.OrchestrationStore.WriteFlow(layout, Source().Flow with { Run = "o1" });

        // The frozen definition, damaged where the run keeps it: a file that is there and does not read.
        File.WriteAllText(layout.DefinitionFile, "null");

        var text = await CliRunner.RunAsync([FlowService.ReadReportCommand, "o1", "-C", kit.Main], TestContext.Current.CancellationToken);
        var markdown = await CliRunner.RunAsync([FlowService.ReadReportCommand, "o1", "--markdown", "-C", kit.Main], TestContext.Current.CancellationToken);
        var json = await CliRunner.RunAsync([FlowService.ReadReportCommand, "o1", "--json", "-C", kit.Main], TestContext.Current.CancellationToken);
        var analysed = await CliRunner.RunAsync([FlowService.AnalyzeReportCommand, "o1", "-C", kit.Main], TestContext.Current.CancellationToken);

        var note = $"'{layout.DefinitionFile}' does not read: it holds null - so the report names no critical path: the steps' dependencies are the definition's";

        Assert.Equal(0, text.ExitCode);
        Assert.Contains("notes:", text.StandardOutput.Replace("\r\n", "\n").Split('\n'));
        Assert.Contains($"  {note}", text.StandardOutput.Replace("\r\n", "\n").Split('\n'));
        Assert.Contains($"- {note}", markdown.StandardOutput.Replace("\r\n", "\n").Split('\n'));

        var document = JsonNode.Parse(json.StandardOutput)!.AsObject();

        Assert.Equal(["exitCode", "summary", "report"], document.Select(member => member.Key));
        Assert.Equal((0, "o1"), (document["exitCode"]!.GetValue<int>(), document["report"]!["run"]!.GetValue<string>()));
        Assert.Empty(document["report"]!["criticalPath"]!.AsArray());
        Assert.Equal([note], document["report"]!["notes"]!.AsArray().Select(each => each!.GetValue<string>()));

        Assert.Equal(HarnessExit.Refused, analysed.ExitCode);
        Assert.Contains($"'{layout.DefinitionFile}' does not read: it holds null, so run 'o1' holds no definition to analyse", analysed.StandardOutput + analysed.StandardError, StringComparison.Ordinal);
    }

    /// <summary>
    /// The verb reads the run's record of affected tests from disk into its report; a record that is there and does not read
    /// is a note in the report, which answers 0 all the same, never a refusal of the whole read.
    /// </summary>
    [Fact]
    public async Task TheRunsRecordOfAffectedTests_IsReadIntoItsReport_AndOneThatDoesNotReadIsANote()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var layout = OrchestratorLayout.Of(new HarnessLayout(kit.Main, kit.Main), "o1");
        var entry = new FlowAffectedTests("verify", ["Plan.1"], "verify", Began);

        kit.Harness.OrchestrationStore.WriteFlow(layout, Source().Flow with { Run = "o1" });
        kit.Harness.OrchestrationStore.WriteAffectedTests(layout, new FlowAffectedTestsFile(FlowAffectedTestsFile.CurrentSchema, "o1", Began, [entry]));

        var read = await CliRunner.RunAsync([FlowService.ReadReportCommand, "o1", "--json", "-C", kit.Main], TestContext.Current.CancellationToken);

        Assert.Equal(
            [entry.Told()],
            JsonNode.Parse(read.StandardOutput)!["report"]!["affectedTests"]!["entries"]!.AsArray().Select(each => each!["said"]!.GetValue<string>()));

        File.WriteAllText(layout.AffectedTestsFile, "null");

        var unread = JsonNode.Parse((await CliRunner.RunAsync([FlowService.ReadReportCommand, "o1", "--json", "-C", kit.Main], TestContext.Current.CancellationToken)).StandardOutput)!;

        Assert.Equal(0, unread["exitCode"]!.GetValue<int>());
        Assert.Null(unread["report"]!["affectedTests"]);
        Assert.Contains(
            $"'{layout.AffectedTestsFile}' does not read: it holds null - so the report says nothing of the tests the run's work items affected",
            unread["report"]!["notes"]!.AsArray().Select(each => each!.GetValue<string>()));
    }

    /// <summary>
    /// Who broke it: each red test a test step proved, with what the run's red results say of it, its owner or not known,
    /// and how it came out in each run of its proof; each proof with how many red tests each verdict holds, its runs, the
    /// views of a copy it made and whether it ended; and the run's totals - the same in text, Markdown and JSON. A run that
    /// proved nothing says nothing of it, and a proof that does not read is a note.
    /// </summary>
    [Fact]
    public void WhoBrokeEachRedTest_IsToldTestByTest_WithEachProofsCounts_AndTheRunsTotals()
    {
        var own = new FlowProofTest("Shop.RateTests.Holds", "Shop.RateTests", FlowProofVerdicts.Own, "items[0]", "it passed without its changes, twice", new FlowProofRuns("red", "red", "passed", "passed"));
        var item = new FlowProof(FlowProof.CurrentSchema, "items[0].verify", 2, "items[0]", [new FlowProofLeg("linux", [own], null)])
        {
            ItemSaid = "work item 'a' (items[0])",
            Ended = true,
            Runs = [new FlowProofRun(1, "/w/a1", "again", ["linux"], false, true, "/r/1"), new FlowProofRun(2, "/c", "without", ["linux"], false, false, "/r/2"), new FlowProofRun(3, "/c", "once more", ["linux"], false, true, "/r/3")],
            Views = [new FlowProofView("items[0]", "/c", ["src/rate.txt"], [], null)],
        };
        var red = new FlowProofTest("linux", null, FlowProofVerdicts.Red, null, "its build failed, and a build reads the same inputs in the same tree; no work item whose folded changes this tree holds selected it, so who broke it is not known", new FlowProofRuns("red", "notRun", null, null));
        var gate = new FlowProof(FlowProof.CurrentSchema, "gate", 1, null, [new FlowProofLeg("linux", [red], "why")]) { Ended = true };
        var cut = new FlowProofTest("T.Holds", null, FlowProofVerdicts.Untold, null, "its proof has not ended", new FlowProofRuns("red", null, null, null));
        var stopped = new FlowProof(FlowProof.CurrentSchema, "items[1].verify", 1, "items[1]", [new FlowProofLeg("linux", [cut], null)]) { ItemSaid = "work item 'b' (items[1])" };

        var report = FlowRunReport.Of(Source() with { Proofs = [item, gate, stopped] });
        var proved = report["whoBrokeIt"]!;

        Assert.Equal(
            ["items[0].verify@2/linux/Shop.RateTests.Holds", "gate@1/linux/linux", "items[1].verify@1/linux/T.Holds"],
            proved["tests"]!.AsArray().Select(test => test!["id"]!.GetValue<string>()));
        Assert.Equal([own.Said(item.ItemSaid), red.Said(null), cut.Said(stopped.ItemSaid)], proved["tests"]!.AsArray().Select(test => test!["said"]!.GetValue<string>()));
        Assert.Equal("""{"with":"red","again":"red","without":"passed","withoutAgain":"passed"}""", proved["tests"]![0]!["runs"]!.ToJsonString());
        Assert.Equal(
            """[{"id":"items[0].verify@2","ended":true,"own":1,"before":0,"changing":0,"untold":0,"red":0,"runs":3,"views":1},{"id":"gate@1","ended":true,"own":0,"before":0,"changing":0,"untold":0,"red":1,"runs":0,"views":0},{"id":"items[1].verify@1","ended":false,"own":0,"before":0,"changing":0,"untold":1,"red":0,"runs":0,"views":0}]""",
            proved["proofs"]!.ToJsonString());
        Assert.Equal("""{"tests":3,"own":1,"before":0,"changing":0,"untold":1,"red":1,"runs":3,"views":1}""", proved["totals"]!.ToJsonString());

        string[] lines =
        [
            $"items[0].verify@2/linux/Shop.RateTests.Holds: {own.Said(item.ItemSaid)} - owner items[0]; runs: its run red, again in its tree red, without the item's changes passed, once more there passed",
            $"gate@1/linux/linux: {red.Said(null)} - owner not known; runs: its run red, again in its tree notRun",
            $"items[1].verify@1/linux/T.Holds: {cut.Said(stopped.ItemSaid)} - owner not known; runs: its run red",
            "items[0].verify@2: 1 own, 0 before, 0 changing, 0 untold, 0 red; 3 run(s), 1 view(s) of a copy",
            "gate@1: 0 own, 0 before, 0 changing, 0 untold, 1 red; 0 run(s), 0 view(s) of a copy",
            "items[1].verify@1: 0 own, 0 before, 0 changing, 1 untold, 0 red; 0 run(s), 0 view(s) of a copy; cut off before it ended, so it names no owner",
            "in all, 3 red test(s): 1 own, 0 before, 0 changing, 1 untold, 1 red; 3 run(s), 1 view(s) of a copy",
        ];

        Assert.Contains($"who broke it:\n{string.Join("\n", lines.Select(line => $"  {line}"))}\n", FlowRunReport.Text(report), StringComparison.Ordinal);
        Assert.Contains($"## Who broke it\n\n{string.Join("\n", lines.Select(line => $"- {line}"))}\n", FlowRunReport.Markdown(report), StringComparison.Ordinal);
        Assert.Null(FlowRunReport.Of(Source())["whoBrokeIt"]);
        Assert.DoesNotContain("who broke it", FlowRunReport.Text(FlowRunReport.Of(Source())), StringComparison.Ordinal);
        Assert.Contains(
            "'/r/proof.json' does not read: its schema is 2, and this build reads 1 - so the report says nothing of who broke the red tests it proved",
            FlowRunReport.Of(Source() with { ProofsUnread = [("/r/proof.json", "its schema is 2, and this build reads 1")] })["notes"]!.AsArray().Select(note => note!.GetValue<string>()));
    }

    /// <summary>
    /// The verb reads each test step's proof from its directory into its report; a proof that is there and does not read
    /// is a note in the report, which answers 0 all the same.
    /// </summary>
    [Fact]
    public async Task EachTestStepsProof_IsReadIntoTheRunsReport_AndOneThatDoesNotReadIsANote()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var layout = OrchestratorLayout.Of(new HarnessLayout(kit.Main, kit.Main), "o1");
        var proof = new FlowProof(FlowProof.CurrentSchema, "verify", 1, null, [new FlowProofLeg("linux", [new FlowProofTest("T.Holds", null, FlowProofVerdicts.Changing, null, "it passed when run again in the same tree", new FlowProofRuns("red", "passed", null, null))], null)]) { Ended = true };
        var file = Path.Combine(layout.InstanceDirectory("verify", null), OrchestratorLayout.ProofFileName);

        kit.Harness.OrchestrationStore.WriteFlow(layout, Source().Flow with { Run = "o1", Steps = [.. Source().Flow.Steps, Step("verify", "test", "Done", Began, Began.AddSeconds(5))] });
        kit.Harness.FileSystem.CreateDirectory(layout.InstanceDirectory("verify", null));
        kit.Harness.OrchestrationStore.WriteProof(file, proof);

        var read = JsonNode.Parse((await CliRunner.RunAsync([FlowService.ReadReportCommand, "o1", "--json", "-C", kit.Main], TestContext.Current.CancellationToken)).StandardOutput)!;

        Assert.Equal(
            ["changes from run to run: it passed when run again in the same tree"],
            read["report"]!["whoBrokeIt"]!["tests"]!.AsArray().Select(test => test!["said"]!.GetValue<string>()));

        File.WriteAllText(file, "null");

        var unread = JsonNode.Parse((await CliRunner.RunAsync([FlowService.ReadReportCommand, "o1", "--json", "-C", kit.Main], TestContext.Current.CancellationToken)).StandardOutput)!;

        Assert.Equal(0, unread["exitCode"]!.GetValue<int>());
        Assert.Null(unread["report"]!["whoBrokeIt"]);
        Assert.Contains(
            $"'{file}' does not read: it holds null - so the report says nothing of who broke the red tests it proved",
            unread["report"]!["notes"]!.AsArray().Select(each => each!.GetValue<string>()));

        File.WriteAllText(file, System.Text.Json.JsonSerializer.Serialize(proof with { Schema = 2 }, JsonStateFile.Options));

        var later = JsonNode.Parse((await CliRunner.RunAsync([FlowService.ReadReportCommand, "o1", "--json", "-C", kit.Main], TestContext.Current.CancellationToken)).StandardOutput)!;

        Assert.Contains(
            $"'{file}' does not read: its schema is 2, and this build reads 1 - so the report says nothing of who broke the red tests it proved",
            later["report"]!["notes"]!.AsArray().Select(each => each!.GetValue<string>()));
    }

    /// <summary>
    /// The verb answers the report over a run's records on disk - the issues it owed a later round among them - in text,
    /// as Markdown and as one JSON document - its code, its line and the report, the shape a read that stopped early
    /// keeps, its report null - and says in its notes an events file's torn last line, reading the report as of the
    /// event before it.
    /// </summary>
    [Fact]
    public async Task TheVerb_AnswersTheReport_FromTheRunsRecordsOnDisk_InOneShape()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var layout = OrchestratorLayout.Of(new HarnessLayout(kit.Main, kit.Main), "o1");
        kit.Harness.OrchestrationStore.WriteFlow(layout, Source().Flow with { Run = "o1" });
        kit.Harness.OrchestrationStore.WriteNextRound(layout, new FlowNextRoundFile(1, "o1", Began, [new FlowNextIssue("nx-1", "a broken parser", "it reads one format", ["src/Parser.cs"], ["src/Parser.cs"], "", [], "a", Began)]));

        var text = await CliRunner.RunAsync([FlowService.ReadReportCommand, "o1", "-C", kit.Main], TestContext.Current.CancellationToken);
        var markdown = await CliRunner.RunAsync([FlowService.ReadReportCommand, "o1", "--markdown", "-C", kit.Main], TestContext.Current.CancellationToken);
        var json = await CliRunner.RunAsync([FlowService.ReadReportCommand, "o1", "--json", "-C", kit.Main], TestContext.Current.CancellationToken);
        var stopped = await CliRunner.RunAsync([FlowService.ReadReportCommand, "o9", "--json", "-C", kit.Main], TestContext.Current.CancellationToken);

        Assert.Equal(0, text.ExitCode);
        Assert.Contains("totals:", text.StandardOutput, StringComparison.Ordinal);
        Assert.Contains("## Steps", markdown.StandardOutput, StringComparison.Ordinal);
        Assert.Contains("| a | orient | Done |", markdown.StandardOutput, StringComparison.Ordinal);

        var document = JsonNode.Parse(json.StandardOutput)!.AsObject();
        var refused = JsonNode.Parse(stopped.StandardOutput)!.AsObject();

        Assert.Equal(["exitCode", "summary", "report"], document.Select(member => member.Key));
        Assert.Equal(["exitCode", "summary", "report"], refused.Select(member => member.Key));
        Assert.Equal((0, "o1"), (document["exitCode"]!.GetValue<int>(), document["report"]!["run"]!.GetValue<string>()));
        Assert.Equal(["a", "b", "c"], document["report"]!["steps"]!.AsArray().Select(step => step!["step"]!.GetValue<string>()));
        Assert.Equal(
            "{\"id\":\"nextRound:nx-1\",\"issue\":\"nx-1\",\"said\":\"'nx-1' a broken parser: next round, not settled\",\"settledBy\":null}",
            document["report"]!["convergence"]!["nextRound"]!.AsArray().Single()!.ToJsonString(new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        Assert.Contains("  issue 'nx-1' a broken parser: next round, not settled", text.StandardOutput.Split('\n'));
        Assert.Equal((HarnessExit.Refused, (JsonNode?)null), (refused["exitCode"]!.GetValue<int>(), refused["report"]));

        // An events file whose writer stopped mid-line: the report reads the events before it, and its notes say so.
        File.WriteAllText(
            layout.EventsFile,
            System.Text.Json.JsonSerializer.Serialize(new FlowEvent(1, Began, FlowEvent.KindOf(FlowChangeKind.SessionBegan)), JsonStateFile.LineOptions) + "\n{\"seq\":2,\"at\":\"2026-");

        var torn = JsonNode.Parse((await CliRunner.RunAsync([FlowService.ReadReportCommand, "o1", "--json", "-C", kit.Main], TestContext.Current.CancellationToken)).StandardOutput)!["report"]!;

        Assert.Equal(FlowTimeConverter.Written(Began), torn["at"]!.GetValue<string>());
        Assert.Equal(
            $"'{layout.EventsFile}' was not read whole: the log's last line has no newline and was set aside: '{{\"seq\":2,\"at\":\"2026-'; the report is as of the event before it",
            torn["notes"]![0]!.GetValue<string>());
    }

    /// <summary>
    /// <c>--steps</c> keeps the rows of the instances it names, every other section whole, and refuses an instance the run
    /// does not hold, naming it, where an empty table would say the run ran none; <c>--by</c> groups the totals' dollars
    /// by what it names, in every form; and the item agents' ledgers are read in one order whatever order the run's steps
    /// name their agents in.
    /// </summary>
    [Fact]
    public async Task TheVerb_KeepsTheRowsAsked_RefusesAnInstanceTheRunDoesNotHold_AndGroupsTheDollarsAsAsked()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var layout = OrchestratorLayout.Of(new HarnessLayout(kit.Main, kit.Main), "o1");
        var source = Source();
        kit.Harness.OrchestrationStore.WriteFlow(layout, source.Flow with { Run = "o1" });
        kit.Harness.OrchestrationStore.WriteDefinition(layout, source.Definition!);

        foreach (var (agent, ledger) in source.Ledgers!)
        {
            kit.Harness.OrchestrationStore.WriteClosureLedger(layout, agent, ledger);
        }

        async Task<JsonNode> ReadAsync(params string[] options)
        {
            var read = await CliRunner.RunAsync([FlowService.ReadReportCommand, "o1", .. options, "--json", "-C", kit.Main], TestContext.Current.CancellationToken);
            Assert.True(read.ExitCode == 0, read.StandardOutput + read.StandardError);
            return JsonNode.Parse(read.StandardOutput)!["report"]!;
        }

        var kept = await ReadAsync("--steps", "b");
        Assert.Equal(["b"], kept["steps"]!.AsArray().Select(step => step!["step"]!.GetValue<string>()));
        Assert.Equal(3, kept["criticalPath"]!.AsArray().Count);

        var unknown = await CliRunner.RunAsync([FlowService.ReadReportCommand, "o1", "--steps", "b", "x", "--steps", "w", "-C", kit.Main], TestContext.Current.CancellationToken);
        Assert.Equal(HarnessExit.UsageError, unknown.ExitCode);
        Assert.Contains("--steps names 'w', 'x', which run 'o1' does not hold", unknown.StandardOutput + unknown.StandardError, StringComparison.Ordinal);

        var byStep = await ReadAsync("--by", "step");
        Assert.True(
            JsonNode.DeepEquals(
                JsonNode.Parse("""{"key":"step","groups":[{"id":"a","group":"a","usd":0.01,"tokens":150500},{"id":"b","group":"b","usd":0.02,"tokens":100500}]}"""),
                byStep["totals"]!["dollarsBy"]),
            byStep["totals"]!["dollarsBy"]!.ToJsonString());

        var text = (await CliRunner.RunAsync([FlowService.ReadReportCommand, "o1", "--by", "step", "-C", kit.Main], TestContext.Current.CancellationToken)).StandardOutput.Replace("\r\n", "\n");
        Assert.Contains("  tokens: 180000 input, 1000 output, 70000 cacheRead, 0 cacheWrite, 0 cacheWrite1h, 0 searches\n", text, StringComparison.Ordinal);
        Assert.Contains("  dollars by step:\n    a: 0.0100 USD, 150500 tokens\n    b: 0.0200 USD, 100500 tokens\n", text, StringComparison.Ordinal);

        // The ledgers in another order - the run's steps naming item-2 first - give the same signals.
        var signals = (await ReadAsync())["signals"]!.ToJsonString();
        kit.Harness.OrchestrationStore.WriteFlow(layout, source.Flow with { Run = "o1", Steps = [source.Flow.Steps[1], source.Flow.Steps[0], source.Flow.Steps[2]] });

        Assert.Equal(signals, (await ReadAsync())["signals"]!.ToJsonString());
        Assert.Contains("classReopenedTwice#2", signals, StringComparison.Ordinal);
    }

    /// <summary>
    /// The report's own numbers: the totals are the steps' measures summed, the run's spend is their sum, and the dollars
    /// are grouped by each part of each attempt by the model that served it - an attempt that fell back over to another
    /// model is two parts, each at its own price - with each step's advice by the advisor's model; by the provider, the
    /// step, the agent or the type where asked.
    /// </summary>
    [Fact]
    public void TheTotals_AreTheStepsMeasuresSummed_TheDollarsByEachPartsModel()
    {
        var report = FlowRunReport.Of(Source());

        Assert.Equal(2, report["totals"]!["agents"]!.GetValue<int>());
        Assert.Equal(1, report["totals"]!["stepsFailed"]!.GetValue<int>());
        Assert.Equal(1, report["totals"]!["retries"]!.GetValue<int>());
        Assert.Equal(1, report["totals"]!["fallbacks"]!.GetValue<int>());
        Assert.Equal(0.03, report["totals"]!["usd"]!.GetValue<double>());
        Assert.Equal(180_000, report["totals"]!["tokens"]!["input"]!.GetValue<long>());

        var source = Source();
        var fellBack = source.Flow.Steps[0] with
        {
            Measure = new FlowStepMeasure(
                Attempts:
                [
                    new FlowStepAttempt(
                        1,
                        Outcome: "Done",
                        Provider: "p2",
                        Model: "model-b",
                        FallbackFrom: "model-a",
                        Usd: 0.6,
                        Parts: [new FlowStepPart("model-a", "p1", new AgentUsage(1000, 0, 0, 0, 0, 0), 0.5), new FlowStepPart("model-b", "p2", new AgentUsage(200, 0, 0, 0, 0, 0), 0.1)]),
                ],
                Advice: new FlowStepAdvice("model-c", 50, 0.05),
                Totals: new FlowStepTotals(new AgentUsage(1200, 0, 0, 0, 0, 0), 0.6)),
        };
        var parted = source with { Flow = source.Flow with { Steps = [fellBack, source.Flow.Steps[1]] } };

        string GroupsBy(string? by)
            => FlowRunReport.Of(parted with { By = by })["totals"]!["dollarsBy"]!.ToJsonString(ReportJson.Options).Replace("\r\n", "\n").Replace("\n", string.Empty).Replace(" ", string.Empty);

        Assert.Equal("""{"key":"model","groups":[{"id":"model-a","group":"model-a","usd":0.5,"tokens":1000},{"id":"model-b","group":"model-b","usd":0.1,"tokens":200},{"id":"model-c","group":"model-c","usd":0.05,"tokens":50},{"id":"model-y","group":"model-y","usd":0.02,"tokens":100500}]}""", GroupsBy(null));
        Assert.Equal("""{"key":"provider","groups":[{"id":"-","group":"-","usd":0.07,"tokens":100550},{"id":"p1","group":"p1","usd":0.5,"tokens":1000},{"id":"p2","group":"p2","usd":0.1,"tokens":200}]}""", GroupsBy("provider"));
        Assert.Equal("""{"key":"type","groups":[{"id":"orient","group":"orient","usd":0.67,"tokens":101750}]}""", GroupsBy("type"));
        Assert.Equal(0.67, FlowRunReport.Of(parted)["totals"]!["usd"]!.GetValue<double>());
    }

    /// <summary>
    /// The run's graph totals sum every step's figures: the pushed pack's tokens beside the pages its steps pulled - the
    /// map's pages and tokens, and the pack's pages, tokens, the nodes they listed and how many of them the steps then
    /// used - so a run measures the pack it pulled as it measures the pack it pushed. A step an earlier build measured,
    /// whose figures hold no pulled pages, adds none. Red with the pulled totals left out, or one of them not summed.
    /// </summary>
    [Fact]
    public void TheRunsGraphTotals_SumThePagesItsStepsPulled_BesideThePushedPacksTokens()
    {
        var source = Source();
        var steps = source.Flow.Steps;
        var held = source with
        {
            Flow = source.Flow with
            {
                Steps =
                [
                    steps[0] with { Graph = JsonNode.Parse("""{"mode":"tools","pack":{"seeds":0,"nodes":0,"tokens":0,"used":0},"pulled":{"map":{"pages":1,"tokens":300},"pack":{"pages":2,"tokens":1500,"nodes":40,"used":3}},"calls":4,"servedTokens":2000}""") },
                    steps[1] with { Graph = JsonNode.Parse("""{"mode":"map","pack":{"seeds":2,"nodes":5,"tokens":800,"used":1},"calls":0,"servedTokens":0}""") },
                    steps[2] with { Graph = JsonNode.Parse("""{"mode":"tools","pack":{"seeds":1,"nodes":3,"tokens":200,"used":0},"pulled":{"map":{"pages":2,"tokens":700},"pack":{"pages":1,"tokens":900,"nodes":25,"used":5}},"calls":3,"servedTokens":1600}""") },
                ],
            },
        };

        var graph = FlowRunReport.Of(held)["totals"]!["graph"]!;

        Assert.Equal((3, 1000, 7, 3600), (graph["steps"]!.GetValue<int>(), graph["packTokens"]!.GetValue<int>(), graph["calls"]!.GetValue<int>(), graph["servedTokens"]!.GetValue<int>()));
        Assert.Equal("""{"map":{"pages":3,"tokens":1000},"pack":{"pages":3,"tokens":2400,"nodes":65,"used":8}}""", graph["pulled"]!.ToJsonString());
    }

    /// <summary>
    /// Every number the sections an analysis may cite hold has its unit in the report's one table of units, and every
    /// entry of the table is a member the report writes: a number the builder writes with no unit is one no placeholder of
    /// an impact could write, and an entry no member is names a unit for nothing - so a member added, renamed or moved
    /// without its unit is caught here. A duration is in seconds but the budget's reasoning in minutes, a cost in dollars,
    /// a cache share in percent, tokens in tokens - a graph's among them - a text that is one number whole in its member's
    /// unit, every other count with what it counts (a graph's calls, the searches, a hotspot's touches, a class's cells),
    /// and a failed attempt's exception and first error each number after its own path.
    /// </summary>
    [Fact]
    public void EveryNumberACitedSectionHolds_HasItsUnitInTheReportsOneTable()
    {
        const string Record = """
            [{"class":"c-rate","claim":"the rate holds over every format",
              "sites":[{"path":"src/Rates/Home.cs","after":"home"},{"path":"src/Old.cs","after":"reads-home"}],
              "universe":{"axes":[],"cellsPinned":4,"cellsArmed":0},
              "neighbours":[{"cell":"json","result":"passed"}]}]
            """;
        var source = Source();
        var steps = source.Flow.Steps;
        var thrown = new ExceptionRecord("InvalidOperationException", "the node has a parent", [new StackFrame("at Rows.Keep()", File: "src/Rows.cs", Line: 12, Column: 3, InTree: true)], []);

        // A run that holds every member the report can write: a step's graph figures and its run, an attempt's exception
        // and first error, a step's exit, a pause between sessions, the budget's minutes and an item's closure counts.
        var held = source with
        {
            Flow = source.Flow with
            {
                Spent = source.Flow.Spent with { Minutes = 1.5 },
                Steps =
                [
                    steps[0] with
                    {
                        Graph = JsonNode.Parse("""{"mode":"tools","from":"base","view":"base","mapTokens":300,"pack":{"seeds":2,"nodes":5,"tokens":800,"used":3},"changesTokens":40,"pulled":{"map":{"pages":1,"tokens":300},"pack":{"pages":1,"tokens":500,"nodes":12,"used":2}},"calls":3,"servedTokens":1200,"bodies":1,"textHits":4,"edits":{"made":1,"refused":0},"wholeFileReads":{"count":1,"tokens":90},"outlinedReads":{"count":1,"tokens":2000,"outlineTokens":150},"escapes":{"count":1,"tokens":70,"lowConfidence":0,"stated":1}}"""),
                        Measure = steps[0].Measure! with { Ran = 10 },
                    },
                    steps[1],
                    steps[2] with
                    {
                        Exit = 20,
                        Measure = steps[2].Measure! with
                        {
                            Attempts = [steps[2].Measure!.Attempts![0] with { Exception = thrown, FirstError = JsonNode.Parse("""{"code":"CS1002","file":"src/a.cs","line":3,"column":9,"count":1}""")!.AsObject() }],
                        },
                    },
                    Step("d", FlowClosureRecords.CheckType, "Done", Began.AddSeconds(60), Began.AddSeconds(70), output: JsonNode.Parse($$"""{"passed":true,"problems":[],"hotspots":[{"class":"c-rate","path":"src/Rates/Home.cs","touches":6}],"touches":[],"record":{{Record}}}""")),
                ],
            },
            Events = [.. source.Events!, new FlowEvent(3, Began.AddSeconds(200), FlowEvent.KindOf(FlowChangeKind.Resumed), null, null, null, null, null, null)],
        };

        var report = FlowRunReport.Of(held);
        var schema = JsonNode.Parse(WorkflowTemplates.TextOf($"schemas/{WorkflowTemplates.AnalystSchema}.schema.json")!)!;
        var sections = schema["properties"]!["painPoints"]!["items"]!["properties"]!["evidence"]!["items"]!["properties"]!["section"]!["enum"]!.AsArray().Select(name => name!.GetValue<string>());
        var numbers = new List<string>();
        var texts = new List<string>();

        void Walk(JsonNode? node, string path)
        {
            switch (node)
            {
                case JsonObject members:
                    foreach (var (name, member) in members)
                    {
                        Walk(member, $"{path}.{name}");
                    }

                    break;

                case JsonArray rows:
                    foreach (var row in rows)
                    {
                        Walk(row, $"{path}[]");
                    }

                    break;

                case JsonValue value when value.GetValueKind() == System.Text.Json.JsonValueKind.Number:
                    numbers.Add(path);
                    break;

                case JsonValue value when value.GetValueKind() == System.Text.Json.JsonValueKind.String:
                    texts.Add(path);
                    break;
            }
        }

        foreach (var section in sections)
        {
            Walk(report[section], section);
        }

        bool Under(string path, string entry) => path == entry || path.StartsWith($"{entry}.", StringComparison.Ordinal) || path.StartsWith($"{entry}[", StringComparison.Ordinal);

        Assert.DoesNotContain(numbers, path => FlowRunReport.UnitOf(path) is null);
        Assert.All(FlowRunReport.Units.Keys, entry => Assert.Contains(numbers.Concat(texts), path => Under(path, entry)));

        string[] pinned = ["theRun.pausedSeconds", "theRun.budget.minutes", "totals.dollarsBy.groups[].usd", "totals.cacheSharePercent", "steps[].graph.pack.tokens", "steps[].graph.calls", "totals.tokens.cacheRead", "totals.tokens.searches", "steps[].ran", "convergence.hotspots[].touches", "errors[].exception.stack[].line", "convergence.items[].classes[].cellsPinned"];

        Assert.All(pinned, path => Assert.Contains(path, numbers.Concat(texts)));
        Assert.Equal(
            [FlowUnit.Seconds, FlowUnit.Minutes, FlowUnit.Dollars, FlowUnit.Percent, FlowUnit.Tokens, FlowUnit.Of("graph call", "graph calls"), FlowUnit.Tokens, FlowUnit.Of("search", "searches"), FlowUnit.Seconds, FlowUnit.Of("touch", "touches"), FlowUnit.ByItsPath, FlowUnit.Of("cell pinned", "cells pinned")],
            pinned.Select(FlowRunReport.UnitOf));
    }

    /// <summary>
    /// A work item opened again in the place of its group's earlier visit is told once, by the instance that first carried
    /// it: by the newest check that judged it, its rounds of review counted over both. One that may be doing another's work
    /// again is told by its own, so neither hides the other's record.
    /// </summary>
    [Fact]
    public void AnItemOpenedAgain_IsToldOnce_AndOneThatMayBeAnothersIsToldByItsOwn()
    {
        static JsonNode Checked(string named) => JsonNode.Parse($$"""
            {"passed":true,"problems":[],"hotspots":[{"class":"{{named}}","path":"src/Home.cs","touches":6}],"touches":[],
             "record":[{"class":"{{named}}","claim":"it holds","sites":[{"path":"src/Home.cs","after":"home"}],"universe":{"axes":[],"cellsPinned":1,"cellsArmed":0},"neighbours":[]}]}
            """)!;

        FlowStepRecord Check(string item, string named)
            => Step($"{item}.check", FlowClosureRecords.CheckType, "Done", Began, Began.AddSeconds(1), output: Checked(named));

        FlowStepRecord Route(string item)
            => Step($"{item}.route", FlowClosureRecords.RouteType, "Done", Began, Began.AddSeconds(1), output: JsonNode.Parse("""{"reopened":[]}"""));

        var source = Source();
        var report = FlowRunReport.Of(source with
        {
            Flow = source.Flow with
            {
                Steps =
                [
                    .. source.Flow.Steps,
                    ItemSteps.Group("items[0]", "one"),
                    Route("items[0]"),
                    Check("items[0]", "c-first"),
                    ItemSteps.Group("items[1]", "two"),
                    Route("items[1]"),
                    Check("items[1]", "c-two"),
                    new FlowStepRecord("items+2", "items", Group: true, nameof(FlowInstanceState.Done), 1, 2, [], [], InPlaceOf: "items"),
                    ItemSteps.Group("items+2[0]", "one", carriesOn: "items[0]"),
                    Route("items+2[0]"),
                    Check("items+2[0]", "c-again"),
                    ItemSteps.Group("items+2[1]", "three"),
                    Check("items+2[1]", "c-three"),
                ],
            },
        });

        Assert.Equal(
            [("items[0]", 2, "c-again"), ("items[1]", 1, "c-two"), ("items+2[1]", 0, "c-three")],
            report["convergence"]!["items"]!.AsArray()
                .Select(FlowClosureItem.In)
                .Select(item => (item.Item, item.ReviewRounds, string.Join(", ", item.Classes.Select(found => found.Class)))));
        Assert.Equal(
            ["c-again", "c-two", "c-three"],
            report["convergence"]!["hotspots"]!.AsArray().Select(hotspot => hotspot!["class"]!.GetValue<string>()));
    }

    /// <summary>
    /// The records of a run that exercises every signal: three steps in a chain, one retried, one cold, one that asked a
    /// person, one whose leg printed lines no parser read; two item agents, each with a class reopened twice.
    /// </summary>
    internal static FlowRunReportSource Source()
    {
        using var temp = new TempDirectory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var definition = WorkflowFileParser.Parse(
            "workflows/flow/flow.yml",
            """
            name: flow
            steps:
              - name: a
                type: orient
              - name: b
                type: orient
                dependsOn: [a]
              - name: c
                type: orient
                dependsOn: [b]
            """);
        var flow = new FlowFile(
            1,
            "r1",
            "flow",
            "digest",
            new Dictionary<string, string>(),
            "Done",
            new FlowBudgetRecord(0.03, 180_000, 0, "no provider lists 'model-z'"),
            0,
            [
                Step("a", "orient", "Done", Began, Began.AddSeconds(10), agent: "item-1", measure: new FlowStepMeasure(Attempts: [Attempt(1, "Done", usd: 0.01, model: "model-x", tokens: new AgentUsage(90_000, 500, 60_000, 0, 0, 0)) with { GraphPages = new FlowStepGraphPages(2, new FlowStepGraphAsk("find", 2, 4)) }], Totals: new FlowStepTotals(new AgentUsage(90_000, 500, 60_000, 0, 0, 0), 0.01))),
                Step("b", "orient", "Done", Began.AddSeconds(15), Began.AddSeconds(45), agent: "item-2", measure: new FlowStepMeasure(
                    Waited:
                    [
                        new FlowStepWait(FlowWaits.Quiet, 5.0),
                        new FlowStepWait(FlowWaits.MachineQueue, 12.5, [new QueueAhead(DispatchClassName.Heavy, ["local/src/them"])]),
                    ],
                    Attempts: [Attempt(1, "Failed"), Attempt(2, "Done", usd: 0.02, model: "model-y", tokens: new AgentUsage(90_000, 500, 10_000, 0, 0, 0), fallbackFrom: "model-w", fallbackReason: "key refused") with { GraphPages = new FlowStepGraphPages(1, new FlowStepGraphAsk("node", 1, 3)) }],
                    Totals: new FlowStepTotals(new AgentUsage(90_000, 500, 10_000, 0, 0, 0), 0.02))),
                Step("c", "class-closure", "Failed", Began.AddSeconds(50), Began.AddSeconds(60), agent: "item-1", measure: new FlowStepMeasure(Attempts: [Attempt(1, "Failed", exit: 20, error: "it did not pass") with { Legs = [new FlowStepLeg("linux", "Failed", Unparsed: 4)] }], Totals: new FlowStepTotals()),
                    output: JsonNode.Parse("""{"hotspots":[{"class":"c-rate","path":"src/Rates/Home.cs","touches":6}]}""")),
            ],
            [],
            Began);
        var questions = new FlowQuestionsFile(1, "r1", Began,
        [
            new FlowQuestionEntry(
                "q1",
                "answered",
                "failure",
                Began.AddSeconds(20),
                [],
                [new FlowQuestionOption("retry", "runs it again"), new FlowQuestionOption("abort", "ends the run")],
                [new FlowAnswerRecord("retry", Began.AddSeconds(80), By: new FlowAnswerBy("person"))]),
            new FlowQuestionEntry(
                "q2",
                "open",
                "loopBound",
                Began.AddSeconds(30),
                [],
                [new FlowQuestionOption("more", "one more"), new FlowQuestionOption("accept", "ends as it stands"), new FlowQuestionOption("abort", "ends the run")],
                []),
        ]);
        var events = new List<FlowEvent>
        {
            new(1, Began, FlowEvent.KindOf(FlowChangeKind.SessionBegan), null, null, null, null, null, null),
            new(2, Began.AddSeconds(100), FlowEvent.KindOf(FlowChangeKind.SessionEnded), null, null, null, null, null, "done"),
        };

        return new FlowRunReportSource(
            layout,
            flow,
            questions,
            null,
            events,
            [
                ("item-2", new FlowClosureLedgerFile(1, "item-2", [new FlowClosureReopens("c-frame", ["b#1.route", "b#2.route"])])),
                ("item-1", new FlowClosureLedgerFile(1, "item-1", [new FlowClosureReopens("c-rate", ["a#1.route", "a#2.route"]), new FlowClosureReopens("c-load", ["a#1.route"])])),
            ],
            definition);
    }

    /// <summary>One step record of these tests' run.</summary>
    private static FlowStepRecord Step(
        string name,
        string type,
        string state,
        DateTimeOffset began,
        DateTimeOffset ended,
        string? agent = null,
        FlowStepMeasure? measure = null,
        JsonNode? output = null)
        => new(name, name, false, state, measure?.Attempts?.Count ?? 1, 1, [], [], Type: type, StartedAt: began, FinishedAt: ended, Agent: agent, Measure: measure, Output: output);

    /// <summary>One attempt of these tests' steps.</summary>
    private static FlowStepAttempt Attempt(int n, string outcome, double? usd = null, string? model = null, AgentUsage? tokens = null, string? fallbackFrom = null, string? fallbackReason = null, int? exit = null, string? error = null)
        => new(n, Outcome: outcome, Exit: exit, Error: error, Model: model, Tokens: tokens, Usd: usd, FallbackFrom: fallbackFrom, FallbackReason: fallbackReason);
}
