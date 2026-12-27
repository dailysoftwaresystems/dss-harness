using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DssHarness.Core;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Repository;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Output;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>
/// The run's status, <c>workflow.json</c>, and its plan, <c>workflow-plan.jsonl</c>: written by one writer alone as each pass
/// of the engine ends - the status atomically, where anything but its time changed: the run's own status, times, progress and
/// waitingOn; the plan as a log of what turned: every place of the definition from the start, in the order of its numbers,
/// with its status, its first start and last finish, its seconds so far and its instances counted by state, never one of
/// them, and after it a line for each pass that turned a place, the entry of each it turned alone - and written by a
/// resume's first pass.
/// </summary>
public sealed class WorkflowStatusTests
{
    /// <summary>The one form a time is written in, and the one a test reads.</summary>
    private static readonly Regex SqlTime = new("""^\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}$""", RegexOptions.Compiled);

    private static WorkflowDefinition Parse(string text)
        => WorkflowFileParser.Parse("workflows/flow/flow.yml", text);

    /// <summary>The run's records, made whole in <paramref name="directory"/> under run <paramref name="run"/>.</summary>
    private static (HarnessFactory Harness, OrchestratorLayout Layout, FlowRunRecords Records) Records(string run, string directory, WorkflowDefinition definition, ManualClock clock)
    {
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(directory, directory), run);
        var context = FlowRunContext.Of(run, definition, startedAt: clock.GetUtcNow());
        return (harness, layout, new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, context, clock));
    }

    /// <summary>
    /// <paramref name="records"/>, the run's status and plan read from the disk as each pass of the engine ends, into
    /// <paramref name="read"/>: what a person reads of the run at the one moment it is written.
    /// </summary>
    private static PassEnds ReadAtEachPass(FlowRunRecords records, HarnessFactory harness, OrchestratorLayout layout, List<Seen> read)
        => new(records, () => read.Add(Read(harness, layout)));

    /// <summary>The run's status and its plan as the disk holds them.</summary>
    private static Seen Read(HarnessFactory harness, OrchestratorLayout layout)
        => new(harness.OrchestrationStore.ReadWorkflowStatus(layout)!, harness.OrchestrationStore.ReadWorkflowPlan(layout)!);

    /// <summary>The plan's entry of the step <paramref name="path"/> declares: the entry its place's number names.</summary>
    internal static WorkflowPlanStep At(WorkflowPlan plan, WorkflowDefinition definition, string path)
        => plan.Steps[FlowScope.Of(definition).All.Single(placed => placed.Path == path).Index];

    /// <summary>The plan of <paramref name="snapshot"/>'s run, whole, as its writer makes it of the run's counts.</summary>
    internal static WorkflowPlan PlanOf(WorkflowDefinition definition, FlowSnapshot snapshot, DateTimeOffset at)
        => WorkflowStatusWriter.PlanOf(FlowRunContext.Of("r1", definition, startedAt: at), snapshot, at);

    /// <summary>A time as the status writes it.</summary>
    private static string Written(DateTimeOffset at) => at.ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    /// <summary>
    /// A run's status and plan are made with the run: the status of schema 3, the run's own and nothing else; the plan a log
    /// whose first line says whose it is, the next every step of the definition, in the order of its places, each by its number
    /// with its status, times, seconds and instances counted, as the first pass leaves them, and each line after it the
    /// entries a pass turned.
    /// </summary>
    [Fact]
    public async Task AStatusAndAPlanAreMadeWithTheRun_EveryStepOfTheDefinitionFromTheStart_InThePlansLog()
    {
        using var temp = new TempDirectory();
        var clock = new ManualClock();
        var definition = Parse("""
            name: flow
            steps:
              - name: one
                type: orient
              - name: group
                dependsOn: [one]
                steps:
                  - name: two
                    type: orient
                  - name: three
                    type: orient
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition, clock);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, new DoneRunner(), new RunnerFacts(), clock, records: records);
            await coordinator.EndsAsync(TestContext.Current.CancellationToken);
        }

        var (status, plan) = Read(harness, layout);
        var now = Written(clock.GetUtcNow());
        var lines = harness.FileSystem.ReadAllText(layout.WorkflowPlanFile).Split('\n', StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(3, status.Schema);
        Assert.Equal(("r1", "flow", "Done"), (status.Run, status.Workflow, status.Status));
        Assert.Matches(SqlTime, Written(status.StartedAt));
        Assert.Matches(SqlTime, Written(status.FinishedAt!.Value));
        Assert.Null(status.WaitingOn);
        // The run's own alone: no step listed - its progress counts them.
        Assert.Equal(["schema", "run", "workflow", "status", "startedAt", "updatedAt", "finishedAt", "progress", "waitingOn"], JsonNode.Parse(harness.FileSystem.ReadAllText(layout.WorkflowStatusFile))!.AsObject().Select(member => member.Key));
        Assert.Equal(["one", "group", "two", "three"], plan.Steps.Select(step => step.Name));
        Assert.Equal([0, 1, 2, 3], plan.Steps.Select(step => step.Place));
        Assert.Equal([null, null, 1, 2], plan.Steps.Select(step => step.Parent));
        Assert.All(plan.Steps, step => Assert.Equal(("Done", new WorkflowInstances(Done: 1)), (step.Status, step.Instances)));
        Assert.Equal(new WorkflowPlanStep(0, "one", null, null, "Done", clock.GetUtcNow(), clock.GetUtcNow(), 0, new WorkflowInstances(Done: 1)), plan.Steps[0]);
        Assert.Equal(("r1", 1), (JsonNode.Parse(lines[0])!["run"]!.GetValue<string>(), JsonNode.Parse(lines[0])!["schema"]!.GetValue<int>()));
        Assert.Equal([0, 1, 2, 3], JsonNode.Parse(lines[1])!["put"]!.AsArray().Select(entry => entry!["place"]!.GetValue<int>()));
        // The first write of the plan is made as the pass that started the first step ends: that step runs, the rest have not started.
        Assert.Equal(["Running", "NotStarted", "NotStarted", "NotStarted"], JsonNode.Parse(lines[1])!["put"]!.AsArray().Select(entry => entry!["status"]!.GetValue<string>()));

        // Each later line puts what its pass turned: the one that turned the step 'two' done puts it so, once.
        Assert.Single(lines.Skip(2), line => line.Contains($"{{\"place\":2,\"name\":\"two\",\"parent\":1,\"status\":\"Done\",\"startedAt\":\"{now}\",", StringComparison.Ordinal));
    }

    /// <summary>
    /// Every step of the definition is in the status before anything of it runs, NotStarted, with no instance counted, its
    /// times null and no seconds - as the pass that started the first step ends.
    /// </summary>
    [Fact]
    public async Task EveryStepIsInTheStatusFromTheStart_NotStartedUntilOneOfItsInstancesRuns()
    {
        using var temp = new TempDirectory();
        var clock = new ManualClock();
        var definition = Parse("""
            name: flow
            steps:
              - name: gate
                type: orient
              - name: work
                type: reason
                prompt: work.md
                outputs: work.json
                dependsOn: [gate]
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition, clock);
        var runner = new HeldRunner();
        var read = new List<Seen>();

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: ReadAtEachPass(records, harness, layout, read));
            var session = coordinator.RunAsync(TestContext.Current.CancellationToken);
            await runner.StartedAsync("gate");
            runner.Complete("gate");
            runner.Complete("work");
            await coordinator.Ends(session);
        }

        var (before, plan) = read.First(seen => At(seen.Plan, definition, "gate").Status == "Running");

        Assert.Equal("Running", before.Status);
        Assert.Equal(new WorkflowPlanStep(1, "work", null, null, "NotStarted", null, null, 0, new WorkflowInstances()), At(plan, definition, "work"));
        Assert.Equal((1, 0, 1), (before.Progress.Steps, before.Progress.NotStarted, before.Progress.Running));
    }

    /// <summary>
    /// A step that runs more than once is counted by its instances together: its status theirs, each state's count, and its
    /// times and seconds those of them all - and a loop's own entry counts its own visits, never its items.
    /// </summary>
    [Fact]
    public async Task AStepThatRunsMoreThanOnce_CountsItsInstancesTogether()
    {
        using var temp = new TempDirectory();
        var clock = new ManualClock();
        var definition = Parse("""
            name: flow
            steps:
              - name: plan
                type: orient
              - name: round
                forEach: plan.list
                dependsOn: [plan]
                steps:
                  - name: check
                    type: orient
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition, clock);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(
                definition,
                new DoneRunner().On("plan", run => FlowStepResult.Ended(passed: true, 0, output: JsonNode.Parse("""{"list": ["a", "b"]}"""))),
                new RunnerFacts(),
                clock,
                records: records);
            await coordinator.EndsAsync(TestContext.Current.CancellationToken);
        }

        var (status, plan) = Read(harness, layout);

        Assert.Equal(("Done", new WorkflowInstances(Done: 2)), (At(plan, definition, "round.check").Status, At(plan, definition, "round.check").Instances));
        Assert.Equal(new WorkflowInstances(Done: 1), At(plan, definition, "round").Instances);
        Assert.Equal((6, 6), (status.Progress.Steps, status.Progress.Done));
        Assert.Null(status.WaitingOn);
    }

    /// <summary>
    /// What the run waits on is said in its status: how many questions are open, and before them the safe pause while it
    /// records and once it ended the session; null where it waits on nothing. The questions' own ids are in
    /// <c>questions.jsonl</c>. Red where either is left out beside the other (WorkflowStatusWriter.WaitingOf).
    /// </summary>
    [Fact]
    public async Task WhatTheRunWaitsOn_IsSaid_ItsOpenQuestionsCounted_AndItsPause()
    {
        using var temp = new TempDirectory();
        var clock = new ManualClock();
        var definition = Parse("""
            name: flow
            steps:
              - name: first
                type: pause
                question: which first?
                options: [stay, go]
              - name: second
                type: pause
                question: which second?
                options: [stay, go]
              - name: gate
                type: build
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition, clock);
        var runner = new HeldRunner();

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: records);
            var session = coordinator.RunAsync(TestContext.Current.CancellationToken);
            await runner.StartedAsync("gate");
            coordinator.RequestPause("interrupt");
            runner.Complete("gate");
            await coordinator.Ends(session);

            var paused = harness.OrchestrationStore.ReadWorkflowStatus(layout);

            Assert.NotNull(paused);
            Assert.Equal("Paused", paused.Status);
            Assert.Equal(["safe pause (interrupt)", "2 open questions"], paused.WaitingOn!);
            Assert.Equal(["q1", "q2"], harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Questions.Select(question => question.Id));

            Assert.True(coordinator.TryAnswer("q1", "go", null, out var problem), problem);
            var second = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

            Assert.Equal(FlowRunStatus.Paused, second.Status);
            Assert.Equal(["1 open question"], harness.OrchestrationStore.ReadWorkflowStatus(layout)!.WaitingOn!);

            Assert.True(coordinator.TryAnswer("q2", "go", null, out problem), problem);
            var third = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

            Assert.Equal(FlowRunStatus.Done, third.Status);
            Assert.Null(harness.OrchestrationStore.ReadWorkflowStatus(layout)!.WaitingOn);
        }
    }

    /// <summary>
    /// The status is of one size however many questions are open: 10, 20 and 30 items that each ask leave files of as many
    /// characters, every count in them of two digits. Red where the file names each question (WorkflowStatusWriter.WaitingOf).
    /// </summary>
    [Fact]
    public async Task TheStatus_IsOfOneSize_HoweverManyQuestionsAreOpen()
    {
        var sizes = new List<(int Questions, string Waits, int Length)>();

        foreach (var size in new[] { 10, 20, 30 })
        {
            using var temp = new TempDirectory();
            var clock = new ManualClock();
            var definition = Parse("""
                name: flow
                steps:
                  - name: plan
                    type: orient
                  - name: items
                    forEach: plan.list
                    dependsOn: [plan]
                    steps:
                      - name: ask
                        type: pause
                        question: which way?
                        options: [stay, go]
                """);
            var (harness, layout, records) = Records("r1", temp.Path, definition, clock);
            var list = new JsonObject { ["list"] = new JsonArray([.. Enumerable.Range(10, size).Select(at => (JsonNode)at.ToString(CultureInfo.InvariantCulture))]) };

            using (records)
            {
                var coordinator = TestAdvice.Coordinator(
                    definition,
                    new DoneRunner().On("plan", _ => FlowStepResult.Ended(passed: true, 0, output: list)),
                    new RunnerFacts(),
                    clock,
                    records: records);
                Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(TestContext.Current.CancellationToken)).Status);
                Assert.Equal(size, coordinator.OpenQuestions.Count);
            }

            sizes.Add((size, string.Join("; ", harness.OrchestrationStore.ReadWorkflowStatus(layout)!.WaitingOn!), harness.FileSystem.ReadAllText(layout.WorkflowStatusFile).Length));
        }

        Assert.Equal(["10 open questions", "20 open questions", "30 open questions"], sizes.Select(each => each.Waits));
        _ = Assert.Single(sizes.Select(each => each.Length).Distinct());
    }

    /// <summary>The status and the plan say nothing they must not: no prompt, no output, no path outside the run and no secret - what they say is safe to show to anyone who may see the run.</summary>
    [Fact]
    public async Task TheStatusHoldsNoPromptOutputPathOrSecret()
    {
        using var temp = new TempDirectory();
        var clock = new ManualClock();
        var definition = Parse("""
            name: flow
            steps:
              - name: plan
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition, clock);
        var runner = new DoneRunner().On("plan", run => FlowStepResult.Ended(passed: true, 0, output: JsonNode.Parse("""{"secret": "sk-live-123456", "prompt": "the full prompt text"}""")));

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: records);
            await coordinator.EndsAsync(TestContext.Current.CancellationToken);
        }

        var text = harness.FileSystem.ReadAllText(layout.WorkflowStatusFile) + harness.FileSystem.ReadAllText(layout.WorkflowPlanFile);

        Assert.DoesNotContain("sk-live-123456", text, StringComparison.Ordinal);
        Assert.DoesNotContain("the full prompt text", text, StringComparison.Ordinal);
        Assert.DoesNotContain("\"output\"", text, StringComparison.Ordinal);
    }

    /// <summary>
    /// A failure the recovery is at work on shows its step Recovering - its failed instance counted as one the recovery works
    /// on - and the progress counts it; once the recovery is done the step shows Failed again beside its visit that passed. A
    /// step whose instance still runs has no finish and no seconds yet.
    /// </summary>
    [Fact]
    public async Task AFailureTheRecoveryIsAtWorkOn_ShowsRecovering_AndARunningStepHasNoFinishYet()
    {
        using var temp = new TempDirectory();
        var clock = new ManualClock();
        var definition = Parse("""
            name: flow
            recover:
              onSuccess: failed-step
              onFailure: pause
              maxVisits: 2
              steps:
                - name: mend
                  type: orient
            steps:
              - name: build
                type: orient
                onFailure: recover
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition, clock);
        var runner = new HeldRunner();
        var read = new List<Seen>();
        var now = clock.GetUtcNow();

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: ReadAtEachPass(records, harness, layout, read));
            var session = coordinator.RunAsync(TestContext.Current.CancellationToken);

            await runner.StartedAsync("build");
            runner.Fail("build");
            await runner.StartedAsync("recover.mend");
            runner.Complete("recover.mend");
            await runner.StartedAsync("build+2");
            runner.Complete("build+2");
            await coordinator.Ends(session);
        }

        var (recovering, plan) = read.First(seen => At(seen.Plan, definition, "recover.mend").Status == "Running");
        var recovery = At(plan, definition, "recover");

        Assert.Equal(new WorkflowPlanStep(0, "build", null, null, "Recovering", now, now, 0, new WorkflowInstances(Recovering: 1, Failed: 1)), At(plan, definition, "build"));
        Assert.Equal((1, 1), (recovering.Progress.Recovering, recovering.Progress.Failed));
        Assert.Equal(
            (FlowScope.Recovery, (int?)null, FlowScope.Recovery, "Running", new WorkflowInstances(Running: 1)),
            (recovery.Name, recovery.Parent, recovery.In, recovery.Status, recovery.Instances));
        Assert.Equal(new WorkflowPlanStep(2, "mend", 1, null, "Running", now, null, 0, new WorkflowInstances(Running: 1)), At(plan, definition, "recover.mend"));

        var (recovered, after) = Read(harness, layout);

        Assert.Equal(new WorkflowPlanStep(0, "build", null, null, "Failed", now, now, 0, new WorkflowInstances(Done: 1, Failed: 1)), At(after, definition, "build"));
        Assert.Equal(0, recovered.Progress.Recovering);
    }

    /// <summary>
    /// A failure the recovery is at work on shows its step Recovering, and is counted so, wherever it stands - inside a group,
    /// or in a work item of a loop: the visit stands in the failure's own scope, and is a visit of the recovery there as at
    /// the flow's top.
    /// </summary>
    /// <param name="step">The path of the step that fails and is given to the recovery.</param>
    /// <param name="failed">The instance of it that fails.</param>
    /// <param name="mend">The step of the recovery's visit that works on it.</param>
    [Theory]
    [InlineData("work.build", "work.build", "work.recover.mend")]
    [InlineData("items.build", "items[0].build", "items[0].recover.mend")]
    public async Task AFailureInsideAGroupOrAWorkItemTheRecoveryIsAtWorkOn_ShowsRecovering(string step, string failed, string mend)
    {
        using var temp = new TempDirectory();
        var clock = new ManualClock();
        var definition = Parse("""
            name: flow
            recover:
              onSuccess: failed-step
              onFailure: pause
              maxVisits: 2
              steps:
                - name: mend
                  type: orient
            steps:
              - name: plan
                type: orient
              - name: work
                dependsOn: [plan]
                steps:
                  - name: build
                    type: orient
                    onFailure: recover
              - name: items
                forEach: plan.list
                dependsOn: [work]
                steps:
                  - name: build
                    type: orient
                    onFailure: recover
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition, clock);
        var runner = new HeldRunner();
        var read = new List<Seen>();

        using (records)
        {
            var session = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: ReadAtEachPass(records, harness, layout, read)).RunAsync(TestContext.Current.CancellationToken);

            runner.Complete("plan", new JsonObject { ["list"] = new JsonArray("a") });

            foreach (var build in new[] { "work.build", "items[0].build" }.Where(build => build != failed))
            {
                runner.Complete(build);
            }

            await runner.StartedAsync(failed);
            runner.Fail(failed);
            await runner.StartedAsync(mend);
            runner.Complete(mend);
            await runner.StartedAsync($"{failed}+2");
            runner.Complete($"{failed}+2");
            await session.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        }

        var (recovering, plan) = read.First(seen => seen.Status.Progress.Recovering > 0);

        Assert.Equal(("Recovering", new WorkflowInstances(Recovering: 1, Failed: 1)), (At(plan, definition, step).Status, At(plan, definition, step).Instances));
        Assert.Equal((1, 1), (recovering.Progress.Recovering, recovering.Progress.Failed));
        Assert.Equal(0, harness.OrchestrationStore.ReadWorkflowStatus(layout)!.Progress.Recovering);
    }

    /// <summary>
    /// A failure whose visit of the recovery the engine holds at work shows its step Recovering, by the engine's own rule of a
    /// visit at work (<see cref="FlowInstance.IsAtWork"/>): a visit a pause or a stop stopped - which runs again at the
    /// resume - is at work; a visit a plan update ended, in a work item it brought to rest, is over, and the step shows Failed.
    /// </summary>
    [Theory]
    [InlineData(null, "Recovering", 1)]
    [InlineData("u1", "Failed", 0)]
    public void AFailureWhoseRecoveryVisitIsStopped_ShowsRecoveringWhileTheVisitIsAtWork(string? endedFor, string shown, int recovering)
    {
        var at = new DateTimeOffset(2026, 11, 27, 10, 0, 0, TimeSpan.Zero);
        var definition = Parse("""
            name: flow
            recover:
              onSuccess: failed-step
              onFailure: pause
              maxVisits: 2
              steps:
                - name: mend
                  type: orient
            steps:
              - name: build
                type: orient
                onFailure: recover
            """);
        var snapshot = new FlowSnapshot(
            FlowRunStatus.Paused,
            null,
            new FlowBudgetRecord(0, 0, 0),
            0,
            null,
            [
                SnapshotStep("build", definition.PlaceOf("build"), "orient", group: false, FlowInstanceState.Failed, at, at),
                SnapshotStep("recover", definition.PlaceOf(FlowScope.Recovery), null, group: true, FlowInstanceState.Stopped, at, null, raisedBy: "build", endedFor: endedFor),
                SnapshotStep("recover.mend", definition.PlaceOf("recover.mend"), "orient", group: false, FlowInstanceState.Stopped, at, null, endedFor: endedFor),
            ],
            [])
        {
            Ids = OrchestrationKit.Spelt,
        };

        var status = WorkflowStatusWriter.StatusOf(FlowRunContext.Of("r1", definition, startedAt: at), snapshot, at);

        Assert.Equal(
            new WorkflowPlanStep(0, "build", null, null, shown, at, at, 0, new WorkflowInstances(Recovering: recovering == 1 ? 1 : null, Failed: 1)),
            At(PlanOf(definition, snapshot, at), definition, "build"));
        Assert.Equal(recovering, status.Progress.Recovering);
    }

    /// <summary>
    /// The plan names no instance, in a run whose records hold keys as in one an earlier release spelt: an entry for each place
    /// of the definition, the flow's recovery last - its own place in "recover", its step as many entries after it as it
    /// stands - each with what its instances together say.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ThePlan_IsAnEntryForEachPlace_AndNamesNoInstance_InAKeyedRunAsInAnEarlierReleasesRun(bool keyed)
    {
        var at = new DateTimeOffset(2026, 11, 27, 10, 0, 0, TimeSpan.Zero);
        var definition = Parse("""
            name: flow
            recover:
              onSuccess: failed-step
              onFailure: pause
              maxVisits: 2
              steps:
                - name: mend
                  type: orient
            steps:
              - name: build
                type: orient
                onFailure: recover
            """);
        var ids = new FlowInstanceTree(keyed);
        var build = ids.Member(null, "build", 1);
        var recover = ids.Member(null, FlowScope.Recovery, 1);
        var mend = ids.Member(recover, "mend", 1);
        var snapshot = new FlowSnapshot(
            FlowRunStatus.Paused,
            null,
            new FlowBudgetRecord(0, 0, 0),
            0,
            null,
            [
                SnapshotStep(build, definition.PlaceOf("build"), "orient", group: false, FlowInstanceState.Failed, at, at),
                SnapshotStep(recover, definition.PlaceOf(FlowScope.Recovery), null, group: true, FlowInstanceState.Stopped, at, null, raisedBy: build),
                SnapshotStep(mend, definition.PlaceOf("recover.mend"), "orient", group: false, FlowInstanceState.Stopped, at, null),
            ],
            [])
        {
            Ids = ids,
        };

        var plan = PlanOf(definition, snapshot, at);

        Assert.Equal(keyed, FlowInstanceId.IsKey(mend));
        Assert.Equal(
            [
                new WorkflowPlanStep(0, "build", null, null, WorkflowPlanStep.Recovering, at, at, 0, new WorkflowInstances(Recovering: 1, Failed: 1)),
                new WorkflowPlanStep(1, FlowScope.Recovery, null, FlowScope.Recovery, "Stopped", at, null, 0, new WorkflowInstances(Stopped: 1)),
                new WorkflowPlanStep(2, "mend", 1, null, "Stopped", at, null, 0, new WorkflowInstances(Stopped: 1)),
            ],
            plan.Steps);
        Assert.DoesNotContain(mend, JsonSerializer.Serialize(plan.Whole(), JsonStateFile.LineOptions), StringComparison.Ordinal);
    }

    /// <summary>
    /// A loop's own visits say how it stands: the instance one iteration of it is, recorded as one of the loop's step too,
    /// is no visit of the loop, so a loop one iteration of which ended and another runs is counted once, running - and a step
    /// one of whose instances ended and another runs has not finished.
    /// </summary>
    [Fact]
    public void ALoop_IsListedByItsOwnVisits_NeverByItsIterations()
    {
        var at = new DateTimeOffset(2026, 11, 27, 10, 0, 0, TimeSpan.Zero);
        var definition = Parse("""
            name: flow
            steps:
              - name: rounds
                repeat:
                  until: 'false'
                  maxIterations: 2
                steps:
                  - name: fix
                    type: orient
            """);
        var ids = new FlowInstanceTree(keyed: true);
        var rounds = ids.Member(null, "rounds", 1);
        var first = ids.IterationAt(rounds, 1);
        var second = ids.IterationAt(rounds, 2);
        var loop = definition.PlaceOf("rounds");
        var snapshot = new FlowSnapshot(
            FlowRunStatus.Running,
            null,
            new FlowBudgetRecord(0, 0, 0),
            0,
            null,
            [
                SnapshotStep(rounds, loop, null, group: true, FlowInstanceState.Running, at, null),
                SnapshotStep(first, loop, null, group: true, FlowInstanceState.Done, at, at),
                SnapshotStep(ids.Member(first, "fix", 1), definition.PlaceOf("rounds.fix"), "orient", group: false, FlowInstanceState.Done, at, at),
                SnapshotStep(second, loop, null, group: true, FlowInstanceState.Running, at, null),
                SnapshotStep(ids.Member(second, "fix", 1), definition.PlaceOf("rounds.fix"), "orient", group: false, FlowInstanceState.Running, at, null),
            ],
            [])
        {
            Ids = ids,
        };

        var plan = PlanOf(definition, snapshot, at);

        Assert.Equal(new WorkflowPlanStep(0, "rounds", null, null, nameof(FlowInstanceState.Running), at, null, 0, new WorkflowInstances(Running: 1)), At(plan, definition, "rounds"));
        Assert.Equal(new WorkflowPlanStep(1, "fix", 1, null, nameof(FlowInstanceState.Running), at, null, 0, new WorkflowInstances(Running: 1, Done: 1)), At(plan, definition, "rounds.fix"));
    }

    /// <summary>
    /// The plan is of the same size whatever the run's length, digits apart: a step of 10, 1,000 or 10,000 instances is one
    /// entry, which counts them - and an entry is of the same size however deep its step is declared, for it says where its
    /// group stands as how many entries back, the digits of its own number apart.
    /// </summary>
    [Fact]
    public void ThePlan_IsOfOneSize_HoweverManyInstancesItsStepsHave_AndHoweverDeepTheyAreDeclared()
    {
        var at = new DateTimeOffset(2026, 11, 27, 10, 0, 0, TimeSpan.Zero);
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: orient
            """);

        int SizeOf(int instances)
        {
            var steps = Enumerable.Range(1, instances).Select(visit => SnapshotStep(visit == 1 ? "build" : $"build+{visit.ToString(CultureInfo.InvariantCulture)}", definition.PlaceOf("build"), "orient", group: false, FlowInstanceState.Done, at, at)).ToList();
            var snapshot = new FlowSnapshot(FlowRunStatus.Done, at, new FlowBudgetRecord(0, 0, 0), 0, null, steps, []) { Ids = OrchestrationKit.Spelt };
            return JsonSerializer.Serialize(PlanOf(definition, snapshot, at).Whole(), JsonStateFile.LineOptions).Length + JsonSerializer.Serialize(WorkflowStatusWriter.StatusOf(FlowRunContext.Of("r1", definition, startedAt: at), snapshot, at), JsonStateFile.Options).Length;
        }

        string LeafOf(int depth)
        {
            var chain = FlowScopeTests.Chain(depth);
            var snapshot = new FlowSnapshot(FlowRunStatus.Running, null, new FlowBudgetRecord(0, 0, 0), 0, null, [], []) { Ids = OrchestrationKit.Spelt };
            return JsonSerializer.Serialize(At(PlanOf(chain, snapshot, at), chain, string.Join(".", Enumerable.Range(1, depth).Select(level => DeepFlow.Name("g", level)).Append("leaf"))) with { Place = 0 }, JsonStateFile.LineOptions);
        }

        // The total, its count done and the step's count done: three numbers, each a digit longer from one size to the next.
        Assert.Equal((3 * 2, 3 * 3), (SizeOf(1_000) - SizeOf(10), SizeOf(10_000) - SizeOf(10)));
        Assert.Equal(LeafOf(10), LeafOf(1_000));
    }

    /// <summary>
    /// The status is written where anything but its time differs from what was last written, and the plan where a count of it
    /// turned, never else: a pass that changed none of it - the same snapshot again, or one taken later with every count as it
    /// was - leaves both files as they were, one whose run status changed writes the status alone, and counts that turned
    /// with nothing the plan shows of them write no line. Red where an entry the same as the one written is written again
    /// (WorkflowStatusWriter.WritePlan).
    /// </summary>
    [Fact]
    public void APassThatChangesNothingOfTheStatus_WritesNothing()
    {
        using var temp = new TempDirectory();
        var clock = new ManualClock();
        var at = clock.GetUtcNow();
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: orient
            """);
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var writer = new WorkflowStatusWriter(harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition, startedAt: at));
        var plan = FlowStepTally.PlanOf([], OrchestrationKit.Spelt);
        var running = new FlowSnapshot(FlowRunStatus.Running, null, new FlowBudgetRecord(0, 0, 0), 0, null, [], []) { Ids = OrchestrationKit.Spelt, Plan = plan };
        harness.FileSystem.CreateDirectory(layout.Directory);

        writer.Write(running, at);
        var first = (harness.FileSystem.ReadAllText(layout.WorkflowStatusFile), harness.FileSystem.ReadAllText(layout.WorkflowPlanFile));
        writer.Write(running, at.AddSeconds(5));
        writer.Write(running with { BudgetGranted = 3, Recorded = [] }, at.AddSeconds(9));
        writer.Write(running with { Plan = FlowStepTally.PlanOf([], OrchestrationKit.Spelt) }, at.AddSeconds(9));

        Assert.Equal(first, (harness.FileSystem.ReadAllText(layout.WorkflowStatusFile), harness.FileSystem.ReadAllText(layout.WorkflowPlanFile)));

        writer.Write(running with { Status = FlowRunStatus.Paused }, at.AddSeconds(10));

        Assert.Equal(("Paused", at.AddSeconds(10)), (harness.OrchestrationStore.ReadWorkflowStatus(layout)!.Status, harness.OrchestrationStore.ReadWorkflowStatus(layout)!.UpdatedAt));
        Assert.Equal(first.Item2, harness.FileSystem.ReadAllText(layout.WorkflowPlanFile));

        // Counts that turned with nothing the plan shows of them - a later last finish at a place one of whose instances
        // runs still - write no line: the entry says what the one written says.
        var counts = FlowPlaceCounts.None with { Running = 1, Done = 1, Unfinished = 1, FirstStart = at, LastFinish = at };
        var turned = FlowPlan.Begun().With(0, counts);
        writer.Write(running with { Status = FlowRunStatus.Paused, Plan = turned }, at.AddSeconds(11));
        var shown = harness.FileSystem.ReadAllText(layout.WorkflowPlanFile);
        writer.Write(running with { Status = FlowRunStatus.Paused, Plan = turned.With(0, counts with { LastFinish = at.AddSeconds(12) }) }, at.AddSeconds(12));

        Assert.NotEqual(first.Item2, shown);
        Assert.Equal(shown, harness.FileSystem.ReadAllText(layout.WorkflowPlanFile));
    }

    /// <summary>
    /// A pass whose plan could not be written leaves the places it turned owed: the next pass's line puts them beside its own,
    /// so the plan read after it holds every change, never one a failed write lost. Red where the plan is taken as written
    /// before the store wrote it (WorkflowStatusWriter.WritePlan).
    /// </summary>
    [Fact]
    public void ThePlacesAPassThatCouldNotWriteThePlanTurned_AreWrittenByTheNextPass()
    {
        using var temp = new TempDirectory();
        var at = new ManualClock().GetUtcNow();
        var definition = Parse("""
            name: flow
            steps:
              - name: one
                type: orient
              - name: two
                type: orient
            """);
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var files = new StatusUnwritten(harness.FileSystem, layout.WorkflowStatusFile, layout.WorkflowPlanFile);
        var writer = new WorkflowStatusWriter(new OrchestrationStore(files, harness.Output), layout, FlowRunContext.Of("r1", definition, startedAt: at));
        var running = FlowPlaceCounts.None with { Running = 1, Unfinished = 1, FirstStart = at };
        var none = new FlowSnapshot(FlowRunStatus.Running, null, new FlowBudgetRecord(0, 0, 0), 0, null, [], []) { Ids = OrchestrationKit.Spelt, Plan = FlowPlan.Begun() };
        var oneRuns = none with { Plan = FlowPlan.Begun().With(0, running) };
        var bothRun = none with { Plan = FlowPlan.Begun().With(0, running).With(1, running) };
        harness.FileSystem.CreateDirectory(layout.Directory);

        writer.Write(none, at);
        files.Ended = true;
        Assert.Equal("the process ended", Assert.Throws<IOException>(() => writer.Write(oneRuns, at.AddSeconds(1))).Message);
        files.Ended = false;
        writer.Write(bothRun, at.AddSeconds(2));

        var lines = harness.FileSystem.ReadAllText(layout.WorkflowPlanFile).Split('\n', StringSplitOptions.RemoveEmptyEntries);

        // Its first line, the one that put every place, and one that puts both: the place the failed pass turned among them.
        Assert.Equal(3, lines.Length);
        Assert.Equal([0, 1], JsonNode.Parse(lines[2])!["put"]!.AsArray().Select(entry => entry!["place"]!.GetValue<int>()));
        Assert.Equal(PlanOf(definition, bothRun, at.AddSeconds(2)).Steps, harness.OrchestrationStore.ReadWorkflowPlan(layout)!.Steps);
    }

    /// <summary>
    /// No release kept the run's plan whole, so a file beside its log named as such a document would be is no plan: read as
    /// none, never taken away by the plan's writer, and the plan named by its log's own path. Red where it is read as an
    /// earlier release's plan (OrchestratorLayout.EarlierFileOf).
    /// </summary>
    [Fact]
    public void AFileBesideThePlansLogNamedAsAWholePlan_IsNeverReadAsThePlan_NorTakenAway()
    {
        using var temp = new TempDirectory();
        var at = new ManualClock().GetUtcNow();
        var definition = Parse("""
            name: flow
            steps:
              - name: one
                type: orient
            """);
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var none = new FlowSnapshot(FlowRunStatus.Running, null, new FlowBudgetRecord(0, 0, 0), 0, null, [], []) { Ids = OrchestrationKit.Spelt, Plan = FlowPlan.Begun() };
        var stray = Path.ChangeExtension(layout.WorkflowPlanFile, ".json");
        var strayText = JsonSerializer.Serialize(PlanOf(definition, none, at), JsonStateFile.LineOptions);
        harness.FileSystem.CreateDirectory(layout.Directory);
        File.WriteAllText(stray, strayText);

        Assert.Null(harness.OrchestrationStore.ReadWorkflowPlan(layout));
        Assert.Equal(layout.WorkflowPlanFile, harness.OrchestrationStore.StandsIn(layout.WorkflowPlanFile));

        new WorkflowStatusWriter(harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition, startedAt: at)).Write(none, at);

        Assert.Equal(strayText, File.ReadAllText(stray));
        Assert.Equal(PlanOf(definition, none, at).Steps, harness.OrchestrationStore.ReadWorkflowPlan(layout)!.Steps);
    }

    /// <summary>
    /// The plan is a view of what the run's state holds, read by no engine: where its log stands and does not read as one - a
    /// line a person changed, with a whole line after it, so no torn last line - the next session's writer makes it again
    /// whole of the plan it holds, says so as a warning naming the file and why, and the log reads as that plan; never
    /// refused, which would end every session of the run over it. Red where the store refuses it as it refuses a record that
    /// is the truth of what it holds (OrchestrationStore.WriteWorkflowPlan).
    /// </summary>
    [Fact]
    public void APlanLogThatDoesNotRead_IsMadeAgainWholeByTheNextWrite_ToldWhy()
    {
        using var temp = new TempDirectory();
        var clock = new ManualClock();
        var at = clock.GetUtcNow();
        var definition = Parse("""
            name: flow
            steps:
              - name: one
                type: orient
              - name: two
                type: orient
            """);
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var context = FlowRunContext.Of("r1", definition, startedAt: at);
        var none = new FlowSnapshot(FlowRunStatus.Running, null, new FlowBudgetRecord(0, 0, 0), 0, null, [], []) { Ids = OrchestrationKit.Spelt, Plan = FlowPlan.Begun() };
        var running = none with { Plan = FlowPlan.Begun().With(0, FlowPlaceCounts.None with { Running = 1, Unfinished = 1, FirstStart = at }) };
        var done = none with { Plan = FlowPlan.Begun().With(0, FlowPlaceCounts.None with { Done = 1, FirstStart = at, LastFinish = at.AddSeconds(2) }) };
        harness.FileSystem.CreateDirectory(layout.Directory);

        var first = new WorkflowStatusWriter(harness.OrchestrationStore, layout, context);
        first.Write(none, at);
        first.Write(running, at.AddSeconds(1));
        var lines = harness.FileSystem.ReadAllText(layout.WorkflowPlanFile).Split('\n', StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(3, lines.Length);
        File.WriteAllText(layout.WorkflowPlanFile, $"{lines[0]}\nnull\n{lines[2]}\n");

        var output = Substitute.For<IHarnessOutput>();
        new WorkflowStatusWriter(new OrchestrationStore(harness.FileSystem, output), layout, context).Write(done, at.AddSeconds(2));

        output.Received(1).Warn(DssHarness.Core.Hosts.ToolPackage.Id, $"'{layout.WorkflowPlanFile}' is {OrchestrationStore.WorkflowPlanKind}, and does not read as one: line 2: it holds null. It is made again whole, of the record as its writer holds it: no engine reads it.");
        output.ReceivedWithAnyArgs(1).Warn(default!, default!);

        // Made again whole: its first line and one that puts every place, as the writer holds the plan.
        Assert.Equal(2, harness.FileSystem.ReadAllText(layout.WorkflowPlanFile).Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
        Assert.Equal(PlanOf(definition, done, at.AddSeconds(2)).Steps, harness.OrchestrationStore.ReadWorkflowPlan(layout)!.Steps);
    }

    /// <summary>
    /// The plan is said again as the very plan said before where no count of it changed - a step put and taken off again, or
    /// one taken off and put back as it stood - so its writer knows by the plan alone that nothing of it changed; a change
    /// puts again the counts of its place alone, and the plan says that place alone turned since the one said before - and,
    /// of a plan made of no other, a place the one before held counts at and it holds none. Red where that place is left
    /// out (FlowPlan.TurnedSince).
    /// </summary>
    [Fact]
    public void ThePlan_IsThePlanSaidBefore_WhereNoCountOfItChanged_AndAChangeTurnsItsOwnPlaceAlone()
    {
        var at = new DateTimeOffset(2026, 11, 27, 10, 0, 0, TimeSpan.Zero);
        var definition = Parse("""
            name: flow
            steps:
              - name: one
                type: orient
              - name: two
                type: orient
            """);
        var one = SnapshotStep("one", definition.PlaceOf("one"), "orient", group: false, FlowInstanceState.Done, at, at);
        var two = SnapshotStep("two", definition.PlaceOf("two"), "orient", group: false, FlowInstanceState.Running, at, null);
        var tally = new FlowStepTally(OrchestrationKit.Spelt);
        tally.Put(one);
        tally.Put(two);
        var said = tally.Plan();

        tally.Take(two);
        tally.Put(two);
        tally.Put(SnapshotStep("one+2", definition.PlaceOf("one"), "orient", group: false, FlowInstanceState.Done, at, at));
        tally.Take(SnapshotStep("one+2", definition.PlaceOf("one"), "orient", group: false, FlowInstanceState.Done, at, at));

        Assert.Same(said, tally.Plan());

        tally.Take(two);
        tally.Put(two with { State = FlowInstanceState.Done, FinishedAt = at });
        var next = tally.Plan();

        Assert.NotSame(said, next);
        Assert.Same(said.At(0), next.At(0));
        Assert.Equal([1], next.TurnedSince(said));
        Assert.Empty(next.TurnedSince(next));

        // Of a plan made of no other, what turned is told by the two compared place by place: a place the one before holds
        // counts at and this none among them.
        Assert.Equal([1], FlowStepTally.PlanOf([one], OrchestrationKit.Spelt).TurnedSince(FlowStepTally.PlanOf([one, two], OrchestrationKit.Spelt)));
        Assert.Equal(new WorkflowInstances(Done: 1), WorkflowStatusWriter.EntryOf(definition.PlaceOf("two")!, next.At(1)).Instances);
    }

    /// <summary>
    /// What a person reads of an id the run's records name: its whole spelling where the run's tree reads it, and the id as
    /// the record names it where the tree cannot - a key no link of the run's holds, which a refusal of a damaged record
    /// still names to say what is wrong.
    /// </summary>
    [Fact]
    public void AnIdIsSaidByItsSpelling_AndAKeyTheTreeCannotReadAsTheRecordNamesIt()
    {
        var keyed = new FlowInstanceTree(keyed: true);
        var loop = keyed.Member(null, "rounds", 2);
        var iteration = keyed.IterationAt(loop, 3);
        var spelt = new FlowInstanceTree(keyed: false);
        var unheld = new FlowInstanceTree(keyed: true).Member(null, "elsewhere", 1);

        Assert.Equal("rounds+2#3", keyed.Said(iteration));
        Assert.Equal(unheld, keyed.Said(unheld));
        Assert.Equal("a.rounds+2#3", spelt.Said("a.rounds+2#3"));
        Assert.Equal("not an id!", spelt.Said("not an id!"));
    }

    /// <summary>
    /// The plan is written by what turned: a pass costs the places it turned, never the definition's size - over a definition
    /// of 10 places and of 1,000 alike, ten passes that each turn one place take the same steps, and the log holds a line for
    /// each, which puts that place alone, after the line that put every place as the writer first wrote. Red where a pass
    /// makes the plan whole again (WorkflowStatusWriter.WritePlan).
    /// </summary>
    [Fact]
    public void ThePlan_IsWrittenByWhatTurned_APassCostsThePlacesItTurned_NeverTheDefinitionsSize()
    {
        const int Passes = 10;
        var at = new DateTimeOffset(2026, 12, 21, 10, 0, 0, TimeSpan.Zero);

        (long Steps, string Lines) Written(int declared)
        {
            using var temp = new TempDirectory();
            var definition = Parse("name: flow\nsteps:\n" + string.Concat(Enumerable.Range(0, declared).Select(place => $"  - name: s{place.ToString("D4", CultureInfo.InvariantCulture)}\n    type: orient\n")));
            var harness = new HarnessFactory();
            var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
            var writer = new WorkflowStatusWriter(harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition, startedAt: at));
            var tally = new FlowStepTally(OrchestrationKit.Spelt);
            var running = new FlowSnapshot(FlowRunStatus.Running, null, new FlowBudgetRecord(0, 0, 0), 0, null, [], []) { Ids = OrchestrationKit.Spelt };
            harness.FileSystem.CreateDirectory(layout.Directory);

            writer.Write(running with { Plan = tally.Plan() }, at);

            var passes = Enumerable.Range(0, Passes).Select(pass =>
            {
                var name = $"s{pass.ToString("D4", CultureInfo.InvariantCulture)}";
                tally.Put(SnapshotStep(name, definition.PlaceOf(name), "orient", group: false, FlowInstanceState.Done, at, at));
                return running with { Plan = tally.Plan() };
            }).ToList();
            var steps = Work.Counted(() =>
            {
                foreach (var pass in passes)
                {
                    writer.Write(pass, at);
                }
            });
            var lines = harness.FileSystem.ReadAllText(layout.WorkflowPlanFile).Split('\n', StringSplitOptions.RemoveEmptyEntries);

            Assert.Equal(2 + Passes, lines.Length);
            Assert.Equal(declared, JsonNode.Parse(lines[1])!["put"]!.AsArray().Count);
            return (steps, string.Join(" ", lines.Skip(2).Select(line => string.Join(",", JsonNode.Parse(line)!["put"]!.AsArray().Select(entry => entry!["place"]!.GetValue<int>())))));
        }

        var small = Written(10);

        Assert.Equal("0 1 2 3 4 5 6 7 8 9", small.Lines);
        Assert.True(small.Steps > 0, "a pass that turns a place takes a step");
        Assert.Equal(small, Written(1_000));
    }

    /// <summary>
    /// A line of the plan puts some entries, each right, each once, each at a place the plan holds or the next after them all:
    /// so an entry's number in the plan is its place's, and a reader takes each place's last entry by it.
    /// </summary>
    [Fact]
    public void ALineOfThePlan_PutsSome_EachRightAndAtAPlaceThePlanHoldsOrTheNext()
    {
        var at = new DateTimeOffset(2026, 12, 21, 10, 0, 0, TimeSpan.Zero);
        static WorkflowPlanStep Entry(int place, string name = "s") => new(place, name, null, null, "NotStarted", null, null, 0, new WorkflowInstances());
        var plan = WorkflowPlan.Begun("r1").Put([Entry(0), Entry(1)], at);

        Assert.Equal(
            [
                "it makes and changes nothing",
                "the plan's entry 2 names no step",
                "the plan's entry -1 is at no place, for a place's number is 0 or more",
                "the plan's entry 3 is put out of the order of the places, or twice",
                "the plan's entry 1 is put out of the order of the places, or twice",
                "the plan's entry 1 names its parent 2 entries before it, where no step stands",
                null,
                null,
            ],
            new WorkflowPlanStep[][] { [], [Entry(2, " ")], [Entry(-1)], [Entry(3)], [Entry(1), Entry(1)], [Entry(1) with { Parent = 2 }], [Entry(1), Entry(2), Entry(3)], [Entry(0)] }
                .Select(put => new WorkflowPlanChange(at, put).Problem(plan)));
    }

    /// <summary>The run's status and its plan, as a person reads them at one moment.</summary>
    /// <param name="Status">The status.</param>
    /// <param name="Plan">The plan.</param>
    internal sealed record Seen(WorkflowStatus Status, WorkflowPlan Plan);

    /// <summary>One instance as the engine's snapshot holds it, with what a test of the status sets and nothing else.</summary>
    internal static FlowSnapshotStep SnapshotStep(string instance, FlowScope.Placed step, string? type, bool group, FlowInstanceState state, DateTimeOffset started, DateTimeOffset? finished, string? raisedBy = null, string? endedFor = null)
        => new(
            instance,
            step,
            type,
            group,
            state,
            Attempt: 1,
            Visit: 1,
            started,
            finished,
            Exit: null,
            Error: null,
            SkippedBecause: null,
            NotRunBecause: null,
            Failure: null,
            EndedByQuestion: null,
            Agent: null,
            Made: null,
            Question: null,
            Handoff: null,
            Output: null,
            FlowValue.Missing,
            Index: null,
            Iteration: null,
            Answers: [],
            WaitsOn: [],
            RaisedBy: raisedBy,
            EndedFor: endedFor);

    /// <summary>
    /// A resume writes the status from the run's state and its step records as its first pass ends, so after a crash it is
    /// behind for a pass at most: the crash lands the gate's start in the records and ends the process within the first
    /// pass, before any status is written, and the resumed session's first pass end says the gate's start the records hold.
    /// </summary>
    [Fact]
    public async Task AResumeWritesTheStatus_AsItsFirstPassEnds()
    {
        using var temp = new TempDirectory();
        var clock = new ManualClock();
        var definition = Parse("""
            name: flow
            steps:
              - name: gate
                type: build
              - name: after
                type: orient
                dependsOn: [gate]
            """);
        var (harness, layout, made) = Records("r1", temp.Path, definition, clock);

        // Only its harness and layout are taken: the records it made hold the run's event log, which one writer holds at a
        // time, so they let it go before the records the crash ends open it.
        made.Dispose();

        var ended = new StatusUnwritten(harness.FileSystem, layout.WorkflowStatusFile, layout.WorkflowPlanFile);
        var records = new FlowRunRecords(ended, new OrchestrationStore(ended, harness.Output), layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock);
        var crashing = new CrashingRecords(records, _ => false, picksStep: (instance, to) => instance == "gate" && to == nameof(FlowInstanceState.Running));
        var runner = new HeldRunner();

        using (records)
        {
            _ = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: crashing).RunAsync(TestContext.Current.CancellationToken);
            await runner.StartedAsync("gate");

            // The crash: the gate's start is in the records, and the process ends before a status or a plan of it is written.
            Assert.True(crashing.Ended);
            ended.Ended = true;
        }

        // The crash came within the first pass, and a status and a plan are written as a pass ends (FlowRunRecords.Write): none is there.
        Assert.Equal(nameof(FlowInstanceState.Running), harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "gate").State);
        Assert.Null(harness.OrchestrationStore.ReadWorkflowStatus(layout));
        Assert.Null(harness.OrchestrationStore.ReadWorkflowPlan(layout));

        var taken = new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!);
        var (_, _, again) = Records("r1", temp.Path, definition, clock);
        var read = new List<Seen>();

        using (again)
        {
            var coordinator = TestAdvice.Coordinator(definition, new DoneRunner(), new RunnerFacts(), clock, resume: taken, records: ReadAtEachPass(again, harness, layout, read));
            var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

            Assert.Equal(FlowRunStatus.Done, end.Status);
        }

        // The first pass's end says the start the records hold, which no plan the crash left said.
        Assert.Equal(At(harness.OrchestrationStore.ReadWorkflowPlan(layout)!, definition, "gate").StartedAt, At(read[0].Plan, definition, "gate").StartedAt);
        Assert.NotNull(At(read[0].Plan, definition, "gate").StartedAt);

        var (status, plan) = Read(harness, layout);

        Assert.Equal("Done", status.Status);
        Assert.Equal(("Done", new WorkflowInstances(Done: 1), new WorkflowInstances(Done: 1)), (At(plan, definition, "gate").Status, At(plan, definition, "gate").Instances, At(plan, definition, "after").Instances));
    }

    /// <summary>A disk that writes no status and no plan once <see cref="Ended"/>: what a process that ended leaves of the status and the plan it owed.</summary>
    private sealed class StatusUnwritten(IFileSystem inner, string status, string plan) : PassThroughFileSystem(inner)
    {
        /// <summary>Whether the process has ended.</summary>
        public bool Ended { get; set; }

        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            Refused(path);
            base.WriteAtomic(path, write, cancellationToken);
        }

        public override IAppendFile OpenForAppend(string path)
        {
            Refused(path);
            return base.OpenForAppend(path);
        }

        private void Refused(string path)
        {
            if (Ended && (string.Equals(path, status, StringComparison.Ordinal) || string.Equals(path, plan, StringComparison.Ordinal)))
            {
                throw new IOException("the process ended");
            }
        }
    }

    /// <summary>
    /// A step whose only instance was drawn ended - skipped where its when read false, or not run where what it waits on
    /// failed - has finished: its time is when it was drawn, never left null as though it had not ended.
    /// </summary>
    [Fact]
    public async Task AStepDrawnEnded_HasFinished()
    {
        using var temp = new TempDirectory();
        var clock = new ManualClock();
        var definition = Parse("""
            name: flow
            steps:
              - name: one
                type: orient
              - name: two
                type: orient
                when: 'false'
                dependsOn: [one]
              - name: three
                type: orient
              - name: four
                type: orient
                dependsOn: [three]
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition, clock);
        var runner = new DoneRunner().On("three", _ => FlowStepResult.Ended(passed: false, DssHarness.Core.Results.HarnessExit.CommandFailed, error: "no"));

        using (records)
        {
            await TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: records).EndsAsync(TestContext.Current.CancellationToken);
        }

        var plan = harness.OrchestrationStore.ReadWorkflowPlan(layout)!;

        var (two, four) = (At(plan, definition, "two"), At(plan, definition, "four"));

        Assert.Equal(("Skipped", "NotRun"), (two.Status, four.Status));
        Assert.Equal((clock.GetUtcNow(), clock.GetUtcNow()), (two.FinishedAt, four.FinishedAt));
    }

    /// <summary>A runner that answers every step as asked, holding open any step whose test wants to time it.</summary>
    private sealed class DoneRunner : IFlowStepRunner
    {
        private readonly Dictionary<string, Func<FlowStepRun, FlowStepResult>> _scripts = new(StringComparer.Ordinal);

        public List<string> Started { get; } = [];

        public DoneRunner On(string step, Func<FlowStepRun, FlowStepResult> script)
        {
            _scripts[step] = script;
            return this;
        }

        public Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
        {
            Started.Add(run.Spelling);
            return Task.FromResult(_scripts.TryGetValue(run.Step.Name, out var script) ? script(run) : FlowStepResult.Ended(passed: true, 0));
        }

        public Task<string?> HandoffAsync(FlowStepRun run, CancellationToken cancellationToken)
            => Task.FromResult<string?>(null);
    }

    /// <summary>A runner that holds every step open until its test completes it.</summary>
    private sealed class HeldRunner : IFlowStepRunner, IHoldsStepStarts
    {
        private readonly Dictionary<string, StepStarts.Gate<FlowStepResult>> _gates = new(StringComparer.Ordinal);
        private readonly StepStarts _starts = new();

        /// <summary>Waits until the coordinator has asked for <paramref name="instance"/> once, failing as soon as the session it waits in ended without it (<see cref="StepStarts"/>).</summary>
        public RunWait<string> StartedAsync(string instance)
            => _starts.WaitAsync(instance);

        /// <summary>Waits until the coordinator has asked for <paramref name="instance"/> once in <paramref name="session"/>, driven on another thread, failing as soon as it ended without it (<see cref="StepStarts"/>).</summary>
        public RunWait<string> StartedAsync(string instance, Task session)
            => _starts.WaitAsync(instance, session);

        /// <inheritdoc/>
        public StepStarts Starts => _starts;

        public void Complete(string instance, JsonObject? output = null)
        {
            lock (_gates)
            {
                if (!_gates.TryGetValue(instance, out var gate))
                {
                    gate = new StepStarts.Gate<FlowStepResult>(_starts);
                    _gates.Add(instance, gate);
                }

                gate.TrySetResult(FlowStepResult.Ended(passed: true, 0, output: output));
            }
        }

        public void Fail(string instance)
        {
            lock (_gates)
            {
                if (!_gates.TryGetValue(instance, out var gate))
                {
                    gate = new StepStarts.Gate<FlowStepResult>(_starts);
                    _gates.Add(instance, gate);
                }

                gate.TrySetResult(FlowStepResult.Ended(passed: false, DssHarness.Core.Results.HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)"));
            }
        }

        public Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
        {
            StepStarts.Gate<FlowStepResult>? gate;

            lock (_gates)
            {
                if (!_gates.TryGetValue(run.Spelling, out gate))
                {
                    gate = new StepStarts.Gate<FlowStepResult>(_starts);
                    _gates.Add(run.Spelling, gate);
                }
            }

            _starts.Made(run.Spelling);

            return gate.Hand(cancellationToken);
        }

        public Task<string?> HandoffAsync(FlowStepRun run, CancellationToken cancellationToken)
            => Task.FromResult<string?>(null);
    }

    /// <summary>The facts every run of these tests asks of its runners.</summary>
    private sealed class RunnerFacts : IFlowRunnerFacts
    {
        public bool WritesTree(string runner) => false;
    }
}
