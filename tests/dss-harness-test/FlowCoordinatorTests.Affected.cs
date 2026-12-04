using System.Collections.Concurrent;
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
    private static AffectedLeg WholeLeg(string leg, string why) => new(leg, 3, [], [], Whole: true, []) { WholeBecause = why };

    private static AffectedLeg ChoseOn(string leg, params string[] units)
        => new(leg, 3, [.. units.Select(unit => new AffectedUnit(unit, AffectedSources.Changes, [], [], []))], [], Whole: false, []);

    /// <summary>What a work item's test step answers it chose, under its item; its keeper and time are the engine's.</summary>
    private static FlowAffectedTests ChosenFor(string item, string name, IReadOnlyList<AffectedLeg>? legs)
        => new(item, [], $"{item}.verify", default) { Item = item, Name = name, Legs = legs };

    /// <summary>An entry of the run's record of affected tests as a test reads it: its key, what it keeps, and who kept it.</summary>
    private static string Kept(FlowAffectedTests entry)
        => $"{entry.Key}: "
            + (entry.Legs is { } legs
                ? legs.Count == 0 ? "owed" : string.Join("; ", legs.Select(leg => leg.Whole ? $"{leg.Leg} whole" : $"{leg.Leg} {string.Join(", ", leg.Names)}"))
                : entry.Units.Count == 0 ? "nothing" : string.Join(", ", entry.Units))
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
        var records = new Snapshots();
        var owedAtStart = new ConcurrentDictionary<string, string>(StringComparer.Ordinal);
        var runner = new FakeRunner()
            .On("plan", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"list": ["a", "b"]}""")))
            .On("verify", run =>
            {
                var item = run.Instance[..^".verify".Length];
                owedAtStart[item] = Kept(records.Affected[^1].Single(entry => entry.Key == item));

                return FlowStepResult.Ended(passed: true, HarnessExit.Success) with
                {
                    Affected = item == "items[0]"
                        ? ChosenFor(item, "a", [WholeLeg("native", "the run graphs no codebase"), ChoseOn("wsl", "A.1")])
                        : ChosenFor(item, "b", [ChoseOn("native", "B.1"), ChoseOn("wsl", "B.2")]),
                };
            });
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: records);

        var end = await coordinator.RunAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(
            ["items[0]: owed (by items[0].verify)", "items[1]: owed (by items[1].verify)"],
            owedAtStart.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => pair.Value));

        var verify = runner.Runs.Single(run => run.Instance == "items[0].verify");

        Assert.Equal(WorkflowStep.FilterFromChanges, verify.Step.FilterFrom);
        Assert.Null(verify.Step.Filter);
        Assert.Empty(verify.Named);
        Assert.Null(verify.Together);
        Assert.Equal(
            ["items[0]: native whole; wsl A.1 (by items[0].verify)", "items[1]: native B.1; wsl B.2 (by items[1].verify)", "kept: Named.1 (by named)"],
            records.Affected[^1].Select(Kept));
        Assert.Equal(["a", "b"], records.Affected[^1].Take(2).Select(entry => entry.Name));

        var gate = runner.Runs.Single(run => run.Instance == "gate");

        Assert.Equal(WorkflowStep.FilterFromItems, gate.Step.FilterFrom);
        Assert.Null(gate.Step.Filter);
        Assert.Equal("work item 'a' (items[0]) ran it whole: the run graphs no codebase", gate.Together!.Of("native").WholeBecause);
        Assert.Null(gate.Together.Of("wsl").WholeBecause);
        Assert.Equal(["A.1", "B.2"], gate.Together.Of("wsl").Units);
        Assert.Equal(["Named.1"], gate.Together.Of("wsl").Named);
        Assert.Equal(
            "work item 'a' (items[0]) kept no choice of units on it, so what it needs there is not known; "
                + "work item 'b' (items[1]) kept no choice of units on it, so what it needs there is not known",
            gate.Together.Of("arm").WholeBecause);
    }

    /// <summary>
    /// A work item's test step whose runner answers no choice - as one that ends before it answers, past its time limit,
    /// leaves it - leaves its item owed on every leg, so the gate runs each leg whole for it; the units its filter names
    /// under both are handed it as named for the item, never as a filter; and a later test step of the item its when skips
    /// takes nothing of what the item kept out, for no skip undoes a change the item made.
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
        var records = new Snapshots();
        var runner = new FakeRunner().On("plan", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"list": ["a"]}""")));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: records);

        var end = await coordinator.RunAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(["plan", "items[0].verify", "gate"], runner.Started);
        Assert.Equal(FlowInstanceState.Skipped, coordinator.Instances["items[0].again"].State);

        var verify = runner.Runs.Single(run => run.Instance == "items[0].verify");

        Assert.Null(verify.Step.Filter);
        Assert.Equal([new AffectedNamed("Plan.1", AffectedNamers.Plan)], verify.Named);
        Assert.Equal(["items[0]: owed (by items[0].verify)"], records.Affected[^1].Select(Kept));
        Assert.Equal(
            "work item 'items[0]' kept no choice of units on it, so what it needs there is not known",
            runner.Runs.Single(run => run.Instance == "gate").Together!.Of("native").WholeBecause);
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
        var records = new Snapshots();
        var runner = new FakeRunner()
            .On("plan", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"list": ["a"]}""")))
            .On("verify", run => FlowStepResult.SkippedFor("its work item's changes reach no test: a change of its notes alone", ChosenFor("items[0]", "a", legs: null)));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: records);

        var end = await coordinator.RunAsync(TestContext.Current.CancellationToken);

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
        var records = new Snapshots();
        var runner = new FakeRunner()
            .On("plan", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"list": ["a"]}""")))
            .On("verify", run => FlowStepResult.Ended(passed: true, HarnessExit.Success) with { Affected = ChosenFor("items[0]", "a", [ChoseOn("wsl", "A.1")]) })
            .On("route", run => FlowStepResult.Ended(passed: true, HarnessExit.Success) with { Named = [new AffectedNamed("Check.1", AffectedNamers.Check)] })
            .On("again", run => FlowStepResult.Ended(passed: true, HarnessExit.Success) with { Affected = ChosenFor("items[0]", "a", [ChoseOn("wsl", "A.2")]) });
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: records);

        var end = await coordinator.RunAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);

        // The check's unit joined the item's entry, the leg's choice as it was; the second visit's choice joined the first's.
        var entry = Assert.Single(records.Affected[^1]);
        Assert.Equal("items[0]: wsl A.2, A.1 (by items[0].again)", Kept(entry));
        Assert.Equal([new AffectedNamed("Check.1", AffectedNamers.Check)], entry.Named);
        Assert.Equal([new AffectedNamed("Check.1", AffectedNamers.Check)], runner.Runs.Single(run => run.Instance == "items[0].again").Named);
        Assert.Empty(runner.Runs.Single(run => run.Instance == "items[0].verify").Named);

        Assert.Equal(
            ["work item 'a' (items[0]): named for it: Check.1 (by check); leg 'wsl': its changes chose 2 of its 3 unit(s)"],
            runner.Runs.Single(run => run.Instance == "items[0].look").Step.Exclude);
        Assert.Equal(
            ["this is read in no work item, so no work item's tests are said", "work item 'a' (items[0]): named for it: Check.1 (by check); leg 'wsl': its changes chose 2 of its 3 unit(s)"],
            runner.Runs.Single(run => run.Instance == "outside").Step.Exclude);

        var gate = runner.Runs.Single(run => run.Instance == "gate").Together!;

        Assert.Equal(["A.2", "A.1"], gate.Of("wsl").Units);
        Assert.Equal(["Check.1"], gate.Of("wsl").Named);
        Assert.Equal("work item 'a' (items[0]) kept no choice of units on it, so what it needs there is not known", gate.Of("native").WholeBecause);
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
        var records = new Snapshots();
        var runner = new FakeRunner()
            .On("route", run => FlowStepResult.Ended(passed: true, HarnessExit.Success) with { Named = [new AffectedNamed("Check.1", AffectedNamers.Check), new AffectedNamed("Check.1", AffectedNamers.Check)] });
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: records);

        var end = await coordinator.RunAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        var entry = Assert.Single(records.Affected[^1]);
        Assert.Equal(("route", null, "route"), (entry.Key, entry.Item, entry.By));
        Assert.Equal([new AffectedNamed("Check.1", AffectedNamers.Check)], entry.Named);
        Assert.Equal(["Check.1"], runner.Runs.Single(run => run.Instance == "gate").Together!.Of("native").Named);
        Assert.Empty(runner.Runs.Single(run => run.Instance == "gate").Together!.Of("native").Units);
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
        var records = new Snapshots();
        var runner = new FakeRunner()
            .On("plan", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"list": ["a"]}""")))
            .On("verify", run => FlowStepResult.Ended(passed: true, HarnessExit.Success) with { Affected = ChosenFor("items[0]", "a", [ChoseOn("native", "N.1"), ChoseOn("wsl", "W.1")]) })
            .On("again", run => FlowStepResult.Ended(passed: true, HarnessExit.Success) with { Affected = ChosenFor("items[0]", "a", [ChoseOn("native", "N.2")]) });
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: records);

        var end = await coordinator.RunAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);

        var gate = runner.Runs.Single(run => run.Instance == "gate").Together!;

        Assert.Equal(["N.2", "N.1"], gate.Of("native").Units);
        Assert.Null(gate.Of("native").WholeBecause);
        Assert.Equal("work item 'a' (items[0]) owes it a choice for its newest changes, so what it needs there now is not known", gate.Of("wsl").WholeBecause);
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
        var records = new Snapshots();
        var runner = new FakeRunner()
            .On("plan", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"list": ["a"]}""")))
            .On("route", run => FlowStepResult.Ended(passed: true, HarnessExit.Success) with { Named = [new AffectedNamed("Check.1", AffectedNamers.Check)] });
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: records);

        var end = await coordinator.RunAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(["a", "items[0]"], records.Affected[^1].Select(entry => entry.Key));
        Assert.Equal(["items[0]", "items[0]"], records.Affected[^1].Select(entry => entry.Item));
        Assert.Equal([new AffectedNamed("Check.1", AffectedNamers.Check)], runner.Runs.Single(run => run.Instance == "items[0].verify").Named);
    }

    /// <summary>
    /// Under filterFrom named, a work item's test step runs the units a check named for the item beside its filter's, and
    /// a later step under the same key joins its units to the key's, never replacing them, so the gate gives every leg
    /// each; the item's entry a check made before any step asked of its changes says it was not asked, never that its
    /// changes reach no test.
    /// </summary>
    [Fact]
    public async Task UnderFilterFromNamed_AnItemsTestStepRunsWhatACheckNamed_AndItsEntrySaysItWasNotAsked()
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
        var records = new Snapshots();
        var runner = new FakeRunner()
            .On("plan", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"list": ["a"]}""")))
            .On("route", run => FlowStepResult.Ended(passed: true, HarnessExit.Success) with { Named = [new AffectedNamed("Check.1", AffectedNamers.Check)] });
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: records);

        var end = await coordinator.RunAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(["Plan.1"], runner.Runs.Single(run => run.Instance == "items[0].first").Step.Filter!.Written);
        Assert.Equal(["Plan.2", "Check.1"], runner.Runs.Single(run => run.Instance == "items[0].again").Step.Filter!.Written);
        Assert.Equal(["a: Plan.1, Plan.2 (by items[0].again)", "items[0]: nothing (by items[0].route)"], records.Affected[^1].Select(Kept));
        Assert.Equal(
            "work item 'items[0]': named for it: Check.1 (by check); no test step of it has asked what its changes reach, so nothing is said of them",
            records.Affected[^1].Single(entry => entry.Key == "items[0]").Told());

        var gate = runner.Runs.Single(run => run.Instance == "gate").Together!.Of("native");

        Assert.Equal(["Plan.1", "Plan.2", "Check.1"], gate.Named);
        Assert.Empty(gate.Units);
        Assert.Null(gate.WholeBecause);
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

        var end = await coordinator.RunAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(["rounds#1.first", "rounds#2.later", "after"], runner.Started);
    }

    /// <summary>
    /// How each unit a work item's test step ran came out is kept with the engine's keeper and time, as the item's entry is,
    /// and its place in the record's own order, after every result kept before it: whatever the runner answered of any of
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
        var records = new Snapshots();

        static FlowStepResult Answered(string unit) => FlowStepResult.Ended(passed: true, HarnessExit.Success) with
        {
            Affected = ChosenFor("items[0]", "a", [ChoseOn("native", unit)]) with
            {
                Ran = [new FlowAffectedRan("native", unit, AgainOutcomes.Passed, [], "someone.else", default) { Order = 7 }],
            },
        };

        var runner = new FakeRunner()
            .On("plan", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"list": ["a"]}""")))
            .On("verify", _ => Answered("A.1"))
            .On("reverify", _ => Answered("B.1"));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: records);

        Assert.Equal(FlowRunStatus.Done, (await coordinator.RunAsync(TestContext.Current.CancellationToken)).Status);

        var entry = records.Affected[^1].Single(kept => kept.Key == "items[0]");

        Assert.Equal(
            [("native", (string?)"A.1", "items[0].verify", 1L), ("native", "B.1", "items[0].reverify", 2L)],
            entry.Ran.Select(ran => (ran.Leg, ran.Unit, ran.By, ran.Order)));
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

        var records = new Snapshots();
        var runner = new FakeRunner()
            .On("plan", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"list": ["a"]}""")))
            .On("given", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success) with { Affected = Came("a") })
            .On("whole", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success) with { Affected = Came("b") });
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: records);

        Assert.Equal(FlowRunStatus.Done, (await coordinator.RunAsync(TestContext.Current.CancellationToken)).Status);

        var kept = records.Affected[^1];

        Assert.Equal(["a", "items[0]"], kept.Select(entry => entry.Key));
        Assert.Equal(["A.1"], kept[0].Units);
        Assert.Equal(((string?)"items[0]", "items[0].given"), (kept[0].Item, kept[0].By));

        var ran = Assert.Single(kept[0].Ran);

        Assert.Equal(("native", (string?)"A.1", AgainOutcomes.Passed, "items[0].given", kept[0].At), (ran.Leg, ran.Unit, ran.Came, ran.By, ran.At));
        Assert.Empty(kept[1].Ran);
    }
}
