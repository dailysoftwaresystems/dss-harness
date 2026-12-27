using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using YamlDotNet.RepresentationModel;

namespace DssHarness.Tests;

/// <summary>
/// The cap on the step instances of a run (<c>maxInstances</c>) at every way the engine makes one but a loop's own: a step
/// drawn, at the top level and in a group; what an ending raises; what a redirect visits again, with the take-ins it raises;
/// a visit of the recovery; a triage; a handler opened again; a step an issue stopped, sent back once it is fixed. Each is
/// refused before any of it is made, in the words a loop is refused in, and a step a retry or a later session would give a
/// new attempt is refused again.
/// </summary>
public sealed partial class FlowCoordinatorTests
{
    /// <summary>The refusal at the run's own cap, as every place that asks it says it.</summary>
    /// <param name="what">What was asked for.</param>
    /// <param name="wouldBring">How many step instances it would bring the run to.</param>
    /// <param name="most">How many the run allows.</param>
    private static string CapRefusal(string what, int wouldBring, int most)
        => string.Create(
            CultureInfo.InvariantCulture,
            $"{what} would bring this run to {wouldBring} step instances, and at most {most} are allowed (maxInstances). A step instance is one run of a step: one for each work item, each iteration and each visit. Raise maxInstances, or lower a loop's bounds");

    /// <summary>What a step that failed ended with: a leg's red, which no policy of these flows retries.</summary>
    private static FlowStepResult CapRed => FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)");

    /// <summary>One instance as the cap left it: its state, its code and its error.</summary>
    private static (FlowInstanceState State, int? Exit, string? Error) CapEnd(FlowCoordinator coordinator, string instance)
    {
        var ended = coordinator.Instances[instance];
        return (ended.State, ended.Exit, ended.Error);
    }

    /// <summary>
    /// A step drawn at the top level past the cap is refused before it runs: it fails with the refusal a loop gives, its code
    /// the refusal's, and the run ends on it as on any failure nothing decides.
    /// </summary>
    [Fact]
    public async Task AStepDrawnPastTheInstanceCap_IsRefusedBeforeItRuns_AndTheRunEndsOnIt()
    {
        var definition = Parse("""
            name: flow
            maxInstances: 2
            steps:
              - name: one
                type: orient
              - name: two
                type: orient
                dependsOn: [one]
              - name: three
                type: orient
                dependsOn: [two]
            """);
        var runner = new FakeRunner();
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["one", "two"], runner.Started);
        Assert.Equal((FlowInstanceState.Failed, HarnessExit.Refused, CapRefusal("step 'three'", 3, 2)), CapEnd(coordinator, "three"));
        Assert.Equal(FlowRunStatus.Failed, end.Status);
    }

    /// <summary>
    /// A member of a group drawn past the cap is refused as a step of the top level is, named by its whole spelling, and its
    /// group takes the failure as it takes any member's.
    /// </summary>
    [Fact]
    public async Task AGroupsMemberDrawnPastTheInstanceCap_IsRefused_AndItsGroupTakesTheFailure()
    {
        var definition = Parse("""
            name: flow
            maxInstances: 2
            steps:
              - name: work
                onFailure: continue
                steps:
                  - name: one
                    type: orient
                  - name: two
                    type: orient
                    dependsOn: [one]
            """);
        var runner = new FakeRunner();
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["work.one"], runner.Started);
        Assert.Equal((FlowInstanceState.Failed, HarnessExit.Refused, CapRefusal("step 'work.two'", 3, 2)), CapEnd(coordinator, "work.two"));
        Assert.Equal((FlowInstanceState.Failed, HarnessExit.Refused), (coordinator.Instances["work"].State, coordinator.Instances["work"].Exit));
        Assert.Equal((FlowRunStatus.Done, "work"), (end.Status, Assert.Single(end.PassedOver)));
    }

    /// <summary>
    /// The step that carries a work item, drawn in its item's place, is asked of the cap as it is drawn: its item was asked
    /// for whole as it opened, but what was drawn since - here the three steps beside the group, freed with it by the list -
    /// took the room it left, so the carrier is refused before it runs, in the words of every refusal at the cap. Whichever
    /// order the schedule draws the item's first step and the three in, the carrier waits for that step to end, so it is
    /// drawn after them all. Red where the place's carrier is drawn to run unasked.
    /// </summary>
    [Fact]
    public async Task AWorkItemsCarrier_DrawnPastTheInstanceCap_IsRefusedBeforeItRuns()
    {
        // The list, 1; the group's visit, 2, and its item asked whole - its record and its four steps - to 7, its record 3;
        // the three beside it, 6; make, 7; the carrier would make 8.
        var definition = Parse("""
            name: flow
            maxInstances: 7
            inputs:
              - name: request
                default: ''
            steps:
              - name: list
                type: orient
              - name: items
                forEach: 'list.items'
                dependsOn: [list]
                steps:
                  - name: make
                    type: orient
                  - name: build
                    type: orient
                    dependsOn: [make]
                  - name: rebuild
                    type: orient
                    dependsOn: [make]
                  - name: withdraw
                    type: orient
                    dependsOn: [make]
              - name: one
                type: orient
                dependsOn: [list]
              - name: two
                type: orient
                dependsOn: [list]
              - name: three
                type: orient
                dependsOn: [list]
              - name: planupdate
                type: orient
            """) with
        {
            Amend = new FlowAmend("request", null, null, "planupdate", null, "planupdate.scope", "items.build", "items.rebuild", "items.withdraw", null),
        };
        var runner = new FakeRunner()
            .On("list", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["items"] = new JsonArray(new JsonObject { ["name"] = "one" }) }));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        _ = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["items[0].make", "list", "one", "three", "two"], runner.Started.Order(StringComparer.Ordinal));
        Assert.Equal((FlowInstanceState.Failed, HarnessExit.Refused, CapRefusal("step 'items[0].build'", 8, 7)), CapEnd(coordinator, "items[0].build"));
    }

    /// <summary>
    /// A step the run passes by is never refused, however many it holds: each is skipped past the cap, and each counts, so
    /// the next step that is to run is refused with them among what the run holds.
    /// </summary>
    [Fact]
    public async Task AStepPassedBy_IsNeverRefusedAtTheInstanceCap_AndCountsAgainstIt()
    {
        var definition = Parse("""
            name: flow
            maxInstances: 2
            steps:
              - name: one
                type: orient
              - name: passed
                type: orient
                when: 'false'
              - name: by
                type: orient
                when: 'false'
              - name: last
                type: orient
                dependsOn: [one, passed, by]
            """);
        var runner = new FakeRunner();
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        _ = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["one"], runner.Started);
        Assert.Equal((FlowInstanceState.Skipped, FlowInstanceState.Skipped), (coordinator.Instances["passed"].State, coordinator.Instances["by"].State));
        Assert.Equal((FlowInstanceState.Failed, HarnessExit.Refused, CapRefusal("step 'last'", 4, 2)), CapEnd(coordinator, "last"));
    }

    /// <summary>
    /// A handler's visit past the cap is refused whole, though the cap leaves room for the handler itself: it is asked for with
    /// every step declared in it, so none of them is made, and the ending it was raised for settles on its failure.
    /// </summary>
    [Fact]
    public async Task AHandlersVisitPastTheInstanceCap_IsRefusedWhole()
    {
        var definition = Parse("""
            name: flow
            maxInstances: 3
            steps:
              - name: build
                type: orient
              - name: mend
                on: {step: build, outcome: failure}
                steps:
                  - name: look
                    type: orient
                  - name: fix
                    type: orient
                    dependsOn: [look]
            """);
        var runner = new FakeRunner().On("build", CapRed);
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["build"], runner.Started);
        Assert.Equal((FlowInstanceState.Failed, HarnessExit.Refused, CapRefusal("what the ending of 'build' raises", 4, 3)), CapEnd(coordinator, "mend"));
        Assert.DoesNotContain("mend.look", coordinator.Instances.Keys, StringComparer.Ordinal);
        Assert.Equal(FlowRunStatus.Failed, end.Status);
    }

    /// <summary>
    /// A handler that is a <c>forEach</c> is asked of the cap for its visit alone where an ending raises it, as the schedule's
    /// own opening of a <c>forEach</c> is - its items asked for as each opens: one over a list of nothing, under a cap that
    /// leaves room for its visit and the step after it but not for every step it declares, opens, ends done with no item, and
    /// the step that waited on the failure it took runs. Red where the raise asks for the handler whole.
    /// </summary>
    [Fact]
    public async Task AForEachHandlerOverNoItem_IsAskedOfTheInstanceCapForItsVisitAlone_WhereAnEndingRaisesIt()
    {
        // plan, 1; build, 2; the handler's visit, 3 - asked for whole, with its two steps, it would bring the run to 5; after, 4.
        var definition = Parse("""
            name: flow
            maxInstances: 4
            steps:
              - name: plan
                type: orient
              - name: build
                type: orient
                dependsOn: [plan]
              - name: fix
                on: {step: build, outcome: failure}
                forEach: 'plan.none'
                steps:
                  - name: look
                    type: orient
                  - name: mend
                    type: orient
                    dependsOn: [look]
              - name: after
                type: orient
                dependsOn: [build]
            """);
        var runner = new FakeRunner()
            .On("plan", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["none"] = new JsonArray() }))
            .On("build", CapRed);
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["after", "build", "plan"], runner.Started.Order(StringComparer.Ordinal));
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["fix"].State);
        Assert.DoesNotContain(coordinator.Instances.Keys, key => key.StartsWith("fix[", StringComparison.Ordinal));
        Assert.Equal(FlowRunStatus.Done, end.Status);
    }

    /// <summary>
    /// What one ending raises is asked for together: where the cap leaves room for one of two handlers' visits, neither runs,
    /// and each is refused in the same words.
    /// </summary>
    [Fact]
    public async Task TheHandlersOfOneEnding_AreRefusedTogether_WhereTheInstanceCapLeavesRoomForOne()
    {
        var definition = Parse("""
            name: flow
            maxInstances: 2
            steps:
              - name: build
                type: orient
              - name: fix
                type: orient
                on: {step: build, outcome: failure}
              - name: tell
                type: orient
                on: {step: build, outcome: failure}
            """);
        var runner = new FakeRunner().On("build", CapRed);
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        _ = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["build"], runner.Started);
        Assert.Equal((FlowInstanceState.Failed, HarnessExit.Refused, CapRefusal("what the ending of 'build' raises", 3, 2)), CapEnd(coordinator, "fix"));
        Assert.Equal((FlowInstanceState.Failed, HarnessExit.Refused, CapRefusal("what the ending of 'build' raises", 3, 2)), CapEnd(coordinator, "tell"));
    }

    /// <summary>
    /// A redirect that would visit more steps again than the cap leaves room for resets none of them, though it leaves room for
    /// the step the redirect names: the handler that decided it ends failed, saying so.
    /// </summary>
    [Fact]
    public async Task ARedirectPastTheInstanceCap_ResetsNothing_AndItsHandlerFails()
    {
        var definition = Parse("""
            name: flow
            maxInstances: 4
            steps:
              - name: build
                type: orient
              - name: check
                type: orient
                dependsOn: [build]
              - name: fix
                type: orient
                on: {step: check, outcome: failure}
                then: build
                maxVisits: 5
            """);
        var runner = new FakeRunner().On("check", CapRed);
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["build", "check", "fix"], runner.Started);
        Assert.Equal((FlowInstanceState.Failed, HarnessExit.Refused, CapRefusal("sending the run back to 'build'", 5, 4)), CapEnd(coordinator, "fix"));
        Assert.Equal(FlowRunStatus.Failed, end.Status);
    }

    /// <summary>
    /// A visit of the recovery past the cap is refused whole, though the cap leaves room for the visit's own record: none of its
    /// steps is made, and the recovery's own <c>onFailure</c> decides.
    /// </summary>
    [Fact]
    public async Task AVisitOfTheRecoveryPastTheInstanceCap_IsRefusedWhole()
    {
        var definition = Parse("""
            name: flow
            maxInstances: 2
            recover:
              onSuccess: failed-step
              onFailure: stop
              steps:
                - name: mend
                  type: orient
            steps:
              - name: build
                type: orient
                onFailure: recover
            """);
        var runner = new FakeRunner().On("build", CapRed);
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["build"], runner.Started);
        Assert.Equal((FlowInstanceState.Failed, HarnessExit.Refused, CapRefusal("a visit of the recovery for 'build'", 3, 2)), CapEnd(coordinator, "recover"));
        Assert.DoesNotContain("recover.mend", coordinator.Instances.Keys, StringComparer.Ordinal);
        Assert.Equal(FlowRunStatus.Failed, end.Status);
    }

    /// <summary>
    /// The step a visit of the recovery put right is asked for with the take-in its tree is owed, before either is made: where
    /// the cap leaves room for the step alone, no take-in runs and the step is not visited again, and the visit fails for it.
    /// </summary>
    [Fact]
    public async Task TheStepTheRecoveryPutRight_IsAskedOfTheInstanceCapWithItsTakeIn()
    {
        var definition = Parse("""
            name: flow
            maxInstances: 5
            recover:
              onSuccess: failed-step
              onFailure: stop
              steps:
                - name: mend
                  type: orient
                - name: take-in
                  type: refresh
                  of: source
                  all: true
            steps:
              - name: one
                type: create-agent
                agent: worker.md
              - name: check
                type: build
                in: one
                dependsOn: [one]
                onFailure: recover
            """);
        var runner = new FakeRunner().On("check", CapRed);
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        // Held: one, check, the visit and its mend. The visit was asked for with both its steps, so it had its room.
        Assert.Equal(["one", "check", "recover.mend"], runner.Started);
        Assert.Equal((FlowInstanceState.Failed, HarnessExit.Refused, CapRefusal("sending the run back to 'check'", 6, 5)), CapEnd(coordinator, "recover"));
        Assert.DoesNotContain("check+2", coordinator.Instances.Keys, StringComparer.Ordinal);
        Assert.Equal(FlowRunStatus.Failed, end.Status);
    }

    /// <summary>The triages of one report are asked for together: where the cap leaves room for one of two, neither issue is triaged, and each is refused in the same words, its failure asking what the run does.</summary>
    [Fact]
    public async Task TheTriagesOfOneReport_AreRefusedTogether_WhereTheInstanceCapLeavesRoomForOne()
    {
        var definition = Parse("""
            name: flow
            maxInstances: 2
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: mend
                  type: orient
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            """);
        var runner = new FakeRunner().On("think", FlowStepResult.Ended(
            passed: true,
            HarnessExit.Success,
            preExisting:
            [
                new FlowPreExistingReport("a broken test", "what it is", "src/Parser.cs", "read the file and saw it", false),
                new FlowPreExistingReport("a stale document", "what it is", "docs/parser.md", "read the file and saw it", false),
            ]));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["think"], runner.Started);
        Assert.Equal((FlowInstanceState.Paused, HarnessExit.Refused, CapRefusal("the triage of what 'think' reported", 3, 2)), CapEnd(coordinator, "triage"));
        Assert.Equal((FlowInstanceState.Paused, HarnessExit.Refused, CapRefusal("the triage of what 'think' reported", 3, 2)), CapEnd(coordinator, "triage+2"));
        Assert.Equal(FlowRunStatus.Paused, end.Status);
    }

    /// <summary>
    /// A step refused at the cap and retried by the answer to its failure is refused again in the same words, never run: the
    /// run holds its refusal's own record, and a retry takes no run past its cap.
    /// </summary>
    [Fact]
    public async Task AStepRefusedAtTheInstanceCap_IsRefusedAgainWhereItIsRetried()
    {
        var definition = Parse("""
            name: flow
            maxInstances: 1
            steps:
              - name: one
                type: orient
              - name: two
                type: orient
                dependsOn: [one]
                onFailure: pause
            """);
        var runner = new FakeRunner();
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());
        var cancel = TestContext.Current.CancellationToken;

        _ = await coordinator.EndsAsync(cancel);
        Assert.Equal((FlowInstanceState.Paused, HarnessExit.Refused, CapRefusal("step 'two'", 2, 1)), CapEnd(coordinator, "two"));
        Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "retry", null, out var problem), problem);

        var end = await coordinator.EndsAsync(cancel);

        Assert.Equal(["one"], runner.Started);
        Assert.Equal((FlowInstanceState.Paused, HarnessExit.Refused, CapRefusal("step 'two'", 2, 1)), CapEnd(coordinator, "two"));
        Assert.Equal(FlowRunStatus.Paused, end.Status);
    }

    /// <summary>
    /// A handler whose <c>then</c> was refused at the cap, retried by the answer to its failure, is refused again in the same
    /// words and never runs again: it would only be refused at its end once more. Red where a new attempt asks the cap of its
    /// own making alone (FlowCoordinator.RefusedAgain).
    /// </summary>
    [Fact]
    public async Task AHandlerWhoseThenWasRefusedAtTheCap_IsRefusedAgainWhereItIsRetried_NeverRunAgain()
    {
        var definition = Parse("""
            name: flow
            maxInstances: 4
            steps:
              - name: build
                type: orient
              - name: check
                type: orient
                dependsOn: [build]
              - name: fix
                type: orient
                on: {step: check, outcome: failure}
                then: build
                maxVisits: 5
                onFailure: pause
            """);
        var runner = new FakeRunner().On("check", CapRed);
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());
        var cancel = TestContext.Current.CancellationToken;

        _ = await coordinator.EndsAsync(cancel);
        Assert.Equal((FlowInstanceState.Paused, HarnessExit.Refused, CapRefusal("sending the run back to 'build'", 5, 4)), CapEnd(coordinator, "fix"));
        Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "retry", null, out var problem), problem);

        var end = await coordinator.EndsAsync(cancel);

        Assert.Equal(["build", "check", "fix"], runner.Started);
        Assert.Equal((FlowInstanceState.Paused, HarnessExit.Refused, CapRefusal("sending the run back to 'build'", 5, 4)), CapEnd(coordinator, "fix"));
        Assert.Equal(FlowRunStatus.Paused, end.Status);
    }

    /// <summary>
    /// A checkpoint push in a run whose checkpoint pushes are off is drawn skipped, never refused, though the run is at its cap:
    /// a step passed by is never refused, and the run ends done. Red where the draw asks the cap of a push it skips
    /// (FlowCoordinator.PassedByDrawing).
    /// </summary>
    [Fact]
    public async Task ACheckpointPushWhosePushesAreOff_IsSkippedAtTheCap_NeverRefused()
    {
        var definition = Parse("""
            name: flow
            maxInstances: 1
            steps:
              - name: one
                type: orient
              - name: checkpoint
                type: push
                checkpoint: true
                dependsOn: [one]
            """);
        var runner = new FakeRunner();
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["one"], runner.Started);
        Assert.Equal(FlowInstanceState.Skipped, coordinator.Instances["checkpoint"].State);
        Assert.Equal(FlowRunStatus.Done, end.Status);
    }

    /// <summary>
    /// A handler that is a group, retried by the answer to its failure, is opened again by the ending it was raised for, asked
    /// of the cap whole: where the cap leaves no room for its new visit, none of it runs, and the new visit is refused in
    /// the words a raise is refused in. Red where a handler opened again is never asked (FlowCoordinator.RaiseAgain).
    /// </summary>
    [Fact]
    public async Task AGroupHandlerRetried_IsAskedOfTheCapWhole_AndRefusedWhereItHasNoRoom()
    {
        var definition = Parse("""
            name: flow
            maxInstances: 3
            steps:
              - name: check
                type: orient
              - name: fix
                on: {step: check, outcome: failure}
                onFailure: pause
                steps:
                  - name: mend
                    type: orient
            """);
        var runner = new FakeRunner().On("check", CapRed).On("mend", CapRed);
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());
        var cancel = TestContext.Current.CancellationToken;

        _ = await coordinator.EndsAsync(cancel);
        Assert.Equal(FlowInstanceState.Paused, coordinator.Instances["fix"].State);
        Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "retry", null, out var problem), problem);

        var end = await coordinator.EndsAsync(cancel);

        // Held: check, fix and its mend; the new visit whole, its record and mend, would bring five.
        Assert.Equal(["check", "fix.mend"], runner.Started);
        Assert.Equal((FlowInstanceState.Paused, HarnessExit.Refused, CapRefusal("what the ending of 'check' raises", 5, 3)), CapEnd(coordinator, "fix+2"));
        Assert.DoesNotContain("fix+2.mend", coordinator.Instances.Keys, StringComparer.Ordinal);
        Assert.Equal(FlowRunStatus.Paused, end.Status);
    }

    /// <summary>
    /// A step an issue stopped is sent back once the recovery fixed that issue, asked of the cap with what it takes along:
    /// where the cap leaves no room for it, it does not run again, and the visit that fixed the issue fails for it. Red
    /// where the reporter is sent back unasked (FlowCoordinator.RunTheReporterAgain).
    /// </summary>
    [Fact]
    public async Task AReporterSentBackOnceItsIssueIsFixed_IsAskedOfTheCap_AndTheFixFailsWhereItHasNoRoom()
    {
        var definition = Parse("""
            name: flow
            maxInstances: 4
            recover:
              onSuccess: failed-step
              onFailure: stop
              steps:
                - name: mend
                  type: orient
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                onPreExisting: triage
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            """);
        var asked = 0;
        var runner = new FakeRunner()
            .On("think", _ => ++asked == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [new FlowPreExistingReport("a hole in the parser", "what it is", "src/Parser.cs", "read the file and saw it", true)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("triage", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["course"] = "fix",
                ["title"] = "a hole in the parser",
                ["description"] = "what it is",
                ["why"] = "not related to the work",
                ["proof"] = new JsonObject { ["kind"] = "read", ["at"] = "abc123", ["file"] = "src/Parser.cs", ["lines"] = "10-14", ["quote"] = "the broken thing" },
                ["where"] = new JsonArray("src/Parser.cs"),
            }));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        // Held: think, its triage, the visit of the recovery and its mend; think again would bring five.
        Assert.Equal(["think", "triage", "recover.mend"], runner.Started);
        Assert.Equal((FlowInstanceState.Failed, HarnessExit.Refused, CapRefusal("sending the run back to 'think'", 5, 4)), CapEnd(coordinator, "recover"));
        Assert.DoesNotContain("think+2", coordinator.Instances.Keys, StringComparer.Ordinal);
        Assert.Equal(FlowRunStatus.Failed, end.Status);
    }

    /// <summary>
    /// A step refused at the cap whose <c>when</c> reads false by the time it is retried is skipped, never refused again: its
    /// <c>when</c> is read first, as the draw reads it, and a step passed by is never refused. Red where the retry asks the cap
    /// before the <c>when</c> (FlowCoordinator.AdmitByItsWhen).
    /// </summary>
    [Fact]
    public async Task AStepRefusedAtTheCap_WhoseWhenReadsFalseByItsRetry_IsSkipped()
    {
        var definition = Parse("""
            name: flow
            maxInstances: 2
            steps:
              - name: one
                type: orient
              - name: late
                type: orient
                dependsOn: [one]
              - name: two
                type: orient
                dependsOn: [one]
                when: 'late.go ?? true'
                onFailure: pause
            """);
        var runner = new FakeRunner().On("late", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse("""{"go": false}""")));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());
        var cancel = TestContext.Current.CancellationToken;

        _ = await coordinator.EndsAsync(cancel);
        Assert.Equal((FlowInstanceState.Paused, HarnessExit.Refused, CapRefusal("step 'two'", 3, 2)), CapEnd(coordinator, "two"));
        Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "retry", null, out var problem), problem);

        var end = await coordinator.EndsAsync(cancel);

        Assert.Equal(["one", "late"], runner.Started);
        Assert.Equal((FlowRunStatus.Done, FlowInstanceState.Skipped), (end.Status, coordinator.Instances["two"].State));
    }

    /// <summary>
    /// A step, and a handler, whose <c>when</c> cannot be read at the cap is made failed for that and counted, never refused:
    /// its <c>when</c> is read before the cap is asked, and it fails for its <c>when</c> alone. Red where the cap is asked
    /// first, or a <c>when</c> that cannot be read is refused at it.
    /// </summary>
    /// <param name="steps">The flow's steps, under a cap of one: <c>two</c>'s <c>when</c> cannot be read.</param>
    /// <param name="oneFails">Whether <c>one</c> fails: <c>two</c> is its handler, where it does, and waits for it otherwise.</param>
    [Theory]
    [InlineData("""
          - name: one
            type: orient
          - name: two
            type: orient
            dependsOn: [one]
            when: 'one.go'
            onFailure: continue
        """, false)]
    [InlineData("""
          - name: one
            type: orient
            onFailure: continue
          - name: two
            type: orient
            on: {step: one, outcome: failure}
            when: 'one.go'
            onFailure: continue
        """, true)]
    public async Task AWhenThatCannotBeRead_AtTheCap_FailsForItsWhen_AndIsCounted(string steps, bool oneFails)
    {
        var definition = Parse($"name: flow\nmaxInstances: 1\nsteps:\n{steps}\n");
        var runner = new FakeRunner().On("one", oneFails
            ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)", output: JsonNode.Parse("{}"))
            : FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse("{}")));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal((FlowRunStatus.Done, 2), (end.Status, coordinator.Instances.Count));
        Assert.Equal((FlowInstanceState.Failed, HarnessExit.ConfigInvalid), (coordinator.Instances["two"].State, coordinator.Instances["two"].Exit));
        Assert.StartsWith("expression 'when' of 'two': ", coordinator.Instances["two"].Error ?? string.Empty, StringComparison.Ordinal);
    }

    /// <summary>
    /// A step made past the cap that failed on a <c>when</c> it could not read, never refused for it, is refused at its retry
    /// while the run holds more than its cap: its making passed the cap, as a refused one's does, and its <c>when</c>, read
    /// now, holds. Red where only a step refused as it was made is refused again (FlowCoordinator.RefusedAgain, the draw).
    /// </summary>
    [Fact]
    public async Task AStepMadePastTheCap_ThatFailedForItsWhen_IsRefusedAtItsRetry()
    {
        var definition = Parse("""
            name: flow
            maxInstances: 1
            steps:
              - name: late
                type: orient
              - name: two
                type: orient
                when: 'late.go'
                onFailure: pause
            """);
        var runner = new FakeRunner().On("late", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse("""{"go": true}""")));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());
        var cancel = TestContext.Current.CancellationToken;

        _ = await coordinator.EndsAsync(cancel);
        Assert.Equal((FlowInstanceState.Paused, HarnessExit.ConfigInvalid), (coordinator.Instances["two"].State, coordinator.Instances["two"].Exit));
        Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "retry", null, out var problem), problem);

        _ = await coordinator.EndsAsync(cancel);

        Assert.Equal(["late"], runner.Started);
        Assert.Equal((FlowInstanceState.Paused, HarnessExit.Refused, CapRefusal("step 'two'", 2, 1)), CapEnd(coordinator, "two"));
    }

    /// <summary>
    /// A handler's visit made past the cap that failed on a <c>when</c> it could not read, never refused for it, is refused at
    /// its retry while the run holds more than its cap, as a step drawn so is: one and late fill the cap of two, one's failure
    /// raises two while late, whose output its <c>when</c> reads, is at work; late then ends, and two's retry, its <c>when</c>
    /// read now and holding, is refused. Red where the visit RaiseFor makes failed for its <c>when</c> never says its making
    /// passed the cap (FlowCoordinator.RaiseFor).
    /// </summary>
    [Fact]
    public async Task AHandlersVisitMadePastTheCap_ThatFailedForItsWhen_IsRefusedAtItsRetry()
    {
        var definition = Parse("""
            name: flow
            maxInstances: 2
            steps:
              - name: one
                type: orient
                onFailure: continue
              - name: late
                type: orient
              - name: two
                type: orient
                on: {step: one, outcome: failure}
                when: 'late.go'
                onFailure: pause
            """);
        var runner = new FakeRunner();
        var one = runner.Hold("one");
        var late = runner.Hold("late");

        await RetriedPastTheCapAsync(definition, runner, "two", () => one.Fail(HarnessExit.CommandFailed, "leg 'windows' ended Red (20)"), late);

        Assert.Equal(["late", "one"], runner.Started.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// The step that carries a work item, drawn past the cap and made failed on a <c>when</c> it could not read, never refused
    /// for it, is refused at its retry while the run holds more than its cap: the list, the group's visit, its item and the
    /// three beside it, late among them, and make fill the cap of seven; the carrier, drawn while late is at work, would
    /// make eight; late then ends, and the carrier's retry, its <c>when</c> read now and holding, is refused. Red where the
    /// place's carrier made failed for its <c>when</c> never says its making passed the cap (FlowCoordinator's draw of a place).
    /// </summary>
    [Fact]
    public async Task AWorkItemsCarrierMadePastTheCap_ThatFailedForItsWhen_IsRefusedAtItsRetry()
    {
        var definition = Parse("""
            name: flow
            maxInstances: 7
            inputs:
              - name: request
                default: ''
            steps:
              - name: list
                type: orient
              - name: items
                forEach: 'list.items'
                dependsOn: [list]
                steps:
                  - name: make
                    type: orient
                  - name: build
                    type: orient
                    dependsOn: [make]
                    when: 'late.go'
                    onFailure: pause
                  - name: rebuild
                    type: orient
                    dependsOn: [make]
                  - name: withdraw
                    type: orient
                    dependsOn: [make]
              - name: one
                type: orient
                dependsOn: [list]
              - name: two
                type: orient
                dependsOn: [list]
              - name: late
                type: orient
                dependsOn: [list]
              - name: planupdate
                type: orient
            """) with
        {
            Amend = new FlowAmend("request", null, null, "planupdate", null, "planupdate.scope", "items.build", "items.rebuild", "items.withdraw", null),
        };
        var runner = new FakeRunner()
            .On("list", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["items"] = new JsonArray(new JsonObject { ["name"] = "one" }) }));
        var late = runner.Hold("late");

        await RetriedPastTheCapAsync(definition, runner, "items[0].build", () => { }, late);

        Assert.Equal(["items[0].make", "late", "list", "one", "two"], runner.Started.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// Runs <paramref name="definition"/> until <paramref name="failed"/> is paused on a <c>when</c> it could not read - after
    /// <paramref name="ending"/>, which ends what makes it - then ends <paramref name="late"/>, whose output that <c>when</c>
    /// reads, retries <paramref name="failed"/>, and holds it refused at the cap, never run.
    /// </summary>
    private static async Task RetriedPastTheCapAsync(WorkflowDefinition definition, FakeRunner runner, string failed, Action ending, HeldStep late)
    {
        var cancel = TestContext.Current.CancellationToken;
        var paused = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), taken: snapshot =>
        {
            if (snapshot.About is { State: FlowInstanceState.Paused, Exit: HarnessExit.ConfigInvalid } about && snapshot.Ids.Spelt(about.Instance) == failed)
            {
                _ = paused.TrySetResult();
            }
        });

        var running = coordinator.RunAsync(cancel);
        await runner.StartedAsync("late").WaitAsync(cancel);
        ending();
        await runner.Starts.Until(paused.Task, $"'{failed}' was never paused on its when");
        late.Done(JsonNode.Parse("""{"go": true}"""));
        _ = await coordinator.Ends(running);

        Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "retry", null, out var problem), problem);
        _ = await coordinator.EndsAsync(cancel);

        Assert.Equal((FlowInstanceState.Paused, HarnessExit.Refused), (coordinator.Instances[failed].State, coordinator.Instances[failed].Exit));
        Assert.DoesNotContain(failed, runner.Started);
    }

    /// <summary>
    /// A step made inside the cap that failed on a <c>when</c> it could not read is counted there, and its retry is never
    /// refused for what was made after it: steps passed by took the run past its cap since, and the retry, its <c>when</c>
    /// read now, runs. Red where every step that never began is refused again while the run holds more than its cap
    /// (FlowCoordinator.RefusedAgain).
    /// </summary>
    [Fact]
    public async Task AStepMadeInsideTheCap_ThatNeverBegan_IsNeverRefusedAtItsRetry()
    {
        var definition = Parse("""
            name: flow
            maxInstances: 2
            steps:
              - name: late
                type: orient
              - name: two
                type: orient
                when: 'late.go'
                onFailure: pause
              - name: passed
                type: orient
                when: 'false'
            """);
        var runner = new FakeRunner().On("late", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse("""{"go": true}""")));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());
        var cancel = TestContext.Current.CancellationToken;

        _ = await coordinator.EndsAsync(cancel);
        Assert.Equal((FlowInstanceState.Paused, HarnessExit.ConfigInvalid), (coordinator.Instances["two"].State, coordinator.Instances["two"].Exit));
        Assert.Equal(FlowInstanceState.Skipped, coordinator.Instances["passed"].State);
        Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "retry", null, out var problem), problem);

        var end = await coordinator.EndsAsync(cancel);

        Assert.Equal(["late", "two"], runner.Started);
        Assert.Equal((FlowRunStatus.Done, FlowInstanceState.Done), (end.Status, coordinator.Instances["two"].State));
    }

    /// <summary>
    /// A session that takes a run up counts what the run's records hold: a step refused at the cap is refused again in the same
    /// words - the same number, for what the stop left never run after it is taken back before the cap is asked - its runner
    /// never asked for it, nothing the run holds is run again for it, and what the stop left is never run again, as it was.
    /// </summary>
    [Fact]
    public async Task ARunAtItsInstanceCap_TakenUpAgain_IsRefusedAsItWas()
    {
        var definition = Parse("""
            name: flow
            maxInstances: 2
            steps:
              - name: one
                type: orient
              - name: two
                type: orient
                dependsOn: [one]
              - name: three
                type: orient
                dependsOn: [two]
              - name: four
                type: orient
                dependsOn: [three]
            """);
        var runner = new FakeRunner();

        var (first, resumed, end) = await TakenUpAgainAsync(definition, new FakeRunner(), runner);

        Assert.Equal(FlowRunStatus.Failed, first.Status);
        Assert.Empty(runner.Started);
        Assert.Equal((FlowInstanceState.Failed, HarnessExit.Refused, CapRefusal("step 'three'", 3, 2)), CapEnd(resumed, "three"));
        Assert.Equal(FlowInstanceState.NotRun, resumed.Instances["four"].State);
        Assert.Equal(FlowRunStatus.Failed, end.Status);
    }

    /// <summary>
    /// A new attempt a session that takes the run up gives a failure that ended it, and that attempt's admission, are never
    /// apart on disk: the write that makes the attempt says its admission is owed, so where the process ends, or a write fails,
    /// between the two, the next session admits it - a step refused at the cap is refused again in the same words, and one
    /// whose <c>when</c> cannot be read fails for it again, its runner never asked for either. Red where the new attempt's
    /// record says nothing of its admission, which leaves the step to run past the cap, or past a <c>when</c> nobody read
    /// (FlowCoordinator.GoOnWhereTheRunStood, FlowStepRecord.AdmissionOwed).
    /// </summary>
    /// <param name="writeFails">Whether the write after the new attempt's fails, where the process otherwise ends after it.</param>
    /// <param name="whenUnread">Whether three fails for a <c>when</c> it cannot read, under no cap it nears, rather than refused at the cap.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task ANewAttemptCutOffFromItsAdmission_IsAdmittedByTheNextSession(bool writeFails, bool whenUnread)
    {
        // Three's when reads what one never says, so it cannot be read in any session.
        var definition = Parse(
            $"name: flow\nmaxInstances: {(whenUnread ? 7 : 2)}\nsteps:\n  - name: one\n    type: orient\n  - name: two\n    type: orient\n    dependsOn: [one]\n"
            + $"  - name: three\n    type: orient\n    dependsOn: [two]\n{(whenUnread ? "    when: 'one.go'\n" : string.Empty)}"
            + "  - name: four\n    type: orient\n    dependsOn: [three]\n");
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var cancel = TestContext.Current.CancellationToken;
        var runner = new FakeRunner();

        FlowRunRecords Records() => new(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition));
        FlowCoordinator Resumed(IFlowRecords records, FakeRunner with) => TestAdvice.Coordinator(
            definition,
            with,
            new RunnerFacts(),
            new JumpingClock(),
            records: records,
            resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!));

        using (var records = Records())
        {
            Assert.Equal(FlowRunStatus.Failed, (await TestAdvice.Coordinator(definition, new FakeRunner(), new RunnerFacts(), new JumpingClock(), records: records).EndsAsync(cancel)).Status);
        }

        using (var records = Records())
        {
            var cut = new CutAfterTheAttempt(records, "three", writeFails);
            var resumed = Resumed(cut, runner);

            if (writeFails)
            {
                Assert.Equal(CutAfterTheAttempt.Said, (await Assert.ThrowsAsync<IOException>(async () => await resumed.EndsAsync(cancel))).Message);
            }
            else
            {
                _ = await resumed.EndsAsync(cancel);
            }

            // The attempt was written, and nothing after it: its admission, the refusal, is on disk nowhere.
            Assert.True(cut.Cut);
        }

        using (var records = Records())
        {
            var resumed = Resumed(records, runner);
            var end = await resumed.EndsAsync(cancel);

            Assert.Empty(runner.Started);

            if (whenUnread)
            {
                Assert.Equal((FlowInstanceState.Failed, HarnessExit.ConfigInvalid), (resumed.Instances["three"].State, resumed.Instances["three"].Exit));
                Assert.StartsWith("expression 'when' of 'three': ", resumed.Instances["three"].Error ?? string.Empty, StringComparison.Ordinal);
            }
            else
            {
                Assert.Equal((FlowInstanceState.Failed, HarnessExit.Refused, CapRefusal("step 'three'", 3, 2)), CapEnd(resumed, "three"));
            }

            Assert.Equal(FlowInstanceState.NotRun, resumed.Instances["four"].State);
            Assert.Equal(FlowRunStatus.Failed, end.Status);
        }
    }

    /// <summary>
    /// A run's records cut right after the write that makes a new attempt of one step: no write after it reaches the disk -
    /// the process ended there, or, where the write after it fails, that write throws as a full disk does.
    /// </summary>
    /// <param name="inner">The run's records.</param>
    /// <param name="step">The step, by its spelling, whose new attempt the cut follows.</param>
    /// <param name="fails">Whether the write after the attempt's fails, rather than never being made.</param>
    private sealed class CutAfterTheAttempt(IFlowRecords inner, string step, bool fails) : RecordsOver(inner)
    {
        /// <summary>What the failed write says.</summary>
        public const string Said = "the disk is full";

        private readonly StepsOwed _owed = new();

        public override bool Owes(string instance) => _owed.Owes(instance) || base.Owes(instance);

        /// <summary>Whether the attempt's write was made, and the cut with it.</summary>
        public bool Cut { get; private set; }

        public override void Write(FlowChangeKind kind, FlowSnapshot snapshot, string? instance = null, string? from = null, string? to = null, int? attempt = null, string? detail = null)
        {
            if (Cut)
            {
                if (fails)
                {
                    throw _owed.Refused(instance, new IOException(Said));
                }

                return;
            }

            base.Write(kind, snapshot, instance, from, to, attempt, detail);
            Cut = kind == FlowChangeKind.Step && snapshot.Said(instance) == step && to == nameof(FlowInstanceState.NotStarted);
        }

        public override void StepAnswered(FlowSnapshot snapshot, string instance, FlowQuestionEntry asking)
        {
            if (!Cut)
            {
                base.StepAnswered(snapshot, instance, asking);
            }
            else if (fails)
            {
                throw new IOException(Said);
            }
        }
    }

    /// <summary>
    /// A session that takes up a run a failure stopped takes back what the stop left never run before anything is asked of the
    /// cap, so what goes on is asked against what the run holds and no more: a handler sent back past the failure, and a handler
    /// that is a group and a visit of the recovery, each going on in the visit that failed, where the cap leaves room for
    /// exactly what the run comes to. Red where the steps the stop left are counted beside the visits made again for them.
    /// </summary>
    /// <param name="flow">The workflow: what fails first, its handler or the recovery failing, and two steps the stop leaves never run.</param>
    /// <param name="fails">The steps that fail in the first session, by name, which pass in the second.</param>
    /// <param name="again">The instance run again by the session that takes the run up.</param>
    /// <param name="made">How many step instances the run holds at its end, which its cap allows exactly.</param>
    [Theory]
    [InlineData("""
        name: flow
        maxInstances: 7
        steps:
          - name: build
            type: orient
          - name: check
            type: orient
            dependsOn: [build]
          - name: fix
            type: orient
            on: {step: check, outcome: failure}
            then: build
            maxVisits: 5
          - name: pack
            type: orient
            dependsOn: [check]
          - name: ship
            type: orient
            dependsOn: [pack]
        """, "check,fix", "fix", 7)]
    [InlineData("""
        name: flow
        maxInstances: 8
        steps:
          - name: build
            type: orient
          - name: check
            type: orient
            dependsOn: [build]
          - name: fix
            on: {step: check, outcome: failure}
            then: build
            maxVisits: 5
            steps:
              - name: mend
                type: orient
          - name: pack
            type: orient
            dependsOn: [check]
          - name: ship
            type: orient
            dependsOn: [pack]
        """, "check,mend", "fix", 8)]
    [InlineData("""
        name: flow
        maxInstances: 6
        recover:
          onSuccess: failed-step
          onFailure: stop
          steps:
            - name: mend
              type: orient
        steps:
          - name: build
            type: orient
            onFailure: recover
          - name: pack
            type: orient
            dependsOn: [build]
          - name: ship
            type: orient
            dependsOn: [pack]
        """, "build,mend", "recover", 6)]
    public async Task WhatAStopLeftNeverRun_IsTakenBack_BeforeTheSessionThatTakesTheRunUpAsksTheCap(string flow, string fails, string again, int made)
    {
        var definition = Parse(flow);
        var failing = new FakeRunner();

        foreach (var step in fails.Split(','))
        {
            _ = failing.On(step, CapRed);
        }

        var (first, resumed, end) = await TakenUpAgainAsync(definition, failing, new FakeRunner());

        Assert.Equal(FlowRunStatus.Failed, first.Status);
        Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        Assert.Equal(FlowInstanceState.Done, resumed.Instances[again].State);
        Assert.Equal(made, resumed.Instances.Count);
        Assert.Equal((FlowInstanceState.Done, FlowInstanceState.Done), (resumed.Instances["pack"].State, resumed.Instances["ship"].State));
    }

    /// <summary>
    /// A handler that is a group and failed by itself - its until could not be read -, retried by the session that takes up the
    /// run its failure stopped, is asked of the cap only once what the stop left never run is taken back: the run holds 7 -
    /// build, check, the handler's failed visit, its iteration and its step, and the two steps the stop left - and the retry
    /// brings a visit, its iteration and its step, 8 once the two are taken back and 10 beside them, against a cap of 9. The
    /// retried visit is admitted and its step runs; then sending the run back to build, which asks for every step it resets at
    /// once - build, check, pack and ship - would bring it to 12, past the cap, and the handler ends the run there, before
    /// anything is reset; 14 where the two were still counted. Red where the
    /// stop's leavings are taken back only after the groups are retried, which refuses the retried visit
    /// (FlowCoordinator.GoOnWhereTheRunStood).
    /// </summary>
    [Fact]
    public async Task AGroupHandlerRetried_IsAskedOfTheCap_OnlyOnceWhatTheStopLeftIsTakenBack()
    {
        var definition = Parse("""
            name: flow
            maxInstances: 9
            steps:
              - name: build
                type: orient
              - name: check
                type: orient
                dependsOn: [build]
              - name: fix
                on: {step: check, outcome: failure}
                then: build
                maxVisits: 5
                repeat:
                  until: mend.go
                  maxIterations: 2
                steps:
                  - name: mend
                    type: orient
              - name: pack
                type: orient
                dependsOn: [check]
              - name: ship
                type: orient
                dependsOn: [pack]
            """);

        var (first, resumed, end) = await TakenUpAgainAsync(definition, new FakeRunner().On("check", CapRed).On("mend", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject())), new FakeRunner().On("mend", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["go"] = true })));

        Assert.Equal(FlowRunStatus.Failed, first.Status);
        Assert.Equal(FlowInstanceState.Done, resumed.Instances["fix+2#1.mend"].State);
        Assert.Equal(
            (FlowInstanceState.Failed, CapRefusal("sending the run back to 'build'", 12, 9)),
            (resumed.Instances["fix+2"].State, resumed.Instances["fix+2"].Error));
        Assert.Equal(FlowRunStatus.Failed, end.Status);
    }

    /// <summary>
    /// A visit of the recovery, taken up where it stood by the session that takes up the run its failure stopped, asks the cap
    /// only for what it sends back, and only once what the stop left never run is taken back: the run holds 5, its cap - build,
    /// the recovery's failed visit and its step, and the two steps the stop left - and 3 once the two are taken back. The visit
    /// goes on, never a new one, and its step runs again; then sending the failed step back, which asks for every step it
    /// resets at once - build, pack and ship - would bring the run to 6, past the cap, and the visit ends the run there, before
    /// anything is reset. Red where the two are still counted, which says 8 (FlowCoordinator.GoOnWhereTheRunStood).
    /// </summary>
    [Fact]
    public async Task ARecoveryTakenUp_AsksTheCapForWhatItSendsBack_OnlyOnceWhatTheStopLeftIsTakenBack()
    {
        var definition = Parse("""
            name: flow
            maxInstances: 5
            recover:
              onSuccess: failed-step
              onFailure: stop
              steps:
                - name: mend
                  type: orient
            steps:
              - name: build
                type: orient
                onFailure: recover
              - name: pack
                type: orient
                dependsOn: [build]
              - name: ship
                type: orient
                dependsOn: [pack]
            """);

        var (first, resumed, end) = await TakenUpAgainAsync(definition, new FakeRunner().On("build", CapRed).On("mend", CapRed), new FakeRunner());

        Assert.Equal(FlowRunStatus.Failed, first.Status);
        Assert.Equal(FlowInstanceState.Done, resumed.Instances["recover.mend"].State);
        Assert.Equal(
            (FlowInstanceState.Failed, CapRefusal("sending the run back to 'build'", 6, 5)),
            (resumed.Instances["recover"].State, resumed.Instances["recover"].Error));
        Assert.Equal(FlowRunStatus.Failed, end.Status);
    }

    /// <summary>
    /// What a session that takes the run up takes back of what a stop left never run, it counts no more: a run whose failure
    /// stopped it with a step after it never run, which holds as many instances as its cap allows, goes on and ends with that
    /// step run, as many as before. Red where what is taken back still counts, which refuses that step.
    /// </summary>
    [Fact]
    public async Task WhatTheSessionThatTakesTheRunUpTakesBack_CountsNoMore()
    {
        var definition = Parse("""
            name: flow
            maxInstances: 3
            steps:
              - name: one
                type: orient
              - name: two
                type: orient
                dependsOn: [one]
              - name: three
                type: orient
                dependsOn: [two]
            """);

        var (first, resumed, end) = await TakenUpAgainAsync(definition, new FakeRunner().On("two", CapRed), new FakeRunner());

        Assert.Equal((FlowRunStatus.Failed, "two"), (first.Status, Assert.Single(first.Failed)));
        Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        Assert.Equal((3, FlowInstanceState.Done), (resumed.Instances.Count, resumed.Instances["three"].State));
    }

    /// <summary>
    /// What a group's failure left never run is drawn again by the session that takes the group up where it stood, though what
    /// the stop left is taken back before the group goes on: once the group no longer blocks it. The visit that failed goes
    /// on, never a new one. Red where the stop's leavings are taken back only before the groups go on.
    /// </summary>
    [Fact]
    public async Task WhatAGroupsFailureLeftNeverRun_IsRunBy_TheSessionThatTakesTheGroupUp()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: stage
                steps:
                  - name: work
                    type: orient
              - name: after
                type: orient
                dependsOn: [stage]
            """);

        var (first, resumed, end) = await TakenUpAgainAsync(definition, new FakeRunner().On("work", CapRed), new FakeRunner());

        Assert.Equal(FlowRunStatus.Failed, first.Status);
        Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        Assert.Equal((FlowInstanceState.Done, FlowInstanceState.Done), (resumed.Instances["stage"].State, resumed.Instances["after"].State));
        Assert.DoesNotContain("stage+2", resumed.Instances.Keys);
    }

    /// <summary>
    /// A run's first session over its records, to its end, and a second that takes the run up from those records, to its end:
    /// how the first ended, the second's coordinator, and how the second ended.
    /// </summary>
    private static async Task<(FlowSessionEnd First, FlowCoordinator Resumed, FlowSessionEnd End)> TakenUpAgainAsync(WorkflowDefinition definition, FakeRunner first, FakeRunner then)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var cancel = TestContext.Current.CancellationToken;
        FlowSessionEnd ended;

        using (var records = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition)))
        {
            ended = await TestAdvice.Coordinator(definition, first, new RunnerFacts(), new JumpingClock(), records: records).EndsAsync(cancel);
        }

        using (var records = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition)))
        {
            var resumed = TestAdvice.Coordinator(
                definition,
                then,
                new RunnerFacts(),
                new JumpingClock(),
                records: records,
                resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!));

            return (ended, resumed, await resumed.EndsAsync(cancel));
        }
    }

    /// <summary>
    /// The instances a run holds are counted as it makes them, never again for each it is to make: a list of four, eight and
    /// twelve items, a step in each, takes work that grows as evenly as the list does - each operation of admission's queues
    /// one step (<see cref="DssHarness.Core.Work.Operation"/>). Red where the run is gone through for each step asked of its
    /// cap, where each record of an item made walks every step ready to start, and where an item whose work is over is looked
    /// at again in each round its loop stands open (FlowSchedule.Looked).
    /// </summary>
    [Fact]
    public async Task TheInstanceCap_IsAsked_InWorkLinearInTheRun()
    {
        const int Size = 4;
        var counted = new Dictionary<int, long>();
        var definition = Parse("""
            name: flow
            steps:
              - name: plan
                type: orient
              - name: items
                forEach: plan.list
                dependsOn: [plan]
                steps:
                  - name: work
                    type: orient
            """);

        foreach (var size in new[] { Size, 2 * Size, 3 * Size })
        {
            var list = new JsonArray([.. Enumerable.Range(0, size).Select(at => (JsonNode)at.ToString("D2", CultureInfo.InvariantCulture))]);
            var runner = new FakeRunner().On("plan", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["list"] = list }));
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

            counted[size] = await DssHarness.Core.Work.CountedAsync(async () =>
            {
                var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);
                Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
            }, operations: true);

            Assert.Equal(1 + size, runner.Started.Count);
        }

        _ = LinearWork.Grows(size => counted[size], Size, "a run of many items, a step of each asked of the run's cap");
    }

    /// <summary>
    /// A chain of handlers, each raised by the failure of the one before, the last passing its own failure over: every link
    /// decided and every ending settled up the chain to the first source's, in work linear in its length - counted at 10, 20
    /// and 30 links, then at 100, 200 and 300. At the cap each handler's visit is refused as it is raised and its failure
    /// raises the next; below it each runs and fails. Red where the work of a link grows with the links before it; the chain
    /// 100,000 long is the next row's.
    /// </summary>
    /// <param name="atTheCap">Whether the run's cap is met once the first source has run.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AChainOfHandlers_IsDecidedAndSettledLinkByLink_AtAnyLength(bool atTheCap)
    {
        foreach (var first in new[] { 10, 100 })
        {
            _ = await LinearWork.HoldsAsync(
                size =>
                {
                    var (coordinator, runner) = ChainRun(size, atTheCap);

                    return async () =>
                    {
                        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

                        // What the row reads of the run once it ended - every instance spelt for each read - is no step of the engine's.
                        _ = DssHarness.Core.Work.Uncounted(() =>
                        {
                            var last = DeepFlow.Name("h", size);
                            var made = coordinator.Instances;

                            Assert.Equal((FlowRunStatus.Done, last), (end.Status, Assert.Single(end.PassedOver)));
                            Assert.Equal((size + 1, atTheCap ? 1 : size + 1), (made.Count, runner.Started.Count));
                            Assert.Equal((FlowInstanceState.Failed, atTheCap ? HarnessExit.Refused : HarnessExit.CommandFailed), (made[last].State, made[last].Exit));

                            if (atTheCap)
                            {
                                Assert.Equal(CapRefusal($"what the ending of '{DeepFlow.Name("h", size - 1)}' raises", size + 1, 1), made[last].Error);
                            }

                            Assert.Equal(DeepFlow.Name("h", 1), made["source"].HandledBy);
                            Assert.All(Enumerable.Range(1, size - 1), level => Assert.Equal(DeepFlow.Name("h", level + 1), made[DeepFlow.Name("h", level)].HandledBy));
                            return true;
                        });
                    };
                },
                first);
        }
    }

    /// <summary>How many handlers the chain decided on a small stack holds.</summary>
    private const int ChainedHandlers = 20_000;

    /// <summary>
    /// The stack that chain is decided on, in bytes: thirteen for each handler, where the least frame a call makes on any
    /// processor this tool runs on takes sixteen - so a decision made inside the one before it, by however little code,
    /// spends the stack, and a chain longer on a larger stack would tell no more.
    /// </summary>
    private const int ChainStack = 256 * 1024;

    /// <summary>
    /// A long chain of handlers is decided link by link and never on the engine's stack, which a chain of
    /// <see cref="ChainedHandlers"/> would spend: run in a child on a stack of <see cref="ChainStack"/>, at the cap and below
    /// it, so an engine that decided a refused visit's failure, or the settling of the ending a handler answers, inside the
    /// call that refused or settled the one before ends that child, never this run. The child says the last handler's code
    /// as the number it is. Its engine is held as every engine the kit makes is (<see cref="TestAdvice.Coordinator"/>): each
    /// change against the steps the changes before it said, each set it keeps and each turn of its schedule at the cost of
    /// what changed, and the engine read whole once it is done with.
    /// </summary>
    [Fact]
    public async Task ALongChainOfHandlers_IsDecidedOnASmallStack()
        => Assert.Equal(
            new ChildRunAnswer(
                0,
                $"at the cap: Done, {DeepFlow.Name("h", ChainedHandlers)} passed over, {ChainedHandlers + 1} instances, 1 started, the last Failed {HarnessExit.Refused}\n"
                    + $"below it: Done, {DeepFlow.Name("h", ChainedHandlers)} passed over, {ChainedHandlers + 1} instances, {ChainedHandlers + 1} started, the last Failed {HarnessExit.CommandFailed}\n",
                string.Empty),
            await ChildRun.MethodAsync(typeof(FlowCoordinatorTests), nameof(ALongChain), TestContext.Current.CancellationToken));

    /// <summary>The child's side of <see cref="ALongChainOfHandlers_IsDecidedOnASmallStack"/>: the chain run at the cap and below it on a small stack, a line each.</summary>
    internal static string ALongChain() => TestThread.Run(
        () =>
        {
            var said = new StringBuilder();

            foreach (var atTheCap in new[] { true, false })
            {
                var (coordinator, runner) = ChainRun(ChainedHandlers, atTheCap);
                var end = coordinator.RunAsync(CancellationToken.None).GetAwaiter().GetResult();
                var last = coordinator.Instances[DeepFlow.Name("h", ChainedHandlers)];

                _ = said.Append(CultureInfo.InvariantCulture, $"{(atTheCap ? "at the cap" : "below it")}: {end.Status}, {string.Join(" ", end.PassedOver)} passed over, {coordinator.Instances.Count} instances, {runner.Started.Count} started, the last {last.State} {last.Exit}\n");
            }

            return said.ToString();
        },
        ChainStack);

    /// <summary>
    /// A coordinator over <see cref="HandlerChain"/> of <paramref name="size"/>, every step of it failing, with its runner. Its
    /// cap on the run's instances is 1 at the cap, and below it the instances the chain makes - its source and each handler -
    /// so no chain longer than the cap a workflow is given where it says none is refused for that cap.
    /// </summary>
    /// <param name="size">How many handlers.</param>
    /// <param name="atTheCap">Whether the run's cap is met once the first source has run.</param>
    private static (FlowCoordinator Coordinator, FakeRunner Runner) ChainRun(int size, bool atTheCap)
    {
        var runner = new FakeRunner().On("source", CapRed);

        for (var level = 1; level <= size; level++)
        {
            _ = runner.On(DeepFlow.Name("h", level), CapRed);
        }

        return (TestAdvice.Coordinator(HandlerChain(size, [("maxInstances", DeepFlow.Text(atTheCap ? "1" : (size + 1).ToString(CultureInfo.InvariantCulture)))]), runner, new RunnerFacts(), new JumpingClock()), runner);
    }

    /// <summary>
    /// Handlers that follow their source are found by the step they answer, never by going through the scope's steps for each:
    /// a chain of handlers behind a step skipped, each following the one before, and handlers on one step that ended done, all
    /// passed by, take work linear in how many there are, each read of the workflow's steps counted, and each entry of a
    /// step's handlers its record is written with counted too. Red where a scope's handlers are looked for among its
    /// declarations for each step answered (FlowCoordinator.HandlersAnswering), where whether another step took on a step's
    /// conversation is looked for among its scope's declarations at each change of the scope (FlowCoordinator.ResumedInstead),
    /// and where the handlers of one ending are decided one by one, its source's record written again with all of them for
    /// each (FlowCoordinator.RaiseFor).
    /// </summary>
    /// <param name="chain">Whether the handlers stand in a chain behind a skipped step, or side by side on one that ended done.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task HandlersThatFollowTheirSource_TakeWorkLinearInThem(bool chain)
        => _ = await LinearWork.HoldsAsync(
            size =>
            {
                var steps = new List<YamlNode>(size + 1)
                {
                    chain ? DeepFlow.Step("source", "orient", ("when", DeepFlow.Text("false"))) : DeepFlow.Step("source", "orient"),
                };

                for (var level = 1; level <= size; level++)
                {
                    var answers = chain && level > 1 ? DeepFlow.Name("h", level - 1) : "source";
                    steps.Add(DeepFlow.Step(DeepFlow.Name("h", level), "orient", ("on", DeepFlow.Map(("step", DeepFlow.Text(answers)), ("outcome", DeepFlow.Text(chain ? "end" : "failure"))))));
                }

                var coordinator = TestAdvice.Coordinator(DeepFlow.Looked(DeepFlow.Read(DeepFlow.List([.. steps]))), new FakeRunner(), new RunnerFacts(), new JumpingClock(), records: new HandlerEntriesCounted());

                return async () =>
                {
                    var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);
                    Assert.Equal((FlowRunStatus.Done, size + 1), (end.Status, DssHarness.Core.Work.Uncounted(() => coordinator.Instances.Count)));
                };
            },
            10);

    /// <summary>
    /// The handlers an answer fail passes by at a handler's bound are found by one set of the source's record, never by going
    /// through that record for each: build fails, raising fix and the other handlers; fix sends the run back, build fails
    /// again, fix is at its bound and the workflow's answer fail lets the failure stand, every other handler owed passed by -
    /// in work linear in how many there are, each operation of admission's queues one step
    /// (<see cref="DssHarness.Core.Work.Operation"/>). Red where each handler declared is looked for among the source's record
    /// (FlowCoordinator's answer fail at a bound), and where each record of a handler raised or started walks every step
    /// ready to start (FlowCoordinator.Snapshot).
    /// </summary>
    [Fact]
    public async Task HandlersAnAnswerFailPassesBy_TakeWorkLinearInThem()
        => _ = await LinearWork.HoldsAsync(
            size =>
            {
                var steps = new List<YamlNode>(size + 2)
                {
                    DeepFlow.Step("build", "orient", ("onFailure", DeepFlow.Text("stop"))),
                    DeepFlow.Step(
                        "fix",
                        "orient",
                        ("on", DeepFlow.Map(("step", DeepFlow.Text("build")), ("outcome", DeepFlow.Text("failure")))),
                        ("then", DeepFlow.Text("build")),
                        ("maxVisits", DeepFlow.Text("1")),
                        ("answers", DeepFlow.Map(("visitBound", DeepFlow.Map(("answer", DeepFlow.Text("fail"))))))),
                };

                for (var level = 1; level <= size; level++)
                {
                    steps.Add(DeepFlow.Step(DeepFlow.Name("h", level), "orient", ("on", DeepFlow.Map(("step", DeepFlow.Text("build")), ("outcome", DeepFlow.Text("failure"))))));
                }

                var coordinator = TestAdvice.Coordinator(DeepFlow.Looked(DeepFlow.Read(DeepFlow.List([.. steps]))), new FakeRunner().On("build", CapRed), new RunnerFacts(), new JumpingClock());

                return async () =>
                {
                    var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);
                    Assert.Equal(FlowRunStatus.Failed, end.Status);
                };
            },
            10,
            operations: true);

    /// <summary>Records that keep nothing and count, at each change of a step, each entry of that step's handlers it is written with.</summary>
    private sealed class HandlerEntriesCounted() : RecordsOver(null)
    {
        public override void Write(FlowChangeKind kind, FlowSnapshot snapshot, string? instance = null, string? from = null, string? to = null, int? attempt = null, string? detail = null)
        {
            if (kind == FlowChangeKind.Step && snapshot.Steps.FirstOrDefault(step => step.Instance == instance) is { Handlers: { } handlers })
            {
                foreach (var _ in handlers)
                {
                    DssHarness.Core.Work.Step();
                }
            }

            base.Write(kind, snapshot, instance, from, to, attempt, detail);
        }
    }

    /// <summary>
    /// The workflow of a step <c>source</c> and <paramref name="size"/> handlers after it, each on the failure of the one
    /// before (<see cref="DeepFlow.Name"/> <c>h</c>, from 1), the last passing its own failure over.
    /// </summary>
    /// <param name="size">How many handlers.</param>
    /// <param name="flowKeys">The workflow's other keys.</param>
    private static WorkflowDefinition HandlerChain(int size, (string Key, YamlNode Value)[] flowKeys)
    {
        var steps = new List<YamlNode>(size + 1) { DeepFlow.Step("source", "orient") };

        for (var level = 1; level <= size; level++)
        {
            var on = ("on", (YamlNode)DeepFlow.Map(("step", DeepFlow.Text(level == 1 ? "source" : DeepFlow.Name("h", level - 1))), ("outcome", DeepFlow.Text("failure"))));
            steps.Add(level == size
                ? DeepFlow.Step(DeepFlow.Name("h", level), "orient", on, ("onFailure", DeepFlow.Text("continue")))
                : DeepFlow.Step(DeepFlow.Name("h", level), "orient", on));
        }

        return DeepFlow.Read(DeepFlow.List([.. steps]), flowKeys);
    }

    /// <summary>
    /// What opening a group brings against a cap is known before it is asked, at any depth: groups 10, 1,000 and 100,000 deep,
    /// each opened whole in its turn, fit a cap of exactly what they hold, and the outermost asked for once more would bring the
    /// run to twice that - in work linear in the groups. Red where the steps of a group are gone through each time one around
    /// them is opened.
    /// </summary>
    [Fact]
    public void WhatAGroupBringsAgainstACap_IsKnown_InWorkLinearInTheDepth()
        => LinearWork.HoldsAtAnySize(
            size =>
            {
                var definition = DeepFlow.Read(DeepFlow.Nest(
                    size,
                    (level, inner) => [DeepFlow.Map(("name", DeepFlow.Text(DeepFlow.Name("g", level))), ("steps", inner))],
                    DeepFlow.Step("leaf", "orient"))) with
                {
                    MaxInstances = size + 1,
                };
                var places = FlowScope.Of(definition).All;

                return () =>
                {
                    var count = new FlowInstanceCaps.Count(new FlowInstanceCaps(definition));

                    foreach (var place in places)
                    {
                        Assert.Null(count.Passes(new FlowInstanceCaps.Asked(place, Whole: true)));
                        count.Add(place, 1);
                    }

                    Assert.Equal(2L * (size + 1), count.Passes(new FlowInstanceCaps.Asked(places[0], Whole: true))!.WouldBring);
                };
            },
            "what opening each group brings against the run's cap");
}
