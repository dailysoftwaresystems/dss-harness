using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Affected;

namespace DssHarness.Tests;

/// <summary>
/// The engine's side of a test step that chooses its units by its work item's changes, and of one that runs the run's work
/// items together: the item's entry kept owed before its step runs, what the step answers each leg chose joined in under the
/// item, a step its runner found nothing to run for ended skipped, and the gate handed the record leg by leg.
/// </summary>
public sealed partial class FlowCoordinatorTests
{
    private static AffectedLeg WholeLeg(string leg, string why) => new(leg, 3, [], [], Whole: true) { WholeBecause = why };

    private static AffectedLeg ChoseOn(string leg, params string[] units)
        => new(leg, 3, [.. units.Select(unit => new AffectedUnit(unit, AffectedSources.Changes, [], [], []))], [], Whole: false);

    /// <summary>What a work item's test step answers it chose, under its item; its keeper and time are the engine's.</summary>
    private static FlowAffectedTests ChosenFor(string item, string name, IReadOnlyList<AffectedLeg>? legs)
        => new(item, [], $"{item}.verify", default) { Item = item, Name = name, Legs = legs };

    /// <summary>An entry of the run's record of affected tests as a test reads it: its key, what it keeps, and who kept it.</summary>
    private static string Kept(FlowAffectedTests entry)
        => $"{entry.Key}: "
            + (entry.Legs is { } legs
                ? legs.Count == 0 ? "owed" : string.Join("; ", legs.Select(leg => leg.Whole ? $"{leg.Leg} whole" : $"{leg.Leg} {string.Join(", ", leg.Names)}"))
                : entry.Units.Count + entry.Filters.Count == 0 ? "nothing" : string.Join(", ", entry.Units.Concat(entry.Filters)))
            + $" (by {entry.By})";

    /// <summary>
    /// A work item's test step that chooses by its item's changes keeps the item's entry, owed on every leg, before its
    /// runner is asked, which is handed no filter; what the runner answers each leg chose is joined in under the item; and a
    /// step that runs the work items together is handed the record leg by leg: a leg one item ran whole runs whole, though
    /// another item and a step's names give it units, saying which item and why; one every item chose on runs every unit
    /// kept on it, the names given every leg apart from them; and one no item chose on runs whole, saying so of each.
    /// </summary>
    [Fact]
    public async Task AWorkItemsTestStep_IsOwedBeforeItRuns_KeepsWhatEachLegChose_AndTheGateRunsALegAnItemRanWholeWhole()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: plan
                type: orient
              - name: items
                forEach: plan.list
                dependsOn: [plan]
                steps:
                  - name: verify
                    type: test
                    filterFrom: changes
              - name: named
                type: test
                dependsOn: [items]
                filter: [Named.1]
                affected: 'kept'
              - name: gate
                type: test
                dependsOn: [named]
                filterFrom: items
            """);
        var owedAtStart = new ConcurrentDictionary<string, string>(StringComparer.Ordinal);
        var runner = new FakeRunner();
        var records = new Snapshots(runner.Starts);
        _ = runner
            .On("plan", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"list": ["a", "b"]}""")))
            .On("verify", run =>
            {
                var item = run.Spelling[..^".verify".Length];
                owedAtStart[item] = Kept(records.Affected[^1].Single(entry => entry.Key == item));

                return FlowStepResult.Ended(passed: true, HarnessExit.Success) with
                {
                    Affected = item == "items[0]"
                        ? ChosenFor(item, "a", [WholeLeg("native", "the run graphs no codebase"), ChoseOn("wsl", "A.1")])
                        : ChosenFor(item, "b", [ChoseOn("native", "B.1"), ChoseOn("wsl", "B.2")]),
                };
            });
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: records);

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(
            ["items[0]: owed (by items[0].verify)", "items[1]: owed (by items[1].verify)"],
            owedAtStart.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => pair.Value));

        var verify = runner.Runs.Single(run => run.Spelling == "items[0].verify");

        Assert.Equal(WorkflowStep.FilterFromChanges, verify.Step.FilterFrom);
        Assert.Null(verify.Step.Filter);
        Assert.Empty(verify.Named);
        Assert.Null(verify.Together);
        Assert.Equal(
            ["items[0]: native whole; wsl A.1 (by items[0].verify)", "items[1]: native B.1; wsl B.2 (by items[1].verify)", "kept: Named.1 (by named)"],
            records.Affected[^1].Select(Kept));
        Assert.Equal(["a", "b"], records.Affected[^1].Take(2).Select(entry => entry.Name));

        var gate = runner.Runs.Single(run => run.Spelling == "gate");

        Assert.Equal(WorkflowStep.FilterFromItems, gate.Step.FilterFrom);
        Assert.Null(gate.Step.Filter);
        Assert.Equal("work item 'a' (items[0]) ran the leg whole: the run graphs no codebase", gate.Together!.Of("native").WholeBecause);
        Assert.Null(gate.Together.Of("wsl").WholeBecause);
        Assert.Equal(["A.1", "B.2"], gate.Together.Of("wsl").Units);
        Assert.Equal(["Named.1"], gate.Together.Of("wsl").Filters);
        Assert.Empty(gate.Together.Of("wsl").Named);
        Assert.Equal(
            "work item 'a' (items[0]) kept no choice of units on the leg, so what it needs there is not known; "
                + "work item 'b' (items[1]) kept no choice of units on the leg, so what it needs there is not known",
            gate.Together.Of("arm").WholeBecause);
    }

    /// <summary>
    /// A work item's test step whose runner answers no choice - as one that ends before it answers, past its time limit,
    /// leaves it - leaves its item owed on every leg, so the gate runs each leg whole for it; the filter a person wrote out
    /// under both is handed it as its filter, for its ask to give each leg's runner as written, and never named for the item;
    /// and a later test step of the item its when skips takes nothing of what the item kept out, for no skip undoes a change
    /// the item made.
    /// </summary>
    [Fact]
    public async Task AWorkItemsTestStepThatAnswersNoChoice_LeavesItsItemOwed_AndALaterSkipTakesNothingOut()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: plan
                type: orient
              - name: items
                forEach: plan.list
                dependsOn: [plan]
                steps:
                  - name: verify
                    type: test
                    filterFrom: both
                    filter: [Plan.1, Plan.1]
                  - name: again
                    type: test
                    dependsOn: [verify]
                    when: 'false'
                    filterFrom: changes
              - name: gate
                type: test
                dependsOn: [items]
                filterFrom: items
            """);
        var runner = new FakeRunner().On("plan", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"list": ["a"]}""")));
        var records = new Snapshots(runner.Starts);
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: records);

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(["plan", "items[0].verify", "gate"], runner.Started);
        Assert.Equal(FlowInstanceState.Skipped, coordinator.Instances["items[0].again"].State);

        var verify = runner.Runs.Single(run => run.Spelling == "items[0].verify");

        Assert.Equal(["Plan.1"], verify.Step.Filter!.Written);
        Assert.Empty(verify.Named);
        Assert.Empty(verify.Names);
        Assert.Equal(["items[0]: owed (by items[0].verify)"], records.Affected[^1].Select(Kept));
        Assert.Equal(
            "work item 'items[0]' kept no choice of units on the leg, so what it needs there is not known",
            runner.Runs.Single(run => run.Spelling == "gate").Together!.Of("native").WholeBecause);
    }

    /// <summary>
    /// A work item's test step whose runner found it had nothing to run ends skipped, saying the runner's why, and the
    /// handlers of a skip follow; what it answers settles its item's owed entry - no leg owes a choice - and a step that runs
    /// the work items together, finding nothing any leg could run, ends skipped with its noTests, its runner never asked.
    /// </summary>
    [Fact]
    public async Task AWorkItemsTestStepItsRunnerFoundNothingFor_EndsSkipped_AndTheGateWithNothingKeptIsSkippedToo()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: plan
                type: orient
              - name: items
                forEach: plan.list
                dependsOn: [plan]
                steps:
                  - name: verify
                    type: test
                    filterFrom: changes
              - name: gate
                type: test
                dependsOn: [items]
                filterFrom: items
                noTests: 'no work item kept a test'
            """);
        var runner = new FakeRunner()
            .On("plan", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"list": ["a"]}""")))
            .On("verify", run => FlowStepResult.SkippedFor("its work item's changes reach no test: a change of its notes alone", ChosenFor("items[0]", "a", legs: null)));
        var records = new Snapshots(runner.Starts);
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: records);

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(["plan", "items[0].verify"], runner.Started);
        Assert.Equal(
            (FlowInstanceState.Skipped, "its work item's changes reach no test: a change of its notes alone"),
            (coordinator.Instances["items[0].verify"].State, coordinator.Instances["items[0].verify"].SkippedBecause));
        Assert.Equal(["items[0]: nothing (by items[0].verify)"], records.Affected[^1].Select(Kept));
        Assert.Equal(
            (FlowInstanceState.Skipped, "the run's work items kept no test: no work item kept a test"),
            (coordinator.Instances["gate"].State, coordinator.Instances["gate"].SkippedBecause));
    }

    /// <summary>
    /// What the audit of a plan names for an item runs with the item's own test step, of the newest audit alone; what the self-audit names is kept with the item it names and run at the next
    /// gate, which tells how each came out; and each is told by who named it. A step that is no such audit names nothing by its answer.
    /// </summary>
    [Fact]
    public async Task WhatAnAuditNames_IsTheItemsItNames_AndToldByWhoNamedIt()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: plan
                type: orient
              - name: check
                type: validate-plan
                items: plan.items
                dependsOn: [plan]
              - name: plan-audit
                type: reason
                agent: thinker
                namesTests: plan-audit
                prompt: prompts/think.md
                outputs: schemas/think.json
                dependsOn: [check]
              - name: items
                forEach: check.items
                dependsOn: [plan-audit]
                steps:
                  - name: agent
                    type: create-agent
                    agent: thinker
                  - name: verify
                    type: test
                    dependsOn: [agent]
                    filterFrom: changes
              - name: other
                type: reason
                agent: thinker
                prompt: prompts/think.md
                outputs: schemas/think.json
                dependsOn: [items]
              - name: self-audit
                type: reason
                agent: thinker
                namesTests: self-audit
                prompt: prompts/think.md
                outputs: schemas/think.json
                dependsOn: [other]
              - name: gate
                type: test
                dependsOn: [self-audit]
                filterFrom: items
            """);
        static FlowStepResult Names(string item, string unit) => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output($$"""{"tests": [{"item": "{{item}}", "tests": ["{{unit}}"], "why": "it starts it"}]}"""));
        var runner = new FakeRunner()
            .On("plan", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"items": [{"name": "a"}, {"name": "b"}]}""")))
            .On("check", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"ok": true, "problems": [], "items": [{"name": "a"}, {"name": "b"}]}""")))
            .On("plan-audit", Names("b", "Starts.1"))
            .On("verify", run => FlowStepResult.Ended(passed: true, HarnessExit.Success) with { Affected = ChosenFor(run.Spelling[..8], run.Spelling[6] == '0' ? "a" : "b", [ChoseOn("wsl", "A.1")]) with { Named = run.Named } })
            .On("other", Names("a", "None.1"))
            .On("self-audit", Names("a", "Late.1"))
            .On("gate", FlowStepResult.Ended(passed: true, HarnessExit.Success) with { NamedRan = new Dictionary<string, bool?> { ["Late.1"] = true, ["Starts.1"] = false } });
        var records = new Snapshots(runner.Starts);
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: records);
        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        AssertDone(coordinator, end);
        Assert.Empty(runner.Runs.Single(run => run.Spelling == "items[0].verify").Named);
        Assert.Equal([new AffectedNamed("Starts.1", AffectedNamers.PlanAudit)], runner.Runs.Single(run => run.Spelling == "items[1].verify").Named);
        Assert.Equal(["Late.1", "Starts.1"], runner.Runs.Single(run => run.Spelling == "gate").Together!.Of("wsl").Named.Order(StringComparer.Ordinal));

        var entries = records.Affected[^1].ToDictionary(entry => entry.Key);

        Assert.Equal([new AffectedNamed("Late.1", AffectedNamers.SelfAudit)], entries["items[0]"].Missed);
        Assert.Equal([new AffectedNamed("Starts.1", AffectedNamers.PlanAudit)], entries["items[1]"].Besides);
        Assert.Equal((0, 0), (entries["items[0]"].Besides.Count, entries["items[1]"].Missed.Count));

        // Each is held at its own answer to the items it may name.
        var held = runner.Runs.Single(run => run.Spelling == "plan-audit").AnswerHolds!;

        Assert.Empty(held(Output("""{"tests": [{"item": "b", "tests": ["X"]}]}""")!));
        Assert.Equal(
            ["tests[0].item: 'c' is no work item of the run: name one exactly, of 'a', 'b'", "tests[0].tests: holds what is no test unit: each is one unit's or one test's name, exactly as a leg's runner lists it"],
            held(Output("""{"tests": [{"item": "c", "tests": [" "]}]}""")!));
        Assert.Equal(["tests: is no list of the tests named for a work item"], held(Output("{}")!));
        Assert.Null(runner.Runs.Single(run => run.Spelling == "other").AnswerHolds);
    }

    /// <summary>The run ended done; where it did not, each step that failed is said with its error.</summary>
    private static void AssertDone(FlowCoordinator coordinator, FlowSessionEnd end)
        => Assert.True(
            end.Status == FlowRunStatus.Done,
            $"{end.Status}: {end.Summary}{string.Concat(coordinator.Instances.Values.Where(step => step.State == FlowInstanceState.Failed).Select(step => $"\n{step.Id} ({step.Exit}): {step.Error}"))}");

    /// <summary>
    /// The audit of a plan that comes again, over a plan that keeps its other items, takes nothing away of what an earlier one named: an item not begun runs that too, and one built already
    /// has what is named now kept with it for the gate, for no test step of it starts again.
    /// </summary>
    [Fact]
    public async Task WhatAnEarlierAuditOfThePlanNamed_StandsBesideALaterOnes_AndABuiltItemsRunsAtTheGate()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: plan
                type: orient
              - name: check
                type: validate-plan
                items: plan.items
                dependsOn: [plan]
              - name: rounds
                dependsOn: [check]
                repeat:
                  until: audit.last
                  maxIterations: 2
                steps:
                  - name: audit
                    type: reason
                    agent: thinker
                    namesTests: plan-audit
                    prompt: prompts/think.md
                    outputs: schemas/think.json
                  - name: items
                    forEach: check.items
                    dependsOn: [audit]
                    steps:
                      - name: verify
                        type: test
                        when: audit.builds == item.name
                        filterFrom: changes
              - name: gate
                type: test
                dependsOn: [rounds]
                filterFrom: items
            """);
        var audits = 0;
        var runner = new FakeRunner()
            .On("plan", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"items": [{"name": "a"}, {"name": "b"}]}""")))
            .On("check", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"ok": true, "problems": [], "items": [{"name": "a"}, {"name": "b"}]}""")))
            .On("audit", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output(audits++ == 0
                ? """{"last": false, "builds": "a", "tests": [{"item": "b", "tests": ["First.1"], "why": "it starts it"}]}"""
                : """{"last": true, "builds": "b", "tests": [{"item": "a", "tests": ["Second.1"], "why": "it starts it"}]}""")))
            .On("verify", run => FlowStepResult.Ended(passed: true, HarnessExit.Success) with { Affected = ChosenFor(run.Spelling[..run.Spelling.LastIndexOf('.')], "x", [ChoseOn("wsl", "A.1")]) with { Named = run.Named } });
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());
        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        AssertDone(coordinator, end);

        var verified = runner.Runs.Where(run => run.Step.Name == "verify").ToList();

        Assert.Equal(2, verified.Count);
        Assert.Contains(new AffectedNamed("First.1", AffectedNamers.PlanAudit), verified[1].Named);
        Assert.Equal(["First.1", "Second.1"], runner.Runs.Single(run => run.Spelling == "gate").Together!.Of("wsl").Named.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// Units a check of a work item names are kept under the item, all else of its entry as it was: the item's next test
    /// step that chooses by its changes is handed them as named by a check, its answer joined to the first visit's, and
    /// the gate gives them every leg beside each leg's choice. A template filled in the item reads its entry as text (run.itemAffected); one filled in no work item
    /// says so, and every entry reads as text anywhere (run.affected).
    /// </summary>
    [Fact]
    public async Task UnitsACheckNamed_AreKeptUnderTheItem_RunByItsNextTestStep_AndGivenEveryLegAtTheGate()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: plan
                type: orient
              - name: items
                forEach: plan.list
                dependsOn: [plan]
                steps:
                  - name: verify
                    type: test
                    filterFrom: changes
                  - name: route
                    type: orient
                    dependsOn: [verify]
                  - name: again
                    type: test
                    dependsOn: [route]
                    filterFrom: changes
                  - name: look
                    type: test
                    dependsOn: [again]
                    exclude: ['{run.itemAffected}']
              - name: outside
                type: test
                dependsOn: [items]
                exclude: ['{run.itemAffected}', '{run.affected}']
              - name: gate
                type: test
                dependsOn: [outside]
                filterFrom: items
            """);
        var runner = new FakeRunner()
            .On("plan", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"list": ["a"]}""")))
            .On("verify", run => FlowStepResult.Ended(passed: true, HarnessExit.Success) with { Affected = ChosenFor("items[0]", "a", [ChoseOn("wsl", "A.1")]) })
            .On("route", run => FlowStepResult.Ended(passed: true, HarnessExit.Success) with { Named = [new AffectedNamed("Check.1", AffectedNamers.Review)] })
            .On("again", run => FlowStepResult.Ended(passed: true, HarnessExit.Success) with { Affected = ChosenFor("items[0]", "a", [ChoseOn("wsl", "A.2")]) });
        var records = new Snapshots(runner.Starts);
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: records);

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);

        // The check's unit joined the item's entry, the leg's choice as it was; the second visit's choice joined the first's.
        var entry = Assert.Single(records.Affected[^1]);
        Assert.Equal("items[0]: wsl A.2, A.1 (by items[0].again)", Kept(entry));
        Assert.Equal([new AffectedNamed("Check.1", AffectedNamers.Review)], entry.Named);
        Assert.Equal([new AffectedNamed("Check.1", AffectedNamers.Review)], runner.Runs.Single(run => run.Spelling == "items[0].again").Named);
        Assert.Empty(runner.Runs.Single(run => run.Spelling == "items[0].verify").Named);

        Assert.Equal(
            ["work item 'a' (items[0]): named for it: Check.1 (by review); leg 'wsl': its changes chose 2 of its 3 unit(s)"],
            runner.Runs.Single(run => run.Spelling == "items[0].look").Step.Exclude);
        Assert.Equal(
            ["this is read in no work item, so no work item's tests are said", "work item 'a' (items[0]): named for it: Check.1 (by review); leg 'wsl': its changes chose 2 of its 3 unit(s)"],
            runner.Runs.Single(run => run.Spelling == "outside").Step.Exclude);

        var gate = runner.Runs.Single(run => run.Spelling == "gate").Together!;

        Assert.Equal(["A.2", "A.1"], gate.Of("wsl").Units);
        Assert.Equal(["Check.1"], gate.Of("wsl").Named);
        Assert.Equal("work item 'a' (items[0]) kept no choice of units on the leg, so what it needs there is not known", gate.Of("native").WholeBecause);
    }

    /// <summary>
    /// Units a check names in a step of no work item are kept under that step, every leg given them at the gate: there is no
    /// item to run them in, and every test a check names runs.
    /// </summary>
    [Fact]
    public async Task UnitsACheckOfNoWorkItemNamed_AreKeptUnderItsStep_AndGivenEveryLegAtTheGate()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: route
                type: orient
              - name: gate
                type: test
                dependsOn: [route]
                filterFrom: items
            """);
        var runner = new FakeRunner()
            .On("route", run => FlowStepResult.Ended(passed: true, HarnessExit.Success) with { Named = [new AffectedNamed("Check.1", AffectedNamers.Review), new AffectedNamed("Check.1", AffectedNamers.Review)] });
        var records = new Snapshots(runner.Starts);
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: records);

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        var entry = Assert.Single(records.Affected[^1]);
        Assert.Equal(("route", null, "route"), (entry.Key, entry.Item, entry.By));
        Assert.Equal([new AffectedNamed("Check.1", AffectedNamers.Review)], entry.Named);
        Assert.Equal(["Check.1"], runner.Runs.Single(run => run.Spelling == "gate").Together!.Of("native").Named);
        Assert.Empty(runner.Runs.Single(run => run.Spelling == "gate").Together!.Of("native").Units);
    }

    /// <summary>
    /// A later visit of a work item never narrows what an earlier one chose: a leg the later visit chose on runs both
    /// visits' units at the gate, and one it did not choose on - its item's changes grew since - is owed again, so the gate
    /// runs it whole, saying so, never only what the earlier visit chose there.
    /// </summary>
    [Fact]
    public async Task ALegALaterVisitDidNotChooseOn_IsOwedAgain_AndTheGateRunsItWhole()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: plan
                type: orient
              - name: items
                forEach: plan.list
                dependsOn: [plan]
                steps:
                  - name: verify
                    type: test
                    filterFrom: changes
                  - name: again
                    type: test
                    dependsOn: [verify]
                    filterFrom: changes
              - name: gate
                type: test
                dependsOn: [items]
                filterFrom: items
            """);
        var runner = new FakeRunner()
            .On("plan", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"list": ["a"]}""")))
            .On("verify", run => FlowStepResult.Ended(passed: true, HarnessExit.Success) with { Affected = ChosenFor("items[0]", "a", [ChoseOn("native", "N.1"), ChoseOn("wsl", "W.1")]) })
            .On("again", run => FlowStepResult.Ended(passed: true, HarnessExit.Success) with { Affected = ChosenFor("items[0]", "a", [ChoseOn("native", "N.2")]) });
        var records = new Snapshots(runner.Starts);
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: records);

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);

        var gate = runner.Runs.Single(run => run.Spelling == "gate").Together!;

        Assert.Equal(["N.2", "N.1"], gate.Of("native").Units);
        Assert.Null(gate.Of("native").WholeBecause);
        Assert.Equal("work item 'a' (items[0]) owes the leg a choice for its newest changes, so what it needs there now is not known", gate.Of("wsl").WholeBecause);
    }

    /// <summary>
    /// The units a check named for a work item are read from the item's own entry - kept under the item - never from an
    /// entry a step of the item kept its filter's units in under another key, though that entry names the item too: the
    /// item's next test step that chooses by its changes is handed them, whichever entry the record holds first.
    /// </summary>
    [Fact]
    public async Task TheUnitsACheckNamed_AreReadFromTheItemsOwnEntry_NeverFromAStepsEntryOfTheItem()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: plan
                type: orient
              - name: items
                forEach: plan.list
                dependsOn: [plan]
                steps:
                  - name: first
                    type: test
                    filter: [Plan.1]
                    affected: 'a'
                  - name: route
                    type: orient
                    dependsOn: [first]
                  - name: verify
                    type: test
                    dependsOn: [route]
                    filterFrom: changes
            """);
        var runner = new FakeRunner()
            .On("plan", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"list": ["a"]}""")))
            .On("route", run => FlowStepResult.Ended(passed: true, HarnessExit.Success) with { Named = [new AffectedNamed("Check.1", AffectedNamers.Review)] });
        var records = new Snapshots(runner.Starts);
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: records);

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(["a", "items[0]"], records.Affected[^1].Select(entry => entry.Key));
        Assert.Equal(["items[0]", "items[0]"], records.Affected[^1].Select(entry => entry.Item));
        Assert.Equal([new AffectedNamed("Check.1", AffectedNamers.Review)], runner.Runs.Single(run => run.Spelling == "items[0].verify").Named);
    }

    /// <summary>
    /// Under filterFrom named, a work item's test step is given its filter alone: the units a check named for the item - an
    /// agent's names - are never joined to it, and the gate gives every leg each by name, and the key's filter as the person
    /// wrote it apart, as a filter its runner lists under and never as a name to find; a later step under the same key
    /// joins its units to the key's, never replacing them; the item's entry a check made before any step asked of its
    /// changes says it was not asked, never that its changes reach no test.
    /// </summary>
    [Fact]
    public async Task UnderFilterFromNamed_WhatACheckNamedNeverJoinsAnItemsFilter_TheGateRunsIt_AndItsEntrySaysItWasNotAsked()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: plan
                type: orient
              - name: items
                forEach: plan.list
                dependsOn: [plan]
                steps:
                  - name: first
                    type: test
                    filter: [Plan.1]
                    affected: 'a'
                  - name: route
                    type: orient
                    dependsOn: [first]
                  - name: again
                    type: test
                    dependsOn: [route]
                    filter: [Plan.2]
                    affected: 'a'
              - name: gate
                type: test
                dependsOn: [items]
                filterFrom: items
            """);
        var runner = new FakeRunner()
            .On("plan", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"list": ["a"]}""")))
            .On("route", run => FlowStepResult.Ended(passed: true, HarnessExit.Success) with { Named = [new AffectedNamed("Check.1", AffectedNamers.Review)] });
        var records = new Snapshots(runner.Starts);
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: records);

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(["Plan.1"], runner.Runs.Single(run => run.Spelling == "items[0].first").Step.Filter!.Written);
        Assert.Equal(["Plan.2"], runner.Runs.Single(run => run.Spelling == "items[0].again").Step.Filter!.Written);
        Assert.Equal(["a: Plan.1, Plan.2 (by items[0].again)", "items[0]: nothing (by items[0].route)"], records.Affected[^1].Select(Kept));
        Assert.Equal(
            "work item 'items[0]': named for it: Check.1 (by review); no test step of it has asked what its changes reach, so nothing is said of them",
            records.Affected[^1].Single(entry => entry.Key == "items[0]").Told());

        var gate = runner.Runs.Single(run => run.Spelling == "gate").Together!.Of("native");

        // The person's filter is never looked up as a name, and the check's name never given as a filter.
        Assert.Equal(["Check.1"], gate.Named);
        Assert.Equal(["Plan.1", "Plan.2"], gate.Filters);
        Assert.Equal(["Plan.1", "Plan.2"], records.Affected[^1].Single(entry => entry.Key == "a").Filters);
        Assert.Empty(records.Affected[^1].Single(entry => entry.Key == "a").Units);
        Assert.Empty(gate.Units);
        Assert.Null(gate.WholeBecause);
    }

    /// <summary>
    /// The names a test step's filter expression reads are an agent's: under filterFrom named they are handed apart from its
    /// filter, to be found in each leg's listing, never as a filter, and kept under its key as names; under both they are
    /// named for its work item, and the step is handed no filter.
    /// </summary>
    [Fact]
    public async Task AnExpressionsNames_AreHandedAsNamesNeverAsAFilter_UnderNamedAndBoth()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: plan
                type: orient
              - name: items
                forEach: plan.list
                dependsOn: [plan]
                steps:
                  - name: named
                    type: test
                    filter: 'plan.tests'
                    affected: 'a'
                  - name: both
                    type: test
                    dependsOn: [named]
                    filterFrom: both
                    filter: 'plan.tests'
            """);
        var runner = new FakeRunner().On("plan", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"list": ["a"], "tests": ["Plan.1", "Plan.2"]}""")));
        var records = new Snapshots(runner.Starts);
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: records);

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);

        var named = runner.Runs.Single(run => run.Spelling == "items[0].named");

        Assert.Null(named.Step.Filter);
        Assert.Equal(["Plan.1", "Plan.2"], named.Names);

        var kept = records.Affected[^1].Single(entry => entry.Key == "a");

        Assert.Equal(["Plan.1", "Plan.2"], kept.Units);
        Assert.Empty(kept.Filters);

        var both = runner.Runs.Single(run => run.Spelling == "items[0].both");

        Assert.Null(both.Step.Filter);
        Assert.Empty(both.Names);
        Assert.Equal([new AffectedNamed("Plan.1", AffectedNamers.Plan), new AffectedNamed("Plan.2", AffectedNamers.Plan)], both.Named);
    }

    /// <summary>
    /// run.laterFilterFrom is both where it is read past the first iteration of the nearest loop the read is in, and absent
    /// - missing, which ?? passes over - in a first iteration and outside every loop.
    /// </summary>
    [Fact]
    public async Task TheRunsLaterFilterFrom_IsBothPastALoopsFirstIteration_AndAbsentElsewhere()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: rounds
                repeat:
                  until: 'later.ok ?? false'
                  maxIterations: 3
                steps:
                  - name: first
                    type: orient
                    when: "run.laterFilterFrom ?? 'named' == 'named'"
                  - name: later
                    type: orient
                    when: "run.laterFilterFrom ?? 'named' == 'both'"
              - name: after
                type: orient
                dependsOn: [rounds]
                when: "run.laterFilterFrom ?? 'absent' == 'absent'"
            """);
        var runner = new FakeRunner().On("later", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"ok": true}""")));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(["rounds#1.first", "rounds#2.later", "after"], runner.Started);
    }

    /// <summary>
    /// How each unit a work item's test step ran came out is kept with the engine's keeper and time, as the item's entry is,
    /// and its place in the record's own order, after every result kept before it - what each run's reports said of each
    /// test, and the red tests it named that no unit of it holds, in the same place: whatever the runner answered of any of
    /// them, never a keeper, a time or a place of its own.
    /// </summary>
    [Fact]
    public async Task EachUnitsOwnResultAWorkItemsStepAnswers_IsKeptWithTheEnginesKeeperTimeAndPlace()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: plan
                type: orient
              - name: items
                forEach: plan.list
                dependsOn: [plan]
                steps:
                  - name: verify
                    type: test
                    filterFrom: changes
                  - name: reverify
                    type: test
                    dependsOn: [verify]
                    filterFrom: changes
            """);

        static FlowStepResult Answered(string unit) => FlowStepResult.Ended(passed: true, HarnessExit.Success) with
        {
            Affected = ChosenFor("items[0]", "a", [ChoseOn("native", unit)]) with
            {
                Ran = [new FlowAffectedRan("native", unit, AgainOutcomes.Passed, [], "someone.else", default) { Order = 7 }],
                Reported = [new FlowAffectedReported("native", new DssHarness.Core.Testing.LegReported([$"{unit}.Holds"])) { Order = 7 }],
                Unplaced = [new FlowAffectedUnplaced("native", [new FlowAffectedRanTest($"{unit}.Lost", null)]) { Order = 7 }],
            },
        };

        var runner = new FakeRunner()
            .On("plan", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"list": ["a"]}""")))
            .On("verify", _ => Answered("A.1"))
            .On("reverify", _ => Answered("B.1"));
        var records = new Snapshots(runner.Starts);
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: records);

        Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(TestContext.Current.CancellationToken)).Status);

        var entry = records.Affected[^1].Single(kept => kept.Key == "items[0]");

        Assert.Equal(
            [("native", (string?)"A.1", "items[0].verify", 1L), ("native", "B.1", "items[0].reverify", 2L)],
            entry.Ran.Select(ran => (ran.Leg, ran.Unit, ran.By, ran.Order)));

        // What each run's reports said, and the red tests it named that no unit of it holds, are kept in the place its results
        // hold, while a result of that run is.
        Assert.Equal([("native", "A.1.Holds", 1L), ("native", "B.1.Holds", 2L)], entry.Reported.Select(said => (said.Leg, said.Reported.Tests[0], said.Order)));
        Assert.Equal([("native", "A.1.Lost", 1L), ("native", "B.1.Lost", 2L)], entry.Unplaced.Select(unplaced => (unplaced.Leg, unplaced.Red[0].Test, unplaced.Order)));
        Assert.Equal(entry.At, entry.Ran[^1].At);
        Assert.NotEqual(default, entry.Ran[0].At);
    }

    /// <summary>
    /// How the units a work item's step was given by its filter came out joins the entry it kept them in as it started,
    /// under the key it filled - the item, its units and the engine's keeper and time kept - so the gate reads the item's own
    /// result of them; a step that kept no units under its key - its filterWhen read false, so it ran every test - keeps
    /// none there, and makes no entry of its own.
    /// </summary>
    [Fact]
    public async Task HowTheUnitsAStepWasGivenCameOut_JoinsTheEntryItKeptThemIn_AndNoneIsMadeWhereItKeptNone()
    {
        var definition = Parse("""
            name: flow
            inputs:
              - name: finalTests
                default: 'all'
            steps:
              - name: plan
                type: orient
              - name: items
                forEach: plan.list
                dependsOn: [plan]
                steps:
                  - name: given
                    type: test
                    filter: [A.1]
                    affected: 'a'
                  - name: whole
                    type: test
                    dependsOn: [given]
                    filterFrom: changes
                    filterWhen: "input.finalTests == 'affected'"
                    affected: 'b'
            """);
        static FlowAffectedTests Came(string key) => new(key, [], "someone.else", default) { Ran = [new FlowAffectedRan("native", "A.1", AgainOutcomes.Passed, [], "someone.else", default)] };

        var runner = new FakeRunner()
            .On("plan", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"list": ["a"]}""")))
            .On("given", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success) with { Affected = Came("a") })
            .On("whole", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success) with { Affected = Came("b") });
        var records = new Snapshots(runner.Starts);
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: records);

        Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(TestContext.Current.CancellationToken)).Status);

        var kept = records.Affected[^1];

        Assert.Equal(["a", "items[0]"], kept.Select(entry => entry.Key));
        // A filter a person wrote is kept as the filter it is, never as names an expression read.
        Assert.Equal(["A.1"], kept[0].Filters);
        Assert.Empty(kept[0].Units);
        Assert.Equal(((string?)"items[0]", "items[0].given"), (kept[0].Item, kept[0].By));

        var ran = Assert.Single(kept[0].Ran);

        Assert.Equal(("native", (string?)"A.1", AgainOutcomes.Passed, "items[0].given", kept[0].At), (ran.Leg, ran.Unit, ran.Came, ran.By, ran.At));
        Assert.Empty(kept[1].Ran);
    }

    /// <summary>
    /// A work item's test step whose filterWhen reads false runs every test of its legs, and the run's gate - a step that
    /// runs the run's work items together - runs every leg whole for that item, whatever its filterFrom, alone or beside an
    /// item step that kept units, saying why, never skipped as keeping no test: its entry says it was given no filter
    /// (FlowAffectedTests.Unfiltered) - under the key it fills where it keeps its filter's units, under its item where its
    /// units are its item's changes', whose runner is handed the item to keep each leg it ran under as that leg's whole
    /// choice - and each is handed the very key it was kept under (FlowStepRun.KeptUnder). Red where either keeps nothing of
    /// it.
    /// </summary>
    [Theory]
    [InlineData("named", "filter: [A.1]", false, "'k' ran every test of its legs: its filterWhen read false")]
    [InlineData("named", "filter: [A.1]", true, "'k' ran every test of its legs: its filterWhen read false")]
    [InlineData("changes", "", false, "work item 'items[0]' ran every test of its legs: its filterWhen read false")]
    [InlineData("both", "filter: [A.1]", true, "work item 'items[0]' ran every test of its legs: its filterWhen read false")]
    public async Task AWorkItemsTestStepWhoseFilterWhenReadFalse_LeavesTheGateEveryLegWholeForItsItem_WhateverItsFilterFrom(string from, string filter, bool beside, string why)
    {
        var definition = Parse($$"""
            name: flow
            steps:
              - name: plan
                type: orient
              - name: items
                forEach: plan.list
                dependsOn: [plan]
                steps:
                  - name: given
                    type: test
                    filter: [B.1]
                    affected: 'g'
                    when: '{{(beside ? "true" : "false")}}'
                  - name: verify
                    type: test
                    dependsOn: [given]
                    filterFrom: {{from}}
                    {{filter}}
                    filterWhen: 'false'
                    affected: 'k'
              - name: gate
                type: test
                dependsOn: [items]
                filterFrom: items
            """);
        var runner = new FakeRunner().On("plan", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"list": ["a"]}""")));
        var records = new Snapshots(runner.Starts);
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: records);

        Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(TestContext.Current.CancellationToken)).Status);
        Assert.Equal((FlowInstanceState.Done, (string?)null), (coordinator.Instances["gate"].State, coordinator.Instances["gate"].SkippedBecause));

        // The item's step ran every test of its legs, given no filter, and is handed the key the engine kept that under to
        // keep each leg it ran under: the one it filled, or the item where its units are its item's changes'.
        var verify = runner.Runs.Single(run => run.Spelling == "items[0].verify");

        Assert.Null(verify.Step.Filter);
        Assert.Equal(from == "named" ? "k" : "items[0]", verify.Ids.Said(verify.KeptUnder!));

        var gate = runner.Runs.Single(run => run.Spelling == "gate").Together!;

        Assert.Equal(why, gate.Of("native").WholeBecause);
        Assert.Equal(why, gate.Of("wsl").WholeBecause);
        // Its entry is kept, under its key where it keeps its filter's units, and under the item where it chooses by changes.
        var key = from == "named" ? "k" : "items[0]";
        IReadOnlyList<string> keys = beside ? ["g", key] : [key];

        Assert.Equal(keys, records.Affected[^1].Select(entry => entry.Key));
        Assert.Equal(FlowAffectedTests.FilterWhenFalse, records.Affected[^1].Single(entry => entry.Key == key).Unfiltered);
    }

    /// <summary>
    /// A step whose filterFrom is a template that fills to named, keeping its units under a key and giving no filter at all,
    /// runs every test of its legs: its entry says it gives no filter (FlowAffectedTests.NoFilter), so the gate - a step that
    /// runs the run's work items together - runs every leg whole for it, saying why, never skipped as keeping no test. Red
    /// where its entry keeps nothing of it: the gate is skipped, running fewer tests than the step ran.
    /// </summary>
    [Fact]
    public async Task AStepThatGivesNoFilterAtAll_ItsFilterFromFilledToNamed_LeavesTheGateEveryLegWholeForIt()
    {
        var definition = Parse("""
            name: flow
            inputs:
              - name: from
                default: 'named'
            steps:
              - name: verify
                type: test
                filterFrom: '{input.from}'
                affected: 'k'
              - name: gate
                type: test
                dependsOn: [verify]
                filterFrom: items
            """);
        var runner = new FakeRunner();
        var records = new Snapshots(runner.Starts);
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: records);

        Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(TestContext.Current.CancellationToken)).Status);
        Assert.Equal((FlowInstanceState.Done, (string?)null), (coordinator.Instances["gate"].State, coordinator.Instances["gate"].SkippedBecause));

        // The step ran every test of its legs, given no filter and no names.
        var verify = runner.Runs.Single(run => run.Spelling == "verify");

        Assert.Null(verify.Step.Filter);
        Assert.Empty(verify.Names);
        Assert.Null(verify.Together);

        var gate = runner.Runs.Single(run => run.Spelling == "gate").Together!;

        Assert.Equal("'k' ran every test of its legs: it gives no filter", gate.Of("native").WholeBecause);
        Assert.Equal("'k' ran every test of its legs: it gives no filter", gate.Of("wsl").WholeBecause);

        var kept = Assert.Single(records.Affected[^1]);

        Assert.Equal(("k", (string?)FlowAffectedTests.NoFilter), (kept.Key, kept.Unfiltered));
    }

    /// <summary>
    /// A step that runs what the run's work items kept (filterFrom: items) inside a work item, its filterWhen read false, runs
    /// every test of its legs and is never handed the item to keep them under: only a step whose units are its item's
    /// changes' given none is (FlowStepRun.KeptUnder), for that one owes the item a choice - another taken for the item's
    /// choice would turn it whole on every leg and empty what the item's changes reach no test of. Red where the items step
    /// is handed its item.
    /// </summary>
    [Fact]
    public async Task AnItemsStepOfAWorkItemWhoseFilterWhenReadFalse_IsNeverHandedItsItemToKeepItsLegsUnder()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: plan
                type: orient
              - name: items
                forEach: plan.list
                dependsOn: [plan]
                steps:
                  - name: verify
                    type: test
                    filterFrom: changes
                  - name: all
                    type: test
                    dependsOn: [verify]
                    filterFrom: items
                    filterWhen: 'false'
            """);
        var runner = new FakeRunner().On("plan", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"list": ["a"]}""")));
        var records = new Snapshots(runner.Starts);
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: records);

        Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(TestContext.Current.CancellationToken)).Status);

        var all = runner.Runs.Single(run => run.Spelling == "items[0].all");

        // It ran every test of its legs, given nothing and handed no item; the item's choice is its changes step's alone.
        Assert.Null(all.KeptUnder);
        Assert.Null(all.Together);
        Assert.Null(all.Step.Filter);
        Assert.Null(runner.Runs.Single(run => run.Spelling == "items[0].verify").KeptUnder);
        Assert.Equal(["items[0]: owed (by items[0].verify)"], records.Affected[^1].Select(Kept));
    }

    /// <summary>
    /// A value of run.affectedTests a use kept as its output, saying that the step that kept an entry ran every test of its
    /// legs, is read so by a later step's filter though a step its when skips took that entry out since: the run's record
    /// keeps every why it said for the run's whole life (FlowAffectedTestsFile.UnknownsSaid), so the step runs every leg
    /// whole, saying why - never refused as a why the record never said, never fewer tests than the entry's step ran. Red
    /// where the record says only what its entries say now: the step fails 12.
    /// </summary>
    [Fact]
    public async Task AKeptValueSayingAnEntryRanEveryTest_RunsEveryLegWhole_ThoughTheEntryIsTakenOutSince()
    {
        const string WhySaid = "the step that kept 'k' ran every test of its legs - its filterWhen read false - so which of them it needs is not known";
        var files = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["flow/part/part.yml"] = """
                name: part
                outputs:
                  - name: told
                    from: run.affectedTests
                steps:
                  - name: chore
                    type: orient
                """,
        };
        var (definition, problems) = WorkflowResolver.Resolve(
            Parse("""
                name: flow
                steps:
                  - name: verify
                    type: test
                    filter: [A.1]
                    filterWhen: 'false'
                    affected: 'k'
                  - name: part
                    dependsOn: [verify]
                    use: ./part/part.yml
                  - name: drop
                    type: test
                    dependsOn: [part]
                    filter: [B.1]
                    affected: 'k'
                    when: 'false'
                  - name: final
                    type: test
                    dependsOn: [drop]
                    filter: 'part.told'
                """),
            "flow",
            path => files.GetValueOrDefault(path));
        var runner = new FakeRunner();
        var records = new Snapshots(runner.Starts);
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: records);

        Assert.Empty(problems);
        Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(TestContext.Current.CancellationToken)).Status);

        // The entry is gone, and what the record said of it stands.
        Assert.Equal("its when read false", coordinator.Instances["drop"].SkippedBecause);
        Assert.Empty(records.Affected[^1]);
        Assert.Equal([WhySaid], records.UnknownsSaid[^1]);

        var final = runner.Runs.Single(run => run.Spelling == "final");

        Assert.Equal($"its filter read that {WhySaid}", final.Together!.Of("native").WholeBecause);
        Assert.Equal($"its filter read that {WhySaid}", final.Together!.Of("wsl").WholeBecause);
        Assert.Empty(final.Names);
    }

    /// <summary>
    /// An entry of the run's record of affected tests holds one owner's units - one work item's, or those of steps of no
    /// work item: a step that fills a key another owner's entry holds - another work item's, one of no work item's where it
    /// is of one, or the reverse - fails 12, naming both, its units never kept there, for joined, the gate's red proof would
    /// credit the entry's owner with them, and with their legs and run, and try the wrong item's changes. Red where the
    /// step's units join the other's entry.
    /// </summary>
    /// <param name="first">What keeps the key first: a work item's step (item), or a step of no work item (none); or a work item's step, the later one of no work item (reverse).</param>
    [Theory]
    [InlineData("item")]
    [InlineData("none")]
    [InlineData("reverse")]
    public async Task AStepFillingAKeyAnotherOwnersEntryHolds_FailsNamingBoth_ItsUnitsNeverKeptThere(string first)
    {
        var keeps = first == "none"
            ? """
                  - name: first
                    type: test
                    dependsOn: [plan]
                    filter: [A.1]
                    affected: 'shared'
                """
            : """
                  - name: first
                    forEach: plan.list
                    dependsOn: [plan]
                    steps:
                      - name: keep
                        type: test
                        filter: [A.1]
                        affected: 'shared'
                """;
        var later = first == "reverse"
            ? """
                  - name: second
                    type: test
                    dependsOn: [first]
                    filter: [B.1]
                    affected: 'shared'
                """
            : """
                  - name: second
                    forEach: plan.list
                    dependsOn: [first]
                    steps:
                      - name: again
                        type: test
                        filter: [B.1]
                        affected: 'shared'
                """;
        var definition = Parse($"""
            name: flow
            steps:
              - name: plan
                type: orient
            {keeps.TrimEnd()}
            {later.TrimEnd()}
            """);
        var runner = new FakeRunner().On("plan", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"list": ["a"]}""")));
        var records = new Snapshots(runner.Starts);
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: records);

        _ = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        var (refused, owner, kept, by) = first switch
        {
            "item" => ("second[0].again", "work item 'first[0]'", "one of work item 'second[0]'", "first[0].keep"),
            "none" => ("second[0].again", "a step of no work item", "one of work item 'second[0]'", "first"),
            _ => ("second", "work item 'first[0]'", "one of no work item", "first[0].keep"),
        };

        Assert.Equal(
            (FlowInstanceState.Failed, HarnessExit.ConfigInvalid, $"expression 'affected' of '{refused}': 'shared' fills to 'shared', under which the run's record of affected tests keeps the units of {owner}, and this step is {kept}: a key holds the units of one work item, or of steps of none, so the gate credits each item with its own alone - fill a key of its own"),
            (coordinator.Instances[refused].State, coordinator.Instances[refused].Exit, coordinator.Instances[refused].Error));
        Assert.DoesNotContain(refused, runner.Started);
        Assert.Equal([$"shared: A.1 (by {by})"], records.Affected[^1].Select(Kept));
    }

    /// <summary>
    /// The one owner of a key holds whichever step came first, and whatever joins it: a work item's step under
    /// <c>filterFrom: changes</c> whose item's own key another item's step filled fails 12, naming the step that filled it,
    /// its choice never joined to that item's units; a step whose check names units for itself, of no work item, under a key
    /// a work item's step filled fails 12, none of them kept; and in the other order each later step that fills the key fails
    /// 12 as any such step does - in a run an earlier release began, which goes on naming an item's and a step's own keys
    /// by their spellings, so a workflow can fill one (<see cref="AFilledKeySpeltAsAStepsOwn_IsNoStepsOwn_InARunThisBuildBegins"/>
    /// for a run this build begins). Red where the later one joins the other's entry.
    /// </summary>
    /// <param name="order">Which keeps the key first: another item's filter, then the item's changes (changesAfter), or the reverse (changesFirst); an item's filter, then a check of no work item naming units (namedAfter), or the reverse (namedFirst).</param>
    [Theory]
    [InlineData("changesAfter")]
    [InlineData("changesFirst")]
    [InlineData("namedAfter")]
    [InlineData("namedFirst")]
    public async Task AKeyIsOneOwnersWhicheverStepCameFirst_TheLaterOfAnotherOwnerFails12_NeverJoinedToIt(string order)
    {
        const string Filler = """
                  - name: first
                    forEach: plan.list
                    dependsOn: [plan]
                    steps:
                      - name: keep
                        type: test
                        filter: [A.1]
                        affected: 'KEY'
                """;
        var steps = order switch
        {
            "changesAfter" => Filler.Replace("KEY", "second[0]", StringComparison.Ordinal) + "\n" + """
                  - name: second
                    forEach: plan.list
                    dependsOn: [first]
                    steps:
                      - name: verify
                        type: test
                        filterFrom: changes
                """,
            "changesFirst" => """
                  - name: first
                    forEach: plan.list
                    dependsOn: [plan]
                    steps:
                      - name: verify
                        type: test
                        filterFrom: changes
                  - name: second
                    forEach: plan.list
                    dependsOn: [first]
                    steps:
                      - name: again
                        type: test
                        filter: [B.1]
                        affected: 'first[0]'
                """,
            "namedAfter" => Filler.Replace("KEY", "review", StringComparison.Ordinal) + "\n" + """
                  - name: review
                    type: orient
                    dependsOn: [first]
                """,
            _ => """
                  - name: review
                    type: orient
                    dependsOn: [plan]
                  - name: second
                    forEach: plan.list
                    dependsOn: [review]
                    steps:
                      - name: again
                        type: test
                        filter: [B.1]
                        affected: 'review'
                """,
        };
        var definition = Parse($"""
            name: flow
            steps:
              - name: plan
                type: orient
            {steps.TrimEnd()}
            """);
        var runner = new FakeRunner()
            .On("review", run => FlowStepResult.Ended(passed: true, HarnessExit.Success) with { Named = [new AffectedNamed("Check.1", AffectedNamers.Review)] });
        var records = new Snapshots(runner.Starts);
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: records, resume: PlannedByAnEarlierRelease(definition));

        _ = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        const string OneOwner = "a key holds the units of one work item, or of steps of none, so the gate credits each item with its own alone";
        var (refused, error, kept) = order switch
        {
            "changesAfter" => ("second[0].verify", $"expression 'filterFrom' of 'second[0].verify': 'changes' fills to 'changes', so this step keeps work item 'second[0]''s choice under the item itself, 'second[0]', under which the run's record of affected tests keeps the units 'first[0].keep' kept, of work item 'first[0]': {OneOwner} - 'first[0].keep' fills a key of its own", "second[0]: A.1 (by first[0].keep)"),
            "changesFirst" => ("second[0].again", $"expression 'affected' of 'second[0].again': 'first[0]' fills to 'first[0]', under which the run's record of affected tests keeps the units of work item 'first[0]', and this step is one of work item 'second[0]': {OneOwner} - fill a key of its own", "first[0]: owed (by first[0].verify)"),
            "namedAfter" => ("review", $"its check named Check.1 for this step, of no work item, kept under the step itself, 'review', under which the run's record of affected tests keeps the units 'first[0].keep' kept, of work item 'first[0]': {OneOwner} - none of them is kept, and 'first[0].keep' fills a key of its own", "review: A.1 (by first[0].keep)"),
            _ => ("second[0].again", $"expression 'affected' of 'second[0].again': 'review' fills to 'review', under which the run's record of affected tests keeps the units of a step of no work item, and this step is one of work item 'second[0]': {OneOwner} - fill a key of its own", "review: nothing (by review)"),
        };

        Assert.Equal(
            (FlowInstanceState.Failed, HarnessExit.ConfigInvalid, error),
            (coordinator.Instances[refused].State, coordinator.Instances[refused].Exit, coordinator.Instances[refused].Error));
        Assert.Equal(order == "namedAfter", runner.Started.Contains(refused));
        Assert.DoesNotContain("plan", runner.Started);
        Assert.Equal([kept], records.Affected[^1].Select(Kept));
    }

    /// <summary>
    /// The state of a run an earlier release began, whose step <c>plan</c> listed one entry and ended: a session that takes
    /// it up goes on under the spellings the run's records name its steps by (<see cref="FlowInstanceTree.OfSession"/>).
    /// </summary>
    /// <param name="definition">The run's definition, whose first step is <c>plan</c>.</param>
    private static FlowResumeState PlannedByAnEarlierRelease(WorkflowDefinition definition)
        => new(
            new FlowFile(
                2,
                "r1",
                "flow",
                FlowRunContext.DigestOf(definition),
                new Dictionary<string, string>(),
                nameof(FlowRunStatus.Paused),
                new FlowBudgetRecord(0, 0, 0),
                0,
                [new FlowStepRecord("plan", "plan", false, nameof(FlowInstanceState.Done), 1, 1, [], [], "orient", Exit: HarnessExit.Success, Output: Output("""{"list": ["a"]}"""))],
                [],
                DateTimeOffset.UnixEpoch),
            [],
            [],
            new Dictionary<string, string>(),
            [],
            []);

    /// <summary>
    /// In a run this build begins a step's own key is its instance's, which no workflow writes: a key filled with a step's
    /// spelling is a key of the filler's own, so the step of no work item whose check names units keeps them under itself,
    /// beside the units a work item's step kept under the filled key - neither refused, neither joined to the other. Red
    /// where a filled spelling is taken for the step's own key.
    /// </summary>
    [Fact]
    public async Task AFilledKeySpeltAsAStepsOwn_IsNoStepsOwn_InARunThisBuildBegins()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: plan
                type: orient
              - name: first
                forEach: plan.list
                dependsOn: [plan]
                steps:
                  - name: keep
                    type: test
                    filter: [A.1]
                    affected: 'review'
              - name: review
                type: orient
                dependsOn: [first]
            """);
        var runner = new FakeRunner()
            .On("plan", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"list": ["a"]}""")))
            .On("review", run => FlowStepResult.Ended(passed: true, HarnessExit.Success) with { Named = [new AffectedNamed("Check.1", AffectedNamers.Review)] });
        var records = new Snapshots(runner.Starts);
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: records);

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal((FlowInstanceState.Done, null), (coordinator.Instances["review"].State, coordinator.Instances["review"].Error));
        Assert.Equal(
            [("first[0].keep", 1, 0), ("review", 0, 1)],
            records.Affected[^1].Select(entry => (entry.By, entry.Filters.Count + entry.Units.Count, entry.Named.Count)).OrderBy(entry => entry.By, StringComparer.Ordinal));
    }

    /// <summary>
    /// What a test step answered of its units is never dropped unsaid: where the entry it kept them in as it started was
    /// taken out while it ran - a step of its own owner that fills the key skipped by its when - or the key holds another
    /// owner's units since, the attempt's own entry of the step's record says it is kept nowhere and why, beside its
    /// output, which keeps the shape its runner gave it, and the step ends as it answered; a work item's choice the same,
    /// where the item's own key holds another owner's since, and so where its runner found it had nothing to run and the
    /// step ends skipped. Red where the output says it in its place, or where nothing says it. The other owner's step runs
    /// in an agent's tree of its own while the item's, on the main tree, runs - two steps that run legs on one tree never
    /// run at once, and the run lets two of its processes run at once, where one is its default; the agent is made before
    /// the plan, for its making writes the main tree. Where the run keeps that step from starting all the same, the row
    /// fails at the run's own word, naming what it waits on, and never waits for a start that cannot come.
    /// </summary>
    /// <param name="how">
    /// The entry gone (gone); the key another owner's since, under a key the step filled (taken), or under its work item's
    /// own (chosen) - where its runner found nothing to run too (skipped).
    /// </param>
    [Theory]
    [InlineData("gone")]
    [InlineData("taken")]
    [InlineData("chosen")]
    [InlineData("skipped")]
    public async Task AResultKeptNowhere_IsSaidBesideTheStepsOutput_WithWhy(string how)
    {
        var chooses = how is "chosen" or "skipped";
        var key = chooses ? "items[0]" : "k";
        var verify = chooses ? "filterFrom: changes" : "filter: [A.1]\n        affected: 'k'";
        var other = how == "gone" ? string.Empty : $$"""
              - name: wait
                type: orient
                dependsOn: [plan]
              - name: other
                type: test
                in: make
                dependsOn: [wait, make]
                filter: [C.1]
                affected: '{{key}}'
            """;
        var definition = Parse($$"""
            name: flow
            maxParallelProcesses: 2
            steps:
              - name: make
                type: create-agent
                agent: worker.md
              - name: plan
                type: orient
                dependsOn: [make]
              - name: items
                forEach: plan.list
                dependsOn: [plan]
                steps:
                  - name: verify
                    type: test
                    {{verify}}
                  - name: mark
                    type: orient
                  - name: skipped
                    type: test
                    dependsOn: [mark]
                    when: 'false'
                    filter: [B.1]
                    affected: '{{key}}'
            {{other}}
            """);
        var runner = new FakeRunner()
            .On("make", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["agent"] = run.Made!.Name }))
            .On("plan", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"list": ["a"]}""")));
        var records = new Snapshots(runner.Starts);
        var held = runner.Hold("verify");
        var mark = runner.Hold("mark");
        var waiting = runner.Hold("wait");
        var skipped = records.SeenAsync(snapshot => snapshot.Steps.Any(step => step.Instance == "items[0].skipped" && step.State == FlowInstanceState.Skipped));
        var keptOut = new TaskCompletionSource<IReadOnlyList<string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var coordinator = TestAdvice.Coordinator(
            definition,
            runner,
            new RunnerFacts(),
            new JumpingClock(),
            records: records,
            leftWaiting: (instance, waitsOn) =>
            {
                // The step of no work item waits on its dependencies alone: room it waits for is a start that never comes
                // while the item's step is held, and the row ends there, at the run's own word.
                if (string.Equals(instance.Spelling, "other", StringComparison.Ordinal) && waitsOn.Any(FlowWaits.ForRoom))
                {
                    _ = keptOut.TrySetResult(waitsOn);
                }
            });
        var session = coordinator.RunAsync(TestContext.Current.CancellationToken);

        // The step keeps its units as it starts; then a step of its own item that fills the key is skipped, taking them out,
        // and - but where the entry is only gone - a step of no work item keeps its own under the key.
        await runner.StartedAsync("items[0].verify").WaitAsync(TestContext.Current.CancellationToken);
        mark.Done();
        _ = await skipped.WaitAsync(TestContext.Current.CancellationToken);

        if (how != "gone")
        {
            waiting.Done();

            if (await runner.Starts.EitherAsync("other", keptOut.Task, "'other' was never started, nor kept waiting") is null)
            {
                Assert.Fail($"'other' never starts beside 'items[0].verify': the run keeps it waiting on {string.Join(", ", await keptOut.Task.WaitAsync(TestBound.Hang, TestContext.Current.CancellationToken))}");
            }
        }

        held.End(how == "skipped"
            ? FlowStepResult.SkippedFor("its work item's changes reach no test", ChosenFor("items[0]", "a", [ChoseOn("native", "A.1")]))
            : FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"legs": 1}""")) with
            {
                Affected = how == "chosen" ? ChosenFor("items[0]", "a", [ChoseOn("native", "A.1")]) : new FlowAffectedTests("k", [], "items[0].verify", default),
            });
        _ = await coordinator.Ends(session);

        const string OneOwner = "a key holds the units of one work item, or of steps of none, so the gate credits each item with its own alone";
        var said = how switch
        {
            "gone" => "how the units it was given came out is kept nowhere: the entry it kept them in, 'k', was taken out while it ran, by a step of its own owner that its when skipped",
            "taken" => $"how the units it was given came out is kept nowhere: 'k' holds the units 'other' kept since, of a step of no work item: {OneOwner}",
            _ => $"what it chose of its work item's tests is kept nowhere: 'items[0]' holds the units 'other' kept since, of a step of no work item: {OneOwner}",
        };
        var step = records.Last!.Steps.Single(record => record.Instance == "items[0].verify");

        IReadOnlyList<string> kept = how == "gone" ? [] : [$"{key}: C.1 (by other)"];

        Assert.Equal<(FlowInstanceState, string?)>(
            how == "skipped" ? (FlowInstanceState.Skipped, null) : (FlowInstanceState.Done, """{"legs":1}"""),
            (step.State, step.Output?.ToJsonString()));
        Assert.Equal<string?>([said], step.Measure!.Attempts!.Select(attempt => attempt.KeptNowhere));
        Assert.Equal(kept, records.Affected[^1].Select(Kept));
    }

    /// <summary>
    /// An <c>affected</c> key spelled like a work item the run made one with an earlier item names that earlier item's own
    /// key: the forEach is sent back over, its new visit's item carrying on the first's, whose step keeps its units under the
    /// item's key; a step of no work item that fills the new visit's spelling, <c>items+2[0]</c>, meets that item's entry and
    /// fails 12 naming it, as two owners of one key do - never an entry of its own beside the item's, under the new
    /// visit's id, which no item's units are kept under. Red where a made item's spelling names its own instance's id
    /// (FlowCoordinator.KeyNamedBy without FlowItems.ItemOf).
    /// </summary>
    [Fact]
    public async Task AnAffectedKeySpellingAnItemOneWithAnEarlierItem_NamesTheEarlierItemsKey()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: plan
                type: orient
              - name: items
                forEach: plan.list
                dependsOn: [plan]
                steps:
                  - name: verify
                    type: test
                    filter: [A.1]
                    affected: 'items[0]'
              - name: check
                type: orient
                dependsOn: [items]
              - name: back
                type: orient
                on: {step: check, outcome: failure}
                then: plan
                maxVisits: 2
              - name: other
                type: test
                dependsOn: [check]
                filter: [C.1]
                affected: 'items+2[0]'
            """);
        var runner = new FakeRunner()
            .On("plan", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"list": ["a"]}""")))
            .On("check", (FlowStepRun run) => run.Visit == 1
                ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "red")
                : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var records = new Snapshots(runner.Starts);
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: records);

        Assert.Equal(FlowRunStatus.Failed, (await coordinator.EndsAsync(TestContext.Current.CancellationToken)).Status);

        // The new visit's item is the first's, and its step joined the item's entry; the other step was refused at its start.
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["items+2[0].verify"].State);
        var other = coordinator.Instances["other"];
        Assert.Equal(
            (FlowInstanceState.Failed, (int?)HarnessExit.ConfigInvalid, (string?)("expression 'affected' of 'other': 'items+2[0]' fills to 'items+2[0]', under which the run's record of affected tests keeps "
                + "the units of work item 'items[0]', and this step is one of no work item: a key holds the units of one work item, or of steps "
                + "of none, so the gate credits each item with its own alone - fill a key of its own")),
            (other.State, other.Exit, other.Error));
        Assert.DoesNotContain("other", runner.Started);
        Assert.Equal(["items[0]: A.1 (by items+2[0].verify)"], records.Affected[^1].Select(Kept));
    }

    /// <summary>
    /// Each attempt's answer kept nowhere is said on its own entry, and never in a later attempt's place: an attempt whose
    /// entry was taken out while it ran says so, and the retry that keeps its units again says nothing - the first's
    /// reason stands beside it, the step's output the last attempt's as its runner gave it. Red where a retry overwrites
    /// the earlier attempt's reason, or where only the step's output said it.
    /// </summary>
    [Fact]
    public async Task EachAttemptsResultKeptNowhere_IsSaidOnItsOwnEntry_NeverOverwrittenByARetry()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: plan
                type: orient
              - name: items
                forEach: plan.list
                dependsOn: [plan]
                steps:
                  - name: verify
                    type: test
                    filter: [A.1]
                    affected: 'k'
                    retries: 1
                  - name: mark
                    type: orient
                  - name: skipped
                    type: test
                    dependsOn: [mark]
                    when: 'false'
                    filter: [B.1]
                    affected: 'k'
            """);
        var runner = new FakeRunner();
        var first = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner
            .On("plan", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"list": ["a"]}""")))
            .OnAsync("verify", run => run.Attempt == 1
                ? first.Hand()
                : Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"legs": 2}""")) with { Affected = new FlowAffectedTests("k", [], "items[0].verify", default) }));
        var records = new Snapshots(runner.Starts);
        var mark = runner.Hold("mark");
        var skipped = records.SeenAsync(snapshot => snapshot.Steps.Any(step => step.Instance == "items[0].skipped" && step.State == FlowInstanceState.Skipped));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: records);
        var session = coordinator.RunAsync(TestContext.Current.CancellationToken);

        // The first attempt keeps its units as it starts, and a step of its own item that fills the key is skipped while it
        // runs, taking them out; the retry keeps them again as it starts.
        await runner.StartedAsync("items[0].verify").WaitAsync(TestContext.Current.CancellationToken);
        mark.Done();
        _ = await skipped.WaitAsync(TestContext.Current.CancellationToken);
        _ = first.TrySetResult(FlowStepResult.Ended(passed: false, HarnessExit.Incomplete, "the runner was cut off") with { Affected = new FlowAffectedTests("k", [], "items[0].verify", default) });
        _ = await coordinator.Ends(session);

        var step = records.Last!.Steps.Single(record => record.Instance == "items[0].verify");

        Assert.Equal<(FlowInstanceState, string?)>((FlowInstanceState.Done, """{"legs":2}"""), (step.State, step.Output?.ToJsonString()));
        Assert.Equal([1, 2], runner.Runs.Where(run => run.Spelling == "items[0].verify").Select(run => run.Attempt));
        Assert.Equal<string?>(
            ["how the units it was given came out is kept nowhere: the entry it kept them in, 'k', was taken out while it ran, by a step of its own owner that its when skipped", null],
            step.Measure!.Attempts!.Select(attempt => attempt.KeptNowhere));
        Assert.Equal(["k: A.1 (by items[0].verify)"], records.Affected[^1].Select(Kept));
    }

    /// <summary>
    /// What a step answered for the run's record of affected tests is kept, or said kept nowhere, whatever ends its attempt
    /// once its runner has answered - drained by a stop, past its time limit, or handed off by a pause, whose ending stands
    /// in the place of what it answered - and never dropped
    /// with its answer: its work item's choice, kept nowhere where the item's own key holds another owner's units, and the
    /// units its check named, refused under that key, each said with why on the attempt's own entry, beside the ending the
    /// engine gives it, which the refusal never takes the place of. Red where the stop's, the time limit's or the handoff's
    /// ending drops what it answered, or where the refusal ends the step 12 in the time limit's place.
    /// </summary>
    /// <param name="by">What ends the attempt: a stop's drain (stop), its time limit (timeLimit), or a pause's handoff (handoff).</param>
    [Theory]
    [InlineData("stop")]
    [InlineData("timeLimit")]
    [InlineData("handoff")]
    public async Task WhatAStepAnswered_IsKeptOrSaidKeptNowhere_WhereAStopOrItsTimeLimitEndsIt(string by)
    {
        var definition = Parse($$"""
            name: flow
            steps:
              - name: first
                type: test
                filter: [C.1]
                affected: 'items[0]'
              - name: plan
                type: orient
                dependsOn: [first]
              - name: items
                forEach: plan.list
                dependsOn: [plan]
                steps:
                  - name: review
                    {{(by == "handoff" ? "type: reason\n        agent: reviewer\n        prompt: review.md\n        outputs: review.json" : "type: orient")}}
                    timeoutMinutes: 1
                    retries: 0
            """);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new FakeRunner().On("plan", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"list": ["a"]}""")));
        var records = new Snapshots(runner.Starts);

        // The step answers only once it is stopped, or asked for its handoff, with its item's choice and a check's units.
        _ = runner.OnAsync("review", async run =>
        {
            if (by == "handoff")
            {
                _ = await runner.Starts.AskedAsync(run.Telling!.Handoff, cancel);
                return Answered();
            }

            await ((Task)new StepStarts.Gate(runner.Starts).Hand(TokenOf(runner, run.Spelling))).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

            return Answered();

            // A runner that hands off answers so: its work is not whole, and an answer that is would end the step itself.
            FlowStepResult Answered() => (by == "handoff"
                ? FlowStepResult.Ended(passed: false, HarnessExit.Incomplete, "handed off", Output("""{"legs": 1}""")) with { AnswersTheStop = true }
                : FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"legs": 1}"""))) with
            {
                Affected = ChosenFor("items[0]", "a", [ChoseOn("native", "A.1")]),
                Named = [new AffectedNamed("Check.1", AffectedNamers.Review)],
            };
        });
        var clock = new TimerClock();
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: records);
        var session = coordinator.RunAsync(cancel);

        await runner.StartedAsync("items[0].review");

        if (by == "stop")
        {
            coordinator.RequestStop();
        }
        else if (by == "handoff")
        {
            coordinator.RequestPause("command");
        }
        else
        {
            await clock.WaitingAsync().WaitAsync(TestBound.Hang, cancel);
            clock.Advance(TimeSpan.FromMinutes(1));
        }

        _ = await coordinator.Ends(session);

        const string OneOwner = "a key holds the units of one work item, or of steps of none, so the gate credits each item with its own alone";
        var review = coordinator.Instances["items[0].review"];

        Assert.Equal<(FlowInstanceState, string?)>(
            by == "timeLimit" ? (FlowInstanceState.Failed, "passed its timeoutMinutes (1)") : (FlowInstanceState.Stopped, null),
            (review.State, review.Error));
        Assert.Equal<string?>(
            [
                $"what it chose of its work item's tests is kept nowhere: 'items[0]' holds the units 'first' kept since, of a step of no work item: {OneOwner}; "
                    + $"its check named Check.1 for work item 'items[0]', kept under the item itself, 'items[0]', under which the run's record of affected tests keeps the units 'first' kept, of a step of no work item: {OneOwner} - none of them is kept, and 'first' fills a key of its own",
            ],
            review.Measure!.Attempts!.Select(attempt => attempt.KeptNowhere));
        Assert.Equal(["items[0]: C.1 (by first)"], records.Affected[^1].Select(Kept));
    }

    /// <summary>
    /// A step whose runner does not end within the drain's bound of a stop, or of its time limit's, gives no answer: what its
    /// answer would keep in the run's record of affected tests - its work item's choice - is said kept nowhere on the
    /// attempt's own entry, for its runner had not answered, beside the ending the engine gives the step; the item's entry
    /// stays owed on every leg, so the gate runs each whole for it. Red where the drain's end leaves it unsaid.
    /// </summary>
    /// <param name="by">What stops the step: a stop (stop), or its time limit (timeLimit).</param>
    [Theory]
    [InlineData("stop")]
    [InlineData("timeLimit")]
    public async Task WhatAStepsAnswerWouldKeep_IsSaidKeptNowhere_WhereItsRunnerDoesNotEndWithinTheDrainsBound(string by)
    {
        var definition = Parse($$"""
            name: flow
            steps:
              - name: plan
                type: orient
              - name: items
                forEach: plan.list
                dependsOn: [plan]
                steps:
                  - name: verify
                    type: test
                    filterFrom: changes
                    retries: 0
                    {{(by == "timeLimit" ? "timeoutMinutes: 1" : string.Empty)}}
            """);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new FakeRunner().On("plan", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"list": ["a"]}""")));
        var records = new Snapshots(runner.Starts);
        var verify = runner.Hold("verify");

        // The clock holds every wait: a stop's step has none but the drain's bound, so the bound it moves past is that one.
        var clock = new TimerClock();
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: records);
        var session = coordinator.RunAsync(cancel);

        await runner.StartedAsync("items[0].verify");

        if (by == "stop")
        {
            coordinator.RequestStop();
        }
        else
        {
            await clock.WaitingAsync().WaitAsync(TestBound.Hang, cancel);
            clock.Advance(TimeSpan.FromMinutes(1));
        }

        // Its runner was told to stop, and runs on: the drain's bound is armed, and passes.
        await clock.WaitingAsync().WaitAsync(TestBound.Hang, cancel);
        Assert.True(TokenOf(runner, "items[0].verify").IsCancellationRequested);
        clock.Advance(TimeSpan.FromSeconds(90));

        _ = await coordinator.Ends(session);
        var stopped = coordinator.Instances["items[0].verify"];

        Assert.Equal<(FlowInstanceState, string?)>(
            by == "stop"
                ? (FlowInstanceState.Stopped, "its runner did not end within 90 s of the stop")
                : (FlowInstanceState.Failed, "passed its timeoutMinutes (1), and its runner did not end within 90 s of the stop"),
            (stopped.State, stopped.Error));
        Assert.Equal<string?>(
            ["what it chose of its work item's tests is kept nowhere: its runner did not end within 90 s of the stop"],
            stopped.Measure!.Attempts!.Select(attempt => attempt.KeptNowhere));
        Assert.Equal(["items[0]: owed (by items[0].verify)"], records.Affected[^1].Select(Kept));
        verify.Done();
    }

    /// <summary>
    /// A step whose runner has answered, the loop not having read the answer yet, is left to that answer by a stop and by a
    /// pause that says all: the answer is read, what it chose of its work item's tests and the units its check named kept or
    /// said kept nowhere, with why, on the attempt's own entry, and the step ends stopped as a stop's drain ends one - never
    /// ended at once, as a retry waiting its turn is, its answer then read for a step that has ended and dropped unsaid. The
    /// runner asks for the stop or the pause as it answers, on the loop's own thread, so the wake that asks it stands in the
    /// loop's channel ahead of the answer, and the loop applies the stop before it reads the answer. Red where the stop ends
    /// the step at once.
    /// </summary>
    /// <param name="by">What ends the attempt: a stop (stop), or a pause that says all (pauseAll).</param>
    [Theory]
    [InlineData("stop")]
    [InlineData("pauseAll")]
    public async Task AnAnswerTheLoopHasNotReadYet_IsReadBeforeAStopOrAPauseThatSaysAllEndsItsStep(string by)
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: first
                type: test
                filter: [C.1]
                affected: 'items[0]'
              - name: plan
                type: orient
                dependsOn: [first]
              - name: items
                forEach: plan.list
                dependsOn: [plan]
                steps:
                  - name: review
                    type: orient
                    retries: 0
            """);
        FlowCoordinator? coordinator = null;
        var runner = new FakeRunner()
            .On("plan", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"list": ["a"]}""")))
            .On("review", _ =>
            {
                if (by == "stop")
                {
                    coordinator!.RequestStop();
                }
                else
                {
                    coordinator!.RequestPause("command", all: true);
                }

                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"legs": 1}""")) with
                {
                    Affected = ChosenFor("items[0]", "a", [ChoseOn("native", "A.1")]),
                    Named = [new AffectedNamed("Check.1", AffectedNamers.Review)],
                };
            });
        var records = new Snapshots(runner.Starts);
        coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: records);

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        const string OneOwner = "a key holds the units of one work item, or of steps of none, so the gate credits each item with its own alone";
        var review = coordinator.Instances["items[0].review"];

        Assert.Equal(by == "stop" ? FlowRunStatus.Stopped : FlowRunStatus.Paused, end.Status);
        Assert.Equal<(FlowInstanceState, string?)>((FlowInstanceState.Stopped, null), (review.State, review.Error));
        Assert.Equal<string?>(
            [
                $"what it chose of its work item's tests is kept nowhere: 'items[0]' holds the units 'first' kept since, of a step of no work item: {OneOwner}; "
                    + $"its check named Check.1 for work item 'items[0]', kept under the item itself, 'items[0]', under which the run's record of affected tests keeps the units 'first' kept, of a step of no work item: {OneOwner} - none of them is kept, and 'first' fills a key of its own",
            ],
            review.Measure!.Attempts!.Select(attempt => attempt.KeptNowhere));
        Assert.Equal(["items[0]: C.1 (by first)"], records.Affected[^1].Select(Kept));
    }

    /// <summary>
    /// A step whose runner has answered, the loop not having read the answer yet, is left to that answer by its time limit:
    /// the limit that passed as it answered is read first, and the step ends as it answered - done, what it chose of its
    /// work item's tests kept - never marked past its limit, its answer then ending it incomplete. The runner moves the
    /// clock past the limit as it answers, on the loop's own thread, and waits for the one timer that fired: the limit's
    /// own callback tells the loop (<see cref="ArmedTimeLimit"/>), so its message stands in the loop's channel ahead of the
    /// answer by the clock alone, whatever thread runs what. Red where the time limit stops a step whose runner has answered.
    /// </summary>
    [Fact]
    public async Task AnAnswerTheLoopHasNotReadYet_IsReadBeforeTheTimeLimitThatPassedAsItAnswered()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: plan
                type: orient
              - name: items
                forEach: plan.list
                dependsOn: [plan]
                steps:
                  - name: verify
                    type: test
                    filterFrom: changes
                    retries: 0
                    timeoutMinutes: 1
            """);
        var cancel = TestContext.Current.CancellationToken;

        // The clock holds every wait: the step's time limit, armed before its runner is asked, is the one its runner moves
        // past as it answers.
        var clock = new TimerClock();
        var runner = new FakeRunner()
            .On("plan", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"list": ["a"]}""")))
            .On("verify", _ =>
            {
                clock.AdvanceAsync(TimeSpan.FromMinutes(1)).Wait(cancel);

                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"legs": 1}""")) with
                {
                    Affected = ChosenFor("items[0]", "a", [ChoseOn("native", "A.1")]),
                };
            });
        var records = new Snapshots(runner.Starts);
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: records);

        var end = await coordinator.EndsAsync(cancel);
        var verify = coordinator.Instances["items[0].verify"];

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal<(FlowInstanceState, string?, bool)>((FlowInstanceState.Done, null, false), (verify.State, verify.Error, verify.PastTimeLimit));
        Assert.Equal<string?>([null], verify.Measure!.Attempts!.Select(attempt => attempt.KeptNowhere));
        Assert.Equal(["items[0]: native A.1 (by items[0].verify)"], records.Affected[^1].Select(Kept));
    }

    /// <summary>
    /// A step its when skips takes out only an entry of its own owner under its key: a work item's step skipped never takes
    /// out the entry a step of no work item kept there, which it never kept its units in - the gate still runs what that
    /// step kept. Red where the skip takes it out.
    /// </summary>
    [Fact]
    public async Task AWorkItemsStepItsWhenSkips_NeverTakesOutTheEntryAnotherOwnerKeptUnderItsKey()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: first
                type: test
                filter: [A.1]
                affected: 'shared'
              - name: plan
                type: orient
                dependsOn: [first]
              - name: items
                forEach: plan.list
                dependsOn: [plan]
                steps:
                  - name: drop
                    type: test
                    filter: [B.1]
                    affected: 'shared'
                    when: 'false'
            """);
        var runner = new FakeRunner().On("plan", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"list": ["a"]}""")));
        var records = new Snapshots(runner.Starts);
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: records);

        Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(TestContext.Current.CancellationToken)).Status);
        Assert.Equal("its when read false", coordinator.Instances["items[0].drop"].SkippedBecause);
        Assert.Equal(["shared: A.1 (by first)"], records.Affected[^1].Select(Kept));
    }

    /// <summary>
    /// How a step's filter's units came out never joins an entry another owner keeps under its key now: where a step its
    /// when skipped took the step's entry out while it ran and a work item's step kept that key since, the step's result is
    /// kept nowhere, never credited to that item. The step runs in an agent's tree of its own, so the item's step, on the
    /// main tree, runs while it does - the run lets two of its processes run at once, where one is its default; the agent
    /// is made before the plan reads the main tree, for its making writes that tree and would wait for the plan, which
    /// waits for the step to start. Red where it joins the item's entry.
    /// </summary>
    [Fact]
    public async Task AStepsResult_NeverJoinsAnEntryAnotherOwnerKeptUnderItsKeySinceItStarted()
    {
        var definition = Parse("""
            name: flow
            maxParallelProcesses: 2
            steps:
              - name: make
                type: create-agent
                agent: worker.md
              - name: plan
                type: orient
                dependsOn: [make]
              - name: first
                type: test
                in: make
                dependsOn: [make]
                filter: [A.1]
                affected: 'shared'
              - name: drop
                type: test
                dependsOn: [plan]
                filter: [C.1]
                affected: 'shared'
                when: 'false'
              - name: items
                forEach: plan.list
                dependsOn: [drop]
                steps:
                  - name: again
                    type: test
                    filter: [B.1]
                    affected: 'shared'
            """);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new FakeRunner()
            .On("make", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["agent"] = run.Made!.Name }));
        var records = new Snapshots(runner.Starts);
        runner
            .OnAsync("plan", async _ =>
            {
                // The step of no work item keeps the key before the skip takes it out.
                await runner.StartedAsync("first");
                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"list": ["a"]}"""));
            })
            .OnAsync("first", async _ =>
            {
                // It ends once the work item's step kept the key anew.
                await runner.StartedAsync("items[0].again");
                return FlowStepResult.Ended(passed: true, HarnessExit.Success) with
                {
                    Affected = new FlowAffectedTests("shared", [], "first", default) { Ran = [new FlowAffectedRan("native", "A.1", AgainOutcomes.Passed, [], "first", default)] },
                };
            });
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: records);
        var end = await coordinator.EndsAsync(cancel);

        // Its summary beside it, so a run that did not end done says why.
        Assert.True(end.Status == FlowRunStatus.Done, $"{end.Status}: {end.Summary}");

        var kept = Assert.Single(records.Affected[^1]);

        Assert.Equal(("shared", (string?)"items[0]", "items[0].again"), (kept.Key, kept.Item, kept.By));
        Assert.Empty(kept.Ran);
    }
}
