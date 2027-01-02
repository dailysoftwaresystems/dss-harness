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
            => new(instance, OrchestrationKit.Spelt.PathOf(instance), group, "Done", 1, OrchestrationKit.Spelt.VisitOf(instance), [], [], Type: group ? null : "orient", StartedAt: Began.AddSeconds(from), FinishedAt: Began.AddSeconds(to));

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
    /// The critical path goes on through a recovery's own steps, each linked as it is declared in the recovery though its visit
    /// stands in the group the failure was taken in, and from the ending that raised a handler that repeats to the first step
    /// of its first iteration: whichever way the run names its instances. Red where a step's declaration is looked for by
    /// where it stands, or an iteration is asked for what raised its loop.
    /// </summary>
    [Fact]
    public void TheCriticalPath_GoesThroughARecoverysSteps_AndIntoALoopAnEndingRaised()
    {
        var definition = WorkflowFileParser.Parse(
            "workflows/flow/flow.yml",
            """
            name: flow
            recover:
              maxVisits: 1
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: diagnose
                  type: orient
                - name: mend
                  type: orient
                  dependsOn: [diagnose]
            steps:
              - name: stage
                steps:
                  - name: build
                    type: orient
                    onFailure: recover
              - name: gate
                type: orient
                dependsOn: [stage]
              - name: fix
                on: {step: gate, outcome: failure}
                repeat:
                  until: change.ok
                  maxIterations: 2
                steps:
                  - name: change
                    type: orient
            """);
        FlowStepRecord Ran(string instance, int from, int to, bool group = false, string? declared = null)
            => new(instance, declared ?? OrchestrationKit.Spelt.PathOf(instance), group, "Done", 1, OrchestrationKit.Spelt.VisitOf(instance), [], [], Type: group ? null : "orient", StartedAt: Began.AddSeconds(from), FinishedAt: Began.AddSeconds(to));

        var flow = Source().Flow with
        {
            Steps =
            [
                Ran("stage", 0, 40, group: true),
                Ran("stage.build", 0, 10),
                Ran("stage.recover", 10, 25, group: true, declared: "recover").RaisedFor("stage.build"),
                Ran("stage.recover.diagnose", 10, 15, declared: "recover.diagnose"),
                Ran("stage.recover.mend", 15, 25, declared: "recover.mend"),
                Ran("stage.build+2", 25, 40),
                Ran("gate", 40, 50),
                Ran("fix", 50, 70, group: true).RaisedFor("gate"),
                Ran("fix#1", 50, 60, group: true),
                Ran("fix#1.change", 50, 60),
                Ran("fix#2", 60, 70, group: true),
                Ran("fix#2.change", 60, 70),
            ],
        };

        foreach (var held in new[] { flow, SpeltRun.Keyed(flow, flow), SpeltRun.Keyed(flow, flow).ByPlace(definition) })
        {
            var path = FlowRunReport.CriticalPathOf(held.PlacedIn(definition), FlowInstanceTree.Of(held), at: null);

            Assert.Equal(
                ["stage.build", "stage.recover.diagnose", "stage.recover.mend", "stage.build+2", "gate", "fix#1.change", "fix#2.change"],
                path.Select(link => link!["step"]!.GetValue<string>()));
            Assert.Equal(70.0, path.Sum(link => link!["seconds"]!.GetValue<double>()));
        }
    }

    /// <summary>
    /// What comes before a group is found once for every step first in it, however many and however deep: of a group that
    /// waits for as many steps as the groups nest in it, each level with a step of its own and the next group, every step
    /// comes after the longest of those, in work linear in both. Red where a step looks for it through the groups around it
    /// again, rather than in the one node the first step to ask linked.
    /// </summary>
    [Fact]
    public void WhatComesBeforeAGroup_IsFoundOnceForEveryStepFirstInIt_InWorkLinearInTheStepsAndTheDepth()
        => LinearWork.Holds(
            size =>
            {
                var firsts = Enumerable.Range(1, size).Select(at => DeepFlow.Name("a", at)).ToList();
                var definition = DeepFlow.Read(DeepFlow.List(
                [
                    .. firsts.Select(name => DeepFlow.Step(name, "orient")),
                    DeepFlow.Map(
                        ("name", DeepFlow.Text("around")),
                        ("dependsOn", DeepFlow.List([.. firsts.Select(DeepFlow.Text)])),
                        ("steps", DeepFlow.Nest(
                            size,
                            (level, inner) =>
                            [
                                DeepFlow.Step(DeepFlow.Name("s", level), "orient"),
                                DeepFlow.Map(("name", DeepFlow.Text(DeepFlow.Name("g", level))), ("steps", inner)),
                            ],
                            DeepFlow.Step("leaf", "orient")))),
                ]));
                var ids = new FlowInstanceTree(keyed: true);
                var steps = new List<FlowStepRecord>();

                string Ran(string? scope, string path, int from, int to, bool group = false)
                {
                    var id = ids.Member(scope, path[(path.LastIndexOf('.') + 1)..], 1);

                    steps.Add(new FlowStepRecord(id, path, group, "Done", 1, 1, [], [], Type: group ? null : "orient", StartedAt: Began.AddSeconds(from), FinishedAt: Began.AddSeconds(to)));
                    return id;
                }

                foreach (var (name, at) in firsts.Select((name, at) => (name, at + 1)))
                {
                    _ = Ran(null, name, 0, at);
                }

                var (scope, path) = (Ran(null, "around", size, size + 5, group: true), "around");

                for (var level = 1; level <= size; level++)
                {
                    _ = Ran(scope, $"{path}.{DeepFlow.Name("s", level)}", size, size + 1);
                    path = $"{path}.{DeepFlow.Name("g", level)}";
                    scope = Ran(scope, path, size, size + 5, group: true);
                }

                _ = Ran(scope, $"{path}.leaf", size, size + 5);

                var placed = (Source().Flow with { Steps = steps }).PlacedIn(definition);

                return () => Assert.Equal(
                    [firsts[^1], $"{path}.leaf"],
                    FlowRunReport.CriticalPathOf(placed, ids, at: null).Select(link => link!["step"]!.GetValue<string>()));
            },
            50,
            "what comes before the steps first in a deep group");

    /// <summary>
    /// A run's report is the same whichever way the run names its instances: by the keys a run this build begins writes, each
    /// step record linked to where it stands, or by the spellings an earlier release did - every section of it, each step,
    /// work item, proof and issue by its spelling. A road of the critical path is told from another of the same time by which
    /// the run made first - the third item before the eleventh, which neither their spellings' order nor their keys' says - and
    /// what comes after a <c>forEach</c> comes after its longest item, though the last one ended in the same second as the
    /// list. Red where the report names one by its record's id, reads a tie by an id's text, or takes an item's record for a
    /// visit of the list.
    /// </summary>
    [Fact]
    public void TheReport_IsTheSame_WhicheverWayTheRunNamesItsInstances()
    {
        FlowStepRecord Ran(string instance, int from, int to, bool group = false, string type = "orient")
            => new(instance, OrchestrationKit.Spelt.PathOf(instance), group, "Done", 1, OrchestrationKit.Spelt.VisitOf(instance), [], [], Type: group ? null : type, StartedAt: Began.AddSeconds(from), FinishedAt: Began.AddSeconds(to))
            {
                Measure = group ? null : new FlowStepMeasure(Attempts: [Attempt(1, "Done", usd: 0.01, model: "model-x")], Totals: new FlowStepTotals(Usd: 0.01)),
            };

        // The third item and the eleventh take the longest, alike, and the last of the list ends with it.
        static int EndOf(int at) => at is 2 or 10 ? 40 : 20;

        var flow = Source().Flow with
        {
            Steps =
            [
                Ran("plan", 0, 10),
                Ran("items", 10, 41, group: true),
                .. Enumerable.Range(0, 12).Select(at => Ran($"items[{at}]", 10, at == 11 ? 41 : EndOf(at) + 1, group: true)),
                .. Enumerable.Range(0, 12).SelectMany(at => new[] { Ran($"items[{at}].build", 10, EndOf(at)), Ran($"items[{at}].verify", EndOf(at), EndOf(at) + 1, type: "test") }),
                Ran("ship", 41, 50),
            ],
        };
        var proof = new FlowProofTest("Shop.RateTests.Holds", "Shop.RateTests", FlowProofVerdicts.Own, "items[2]", "it passed without its changes, twice", new FlowProofRuns("red", "red", "passed", "passed"))
        {
            Evidence = [new FlowProofReach("items[10]", "eleven", "changes", [])],
        };
        var source = Source() with
        {
            Definition = WorkflowFileParser.Parse(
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
                      - name: verify
                        type: test
                        dependsOn: [build]
                  - name: ship
                    type: orient
                    dependsOn: [items]
                """),
            Flow = flow,
            Questions = new FlowQuestionsFile(1, "r1", Began,
            [
                new FlowQuestionEntry("q1", "open", "failure", Began.AddSeconds(20), [], [new FlowQuestionOption("retry", "runs it again"), new FlowQuestionOption("abort", "ends the run")], [], RaisedBy: new FlowQuestionRaisedBy("step", "items[10].verify")),
            ]),
            Affected = new FlowAffectedTestsFile(FlowAffectedTestsFile.CurrentSchema, "r1", Began,
            [
                new FlowAffectedTests("items[2]", [], "items[2].verify", Began) { Item = "items[2]", Name = "three", Named = [new AffectedNamed("Check.1", AffectedNamers.Review)], Legs = [] },
                new FlowAffectedTests("shared", ["Plan.1"], "ship", Began),
            ]),
            Proofs = [new FlowProof(FlowProof.CurrentSchema, "items[2].verify", 1, "items[2]", [new FlowProofLeg("linux", [proof], null)]) { ItemSaid = "work item 'three' (items[2])", Ended = true }],
            NextRound = new FlowNextRoundFile(1, "r1", Began, [new FlowNextIssue("nx-1", "a broken test", "what it is", ["src/a.cs"], ["src/a.cs"], "the parser", [], "triage", Began) { SettledBy = "items[10]" }]),
        };
        var keyed = SpeltRun.Keyed(source, flow);

        keyed = keyed with { Affected = keyed.Affected!.AsWritten(FlowItems.Of(keyed.Flow)) };

        Assert.Null(keyed.Flow.Problem());
        Assert.All(keyed.Flow.Steps, step => Assert.True(FlowInstanceId.IsKey(step.Instance), step.Instance));
        Assert.Equal((true, true), (FlowInstanceId.IsKey(keyed.Proofs![0].Step), FlowInstanceId.IsKey(keyed.NextRound!.Issues[0].SettledBy!)));

        var report = FlowRunReport.Of(source);

        Assert.Equal(report.ToJsonString(ReportJson.Options), FlowRunReport.Of(keyed).ToJsonString(ReportJson.Options));
        Assert.Equal(["plan", "items[2].build", "items[2].verify", "ship"], report["criticalPath"]!.AsArray().Select(link => link!["step"]!.GetValue<string>()));
        Assert.Equal("items[2].verify@1/linux/Shop.RateTests.Holds", report["whoBrokeIt"]!["tests"]![0]!["id"]!.GetValue<string>());
        Assert.Equal(("items[2]", "items[10]"), (report["whoBrokeIt"]!["tests"]![0]!["owner"]!.GetValue<string>(), report["whoBrokeIt"]!["tests"]![0]!["selectedBy"]![0]!.GetValue<string>()));
        Assert.Equal(["items[2]", "shared"], report["affectedTests"]!["entries"]!.AsArray().Select(entry => entry!["id"]!.GetValue<string>()));
        Assert.Equal("'nx-1' a broken test: fixed in a later round, by 'items[10]'", report["convergence"]!["nextRound"]![0]!["said"]!.GetValue<string>());
    }

    /// <summary>
    /// An issue owed the next round that a triage of the same issue took up before it is said so, by that triage, whose own record
    /// says what became of it - given up, here. Red where the report says a later round fixed it.
    /// </summary>
    [Fact]
    public void AnIssueATriageTookUpBeforeItsRound_IsNotSaidFixedInALaterOne()
    {
        var source = Source();
        var triage = new FlowStepRecord("triage", "triage", false, "Skipped", 1, 1, [], [], Type: "reason", StartedAt: Began, FinishedAt: Began.AddSeconds(1), Issue: new FlowPreExistingReport("a line dropped", "what it is", "src/a.cs", "read the file and saw it", true));
        var report = FlowRunReport.Of(source with
        {
            Flow = source.Flow with { Steps = [.. source.Flow.Steps, triage] },
            NextRound = new FlowNextRoundFile(1, "r1", Began, [new FlowNextIssue("nx-1", "a line dropped", "what it is", ["src/a.cs"], ["src/a.cs"], "the parser", [], "triage", Began) { SettledBy = "triage" }]),
        });

        Assert.Equal("'nx-1' a line dropped: taken up again before that round, by 'triage'", report["convergence"]!["nextRound"]![0]!["said"]!.GetValue<string>());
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
            => Step(name, "orient", "Done", Began.AddSeconds(from), Began.AddSeconds(to), measure: runs.Length == 0 ? null : new FlowStepMeasure(Ran: runs.Sum(run => run.To - run.From), Attempts: [new FlowStepAttempt(1, Outcome: "Done", Runs: [.. runs.Select(run => new FlowStepSpan(Began.AddSeconds(run.From), Began.AddSeconds(run.To)))])]));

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
                new(1, Began, FlowEvent.KindOf(FlowChangeKind.SessionBegan), Session: 1),
                new(2, Began.AddSeconds(100), FlowEvent.KindOf(FlowChangeKind.SessionEnded), Detail: "paused", Session: 1),
                new(3, Began.AddSeconds(1000), FlowEvent.KindOf(FlowChangeKind.Resumed), Session: 2),
                new(4, Began.AddSeconds(1100), FlowEvent.KindOf(FlowChangeKind.SessionEnded), Detail: "done", Session: 2),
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
    /// The critical path weighs a step's runs by what its measure says they took - the seconds the engine counted as each
    /// closed - never their times summed again from its record, which says them to the second: a run from 0.9 s to 1.1 s past
    /// the minute, read back as from 0 s to 1 s, weighs the 0.2 s the step ran, not a whole second. Red where the report
    /// sums the runs' times again (FlowRunReport.WeightOf).
    /// </summary>
    [Fact]
    public void TheCriticalPath_WeighsAStepsRunsByWhatItsMeasureSaysTheyTook()
    {
        var minute = Began.AddMinutes(1);
        var attempt = new FlowStepAttempt(1, Outcome: "Done", Runs: [new FlowStepSpan(minute, minute.AddSeconds(1))], Ran: 0.2);
        var source = Source() with
        {
            Flow = Source().Flow with
            {
                Steps = [Step("a", "orient", "Done", minute, minute.AddSeconds(1), measure: new FlowStepMeasure(Ran: 0.2, Attempts: [attempt]))],
            },
        };

        var path = FlowRunReport.Of(source)["criticalPath"]!.AsArray();

        Assert.Equal([("a", 0.2)], path.Select(link => (link!["step"]!.GetValue<string>(), link["seconds"]!.GetValue<double>())));
    }

    /// <summary>
    /// No figure of the report contradicts its own step table: a step's seconds are one number wherever they are said - its row, the critical path, the
    /// slowest - with no wait in them, for room or for a person; the tokens of every kind and the advisor's add up to the budget's, as each step's row holds
    /// its own advice's; and a group, which runs nothing, is no step run. Red where a step's span is said as its run time, where a wait for room is added to
    /// it, and where the advisor's tokens are told in the dollars alone.
    /// </summary>
    [Fact]
    public void NoFigureOfTheReport_ContradictsItsStepTable()
    {
        var asked = new AgentUsage(6, 776, 41_111, 21_763, 0, 0);
        FlowStepRecord Ran(string name, int from, int to, double ran, string waitedOn, double waited, AgentUsage? used = null, FlowStepAdvice? advice = null)
            => Step(name, "orient", "Done", Began.AddSeconds(from), Began.AddSeconds(to), measure: new FlowStepMeasure(
                Waited: [new FlowStepWait(waitedOn, waited)],
                Ran: ran,
                Attempts: [new FlowStepAttempt(1, Outcome: "Done", Tokens: used, Runs: [new FlowStepSpan(Began.AddSeconds(from), Began.AddSeconds(from + (int)ran))], Ran: ran)],
                Totals: new FlowStepTotals(used),
                Advice: advice));
        var source = Source();
        var report = FlowRunReport.Of(source with
        {
            Flow = source.Flow with
            {
                Spent = new FlowBudgetRecord(0.01, asked.AllTokens + 17_224 + 300, 0) { Advice = new FlowStepAdvice("model-x", 300, 0.001) },
                Steps =
                [
                    Ran("a", 0, 102, 0.0336381, "q1", 102.2202134, advice: new FlowStepAdvice("model-x", 17_224, 0.0024522)),
                    Ran("b", 102, 236, 133.3495192, FlowWaits.NotWeighed, 0.0155968, asked),
                    Ran("c", 236, 260, 23.8081685, FlowWaits.NotWeighed, 0.1049163),
                    Step("c", "orient", "Done", Began, Began.AddSeconds(260)) with { Instance = "g", Group = true, Type = null },
                ],
            },
        });

        var rows = report["steps"]!.AsArray().Where(step => step!["ran"] is not null).ToDictionary(step => step!["id"]!.GetValue<string>(), step => step!["ran"]!.GetValue<string>());
        Assert.Equal(["a 0.0", "b 133.3", "c 23.8"], rows.Select(row => $"{row.Key} {row.Value}"));
        Assert.All(report["criticalPath"]!.AsArray(), link => Assert.Equal(rows[link!["id"]!.GetValue<string>()], link["seconds"]!.GetValue<double>().ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)));
        Assert.Contains("b", report["criticalPath"]!.AsArray().Select(link => link!["id"]!.GetValue<string>()));

        // The step that waited for a person ran nothing to speak of, and is no slow one.
        Assert.Equal(
            ["b took 133.3 s of run time", "c took 23.8 s of run time"],
            report["signals"]!.AsArray().Where(signal => signal!["kind"]!.GetValue<string>() == "slowestStep").Select(signal => signal!["said"]!.GetValue<string>()));

        var tokens = report["totals"]!["tokens"]!.AsObject();
        Assert.Equal(17_524, tokens["advice"]!.GetValue<long>());
        Assert.Equal(report["theRun"]!["budget"]!["tokens"]!.GetValue<long>(), tokens.Where(kind => kind.Key != "searches").Sum(kind => kind.Value!.GetValue<long>()));
        Assert.Equal(["17224", asked.AllTokens.ToString(System.Globalization.CultureInfo.InvariantCulture)], report["steps"]!.AsArray().Where(step => step!["tokens"] is not null).Select(step => step!["tokens"]!.ToJsonString()));
        Assert.Contains(", 17524 advice\n", FlowRunReport.Text(report), StringComparison.Ordinal);
        Assert.Equal(3, report["totals"]!["stepsRun"]!.GetValue<int>());

        // Of all the input there was: what was read of the cache, beside what was written to it and what was sent afresh.
        Assert.Equal(65.4, report["totals"]!["cacheSharePercent"]!.GetValue<double>());
    }

    /// <summary>
    /// A step whose measure holds the time it ran and no runs keeps its waits for room in the critical path: 5 s of work that
    /// waited 60 s for the machine is a longer road than 30 s of work, and a person's wait is on none. One nothing measured is
    /// said by its wall time, and as that. Red where the waits are added to the steps that keep runs alone, and where a wall
    /// time is said as run time.
    /// </summary>
    [Fact]
    public void AStepMeasuredWithoutItsRuns_KeepsItsWaitsForRoomOnTheCriticalPath_AndOneNotMeasuredSaysSo()
    {
        var source = Source() with
        {
            Definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", "name: flow\nsteps:\n  - name: a\n    type: orient\n  - name: b\n    type: orient\n"),
        };
        JsonObject Of(params FlowStepRecord[] steps) => FlowRunReport.Of(source with { Flow = source.Flow with { Steps = steps } });
        FlowStepRecord Waited(string on) => Step("a", "orient", "Done", Began, Began.AddSeconds(65), measure: new FlowStepMeasure(Waited: [new FlowStepWait(on, 60)], Ran: 5));
        var other = Step("b", "orient", "Done", Began, Began.AddSeconds(30), measure: new FlowStepMeasure(Ran: 30));
        string[] PathOf(JsonObject report) => [.. report["criticalPath"]!.AsArray().Select(link => $"{link!["id"]!.GetValue<string>()} {link["seconds"]!.GetValue<double>().ToString(System.Globalization.CultureInfo.InvariantCulture)}")];

        Assert.Equal(["a 5"], PathOf(Of(Waited(FlowWaits.NotWeighed), other)));
        Assert.Equal(["b 30"], PathOf(Of(Waited("q1"), other)));

        Assert.Equal(
            ["a took 65.0 s from its start to its end, its waits in it: its run time was not measured"],
            Of(Step("a", "orient", "Done", Began, Began.AddSeconds(65)))["signals"]!.AsArray().Where(signal => signal!["kind"]!.GetValue<string>() == "slowestStep").Select(signal => signal!["said"]!.GetValue<string>()));
    }

    /// <summary>
    /// The steps that failed and that did not run are counted once each: a group with a failed or a skipped step in it is
    /// that step's, however deep it stands, and one that failed or was skipped by itself - its items not read, its `when`
    /// false - is counted, so no failure is left out. Red where every group is counted, and where none is.
    /// </summary>
    [Fact]
    public void AGroup_IsCountedAsFailedOrSkipped_OnlyWhereNothingInItIs()
    {
        FlowStepRecord At(string instance, string state, bool group = false, string? skipped = null)
            => Step(instance, "orient", state, Began, Began.AddSeconds(1)) with { Instance = instance, Group = group, Type = group ? null : "orient", SkippedBecause = skipped };
        var source = Source();
        var totals = FlowRunReport.Of(source with
        {
            Flow = source.Flow with
            {
                Steps =
                [
                    At("g", "Failed", group: true), At("g[0]", "Failed", group: true), At("g[0].b", "Failed"), At("g[1].b", "Done"),
                    At("alone", "Failed", group: true),
                    At("s", "Skipped", group: true, skipped: "its when read false"),
                    At("t", "Skipped", group: true, skipped: "withdrawn"), At("t[0].b", "Skipped", skipped: "withdrawn"), At("t[1].b", "Skipped", skipped: "withdrawn"),
                ],
            },
        })["totals"]!;

        Assert.Equal((2, 3, 1), (totals["stepsFailed"]!.GetValue<int>(), totals["stepsSkipped"]!.GetValue<int>(), totals["stepsRun"]!.GetValue<int>()));
    }

    /// <summary>
    /// An attempt's cache share is of all its input, what it wrote to the cache among it, so one that wrote its prompt again at each turn is named; one of a
    /// single turn had nothing in the cache to read, and is not. Red where the writes are left out of the share.
    /// </summary>
    [Fact]
    public void ACacheShare_IsOfAllAnAttemptsInput_AndAnAttemptOfOneTurnHasNone()
    {
        FlowStepRecord Asked(string name, int turns)
            => Step(name, "orient", "Done", Began, Began.AddSeconds(10), measure: new FlowStepMeasure(Attempts: [Attempt(1, "Done", model: "model-x", tokens: new AgentUsage(10, 500, 20_000, 79_990, 0, 0)) with { Turns = turns }], Totals: new FlowStepTotals(new AgentUsage(10, 500, 20_000, 79_990, 0, 0))));
        var source = Source();
        var report = FlowRunReport.Of(source with { Flow = source.Flow with { Steps = [Asked("a", 5), Asked("b", 1)] } });

        Assert.Equal(
            ["a attempt 1 read 20.0% of its input from the cache (20000 of 100000 tokens)"],
            report["signals"]!.AsArray().Where(signal => signal!["kind"]!.GetValue<string>() == "cacheShare").Select(signal => signal!["said"]!.GetValue<string>()));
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
                new(1, Began, FlowEvent.KindOf(FlowChangeKind.SessionBegan), Session: 1),
                new(2, Began.AddSeconds(100), FlowEvent.KindOf(FlowChangeKind.SessionEnded), Detail: "paused", Session: 1),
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
                new(1, Began, FlowEvent.KindOf(FlowChangeKind.SessionBegan), Session: 1),
                new(2, Began.AddSeconds(100), FlowEvent.KindOf(FlowChangeKind.Step), Instance: "a", Session: 1),
                new(3, Began.AddSeconds(1000), FlowEvent.KindOf(FlowChangeKind.SessionBegan), Session: 2),
                new(4, Began.AddSeconds(1100), FlowEvent.KindOf(FlowChangeKind.SessionEnded), Detail: "done", Session: 2),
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
    /// The report tells what each attempt's conversations held of their model's context, how that ended them, what they came
    /// to and how often they were compacted; one that took more than one is listed for a person and is a signal, for its work
    /// did not fit its agent's context, and one that held one is neither.
    /// </summary>
    [Fact]
    public void AnAttemptThatTookMoreThanOneConversation_IsToldWithEach_AndIsASignal()
    {
        var steps = new[]
        {
            FlowItemSizesTests.Step("build", "reason", attempts:
            [
                new FlowStepAttempt(1, Compactions: 1) { Conversations = [new(900_000, 1_000_000, FlowStepConversation.HandedOff, ["its tree changed"]), new(41_000, 1_000_000, FlowStepConversation.Filled, []), new(12, null)] },
            ]),
            FlowItemSizesTests.Step("review", "reason", attempts: [new FlowStepAttempt(1) { Conversations = [new(7, 10)] }]),
        };
        var flow = FlowItemSizesTests.Flow(steps, "o1");
        var report = FlowRunReport.Of(Source() with { Flow = flow });

        Assert.Equal(["build@1", "review@1"], report["conversations"]!.AsArray().Select(held => held!["id"]!.GetValue<string>()));
        Assert.Equal(
            """[{"tokens":900000,"context":1000000,"ended":"handedOff","progress":["its tree changed"],"said":"900,000 of 1,000,000 tokens, handed off, its tree changed"},{"tokens":41000,"context":1000000,"ended":"filled","progress":[],"said":"41,000 of 1,000,000 tokens, its context filled, came no further"},{"tokens":12,"context":null,"ended":null,"progress":null,"said":"12 tokens"}]""",
            report["conversations"]![0]!["conversations"]!.ToJsonString());
        Assert.Equal(
            ["build attempt 1 took 3 conversation(s): its work did not fit its agent's context"],
            report["signals"]!.AsArray().Where(signal => signal!["kind"]!.GetValue<string>() == "moreThanOneConversation").Select(signal => signal!["said"]!.GetValue<string>()));
        Assert.Contains(
            "build@1 held 3 conversation(s), compacted once: 900,000 of 1,000,000 tokens, handed off, its tree changed; then 41,000 of 1,000,000 tokens, its context filled, came no further; then 12 tokens",
            FlowRunReport.Markdown(report),
            StringComparison.Ordinal);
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
                "'c-rate' of agent 'item-1' was reopened twice",
                "'c-frame' of agent 'item-2' was reopened twice",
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
    /// The report says what ended each attempt of a step that ran more than one - the engine's death that cut one off, which
    /// failed nothing, as the failure of another - with how long it ran and what it spent, and that an agent's attempt no
    /// turn's usage was reported of spent what is not known; and the signal of the step says why it ran again. A step of one
    /// attempt has no row. Red where the attempts are left to the run's records (FlowRunReport.AttemptsOf), as a model that
    /// read the report and searched them for an engine's death was paid for.
    /// </summary>
    [Fact]
    public void WhatEndedEachAttempt_OfAStepThatRanMoreThanOne_IsSaid()
    {
        const string Died = "the engine's process ended";
        var source = Source();
        var report = FlowRunReport.Of(source with
        {
            Flow = source.Flow with
            {
                Steps =
                [
                    source.Flow.Steps[0],
                    Step("b", "reason", "Done", Began, Began.AddSeconds(60), measure: new FlowStepMeasure(Attempts:
                    [
                        Attempt(1, "Stopped", model: "model-y", error: Died) with { Ran = 245 },
                        Attempt(2, "Failed", exit: 20, error: "it did not pass"),
                        Attempt(3, "Done", usd: 0.12069, model: "model-y", tokens: new AgentUsage(4, 6, 10, 0, 0, 0), exit: 0) with { Ran = 187.04 },
                    ])),
                ],
            },
        });

        Assert.Equal(
            [
                $$"""{"id":"b@1","step":"b","attempt":1,"ended":"Stopped","why":"{{Died}}","exit":null,"ranSeconds":245,"model":"model-y","tokens":null,"usd":null,"uncounted":"no turn of it was reported whole, so what it spent is not known"}""",
                """{"id":"b@2","step":"b","attempt":2,"ended":"Failed","why":"it did not pass","exit":20,"ranSeconds":null,"model":null,"tokens":null,"usd":null,"uncounted":null}""",
                """{"id":"b@3","step":"b","attempt":3,"ended":"Done","why":null,"exit":0,"ranSeconds":187,"model":"model-y","tokens":20,"usd":0.1207,"uncounted":null}""",
            ],
            report["attempts"]!.AsArray().Select(row => row!.ToJsonString(ReportJson.LineOptions)));

        var lines = FlowRunReport.Text(report).Split('\n');
        var at = Array.IndexOf(lines, "attempts of the steps that ran more than once:");

        Assert.Equal(
            [
                $"  b@1 ended stopped ({Died}), ran 245.0 s, on model-y; no turn of it was reported whole, so what it spent is not known",
                "  b@2 ended failed (it did not pass), exit 20",
                "  b@3 ended done, exit 0, ran 187.0 s, on model-y, 20 tokens, 0.1207 USD",
            ],
            lines[(at + 1)..(at + 4)]);
        Assert.Equal(
            $"b ran 3 attempts: attempt 1 ended stopped ({Died}); attempt 2 ended failed (it did not pass)",
            report["signals"]!.AsArray().Single(signal => signal!["kind"]!.GetValue<string>() == "retriedStep")!["said"]!.GetValue<string>());
    }

    /// <summary>
    /// A wait that rounds to 0.0 s is said nowhere, and is no signal however little its step took; and a step that waited
    /// before it started is weighed from when it was ready, so its wait is a share of the time it is inside. Red where a wait
    /// is weighed before it is read as its words say it (FlowRunReport.IsSaid), and where a wait before the start is held to
    /// the step's run alone.
    /// </summary>
    [Fact]
    public void AWaitSaidAsNothing_IsNoSignal_AndAWaitIsAShareOfTheTimeFromReady()
    {
        var source = Source();
        var report = FlowRunReport.Of(source with
        {
            Flow = source.Flow with
            {
                Steps =
                [
                    Step("a", "orient", "Done", Began, Began.AddSeconds(0.05), measure: new FlowStepMeasure(Ran: 0.05, Waited: [new FlowStepWait(FlowWaits.NotWeighed, 0.04)])),
                    Step("b", "orient", "Done", Began.AddSeconds(60), Began.AddSeconds(65), measure: new FlowStepMeasure(ReadyAt: Began, Ran: 5, Waited: [new FlowStepWait(FlowWaits.NotWeighed, 0.04), new FlowStepWait(FlowWaits.Quiet, 60)])),
                ],
            },
        });

        Assert.Equal(
            ["b waited 60.0 s on the run to be quiet, over 10% of its 65.0 s"],
            report["signals"]!.AsArray().Where(signal => signal!["kind"]!.GetValue<string>() == "queueWait").Select(signal => signal!["said"]!.GetValue<string>()));
        Assert.Equal([null, "60.0 s on the run to be quiet"], report["steps"]!.AsArray().Select(step => step!["waited"]?.GetValue<string>()));
    }

    /// <summary>
    /// A total a part of which is not known says so wherever it stands - the run's budget, the totals and the step's own cell - and
    /// the document holds why beside each. Red where the totals or the step's row show what was counted as the whole.
    /// </summary>
    /// <param name="usd">What was counted of the step.</param>
    /// <param name="cell">What the step's cost is said as.</param>
    [Theory]
    [InlineData(0.9473, "at least 0.9473 USD")]
    [InlineData(0.0, "not known")]
    public void ATotalAPartOfWhichIsNotKnown_SaysSo_WhereverItStands(double usd, string cell)
    {
        const string Why = "an answer of 'model-x' was cut";
        var source = Source();
        var attempt = Attempt(1, "Stopped", usd: usd, model: "model-x", tokens: new AgentUsage(10, 0, 0, 0, 0, 0)) with { Uncounted = Why };
        var step = source.Flow.Steps[0] with { Measure = new FlowStepMeasure().Charged(1, new FlowTurnSpend(attempt.Tokens!, usd, Why, "model-x")) };
        var report = FlowRunReport.Of(source with { Flow = source.Flow with { Steps = [step], Spent = new FlowBudgetRecord(usd, 10, 1, Why) } });
        var lines = FlowRunReport.Text(report).Split('\n').Select(line => line.Trim()).ToList();
        var said = $"at least {usd.ToString("0.0000", System.Globalization.CultureInfo.InvariantCulture)} USD (the rest is not known: {Why})";

        Assert.Equal((Why, Why), (report["totals"]!["uncounted"]!.GetValue<string>(), report["steps"]![0]!["uncounted"]!.GetValue<string>()));
        Assert.Contains($"usd: {said}", lines);
        Assert.Contains($"budget: {said}, 10 tokens, 1.0 minutes of reasoning", lines);
        Assert.DoesNotContain(lines, line => line.StartsWith("uncounted:", StringComparison.Ordinal));
        Assert.Contains($" {cell} ", Assert.Single(lines, line => line.StartsWith("a ", StringComparison.Ordinal) && line.Contains(" orient ", StringComparison.Ordinal)), StringComparison.Ordinal);
    }

    /// <summary>
    /// The graph's figures are said in words, each count with what it counts and nothing that is nought, so a graph no step
    /// asked anything of is said as that. Red where the totals say the members' own names (FlowRunReport.GraphSaid).
    /// </summary>
    /// <param name="graph">The one step's graph.</param>
    /// <param name="said">The totals' line.</param>
    [Theory]
    [InlineData("""{"mode":"tools","pack":{"seeds":0,"nodes":0,"tokens":0,"used":0},"calls":0,"servedTokens":0}""", "  graph: 1 step given a graph: none asked it anything")]
    [InlineData("""{"mode":"tools","calls":1,"servedTokens":90,"textHits":7,"wholeFileReads":{"count":2,"tokens":500},"escapes":{"count":1,"tokens":70,"lowConfidence":1,"stated":0}}""", "  graph: 1 step given a graph: 1 graph call (90 tokens served, 7 text hits), 2 whole-file reads (500 tokens), 1 graph escape (70 tokens, 1 low-confidence escape)")]
    public void TheGraphsFigures_AreSaidInWords_AndNoneThatIsNought(string graph, string said)
    {
        var source = Source();
        var report = FlowRunReport.Of(source with { Flow = source.Flow with { Steps = [source.Flow.Steps[0] with { Graph = JsonNode.Parse(graph) }] } });

        Assert.Equal([said], FlowRunReport.Text(report).Split('\n').Where(line => line.StartsWith("  graph: ", StringComparison.Ordinal)));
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
            "classReopenedTwice#1: 'c-rate' of agent 'item-1' was reopened twice",
            "classReopenedTwice#2: 'c-frame' of agent 'item-2' was reopened twice",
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
        var person = "q1; question q1; kind failure; type how; askedAt";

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
                      "exception": {"type": "InvalidOperationException", "message": "the node has a parent", "stack": [{"text": "at Rows.Keep()", "file": "src/Rows.cs", "line": 12, "column": null, "module": null, "symbol": null, "kind": "call", "inTree": true}]},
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
    /// An error of several lines is said whole among the errors, and by its first line in the steps' table, whose rows stay a
    /// line each.
    /// </summary>
    [Fact]
    public void AnErrorOfSeveralLines_IsWholeAmongTheErrors_AndItsFirstLineInTheTable()
    {
        const string Said = "not folded: 1 of its paths cannot be folded\n  'open/x.txt' lies in 'open'";
        var source = Source();
        var failed = source.Flow.Steps[2] with { Error = Said, Measure = new FlowStepMeasure(Attempts: [new FlowStepAttempt(1, Outcome: "Failed", Exit: 13, Error: Said)]) };
        var report = FlowRunReport.Of(source with { Flow = source.Flow with { Steps = [source.Flow.Steps[0], source.Flow.Steps[1], failed] } });
        var text = FlowRunReport.Text(report);

        Assert.Contains($"c@1, exit 13: {Said}", text, StringComparison.Ordinal);
        Assert.Equal(2, text.Split("not folded: 1 of its paths cannot be folded").Length - 1);
        Assert.Equal(1, text.Split("'open/x.txt'").Length - 1);
    }

    /// <summary>
    /// Every attempt that answered what is kept nowhere in the run's record of affected tests is a row of its own
    /// (<c>&lt;instance&gt;@&lt;attempt&gt;</c>), however it ended: what and why, read from the attempt's own entry - an
    /// attempt before the last keeps its own, and one whose answer was kept whole says nothing - and every form says each
    /// under a section of its own. A run none of whose attempts answered such holds the list empty, and no form says the
    /// section. Red where the report reads the step's last attempt alone, or leaves the section out.
    /// </summary>
    [Fact]
    public void EachAttemptsAnswerKeptNowhere_IsARowOfItsOwn_ReadFromItsEntry_InEveryForm()
    {
        const string Gone = "how the units it was given came out is kept nowhere: the entry it kept them in, 'k', was taken out while it ran, by a step of its own owner that its when skipped";
        const string Refused = "its check named N.1 for work item 'items[0]', kept under the item itself, 'items[0]', under which the run's record of affected tests keeps the units 'first' kept, of a step of no work item";
        var source = Source();
        var stopped = source.Flow.Steps[1] with
        {
            Measure = new FlowStepMeasure(Attempts: [new FlowStepAttempt(1, Outcome: "Stopped", KeptNowhere: Refused)]),
        };
        var retried = source.Flow.Steps[2] with
        {
            Measure = new FlowStepMeasure(Attempts:
            [
                new FlowStepAttempt(1, Outcome: "Failed", Exit: 75, Error: "the runner was cut off", KeptNowhere: Gone),
                new FlowStepAttempt(2, Outcome: "Done", Exit: 0),
            ]),
        };

        var report = FlowRunReport.Of(source with { Flow = source.Flow with { Steps = [source.Flow.Steps[0], stopped, retried] } });
        var nowhere = report["keptNowhere"]!.AsArray();

        Assert.Equal(2, nowhere.Count);
        Assert.True(JsonNode.DeepEquals(new JsonObject { ["id"] = "b@1", ["step"] = "b", ["attempt"] = 1, ["said"] = Refused }, nowhere[0]), nowhere[0]!.ToJsonString());
        Assert.True(JsonNode.DeepEquals(new JsonObject { ["id"] = "c@1", ["step"] = "c", ["attempt"] = 1, ["said"] = Gone }, nowhere[1]), nowhere[1]!.ToJsonString());

        var text = FlowRunReport.Text(report).Split('\n');
        var at = Array.IndexOf(text, "kept nowhere:");

        Assert.True(at >= 0, string.Join("\n", text));
        Assert.Equal([$"  b@1: {Refused}", $"  c@1: {Gone}"], text[(at + 1)..(at + 3)]);

        var markdown = FlowRunReport.Markdown(report).Split('\n');
        var heading = Array.IndexOf(markdown, "## Kept nowhere");

        Assert.True(heading >= 0, string.Join("\n", markdown));
        Assert.Equal([string.Empty, $"- b@1: {Refused}", $"- c@1: {Gone}"], markdown[(heading + 1)..(heading + 4)]);

        var none = FlowRunReport.Of(Source());

        Assert.Empty(none["keptNowhere"]!.AsArray());
        Assert.DoesNotContain("kept nowhere:", FlowRunReport.Text(none).Split('\n'));
        Assert.DoesNotContain("## Kept nowhere", FlowRunReport.Markdown(none).Split('\n'));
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
    /// Each leg an attempt ran in shards is told with every shard's time, verdict and units, the slowest and the fastest, the first of those alike, and how many of them ran; a leg that was not split is not among them,
    /// and a run with none says nothing of it. The same bytes twice.
    /// </summary>
    [Fact]
    public void ALegsShards_AreTold_WithTheSlowest_TheFastest_AndWhatDidNotPass()
    {
        var source = Source();
        var legs = new FlowStepLeg[]
        {
            new("wsl", "failed", 1900, Shards: [new(1, 3, 120, "passed", 40), new(2, 3, 1860.04, "passed", 41), new(3, 3, 120, "failed", 40)]),
            new("native", "passed", 60),
            new("mac", "failed", 9, Shards: [new(2, 2, 7.25, "passed", 1)]),
        };

        var measured = source with
        {
            Flow = source.Flow with
            {
                Steps = [.. source.Flow.Steps.Select(step => step.Instance == "a" ? step with { Measure = step.Measure! with { Attempts = [step.Measure.Attempts![0] with { Legs = legs }] } } : step)],
            },
        };

        var report = FlowRunReport.Of(measured);

        Assert.Equal(
            """[{"id":"a@1/wsl","step":"a","attempt":1,"leg":"wsl","count":3,"slowest":2,"fastest":1,"shards":[{"index":1,"seconds":120,"verdict":"passed","units":40},{"index":2,"seconds":1860,"verdict":"passed","units":41},{"index":3,"seconds":120,"verdict":"failed","units":40}]},"""
                + """{"id":"a@1/mac","step":"a","attempt":1,"leg":"mac","count":2,"slowest":2,"fastest":2,"shards":[{"index":2,"seconds":7.3,"verdict":"passed","units":1}]}]""",
            report["shards"]!.ToJsonString());
        Assert.Equal(report.ToJsonString(), FlowRunReport.Of(measured).ToJsonString());

        Assert.Equal(
            ["  a@1/wsl: 3 shard(s); slowest 2/3 1860.0 s of 41 unit(s), fastest 1/3 120.0 s of 40 unit(s); 3/3 failed", "  a@1/mac: 2 shard(s), 1 of them run, 2/2 7.3 s of 1 unit(s)"],
            FlowRunReport.Text(report).Split('\n').SkipWhile(line => line != "shards:").Skip(1).TakeWhile(line => line.Length > 0));
        Assert.Contains("## Shards\n\n- a@1/wsl: 3 shard(s);", FlowRunReport.Markdown(report), StringComparison.Ordinal);
        Assert.Empty(FlowRunReport.Of(source)["shards"]!.AsArray());
        Assert.DoesNotContain("## Shards", FlowRunReport.Markdown(FlowRunReport.Of(source)), StringComparison.Ordinal);
    }

    /// <summary>
    /// What the choice of tests saved is told of each leg and in all: the units listed and run, how long they worked - every shard's time added, else the test phase's - and an estimate of all that was listed, each unit
    /// left out as long as its leg's that ran; a choice of none is nought of the same, a unit whose name another of the listing bears is each of them, and a choice whose tests no attempt timed, as one whose build failed and whose shards never ran,
    /// is counted by itself and in none of what ran.
    /// </summary>
    [Fact]
    public void WhatTheChoiceOfTestsSaved_IsTold_InUnitsAndInSecondsEstimated()
    {
        static AffectedLeg Leg(string name, int listed, int ran, bool whole = false)
            => new(name, listed, [.. Enumerable.Range(0, ran).Select(at => new AffectedUnit($"U{at}", AffectedSources.Changes, [], [], []))], [], whole);

        static FlowAffectedTests Entry(string key, string by, params AffectedLeg[] legs) => new(key, [], by, Began) { Legs = legs };

        var source = Source();
        var measured = new Dictionary<string, FlowStepLeg[]>(StringComparer.Ordinal)
        {
            ["a"] = [new("wsl", "passed", 100, Phases: [new("build", 90), new("test", 9)], Shards: [new(1, 2, 3, "passed", 1), new(2, 2, 5, "passed", 3)]), new("mac", "passed", 50, Phases: [new("build", 40), new("test", 10)])],
            ["b"] = [new("native", "failed", 7, Phases: [new("build", 7)], Shards: [])],
        };
        var run = source with
        {
            Affected = new FlowAffectedTestsFile(FlowAffectedTestsFile.CurrentSchema, "r1", Began,
            [
                Entry("one", "a", Leg("wsl", 10, 3) with { Units = [new AffectedUnit("Two", AffectedSources.Changes, [], [], []) { Alike = 2 }, .. Leg("wsl", 10, 2).Units] }, Leg("mac", 5, 0, whole: true)),
                Entry("two", "b", Leg("wsl", 10, 0), Leg("native", 6, 2)),
            ]),
            Flow = source.Flow with
            {
                Steps = [.. source.Flow.Steps.Select(step => measured.TryGetValue(step.Instance, out var legs) ? step with { Measure = step.Measure! with { Attempts = [.. step.Measure.Attempts!.SkipLast(1), step.Measure.Attempts![^1] with { Legs = legs }] } } : step)],
            },
        };

        var report = FlowRunReport.Of(run);
        var affected = report["affectedTests"]!;

        // Two seconds a unit of wsl's: six left out of the first choice, all ten of the second.
        Assert.Equal(
            ["wsl 10 4 8 20", "mac 5 5 10 10", "wsl 10 0 0 20", "native 6   "],
            affected["entries"]!.AsArray().SelectMany(entry => entry!["legs"]!.AsArray()).Select(leg => $"{leg!["id"]} {leg["listed"]} {leg["ran"]} {leg["ranSeconds"]} {leg["wholeSeconds"]}"));
        Assert.EndsWith(""","listed":25,"ran":9,"ranSeconds":18,"wholeSeconds":50,"unestimated":0,"untimed":1}""", affected["totals"]!.ToJsonString(), StringComparison.Ordinal);
        Assert.Contains(
            "\n  ran 9 of 25 listed unit(s) (36.0%): 18.0 s of an estimated 50.0 s, each unit left out taken as long as its leg's that ran\n  1 choice(s) of units whose tests no step timed, so whether they ran is not told, and they are counted in none of what ran\n",
            FlowRunReport.Text(report),
            StringComparison.Ordinal);
        Assert.Equal(report.ToJsonString(), FlowRunReport.Of(run).ToJsonString());

        // Named for by a check since, which keeps the entry: its legs are timed by the step whose choice they are.
        var kept = run with { Affected = run.Affected with { Entries = [run.Affected.Entries[0] with { By = "b", ChosenBy = "a" }, run.Affected.Entries[1]] } };

        Assert.Equal(affected["totals"]!.ToJsonString(), FlowRunReport.Of(kept)["affectedTests"]!["totals"]!.ToJsonString());

        // Visited again, wsl ran whole and then two units, which took the 8 seconds: four a unit, by which the other choice is told; and the last visit owes mac a choice, so its time is of none known.
        var again = run with
        {
            Affected = run.Affected with
            {
                Entries =
                [
                    Entry("one", "a", FlowAffectedTests.Joined(Leg("wsl", 10, 0, whole: true), Leg("wsl", 10, 2)), Leg("mac", 5, 1) with { Owed = true }),
                    Entry("two", "b", Leg("wsl", 10, 0)),
                ],
            },
        };

        Assert.Equal(
            ["wsl 10 2 8 40", "mac 5   ", "wsl 10 0 0 40"],
            FlowRunReport.Of(again)["affectedTests"]!["entries"]!.AsArray().SelectMany(entry => entry!["legs"]!.AsArray()).Select(leg => $"{leg!["id"]} {leg["listed"]} {leg["ran"]} {leg["ranSeconds"]} {leg["wholeSeconds"]}"));
    }

    /// <summary>
    /// The run's record of affected tests is a section of its own, alike in every form: each entry as it reads, each of
    /// its legs' choice counted by what chose each unit, each unit a check named of which a leg's runner lists a unit no
    /// change chose - what the graph missed, said only where every leg chose, and never of a name its runner
    /// lists nothing for, which ran nowhere - the units named and run nowhere, and the run's totals of each. A run that
    /// keeps no record says nothing of it, and one whose record does not read says so in its notes, never refusing the
    /// whole report.
    /// </summary>
    [Fact]
    public void TheAffectedTests_AreToldEntryByEntry_WithWhatTheGraphMissed_AndTheRunsTotals()
    {
        var chose = new AffectedLeg(
            "wsl",
            8,
            [
                new AffectedUnit("A.1", AffectedSources.Changes, ["t:A"], [new ChangeAsked("src/a.cs")], []),
                new AffectedUnit("Check.1", AffectedSources.Named, [], [], []),
                new AffectedUnit("Check.2", AffectedSources.Named, [], [], []),
                new AffectedUnit("Smoke.1", AffectedSources.Filter, [], [], []),
            ],
            [],
            false)
        {
            NamedUnits = [new AffectedNamedUnits("Check.1", ["Check.1"]), new AffectedNamedUnits("Check.2", ["Check.2"]), new AffectedNamedUnits("Gone", [])],
            Filters = ["Smoke*"],
        };
        var whole = new AffectedLeg("native", 0, [], [], true) { WholeBecause = "noGraph: the run graphs no codebase" };
        var untested = new AffectedUntested(new ChangeAsked("docs/a.md"), [new AffectedStep("md:docs/a.md", "a.md", "was changed")]);
        var a = new FlowAffectedTests("items[0]", [], "items[0].verify", Began)
        {
            Item = "items[0]",
            Name = "a",
            Named = [new AffectedNamed("Check.1", AffectedNamers.Review), new AffectedNamed("Check.2", AffectedNamers.Review), new AffectedNamed("Gone", AffectedNamers.Review), new AffectedNamed("Plan.1", AffectedNamers.Plan),
                new AffectedNamed("Late.1", AffectedNamers.SelfAudit), new AffectedNamed("Starts.1", AffectedNamers.PlanAudit), new AffectedNamed("Never.1", AffectedNamers.SelfAudit)],
            NamedRan = [new FlowNamedRan("Late.1", true), new FlowNamedRan("Starts.1", true)],
            Legs = [chose],
            Ran = [new FlowAffectedRan("wsl", "Check.1", AgainOutcomes.Red, [], "items[0].verify", Began)],
            Untested = [untested],
            Nowhere = ["Gone"],
        };
        var b = new FlowAffectedTests("items[1]", [], "items[1].verify", Began) { Item = "items[1]", Name = "b", Named = [new AffectedNamed("Other.1", AffectedNamers.Review)], Legs = [chose with { Units = [] }, whole] };
        var step = new FlowAffectedTests("verify", ["Plan.1"], "verify", Began);
        var source = Source() with { Affected = new FlowAffectedTestsFile(FlowAffectedTestsFile.CurrentSchema, "r1", Began, [a, b, step]) };

        var report = FlowRunReport.Of(source);
        var affected = report["affectedTests"]!;

        Assert.Equal(["items[0]", "items[1]", "verify"], affected["entries"]!.AsArray().Select(entry => entry!["id"]!.GetValue<string>()));
        Assert.Equal([a.Told(), b.Told(), step.Told()], affected["entries"]!.AsArray().Select(entry => entry!["said"]!.GetValue<string>()));
        Assert.Equal(
            """[{"id":"wsl","listed":8,"ran":null,"ranSeconds":null,"wholeSeconds":null,"changes":1,"named":2,"filter":1,"whole":null}]""",
            affected["entries"]![0]!["legs"]!.ToJsonString());
        Assert.Equal("""[{"unit":"Check.1","by":"review"},{"unit":"Late.1","by":"self-audit"},{"unit":"Starts.1","by":"plan-audit"}]""", affected["entries"]![0]!["missed"]!.ToJsonString());
        Assert.Equal("""[{"unit":"Check.2","by":"review"}]""", affected["entries"]![0]!["besides"]!.ToJsonString());
        Assert.Empty(affected["entries"]![1]!["missed"]!.AsArray());
        Assert.Equal(
            """{"entries":3,"changes":1,"named":2,"filter":1,"wholeLegs":1,"untested":1,"nowhere":2,"missed":{"review":1,"self-audit":1,"plan-audit":1},"besides":{"review":1,"self-audit":0,"plan-audit":0},"listed":8,"ran":0,"ranSeconds":null,"wholeSeconds":null,"unestimated":1,"untimed":1}""",
            affected["totals"]!.ToJsonString());

        string[] lines =
        [
            a.Told(),
            "the graph missed 'Check.1' of 'items[0]': a review named it, no change chose it, and it failed",
            "the graph missed 'Late.1' of 'items[0]': the self-audit named it, no change chose it, and it failed",
            "the graph missed 'Starts.1' of 'items[0]': the audit of its plan named it, before anything of it was built, no change chose it, and it failed",
            "not run 'Never.1' of 'items[0]': the self-audit named it, and no test step of the item and no gate ran it since",
            "run besides 'Check.2' of 'items[0]': a review named it, no change chose it, and no run named it red",
            b.Told(),
            step.Told(),
            "in all, 3 entr(ies): unit(s) chosen for the changes 1, named 2, listed under a filter as a person wrote it 1; leg(s) run whole 1; change(s) that reach no test 1; unit(s) named and run nowhere 2; unit(s) the graph missed 1 by a review, 1 by the self-audit and 1 by the audit of a plan; unit(s) run besides 1 by a review, 0 by the self-audit and 0 by the audit of a plan",
            "ran 0 of 8 listed unit(s) (0.0%); how long 1 choice(s) of none would have taken is not told, for no unit of the leg was timed",
            "1 choice(s) of units whose tests no step timed, so whether they ran is not told, and they are counted in none of what ran",
        ];

        Assert.Contains($"affected tests:\n{string.Join("\n", lines.Select(line => $"  {line}"))}\n", FlowRunReport.Text(report), StringComparison.Ordinal);
        Assert.Contains($"## Affected tests\n\n{string.Join("\n", lines.Select(line => $"- {line}"))}\n", FlowRunReport.Markdown(report), StringComparison.Ordinal);

        Assert.Null(FlowRunReport.Of(Source())["affectedTests"]);
        Assert.DoesNotContain("affected tests", FlowRunReport.Text(FlowRunReport.Of(Source())), StringComparison.Ordinal);

        var unread = FlowRunReport.Of(source with { Affected = null, AffectedUnread = ("/r/affected-tests.json", new StoreUnread("its schema is 3, and this build reads 2", AsOne: true)) });

        Assert.Contains(
            $"'/r/affected-tests.json' does not read: its schema is 3, and this build reads 2 - so the report says nothing of the tests the run's work items affected",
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
    /// report as of the event before it; a definition that is not there, or is there and does not read with why said; and a
    /// step's record that names none of the definition's steps, with the file and the record - so no critical path is named,
    /// and none is worked out without what that step waits for.
    /// A record this process could not read at all - the definition, the record of affected tests, a proof - is said so,
    /// never said not to read (<see cref="StoreUnread"/>).
    /// </summary>
    [Fact]
    public void TheNotes_SayAnEventsFileNotReadWhole_AndADefinitionThatIsNotThereOrDoesNotReadOrHoldsNoStepOfARecord()
    {
        var source = Source();
        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;
        var torn = temp.Combine("torn.jsonl");
        var cut = temp.Combine("cut.jsonl");

        foreach (var file in new[] { torn, cut })
        {
            using var log = FlowEventLog.Open(files, file, FlowEventLog.Read(files, file));
            _ = log.Append(Began, FlowChangeKind.SessionBegan, 1);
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
            FlowRunReport.Of(source with { Definition = null, DefinitionWhy = new StoreUnread("it holds null", AsOne: true) })["notes"]!.AsArray().Select(note => note!.GetValue<string>()));

        foreach (var (step, place, why) in new[] { ("nowhere.b", (int?)null, "names step 'nowhere.b', and the run's definition holds none there"), ("b", 3, "names step 3 of the run's definition, and the definition holds 3"), ("b", 2, "names step 2 of the run's definition, which is 'c' and not 'b'") })
        {
            var misplaced = FlowRunReport.Of(source with { Flow = source.Flow with { Steps = [.. source.Flow.Steps.Select(record => record.Instance == "b" ? record with { Step = step, Place = place } : record)] } });

            Assert.Equal(
                [$"'{source.Layout.StepsFile}', the record of 'b', {why} - so the report names no critical path: the steps' dependencies are the definition's"],
                misplaced["notes"]!.AsArray().Select(note => note!.GetValue<string>()));
            Assert.Empty(misplaced["criticalPath"]!.AsArray());
            Assert.Equal(["a", "b", "c"], misplaced["steps"]!.AsArray().Select(row => row!["step"]!.GetValue<string>()));
        }

        // Records this process could not read at all are said so, never said not to read.
        var disk = new StoreUnread("the disk is unreadable", AsOne: false);
        Assert.Equal(
            [
                $"'{source.Layout.DefinitionFile}' could not be read: the disk is unreadable - so the report names no critical path: the steps' dependencies are the definition's",
                $"'{source.Layout.AffectedTestsFile}' could not be read: the disk is unreadable - so the report says nothing of the tests the run's work items affected",
                "'/r/proof.json' could not be read: the disk is unreadable - so the report says nothing of who broke the red tests it proved",
            ],
            FlowRunReport.Of(source with { Definition = null, DefinitionWhy = disk, AffectedUnread = (source.Layout.AffectedTestsFile, disk), ProofsUnread = [("/r/proof.json", disk)] })["notes"]!.AsArray().Select(note => note!.GetValue<string>()));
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
    /// A run whose log says once what holds a whole class of its steps, and whose definition - which alone tells a step's
    /// class - is not there or does not read, is read all the same: the listing and the report answer 0, each step that has
    /// not started told by its own words as written (one its own words hold on nothing is what runs next), and each says once,
    /// naming the file and why, that the class's word is not told of them; the analysis keeps its own refusal. A read refused
    /// for the definition would leave a run nobody can list.
    /// </summary>
    /// <param name="there">Whether the definition is there, not reading; else it is not there at all.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARunWhoseDefinitionDoesNotRead_IsListedAndReported_ByEachStepsOwnWords_SayingOnceWhy(bool there)
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var layout = OrchestratorLayout.Of(new HarnessLayout(kit.Main, kit.Main), "o1");
        var store = kit.Harness.OrchestrationStore;
        var source = Source().Flow;
        var waiting = new FlowStepRecord("d", "d", false, nameof(FlowInstanceState.NotStarted), 1, 1, [], [], Type: "orient");
        store.WriteFlow(layout, source with { Run = "o1", Status = "Running", Steps = [.. source.Steps, waiting] });

        // The log says once that every ordinary step waits on the resume, as the engine says a pause: no step's record says it.
        File.AppendAllText(layout.StepsFile, $"{{\"at\":\"2026-12-12 12:00:00.000\",\"waits\":[{{\"class\":\"ordinary\",\"on\":[{JsonValue.Create(FlowWaits.Resume).ToJsonString()}]}}]}}\n");
        store.WriteFlowState(layout, store.ReadFlowState(layout)! with { Log = new FlowStepsAt(OrchestratorLayout.StepsFileName, new FileInfo(layout.StepsFile).Length) });

        if (there)
        {
            File.WriteAllText(layout.DefinitionFile, "null");
        }
        else
        {
            File.Delete(layout.DefinitionFile);
        }

        var warned = $"{DssHarness.Core.Hosts.ToolPackage.Id}: WARN - {OrchestrationStore.ClassWordsUntold(layout, there ? new StoreUnread("it holds null", AsOne: true) : null)}";
        var listed = await CliRunner.RunAsync(["list-orchestrator", "o1", "--json", "-C", kit.Main], TestContext.Current.CancellationToken);
        var reported = await CliRunner.RunAsync([FlowService.ReadReportCommand, "o1", "--json", "-C", kit.Main], TestContext.Current.CancellationToken);
        var analysed = await CliRunner.RunAsync([FlowService.AnalyzeReportCommand, "o1", "-C", kit.Main], TestContext.Current.CancellationToken);

        Assert.Equal((0, 0), (listed.ExitCode, reported.ExitCode));
        Assert.Equal(["d"], JsonNode.Parse(listed.StandardOutput)!["orchestrators"]![0]!["run"]!["next"]!.AsArray().Select(next => next!.GetValue<string>()));
        Assert.Single(listed.StandardError.Replace("\r\n", "\n").Split('\n'), line => line == warned);
        Assert.Single(reported.StandardError.Replace("\r\n", "\n").Split('\n'), line => line == warned);
        Assert.Equal("o1", JsonNode.Parse(reported.StandardOutput)!["report"]!["run"]!.GetValue<string>());

        Assert.Equal(HarnessExit.Refused, analysed.ExitCode);
        Assert.Contains(
            there ? $"'{layout.DefinitionFile}' does not read: it holds null, so run 'o1' holds no definition to analyse" : $"'{layout.DefinitionFile}' is not there, so run 'o1' holds no definition to analyse",
            analysed.StandardOutput + analysed.StandardError,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The verb reads the run's record of affected tests from disk into its report; a record that is there and does not read is a note in the report, naming the
    /// file it stands in, which answers 0 all the same, never a refusal of the whole read.
    /// </summary>
    [Fact]
    public async Task TheRunsRecordOfAffectedTests_IsReadIntoItsReport_AndOneThatDoesNotReadIsANote()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var layout = OrchestratorLayout.Of(new HarnessLayout(kit.Main, kit.Main), "o1");
        var entry = new FlowAffectedTests("verify", ["Plan.1"], "verify", Began);

        kit.Harness.OrchestrationStore.WriteFlow(layout, Source().Flow with { Run = "o1" });
        kit.Harness.OrchestrationStore.WriteAffectedTests(layout, new FlowAffectedTestsFile(FlowAffectedTestsFile.CurrentSchema, "o1", Began, [entry]), FlowInstanceTree.Of(null));

        var read = await CliRunner.RunAsync([FlowService.ReadReportCommand, "o1", "--json", "-C", kit.Main], TestContext.Current.CancellationToken);

        Assert.Equal(
            [entry.Told()],
            JsonNode.Parse(read.StandardOutput)!["report"]!["affectedTests"]!["entries"]!.AsArray().Select(each => each!["said"]!.GetValue<string>()));

        File.WriteAllText(layout.AffectedTestsFile, "null\n");
        await IsANoteAsync(layout.AffectedTestsFile, "line 1: it holds null");

        async Task IsANoteAsync(string file, string why)
        {
            var unread = JsonNode.Parse((await CliRunner.RunAsync([FlowService.ReadReportCommand, "o1", "--json", "-C", kit.Main], TestContext.Current.CancellationToken)).StandardOutput)!;

            Assert.Equal(0, unread["exitCode"]!.GetValue<int>());
            Assert.Null(unread["report"]!["affectedTests"]);
            Assert.Contains(
                $"'{file}' does not read: {why} - so the report says nothing of the tests the run's work items affected",
                unread["report"]!["notes"]!.AsArray().Select(each => each!.GetValue<string>()));
        }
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
            """[{"id":"items[0].verify@2","ended":true,"own":1,"before":0,"changing":0,"load":0,"untold":0,"red":0,"runs":3,"views":1},{"id":"gate@1","ended":true,"own":0,"before":0,"changing":0,"load":0,"untold":0,"red":1,"runs":0,"views":0},{"id":"items[1].verify@1","ended":false,"own":0,"before":0,"changing":0,"load":0,"untold":1,"red":0,"runs":0,"views":0}]""",
            proved["proofs"]!.ToJsonString());
        Assert.Equal("""{"tests":3,"own":1,"before":0,"changing":0,"load":0,"untold":1,"red":1,"runs":3,"views":1}""", proved["totals"]!.ToJsonString());

        string[] lines =
        [
            $"items[0].verify@2/linux/Shop.RateTests.Holds: {own.Said(item.ItemSaid)} - owner items[0]; runs: its run red, again in its tree red, without the item's changes passed, once more there passed",
            $"gate@1/linux/linux: {red.Said(null)} - owner not known; runs: its run red, again in its tree notRun",
            $"items[1].verify@1/linux/T.Holds: {cut.Said(stopped.ItemSaid)} - owner not known; runs: its run red",
            "items[0].verify@2: 1 own, 0 before, 0 changing, 0 load, 0 untold, 0 red; 3 run(s), 1 view(s) of a copy",
            "gate@1: 0 own, 0 before, 0 changing, 0 load, 0 untold, 1 red; 0 run(s), 0 view(s) of a copy",
            "items[1].verify@1: 0 own, 0 before, 0 changing, 0 load, 1 untold, 0 red; 0 run(s), 0 view(s) of a copy; cut off before it ended, so it names no owner",
            "in all, 3 red test(s): 1 own, 0 before, 0 changing, 0 load, 1 untold, 1 red; 3 run(s), 1 view(s) of a copy",
        ];

        Assert.Contains($"who broke it:\n{string.Join("\n", lines.Select(line => $"  {line}"))}\n", FlowRunReport.Text(report), StringComparison.Ordinal);
        Assert.Contains($"## Who broke it\n\n{string.Join("\n", lines.Select(line => $"- {line}"))}\n", FlowRunReport.Markdown(report), StringComparison.Ordinal);
        Assert.Null(FlowRunReport.Of(Source())["whoBrokeIt"]);
        Assert.DoesNotContain("who broke it", FlowRunReport.Text(FlowRunReport.Of(Source())), StringComparison.Ordinal);
        Assert.Contains(
            "'/r/proof.json' does not read: its schema is 2, and this build reads 1 - so the report says nothing of who broke the red tests it proved",
            FlowRunReport.Of(Source() with { ProofsUnread = [("/r/proof.json", new StoreUnread("its schema is 2, and this build reads 1", AsOne: true))] })["notes"]!.AsArray().Select(note => note!.GetValue<string>()));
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
            System.Text.Json.JsonSerializer.Serialize(new FlowEvent(1, Began, FlowEvent.KindOf(FlowChangeKind.SessionBegan), Session: 1), JsonStateFile.LineOptions) + "\n{\"seq\":2,\"at\":\"2026-");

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
    /// <c>--steps</c> names a step by the spelling every answer names it by, however deep it stands, in a run whose records
    /// hold its key - its row is kept, named by that spelling - and takes no key: one is refused as naming no step of the run.
    /// </summary>
    [Fact]
    public async Task TheVerbsSteps_AreNamedByTheirSpellings_InARunOfKeys_AndNoneByItsKey()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var layout = OrchestratorLayout.Of(new HarnessLayout(kit.Main, kit.Main), "o1");
        static FlowStepRecord Ran(string instance, bool group = false)
            => new(instance, OrchestrationKit.Spelt.PathOf(instance), group, "Done", 1, 1, [], [], Type: group ? null : "orient", StartedAt: Began, FinishedAt: Began.AddSeconds(10));
        var flow = Source().Flow with { Run = "o1", Steps = [Ran("items", group: true), Ran("items[2]", group: true), Ran("items[2].build"), Ran("ship")] };
        kit.Harness.OrchestrationStore.WriteFlow(layout, SpeltRun.Keyed(flow, flow));
        kit.Harness.OrchestrationStore.WriteDefinition(
            layout,
            WorkflowFileParser.Parse(
                "workflows/flow/flow.yml",
                "name: flow\nsteps:\n  - name: items\n    forEach: plan.list\n    steps:\n      - name: build\n        type: orient\n  - name: ship\n    type: orient\n"));

        Task<DssHarness.Core.Processes.ProcessResult> ReadAsync(string step)
            => CliRunner.RunAsync([FlowService.ReadReportCommand, "o1", "--steps", step, "--json", "-C", kit.Main], TestContext.Current.CancellationToken);

        var kept = await ReadAsync("items[2].build");
        Assert.True(kept.ExitCode == 0, kept.StandardOutput + kept.StandardError);
        Assert.Equal(["items[2].build"], JsonNode.Parse(kept.StandardOutput)!["report"]!["steps"]!.AsArray().Select(row => row!["step"]!.GetValue<string>()));

        var key = SpeltRun.KeyOf("items[2].build");
        var refused = await ReadAsync(key);
        Assert.Equal(HarnessExit.UsageError, refused.ExitCode);
        Assert.Contains($"--steps names '{key}', which run 'o1' does not hold", refused.StandardOutput + refused.StandardError, StringComparison.Ordinal);

        // A refusal says back what it was given, here a key: no step is named by one to a person who did not write it.
        _ = SaidKeys.Taken();
    }

    /// <summary>
    /// The report's dollars are the run's spend by the one fold the resume makes of it: a run whose state carries what a build
    /// that kept no measures recorded - a quarter of a dollar - says its steps' 0.03 and that quarter, 0.28, as the run's
    /// <c>spent.usd</c> holds them. Red where the report sums the measures alone (FlowBudgetSpent.Summed in FlowRunReport).
    /// </summary>
    [Fact]
    public void TheReportsDollars_AreTheRunsSpend_WithWhatABuildThatKeptNoMeasuresRecorded()
    {
        var source = Source();
        var unmeasured = source with { Flow = source.Flow with { Spent = source.Flow.Spent with { Usd = 0.28, Unmeasured = new FlowUnmeasuredSpend(0.25, 1_000) } } };

        Assert.Equal(0.28, FlowRunReport.Of(unmeasured)["totals"]!["usd"]!.GetValue<double>());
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
                        Parts:
                        [
                            // One model at two prices, its large-prompt set's the second: one group by its model all the same.
                            new FlowStepPart("model-a", "p1", new AgentUsage(600, 0, 0, 0, 0, 0), 0.125, null, new FlowStepPrice("p1", "model-a", "USD", InputMiss: 1.0)),
                            new FlowStepPart("model-a", "p1", new AgentUsage(400, 0, 0, 0, 0, 0), 0.375, null, new FlowStepPrice("p1", "model-a", "USD", InputMiss: 2.0)),
                            new FlowStepPart("model-b", "p2", new AgentUsage(200, 0, 0, 0, 0, 0), 0.1),
                        ]),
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
    /// A step whose graph figures are partial - gathered from records not all read, as its own <c>partial</c> says - makes
    /// the run's graph totals partial: the totals name it, and the report's notes say so, in every form that says them; a
    /// run whose steps' figures are whole says neither. A run whose records name its steps by their keys names the step by
    /// its spelling all the same. Red where the totals sum partial figures as if they were whole, and where a key is said.
    /// </summary>
    [Fact]
    public void TheRunsGraphTotals_OfAStepWhoseFiguresArePartial_ArePartial_AndSaidSoInItsNotes()
    {
        var source = Source();
        var steps = source.Flow.Steps;
        var whole = source with
        {
            Flow = source.Flow with
            {
                Steps =
                [
                    steps[0] with { Graph = JsonNode.Parse("""{"mode":"tools","pack":{"seeds":0,"nodes":0,"tokens":0,"used":0},"calls":4,"servedTokens":2000}""") },
                    steps[1] with { Graph = JsonNode.Parse("""{"mode":"map","pack":{"seeds":2,"nodes":5,"tokens":800,"used":1},"calls":0,"servedTokens":0}""") },
                    steps[2],
                ],
            },
        };
        var held = whole with
        {
            Flow = whole.Flow with
            {
                Steps =
                [
                    whole.Flow.Steps[0] with { Graph = JsonNode.Parse("""{"mode":"tools","pack":{"seeds":0,"nodes":0,"tokens":0,"used":0},"calls":4,"servedTokens":2000,"partial":["its graph.jsonl does not read: a line is torn."]}""") },
                    whole.Flow.Steps[1],
                    whole.Flow.Steps[2],
                ],
            },
        };
        var note = $"the codebase graph figures of '{steps[0].Instance}' are partial - not every graph record of theirs was read, as each step's own graph says - so the run's graph totals are partial too";

        var report = FlowRunReport.Of(held);

        Assert.Equal($"[\"{steps[0].Instance}\"]", report["totals"]!["graph"]!["partial"]!.ToJsonString());
        Assert.Equal(4, report["totals"]!["graph"]!["calls"]!.GetValue<int>());
        Assert.Equal([note], report["notes"]!.AsArray().Select(line => line!.GetValue<string>()));
        Assert.Contains($"  {note}", FlowRunReport.Text(report).Split('\n'));
        Assert.Contains($"- {note}", FlowRunReport.Markdown(report).Split('\n'));
        Assert.Contains(FlowRunReport.Text(report).Split('\n'), line => line == $"  graph: 2 steps given a graph: 800 tokens of packs handed, 4 graph calls (2000 tokens served); partial: {steps[0].Instance}");

        var keyed = held with { Flow = SpeltRun.Keyed(held.Flow, held.Flow) };
        var keyedReport = FlowRunReport.Of(keyed);

        Assert.True(FlowInstanceId.IsKey(keyed.Flow.Steps[0].Instance));
        Assert.Equal(report["totals"]!["graph"]!.ToJsonString(), keyedReport["totals"]!["graph"]!.ToJsonString());
        Assert.Contains(note, keyedReport["notes"]!.AsArray().Select(line => line!.GetValue<string>()));

        var wholeReport = FlowRunReport.Of(whole);

        Assert.Null(wholeReport["totals"]!["graph"]!["partial"]);
        Assert.Empty(wholeReport["notes"]!.AsArray());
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
        // and first error, a step's exit, a pause between sessions, the budget's minutes, an item's closure counts and the
        // critical path - which a run whose records name a step its definition does not declare has none of, so the check
        // step is declared too.
        var held = source with
        {
            Definition = WorkflowFileParser.Parse(
                "workflows/flow/flow.yml",
                "name: flow\nsteps:\n  - name: a\n    type: orient\n  - name: b\n    type: orient\n    dependsOn: [a]\n  - name: c\n    type: orient\n    dependsOn: [b]\n  - name: d\n    type: orient\n    dependsOn: [c]\n"),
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
                    steps[1] with
                    {
                        Measure = steps[1].Measure! with { Attempts = [steps[1].Measure!.Attempts![0] with { Exit = 20, Ran = 4 }, steps[1].Measure!.Attempts![1]] },
                    },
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
            Events = [.. source.Events!, new FlowEvent(3, Began.AddSeconds(200), FlowEvent.KindOf(FlowChangeKind.Resumed), Session: 2)],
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
    /// A check whose output's record counts its cells pinned below none - an earlier release stored its agent's answer as
    /// given, which no door held to a least of 0 - never refuses the report: it is made, the class kept among its item's
    /// counts with its cells pinned left out of the document and said uncounted, and a note names the step by its instance,
    /// the count and where it stands, and the report as what leaves it out - the step as a person reads it, its spelling,
    /// where the run keeps its steps by their keys. Records an earlier release wrote read forever. Red where the stored count
    /// refuses the report, or the note names no step, a step by its key, or no report.
    /// </summary>
    [Fact]
    public void ACheckCountingItsCellsPinnedBelowNone_IsReportedUncounted_WithANoteNamingTheStep()
    {
        var source = Source();
        var held = source with
        {
            Flow = source.Flow with
            {
                Steps =
                [
                    .. source.Flow.Steps,

                    // The loop's own visit beside its item, as every run holds it: the item is that visit's, and a run kept by
                    // its keys places the item by it.
                    new FlowStepRecord("items", "items", Group: true, nameof(FlowInstanceState.Done), 1, 1, [], []),
                    ItemSteps.Group("items[0]", "one"),
                    Step(
                        "items[0].check",
                        FlowClosureRecords.CheckType,
                        "Done",
                        Began,
                        Began.AddSeconds(1),
                        output: JsonNode.Parse("""
                            {"passed":true,"problems":[],"hotspots":[],"touches":[],
                             "record":[{"class":"c-rate","claim":"it holds","universe":{"axes":[],"cellsPinned":-1,"cellsArmed":0},"neighbours":[]}]}
                            """)),
                ],
            },
        };
        var keyed = held with { Flow = SpeltRun.Keyed(held.Flow, held.Flow) };

        // The premise: the run kept by its keys names the check by its key - the check added last, beside the source's own.
        var check = keyed.Flow.Steps[^1];
        Assert.Equal((FlowClosureRecords.CheckType, true), (check.Type, FlowInstanceId.IsKey(check.Instance)));

        foreach (var report in new[] { FlowRunReport.Of(held), FlowRunReport.Of(keyed) })
        {
            Said(report);
        }

        static void Said(JsonObject report)
        {
            const string Note = "The output of 'items[0].check' counts -1 at '$.record[0].universe.cellsPinned', no whole number of none or more, and a record is never guessed at: "
                + "the run's report leaves it out of its counts, saying it uncounted";

            Assert.Equal(Note, report["notes"]!.AsArray()[^1]!.GetValue<string>());
            Assert.Single(report["notes"]!.AsArray(), note => string.Equals(note!.GetValue<string>(), Note, StringComparison.Ordinal));

            var item = report["convergence"]!["items"]!.AsArray().Single(row => string.Equals(row!["item"]!.GetValue<string>(), "items[0]", StringComparison.Ordinal))!;

            Assert.False(item["classes"]![0]!.AsObject().ContainsKey("cellsPinned"));
            Assert.Contains("item 'items[0]': 0 review round(s), 0 home audit(s), classes 'c-rate' (0 site(s) consolidated, 0 deleted, cells pinned uncounted, 0 neighbour(s) measured, 0 unmeasured, never sent back)", FlowRunReport.Text(report), StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The classes a run's items closed, in its report, are read by the record's one class reader
    /// (<see cref="ClassClosureRecord.ClassOf"/>): an entry of a check's record naming no class - or one that is no text -
    /// is no class closed, left out as the item's counts leave it, never said as the claim of a class ''. Red where the
    /// report reads the class itself.
    /// </summary>
    [Fact]
    public void AClosingRecordsEntryNamingNoClass_IsNoClassTheReportSaysClosed()
    {
        var source = Source();

        var report = FlowRunReport.Of(source with
        {
            Flow = source.Flow with
            {
                Steps =
                [
                    .. source.Flow.Steps,
                    ItemSteps.Group("items[0]", "one"),
                    Step(
                        "items[0].check",
                        FlowClosureRecords.CheckType,
                        "Done",
                        Began,
                        Began.AddSeconds(1),
                        output: JsonNode.Parse("""
                            {"passed":true,"problems":[],"hotspots":[],"touches":[],
                             "record":[{"class":"c-rate","claim":"the rate holds"},{"claim":"it names no class"},{"class":7,"claim":"its class is no text"}]}
                            """)),
                ],
            },
        });

        Assert.Equal(
            """[{"id":"classesClosed:items[0]:c-rate","item":"items[0]","class":"c-rate","claim":"the rate holds"}]""",
            report["convergence"]!["classesClosed"]!.ToJsonString());
    }

    /// <summary>
    /// A class's claim in the report is said by the one owner the run's words say it by
    /// (<see cref="FlowClosureRecords.ClaimsOf"/>), the claim read by the record's own reading
    /// (<see cref="ClassClosureRecord.ClaimOf"/>): a claim that is no text - a stored output changed by hand - is said empty,
    /// as <c>{run.claims}</c> says it (<see cref="FlowPreExistingTests.TheRunsWords_GatherEachItemsNewestJudgedRecord_ByTheStepsThatJudgeAndCountIt"/>),
    /// never as the digits the words leave out. Red where the report reads the claim itself.
    /// </summary>
    [Fact]
    public void AClaimThatIsNoText_IsSaidEmptyInTheReport_AsTheRunsWordsSayIt()
    {
        var source = Source();

        var report = FlowRunReport.Of(source with
        {
            Flow = source.Flow with
            {
                Steps =
                [
                    .. source.Flow.Steps,
                    ItemSteps.Group("items[0]", "one"),
                    Step(
                        "items[0].check",
                        FlowClosureRecords.CheckType,
                        "Done",
                        Began,
                        Began.AddSeconds(1),
                        output: JsonNode.Parse("""
                            {"passed":true,"problems":[],"hotspots":[],"touches":[],
                             "record":[{"class":"c-count","claim":7},{"class":"c-rate","claim":"the rate holds"}]}
                            """)),
                ],
            },
        });

        Assert.Equal(
            """[{"id":"classesClosed:items[0]:c-count","item":"items[0]","class":"c-count","claim":""},{"id":"classesClosed:items[0]:c-rate","item":"items[0]","class":"c-rate","claim":"the rate holds"}]""",
            report["convergence"]!["classesClosed"]!.ToJsonString());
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
            2,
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
            new(1, Began, FlowEvent.KindOf(FlowChangeKind.SessionBegan), Session: 1),
            new(2, Began.AddSeconds(100), FlowEvent.KindOf(FlowChangeKind.SessionEnded), Detail: "done", Session: 1),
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
