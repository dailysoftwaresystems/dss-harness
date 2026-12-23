using System.Text.Json.Nodes;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// What the engine hands each step's runner of the run's own steps (<see cref="FlowRunHeld"/>): the same as the run's record
/// of them says, so no step reads that record; one reading, which nothing told later changes; and found by what it is asked
/// for by, however long the run.
/// </summary>
public sealed class FlowRunHeldTests
{
    private static readonly DateTimeOffset At = DateTimeOffset.UnixEpoch;

    /// <summary>A run that makes its graph, and of each item an agent, work in it and a test of it.</summary>
    private static readonly WorkflowDefinition Definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
        name: flow
        steps:
          - name: plan
            type: orient
          - name: codebase
            type: graphify-codebase
            dependsOn: [plan]
          - name: items
            dependsOn: [codebase]
            forEach: plan.items
            steps:
              - name: make
                type: create-agent
                agent: builder
              - name: verify
                type: test
                in: make
                dependsOn: [make]
                filter: [RateTests]
                affected: 'kept'
                onFailure: continue
              - name: review
                type: build
                in: make
                dependsOn: [verify]
              - name: close
                type: delete-agent
                of: make
                dependsOn: [review]
          - name: check
            type: build
            dependsOn: [items]
          - name: back
            type: orient
            on: {step: check, outcome: failure}
            then: plan
            maxVisits: 2
        """);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// What each step of a run is handed says of every work item, agent, declared step and red leg what the run's record of
    /// its steps says then, and of every entry of its affected tests what that record says - of items in two visits of their
    /// group, a test that failed and then passed, a graph made twice, and units a test step kept under its item's key. Red
    /// where the engine tells what it hands of fewer steps than its records, or before another change of them, or hands no
    /// entry it keeps, or keeps one it does not hand.
    /// </summary>
    [Fact]
    public async Task WhatEachStepIsHanded_IsWhatTheRunsRecordOfItsStepsSays()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var (asked, reds) = (new List<string>(), 0);

        var runner = new Runner(run =>
        {
            // What the run holds when a step is asked is what it wrote as it started that step, or later: read between two
            // readings that are one, it is what both say.
            var flow = harness.OrchestrationStore.ReadFlow(layout)!;
            var affected = harness.OrchestrationStore.ReadAffectedTests(layout, FlowItems.Of(flow))?.Entries;
            asked.Add($"{run.Spelling}: {Said(run.Held, flow)}");
            Assert.Equal(Said(FlowRunHeld.Of(flow, Definition, affected), flow), Said(run.Held, flow));

            return run.Step.Name switch
            {
                "plan" => Ended(new JsonObject { ["items"] = new JsonArray(new JsonObject { ["name"] = "one" }) }),
                "verify" when reds == 0 => FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "red", output: RedOf($"leg{++reds}")),
                "check" when run.Visit == 1 => FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "red"),
                _ => Ended(null),
            };
        });

        using (var records = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", Definition)))
        {
            var end = await TestAdvice.Coordinator(Definition, runner, new RunnerFacts(), new JumpingClock(), records: records).RunAsync(Token);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        }

        Assert.Contains(asked, said => said.StartsWith("check: ", StringComparison.Ordinal) && said.Contains("graphed", StringComparison.Ordinal));
        Assert.Contains(asked, said => said.StartsWith("items+2[0].review: ", StringComparison.Ordinal) && said.Contains("owned by items[0]", StringComparison.Ordinal));
        Assert.Contains(asked, said => said.StartsWith("items[0].review: ", StringComparison.Ordinal) && said.Contains("red leg1", StringComparison.Ordinal));

        // The verify step kept its filter's units under the item's key as it started, so every step after it is handed them.
        Assert.Contains(asked, said => said.StartsWith("items[0].review: ", StringComparison.Ordinal) && said.Contains(", keeps kept, newest ", StringComparison.Ordinal));
        Assert.DoesNotContain(asked, said => said.StartsWith("items[0].make: ", StringComparison.Ordinal) && said.Contains("keeps kept", StringComparison.Ordinal));
    }

    /// <summary>
    /// A run taken up again hands its steps every entry of its affected tests its record keeps, before any step of the new
    /// session keeps one: the review the session before failed after its item's test kept units handed its failure to the
    /// forEach, whose stop ended the run, so the session that takes the run up goes on in that visit where it stood - the
    /// review first, handed them - and runs only what was not done: the review, the close after it and the check after
    /// the forEach, never the make or the test that finished (counted by the steps the session starts). Red where the
    /// resume restores the entries without telling what the engine hands, and where it opens the forEach again whole.
    /// </summary>
    [Fact]
    public async Task ARunTakenUpAgain_HandsItsStepsTheEntriesItsRecordKeeps()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var (asked, resumed) = (new List<string>(), false);

        var runner = new Runner(run =>
        {
            var flow = harness.OrchestrationStore.ReadFlow(layout)!;
            var affected = harness.OrchestrationStore.ReadAffectedTests(layout, FlowItems.Of(flow))?.Entries;

            if (resumed)
            {
                asked.Add($"{run.Spelling}: {Said(run.Held, flow)}");
                Assert.Equal(Said(FlowRunHeld.Of(flow, Definition, affected), flow), Said(run.Held, flow));
            }

            return run.Step.Name switch
            {
                "plan" => Ended(new JsonObject { ["items"] = new JsonArray(new JsonObject { ["name"] = "one" }) }),
                "review" when !resumed => FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "red"),
                _ => Ended(null),
            };
        });

        using (var records = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", Definition)))
        {
            var end = await TestAdvice.Coordinator(Definition, runner, new RunnerFacts(), new JumpingClock(), records: records).RunAsync(Token);
            Assert.True(FlowRunStatus.Failed == end.Status, end.Summary);
        }

        resumed = true;

        using (var records = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", Definition)))
        {
            var resume = new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(Definition, harness.OrchestrationStore.ReadDefinition(layout)!);
            var end = await TestAdvice.Coordinator(Definition, runner, new RunnerFacts(), new JumpingClock(), records: records, resume: resume).RunAsync(Token);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        }

        // The new session runs only the steps not done, the review first, and no step of the session has kept a unit by then.
        Assert.Equal(["items[0].review", "items[0].close", "check"], asked.Select(said => said[..said.IndexOf(": ", StringComparison.Ordinal)]));
        Assert.Contains(", keeps kept, newest ", asked[0], StringComparison.Ordinal);
    }

    /// <summary>
    /// The newest visit of a step is asked for in one scope of the run: never another item's, whichever ended last; the one
    /// that ended last there, one that has not ended only where none did, and the last the run made of two that ended at
    /// once; never one that has not begun, nor one the run took back.
    /// </summary>
    [Fact]
    public void TheNewestVisitOfAStep_IsThatOfItsOwnScope_WhichEndedLast()
    {
        var held = new FlowRunHeld(SpeltRun.ItemsOf(null, OrchestrationKit.Spelt));
        var verify = Definition.PlaceOf("items.verify");

        held.Say([], [Step("items[0].verify", "items.verify", FlowInstanceState.Running, agent: "a1"), Step("items[1].verify", "items.verify", FlowInstanceState.Done, 9, "a2"), Step("items[2].verify", "items.verify", FlowInstanceState.NotStarted)]);

        Assert.Equal(("items[0].verify", "a1"), held.Now().NewestBegun(verify, "items[0]"));
        Assert.Equal(("items[1].verify", "a2"), held.Now().NewestBegun(verify, "items[1]"));
        Assert.Null(held.Now().NewestBegun(verify, "items[2]"));
        Assert.Null(held.Now().NewestBegun(verify, string.Empty));

        held.Say([], [Step("items[0].verify+2", "items.verify", FlowInstanceState.Done, 3, "a3"), Step("items[0].verify+3", "items.verify", FlowInstanceState.Done, 3, "a4"), Step("items[0].verify+4", "items.verify", FlowInstanceState.Running, agent: "a5")]);
        Assert.Equal(("items[0].verify+3", "a4"), held.Now().NewestBegun(verify, "items[0]"));

        held.Say([], [Step("items[0].verify", "items.verify", FlowInstanceState.Failed, 4, "a1")]);
        Assert.Equal(("items[0].verify", "a1"), held.Now().NewestBegun(verify, "items[0]"));

        held.Say(["items[0].verify", "items[0].verify+3"], []);
        Assert.Equal(("items[0].verify+2", "a3"), held.Now().NewestBegun(verify, "items[0]"));
    }

    /// <summary>
    /// When a visit ended is read to the whole second the run's records keep, so what a runner is handed and what a reader
    /// of the records reads put the visits of a step in one order: of two that ended within one second the one the run made
    /// last is the newer, whichever ended later inside that second. Red where the engine reads finer than its records - a
    /// retry that ended within the second of the visit it retried is then the newer or the older by a time no record keeps,
    /// and a reader takes another visit than the engine handed - and where the one made first is taken.
    /// </summary>
    [Fact]
    public void TheNewestVisitOfAStep_IsReadToTheSecondItsRecordsKeep_TheOneMadeLastOfTwoThatEndedInOne()
    {
        var verify = Definition.PlaceOf("items.verify");
        var held = new FlowRunHeld(SpeltRun.ItemsOf(null, OrchestrationKit.Spelt));

        held.Say(
            [],
            [
                Step("items[0].verify", "items.verify", FlowInstanceState.Failed, agent: "a1") with { FinishedAt = At.AddMilliseconds(900) },
                Step("items[0].verify+2", "items.verify", FlowInstanceState.Done, agent: "a2") with { FinishedAt = At.AddMilliseconds(100) },
                Step("items[1].verify", "items.verify", FlowInstanceState.Failed, agent: "a3") with { FinishedAt = At.AddMilliseconds(100) },
                Step("items[1].verify+2", "items.verify", FlowInstanceState.Done, agent: "a4") with { FinishedAt = At.AddMilliseconds(900) },
            ]);

        Assert.Equal(("items[0].verify+2", "a2"), held.Now().NewestBegun(verify, "items[0]"));
        Assert.Equal(("items[1].verify+2", "a4"), held.Now().NewestBegun(verify, "items[1]"));
    }

    /// <summary>
    /// The red legs an agent left are those of its newest step that ran legs and was red: never another agent's, one a model
    /// answered, one that has not ended, or an older one's beside them; and the run has made its graph while one of the
    /// steps that make it stands done.
    /// </summary>
    [Fact]
    public void TheNewestRedLegs_AndWhetherTheRunHasItsGraph_FollowTheStepsAsTheyAreTold()
    {
        var held = new FlowRunHeld(SpeltRun.ItemsOf(null, OrchestrationKit.Spelt));

        held.Say([],
        [
            Step("items[0].verify", "items.verify", FlowInstanceState.Failed, 1, "a1") with { Output = RedOf("old") },
            Step("items[0].review", "items.review", FlowInstanceState.Failed, 2, "a1") with { Output = RedOf("one", "two") },
            Step("items[1].verify", "items.verify", FlowInstanceState.Failed, 3, "a2") with { Output = RedOf("other") },
            Step("plan", "plan", FlowInstanceState.Done, 4, "a1") with { Output = RedOf("answered") },
            Step("items[2].verify", "items.verify", FlowInstanceState.Running, agent: "a1") with { Output = RedOf("running") },
            Step("items[3].verify", "items.verify", FlowInstanceState.Done, 5, "a1") with { Output = new JsonObject { ["passed"] = true } },
            Step("codebase", "codebase", FlowInstanceState.Failed, 6),
        ]);

        Assert.Equal(["one", "two"], held.Now().NewestRedLegsOf("a1").Select(leg => leg.Leg));
        Assert.Equal(["other"], held.Now().NewestRedLegsOf("a2").Select(leg => leg.Leg));
        Assert.Empty(held.Now().NewestRedLegsOf("a3"));
        Assert.Equal((false, "codebase", "Failed"), (held.Now().Graphed, held.Now().NewestGraphing!.Value.Place.Path, held.Now().NewestGraphing!.Value.Record.State));

        held.Say([], [Step("codebase+2", "codebase", FlowInstanceState.Done, 7)]);
        Assert.Equal((true, "codebase+2"), (held.Now().Graphed, held.Now().NewestGraphing!.Value.Record.Instance));

        held.Say(["codebase+2", "items[0].review"], []);
        Assert.Equal((false, "codebase"), (held.Now().Graphed, held.Now().NewestGraphing!.Value.Record.Instance));
        Assert.Equal(["old"], held.Now().NewestRedLegsOf("a1").Select(leg => leg.Leg));
    }

    /// <summary>
    /// What a runner was handed is one reading: a step told after it changes nothing of it, its work items among it, while
    /// what is asked for again is what the run says by then. Red where a runner reads what the engine is still telling.
    /// </summary>
    [Fact]
    public void WhatARunnerWasHanded_IsOneReading_WhateverIsToldAfter()
    {
        var held = new FlowRunHeld(SpeltRun.ItemsOf(null, OrchestrationKit.Spelt));
        var verify = Definition.PlaceOf("items.verify");
        held.Say([], [Step("items[0].verify", "items.verify", FlowInstanceState.Done, 1, "a1")]);
        var handed = held.Now();

        held.Say([], [Step("items[0].verify+2", "items.verify", FlowInstanceState.Failed, 2, "a1") with { Output = RedOf("later") }, Step("items[1].verify", "items.verify", FlowInstanceState.Done, 2, "a1"), Step("codebase", "codebase", FlowInstanceState.Done, 2)]);

        Assert.Equal(("items[0].verify", "a1"), handed.NewestBegun(verify, "items[0]"));
        Assert.Equal((false, "items[0]"), (handed.Graphed, handed.Items.OwnerOf("a1")));
        Assert.Empty(handed.NewestRedLegsOf("a1"));

        Assert.Equal(("items[0].verify+2", "a1"), handed.Now().NewestBegun(verify, "items[0]"));
        Assert.Equal((true, (string?)null), (handed.Now().Graphed, handed.Now().Items.OwnerOf("a1")));
        Assert.Equal("later", Assert.Single(handed.Now().NewestRedLegsOf("a1")).Leg);
    }

    /// <summary>
    /// A run of any length tells each of its steps once as it changes, and each step asks what it is handed, in work linear
    /// in the steps: red where one change tells every step again, or one ask looks through them all.
    /// </summary>
    [Fact]
    public void ARunsSteps_AreToldAndAskedFor_InWorkLinearInThem_AnySize()
        => LinearWork.HoldsAtAnyWidth(size =>
        {
            var verify = Definition.PlaceOf("items.verify");
            var steps = Enumerable.Range(0, size).Select(at => Step($"items[{at}].verify", "items.verify", FlowInstanceState.Failed, at, $"a{at}") with { Output = RedOf("leg") }).ToList();

            // The ids the run's items are read by keep each instance's reading once it is read, in a tree every row of the
            // process shares: each read here first, so no size pays it and the counts are the run's own, whatever ran before.
            var reading = SpeltRun.ItemsOf(null, OrchestrationKit.Spelt);
            steps.ForEach(step => _ = reading.CarriersOf(step.Instance));

            return () =>
            {
                var held = new FlowRunHeld(SpeltRun.ItemsOf(null, OrchestrationKit.Spelt));

                for (var at = 0; at < size; at++)
                {
                    held.Say([], [steps[at]]);
                    var now = held.Now();

                    Assert.Equal((steps[at].Instance, steps[at].Agent), now.NewestBegun(verify, $"items[{at}]"));
                    Assert.Equal($"items[{at}]", now.Items.OwnerOf($"a{at}"));
                    Assert.Single(now.NewestRedLegsOf($"a{at}"));
                }
            };
        });

    /// <summary>All <paramref name="held"/> answers of what <paramref name="flow"/> names, in words (<see cref="StepsLogHeld.Said"/>).</summary>
    private static string Said(FlowRunHeld held, FlowFile flow) => StepsLogHeld.Said(held, flow, Definition);

    /// <summary>A step as the engine says it, ended <paramref name="ended"/> minutes on where it ended.</summary>
    private static FlowSnapshotStep Step(string id, string path, FlowInstanceState state, int? ended = null, string? agent = null)
    {
        var place = Definition.PlaceOf(path);

        return new(id, place, place.Step.Type, false, state, 1, 1, null, ended is { } minutes ? At.AddMinutes(minutes) : null, null, null, null, null, null, null, agent, null, null, null, null, FlowValue.Missing, null, null, [], []);
    }

    private static JsonObject RedOf(params string[] legs)
        => new() { ["passed"] = false, ["red"] = new JsonArray([.. legs.Select(leg => new JsonObject { ["leg"] = leg, ["phase"] = "test", ["detail"] = "red" })]) };

    private static FlowStepResult Ended(JsonNode? output) => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: output);

    /// <summary>Ends each step as <paramref name="ends"/> answers it, on the thread it is asked on.</summary>
    private sealed class Runner(Func<FlowStepRun, FlowStepResult> ends) : IFlowStepRunner
    {
        public Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken) => Task.FromResult(ends(run));

        public Task<string?> HandoffAsync(FlowStepRun run, CancellationToken cancellationToken) => Task.FromResult<string?>(null);
    }

    private sealed class RunnerFacts : IFlowRunnerFacts
    {
        public bool WritesTree(string runner) => false;
    }
}
