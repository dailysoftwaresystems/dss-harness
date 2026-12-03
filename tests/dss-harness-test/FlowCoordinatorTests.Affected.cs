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
    /// kept on it; and one no item chose on runs whole, saying so of each.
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
        Assert.Equal(["A.1", "B.2", "Named.1"], gate.Together.Of("wsl").Units);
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
}
