using System.Text.Json.Nodes;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// The planning of a plan update: the step the <c>amend</c> block names raised by an update alone, in the newest
/// instance of its scope and ahead of everything else; the run held while the update is under way - nothing started
/// outside that scope, what is in flight untouched; <c>then</c> followed by the redirect's machinery inside that
/// scope; the updated plan standing when the scope has come to rest; <c>{update.cause}</c> and its two fellows
/// filled in the prompts of the scope, and the sentence that says none is under way outside one; an update queued
/// behind one under way, taken in the order given; a failed planning step's <c>onFailure</c> deciding, an update
/// given up with the hold ended and the record saying no plan holds the change; and the whole of it across a crash
/// and a safe pause. All over fake step runners and the run's real records in a directory of their own.
/// </summary>
public sealed class FlowPlanUpdateTests
{
    /// <summary>Every bound a test of a session waits for: a session that hangs fails the test rather than the run's minutes.</summary>
    private static readonly TestBound Bound = TestBound.Hang;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// The flow these tests update the plan of: a planning block whose <c>planupdate</c> step is raised by an update
    /// alone - beside <c>plan</c>, its ordinary planner, and <c>check</c>, the step the block's <c>then</c> names -
    /// a pause the block ends at, a pause after it, and a step after that, held by an update as it is outside the
    /// scope.
    /// </summary>
    private const string Flow = """
        name: flow
        inputs:
          - name: request
        steps:
          - name: ask
            type: pause
            question: '{input.request}'
            options: [stay, go]
          - name: planning
            dependsOn: [ask]
            gather: [scope]
            steps:
              - name: plan
                type: reason
                agent: planner
                prompt: plan.md
                outputs: plan.json
              - name: planupdate
                type: reason
                agent: planner
                prompt: plan.md
                outputs: plan.json
              - name: check
                type: orient
                dependsOn: [plan]
              - name: probe
                type: pause
                question: 'cause: {update.cause}|since: {update.since}|work: {update.work}'
                options: [stay, go]
                dependsOn: [check]
          - name: gate
            type: pause
            question: held?
            options: [stay, go]
            dependsOn: [planning]
          - name: later
            type: orient
            dependsOn: [gate]
        """;

    /// <summary>The flow without its probe, for the tests that drive an update whole without a pause inside the scope.</summary>
    internal const string Lean = """
        name: flow
        inputs:
          - name: request
        steps:
          - name: ask
            type: pause
            question: '{input.request}'
            options: [stay, go]
          - name: planning
            dependsOn: [ask]
            gather: [scope]
            steps:
              - name: plan
                type: reason
                agent: planner
                prompt: plan.md
                outputs: plan.json
              - name: planupdate
                type: reason
                agent: planner
                prompt: plan.md
                outputs: plan.json
              - name: check
                type: orient
                dependsOn: [plan]
          - name: gate
            type: pause
            question: held?
            options: [stay, go]
            dependsOn: [planning]
          - name: later
            type: orient
            dependsOn: [gate]
        """;

    /// <summary>
    /// The flow of <see cref="Lean"/> whose last step, <c>later</c>, is a reason step at the top level, outside every
    /// group: a safe pause hands it off, and no group stands open over it.
    /// </summary>
    private const string ReasoningLast = """
        name: flow
        inputs:
          - name: request
        steps:
          - name: ask
            type: pause
            question: '{input.request}'
            options: [stay, go]
          - name: planning
            dependsOn: [ask]
            gather: [scope]
            steps:
              - name: plan
                type: reason
                agent: planner
                prompt: plan.md
                outputs: plan.json
              - name: planupdate
                type: reason
                agent: planner
                prompt: plan.md
                outputs: plan.json
              - name: check
                type: orient
                dependsOn: [plan]
          - name: gate
            type: pause
            question: held?
            options: [stay, go]
            dependsOn: [planning]
          - name: later
            type: reason
            agent: builder
            prompt: later.md
            outputs: later.json
            dependsOn: [gate]
        """;

    /// <summary>The flow of <see cref="Lean"/> with a handler of <c>later</c>'s ending done: <c>tell</c>, raised by that ending alone.</summary>
    private const string Telling = Lean + """

          - name: tell
            type: orient
            on:
              step: later
              outcome: success
        """;

    /// <summary>The flow of <see cref="Lean"/> whose planning step gives a failed update up: <c>onFailure: continue</c>.</summary>
    private static WorkflowDefinition GivingUp => Deciding(Parse(Lean), "planupdate", "continue");

    /// <summary><paramref name="definition"/> with the failure of the step <paramref name="name"/> of its planning decided by <paramref name="policy"/>, its <c>onFailure</c>.</summary>
    private static WorkflowDefinition Deciding(WorkflowDefinition definition, string name, string policy)
        => definition with
        {
            Steps = [.. definition.Steps.Select(step => step.Name == "planning"
                ? step with { Steps = [.. step.Steps.Select(inner => inner.Name == name ? inner with { OnFailure = policy } : inner)] }
                : step)],
        };

    internal static WorkflowDefinition Parse(string text)
        => WorkflowFileParser.Parse("workflows/flow/flow.yml", text) with
        {
            Amend = new FlowAmend("request", 5, null, "planning.planupdate", "check", "planning.scope", "later", "later", "later", null),
        };

    /// <summary>The run's records in a directory of their own.</summary>
    internal static (HarnessFactory Harness, OrchestratorLayout Layout, FlowRunRecords Records) Records(string run, string directory, WorkflowDefinition definition)
    {
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(directory, directory), run);
        return (harness, layout, new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of(run, definition)));
    }

    /// <summary>A runner that answers each step as its test scripted it, holds one open where the test asks, and tells the test each start.</summary>
    internal sealed class FakeRunner : IFlowStepRunner, IHoldsStepStarts, IKeepsStarts
    {
        private readonly Dictionary<string, Func<FlowStepRun, FlowStepResult>> _scripts = new(StringComparer.Ordinal);
        private readonly Dictionary<string, StepStarts.Gate<FlowStepResult>> _gates = new(StringComparer.Ordinal);
        private readonly StepStarts _starts = new();

        /// <summary>Every instance asked, in the order the coordinator started it.</summary>
        public List<string> Started { get; } = [];

        /// <inheritdoc/>
        System.Collections.IList IKeepsStarts.Started => Started;

        /// <summary>Waits until the coordinator has asked for <paramref name="instance"/> once, failing as soon as the session it waits in ended without it (<see cref="StepStarts"/>).</summary>
        public RunWait<string> StartedAsync(string instance)
            => _starts.WaitAsync(instance);

        /// <summary>Waits until the coordinator has asked for <paramref name="instance"/> once in <paramref name="session"/>, driven on another thread, failing as soon as it ended without it (<see cref="StepStarts"/>).</summary>
        public RunWait<string> StartedAsync(string instance, Task session)
            => _starts.WaitAsync(instance, session);

        /// <inheritdoc/>
        public StepStarts Starts => _starts;

        /// <summary>Answers <paramref name="step"/> with one result, every time it is asked.</summary>
        public FakeRunner On(string step, FlowStepResult result)
        {
            _scripts[step] = _ => result;
            return this;
        }

        /// <summary>Answers <paramref name="step"/> by its script, which sees the whole run.</summary>
        public FakeRunner On(string step, Func<FlowStepRun, FlowStepResult> script)
        {
            _scripts[step] = script;
            return this;
        }

        /// <summary>Holds <paramref name="step"/> open until the test completes it, or a stop cancels it.</summary>
        public StepStarts.Gate<FlowStepResult> Hold(string step)
        {
            var gate = new StepStarts.Gate<FlowStepResult>(_starts);
            _gates[step] = gate;
            return gate;
        }

        /// <inheritdoc/>
        public async Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
        {
            Started.Add(run.Spelling);
            var script = _scripts.GetValueOrDefault(run.Step.Name);
            var gate = _gates.GetValueOrDefault(run.Step.Name);

            _starts.Made(run.Spelling);

            if (script is not null)
            {
                return script(run);
            }

            if (gate is not null)
            {
                return await gate.Hand(cancellationToken).ConfigureAwait(false);
            }

            // A plan of no work items and no scope: what a check reads its items of reads a list, and a plan that holds no list
            // is one its check fails over.
            return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: run.Step.Name == "plan" ? Output("""{"items": [], "scope": []}""") : null);
        }

        /// <inheritdoc/>
        public Task<string?> HandoffAsync(FlowStepRun run, CancellationToken cancellationToken)
            => Task.FromResult<string?>("what I did, what is left, what I was in the middle of");
    }

    /// <summary>A step's output, read from JSON text.</summary>
    private static JsonNode? Output(string json)
        => JsonNode.Parse(json);

    /// <summary>The runners a workflow names, as a test answers them.</summary>
    internal sealed class RunnerFacts : IFlowRunnerFacts
    {
        /// <inheritdoc/>
        public bool WritesTree(string runner) => false;
    }

    /// <summary>
    /// An update taken where the plan's scope has begun raises the planning step - a new visit of it in the newest
    /// instance of that scope, which had ended and is in progress again - admitted ahead of everything else while
    /// the run is held: nothing starts outside the scope, and what the session left waiting outside waits still. The
    /// step's <c>then</c> is followed by the redirect's machinery inside the scope, a question open on the step it
    /// resets withdrawn, and once the scope has come to rest the plan stands: the update is done, the hold ends, and
    /// the steps that start from here on go on. The prompts of the scope read the update while it is under way, and
    /// the sentence that says none is outside one.
    /// </summary>
    [Fact]
    public async Task AnUpdateRaisesThePlanningStep_HoldsTheRun_AndStandsWhenItsScopeRests()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Flow);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner();

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            // To the pause inside the planning, where no update is under way: its own question says so.
            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            _ = await coordinator.EndsAsync(Token);
            Assert.Equal(
                "cause: no plan update is under way|since: no plan update is under way|work: no plan update is under way",
                coordinator.OpenQuestions.Single().Problem);
            var probe = coordinator.OpenQuestions.Single().Id;
            Assert.True(coordinator.TryAnswer(probe, "go", null, out _));

            // Out of the planning and to the pause after it: the scope an update is planned in has begun and ended.
            _ = await coordinator.EndsAsync(Token);
            var gate = coordinator.OpenQuestions.Single().Id;

            // The amendment, between two sessions: the update is under way, the planning step raised in the scope's
            // one instance, the run held - `later`, ready and outside once the pause is answered, starts nothing yet -
            // and flow.json says the hold.
            var was = runner.Started.Count;
            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("in fact, build only the parser", "amend-orchestrator-request", out var problem), problem ?? "taken");
            Assert.Null(problem);
            Assert.True(coordinator.TryAnswer(gate, "go", null, out _));

            var flow = harness.OrchestrationStore.ReadSpeltFlow(layout)!;
            Assert.Equal("u1", flow.Hold!.Update);
            Assert.Equal(FlowUpdateStates.UnderWay, harness.OrchestrationStore.ReadSpeltUpdates(layout)!.Updates.Single().State);

            // The session drives the update whole: the planning step first, the check it sends the run back to again,
            // and the probe the check's resetting drew again - asking now with what raised the update, word for word.
            _ = await coordinator.EndsAsync(Token);

            var asked = coordinator.OpenQuestions.Single();
            Assert.StartsWith("cause: the request as it stood:\nbuild the tool\n\namended:", asked.Problem, StringComparison.Ordinal);
            Assert.Contains("\n\namended:in fact, build only the parser|since: ", asked.Problem, StringComparison.Ordinal);
            Assert.Contains("|work: in flight: 'planning.probe+2' (probe)", asked.Problem, StringComparison.Ordinal);
            Assert.Equal(FlowUpdateStates.UnderWay, harness.OrchestrationStore.ReadSpeltUpdates(layout)!.Updates.Single().State);
            Assert.DoesNotContain(runner.Started, started => started == "later");

            // What the check's resetting drew is part of the update: the probe's answer settles it, the scope comes
            // to rest, the plan stands, and only then does the held step outside start.
            Assert.True(coordinator.TryAnswer(asked.Id, "go", null, out _));
            var settled = await coordinator.EndsAsync(Token);

            Assert.Equal(FlowRunStatus.Done, settled.Status);

            var update = harness.OrchestrationStore.ReadSpeltUpdates(layout)!.Updates.Single();
            Assert.Equal(("u1", FlowUpdateStates.Done, "check"), (update.Id, update.State, update.Then));
            Assert.NotNull(update.Step);

            var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps;
            Assert.Single(steps, step => step.Instance == "planning.planupdate" && step.RaisedByUpdate == "u1");
            Assert.Equal(2, steps.Count(step => step.Step == "planning.check"));
            Assert.Contains(steps, step => step.Step == "planning.check" && step.LeftBy == "planning.planupdate");
            Assert.Null(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Hold);

            // Ahead of everything else: the planning step started first among what the session started, and `later` -
            // ready before it - started only once the plan stood.
            var session = runner.Started.Skip(was).ToList();
            Assert.Equal("planning.planupdate", session[0]);
            Assert.True(session.IndexOf("later") > session.IndexOf("planning.check", 1), string.Join(", ", session));
        }

        // What the hold covers is said as the engine holds it: the scope and every other iteration of the loop it is one of.
        Assert.Contains(
            "nothing started outside what the hold covers - that scope and every other iteration of the loop it is one of - what is in flight untouched)",
            Prose.Document("README.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            "nothing starts outside what the hold covers - that scope and every other iteration of the loop it is one of (`FlowCoordinator.HeldForThePlanning`) - a held step reserving no claim,",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A run a safe pause left inside its planning block - the block standing open over its planner, handed off, and
    /// nothing asked - is not done to the engine that takes it up: before its first session the run stands paused, and an
    /// amendment handed over then passes the gate that refuses a run with nothing left to go back to, and is taken - as a
    /// queued one the session's start takes, or one in the inbox, is.
    /// </summary>
    [Fact]
    public async Task ARunPausedInsideItsPlanning_IsNotDone_AndTakesAnAmendmentBeforeItsNextSession()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Lean);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner();
        var inputs = new Dictionary<string, string> { ["request"] = "build the tool" };
        _ = runner.Hold("plan");

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), inputs: inputs, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.EndsAsync(Token);
            coordinator.Takes(coordinator.OpenQuestions.Single().Id, "go", null);

            // The planner runs inside the block, and the safe pause hands it off.
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("planning.plan");
            coordinator.RequestPause("command");
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
        }

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var resumed = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), inputs: inputs, records: again, resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!), updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            Assert.Equal(
                [("planning", nameof(FlowInstanceState.Running)), ("planning.plan", nameof(FlowInstanceState.Stopped))],
                harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Where(step => step.Step.StartsWith("planning", StringComparison.Ordinal)).Select(step => (step.Instance, step.State)));
            Assert.Equal(FlowRunStatus.Paused, resumed.Status);
            Assert.Equal(FlowHandedOver.Taken, resumed.AmendmentHandedOver("in fact, build only the parser", "amend-orchestrator-request", out var problem));
            Assert.Null(problem);
            Assert.Equal(("u1", FlowUpdateStates.UnderWay), (harness.OrchestrationStore.ReadSpeltUpdates(layout)!.Updates.Single().Id, harness.OrchestrationStore.ReadSpeltUpdates(layout)!.Updates.Single().State));
        }
    }

    /// <summary>
    /// A run a safe pause left at a reason step outside every group - handed off and stopped, to run again at the resume,
    /// no group standing open over it and nothing else left - is not done to the engine built from its records: before its
    /// first session the run stands paused, so the amendment amend-orchestrator-request queued while no engine ran passes
    /// the gate that refuses a run with nothing left to go back to and is taken as the session's start takes it, nothing
    /// written done meanwhile; and the session then plans it and runs the step again.
    /// </summary>
    [Fact]
    public async Task ARunPausedAtAReasonStepOutsideEveryGroup_IsNotDoneBeforeItsNextSession_AndTakesItsQueuedAmendment()
    {
        using var temp = new TempDirectory();
        var definition = Parse(ReasoningLast);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var clock = new JumpingClock();

        using (records)
        {
            var run = await ToLaterInFlightAsync(definition, records, harness, layout, clock);
            run.Coordinator.RequestPause("command");
            Assert.Equal(FlowRunStatus.Paused, (await run.Session.WaitAsync(Bound, Token)).Status);
        }

        Assert.Equal((nameof(FlowRunStatus.Paused), nameof(FlowInstanceState.Stopped)), StandingOf(harness, layout, "later"));
        Queue(harness, layout, clock, "in fact, build only the parser");

        var (_, _, again) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner();

        using (again)
        {
            var resumed = Resumed(definition, again, harness, layout, runner, clock);

            Assert.Equal(FlowRunStatus.Paused, resumed.Status);
            Assert.Equal(["update u1, an amendment queued until the run could take it, was taken"], resumed.TakeQueuedUpdates());

            // Taken, and the run's state never said done for it: what the taking wrote says the run paused until the
            // session goes on with it.
            Assert.Equal([("u1", FlowUpdateStates.UnderWay, (string?)null)], UpdatesOf(harness, layout).Updates.Select(update => (update.Id, update.State, update.Why)));
            Assert.Equal((nameof(FlowRunStatus.Paused), nameof(FlowInstanceState.Stopped)), StandingOf(harness, layout, "later"));
            Assert.Equal("u1", harness.OrchestrationStore.ReadSpeltFlow(layout)!.Hold!.Update);

            // The session plans the amendment, and only then runs the step the pause handed off again.
            var end = await resumed.Ends(Task.Run(() => resumed.RunAsync(Token), Token));

            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
            Assert.Equal([("u1", FlowUpdateStates.Done)], UpdatesOf(harness, layout).Updates.Select(update => (update.Id, update.State)));
            Assert.Equal("planning.planupdate", runner.Started[0]);
            Assert.Equal("later", runner.Started[^1]);
            Assert.Single(runner.Started, started => started == "later");
        }
    }

    /// <summary>
    /// An answer changed before the next session of a run a safe pause left at a reason step outside every group - the
    /// change answer-orchestrator --again gives the engine it builds from the run's records, within the change's window -
    /// is taken: the run is not done, for the step the pause handed off runs again at the resume, and the gate that
    /// refuses a change with nothing left to go back to lets it through.
    /// </summary>
    [Fact]
    public async Task AnAnswerChangedBeforeTheNextSessionOfARunPausedAtAReasonStepOutsideEveryGroup_IsTaken()
    {
        using var temp = new TempDirectory();
        var definition = Parse(ReasoningLast);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var clock = new JumpingClock();
        string gate;

        using (records)
        {
            var run = await ToLaterInFlightAsync(definition, records, harness, layout, clock);
            gate = run.Gate;
            run.Coordinator.RequestPause("command");
            Assert.Equal(FlowRunStatus.Paused, (await run.Session.WaitAsync(Bound, Token)).Status);
        }

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var resumed = Resumed(definition, again, harness, layout, new FakeRunner(), clock);

            Assert.True(resumed.TryChangeAnswer("stay", null, out var problem, "answer-orchestrator", gate), problem ?? "changed");
            Assert.Null(problem);
            Assert.Equal(
                [("u1", FlowUpdateCauses.ChangedAnswer, FlowUpdateStates.UnderWay, gate, "go", "stay")],
                UpdatesOf(harness, layout).Updates.Select(update => (update.Id, update.Cause, update.State, update.Question, update.FromAnswer, update.ToAnswer)));
            Assert.Equal(nameof(FlowRunStatus.Paused), harness.OrchestrationStore.ReadSpeltFlow(layout)!.Status);
        }
    }

    /// <summary>
    /// A changed answer whose write the disk refused sets nothing going in the session that ends: its pause is not visited
    /// again, though the change's entry stands under way, and the run taken up finishes the change from that entry, the pause
    /// visited once. Red where the change goes on over a write that failed (FlowCoordinator.FinishTheChange).
    /// </summary>
    [Fact]
    public async Task AChangedAnswerTheDiskRefuses_VisitsItsPauseAgainOnlyAtTheResume()
    {
        using var temp = new TempDirectory();
        var definition = Parse(ReasoningLast);
        var (harness, layout, unused) = Records("r1", temp.Path, definition);
        unused.Dispose();
        var clock = new JumpingClock();
        var full = new IOException("There is not enough space on the disk.");
        string gate;

        using (var records = WriteFailsOnce.Records(harness, layout, definition, OrchestratorLayout.QuestionsFileName, "changed by update", full))
        {
            var run = await ToLaterInFlightAsync(definition, records, harness, layout, clock);
            gate = run.Gate;
            var offered = run.Coordinator.OfferAnswerAsync(gate, "stay", again: true);

            _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => offered.WaitAsync(Bound, Token));
            _ = run.Later.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            Assert.Contains(full, KnownCauses.EachKept(await Assert.ThrowsAnyAsync<Exception>(() => run.Session.WaitAsync(Bound, Token))));
        }

        Assert.Equal([("u1", FlowUpdateStates.UnderWay)], UpdatesOf(harness, layout).Updates.Select(update => (update.Id, update.State)));
        Assert.DoesNotContain(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps, step => step.Instance == "gate+2");

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var resumed = Resumed(definition, again, harness, layout, new FakeRunner(), clock);
            var end = await resumed.EndsAsync(Token);

            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
            Assert.Equal(FlowInstanceState.Done, resumed.Instances["gate+2"].State);
            Assert.DoesNotContain("gate+3", resumed.Instances.Keys, StringComparer.Ordinal);
            Assert.Equal(["go", "stay"], resumed.Questions.Single(asked => asked.Id == gate).Given.Select(given => given.Answer));
        }
    }

    /// <summary>
    /// A run a hard stop ended while its last step ran - stopped, to run again at the resume, nothing else left - is not
    /// done to the engine built from its records either: before its first session it stands paused, and the amendment
    /// queued while no engine ran is taken, nothing written done meanwhile.
    /// </summary>
    [Fact]
    public async Task AHardStoppedRun_IsNotDoneBeforeItsNextSession_AndTakesItsQueuedAmendment()
    {
        using var temp = new TempDirectory();
        var definition = Parse(ReasoningLast);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var clock = new JumpingClock();

        using (records)
        {
            var run = await ToLaterInFlightAsync(definition, records, harness, layout, clock);
            run.Coordinator.RequestStop();
            Assert.Equal(FlowRunStatus.Stopped, (await run.Session.WaitAsync(Bound, Token)).Status);
        }

        Assert.Equal((nameof(FlowRunStatus.Stopped), nameof(FlowInstanceState.Stopped)), StandingOf(harness, layout, "later"));
        Queue(harness, layout, clock, "in fact, build only the parser");

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var resumed = Resumed(definition, again, harness, layout, new FakeRunner(), clock);

            Assert.Equal(FlowRunStatus.Paused, resumed.Status);
            Assert.Equal(["update u1, an amendment queued until the run could take it, was taken"], resumed.TakeQueuedUpdates());
            Assert.Equal([("u1", FlowUpdateStates.UnderWay, (string?)null)], UpdatesOf(harness, layout).Updates.Select(update => (update.Id, update.State, update.Why)));
            Assert.Equal((nameof(FlowRunStatus.Paused), nameof(FlowInstanceState.Stopped)), StandingOf(harness, layout, "later"));
        }
    }

    /// <summary>
    /// A failure a safe pause left owed - a machine step the pause left running that ended failed, whose policy the next
    /// session decides - keeps the run from done to the engine built from its records: before its first session it
    /// stands paused, and the amendment queued while no engine ran is taken, nothing written done meanwhile.
    /// </summary>
    [Fact]
    public async Task AFailureAPauseLeftOwed_KeepsTheRunFromDoneBeforeItsNextSession_AndItsQueuedAmendmentIsTaken()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Lean);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var clock = new JumpingClock();

        using (records)
        {
            var run = await ToLaterInFlightAsync(definition, records, harness, layout, clock);
            run.Coordinator.RequestPause("command");
            // The machine step ends failed - with a code no retry takes - while the pause records what it left running.
            run.Later.SetResult(FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "a leg failed"));
            Assert.Equal(FlowRunStatus.Paused, (await run.Session.WaitAsync(Bound, Token)).Status);
            Assert.Equal(FlowFailure.Owed, run.Coordinator.Instances["later"].Failure);
        }

        Assert.Equal((nameof(FlowRunStatus.Paused), nameof(FlowInstanceState.Failed)), StandingOf(harness, layout, "later"));
        Queue(harness, layout, clock, "in fact, build only the parser");

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var resumed = Resumed(definition, again, harness, layout, new FakeRunner(), clock);

            Assert.Equal(FlowRunStatus.Paused, resumed.Status);
            Assert.Equal(["update u1, an amendment queued until the run could take it, was taken"], resumed.TakeQueuedUpdates());
            Assert.Equal([("u1", FlowUpdateStates.UnderWay, (string?)null)], UpdatesOf(harness, layout).Updates.Select(update => (update.Id, update.State, update.Why)));
            Assert.Equal((nameof(FlowRunStatus.Paused), nameof(FlowInstanceState.Failed)), StandingOf(harness, layout, "later"));
        }
    }

    /// <summary>
    /// A handler a safe pause left owed - a machine step the pause left running ended done, and the raise of its handler
    /// waits for the next session - keeps the run from done to the engine built from its records, though every step of it
    /// has ended: before its first session it stands paused, and the amendment queued while no engine ran is taken,
    /// nothing written done meanwhile.
    /// </summary>
    [Fact]
    public async Task AHandlerAPauseLeftOwed_KeepsTheRunFromDoneBeforeItsNextSession_AndItsQueuedAmendmentIsTaken()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Telling);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var clock = new JumpingClock();

        using (records)
        {
            var run = await ToLaterInFlightAsync(definition, records, harness, layout, clock);
            run.Coordinator.RequestPause("command");
            run.Later.SetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            Assert.Equal(FlowRunStatus.Paused, (await run.Session.WaitAsync(Bound, Token)).Status);
        }

        var flow = harness.OrchestrationStore.ReadSpeltFlow(layout)!;
        Assert.Equal((nameof(FlowRunStatus.Paused), nameof(FlowInstanceState.Done)), StandingOf(harness, layout, "later"));
        Assert.Equal([new FlowHandlerState("tell", "owed")], flow.Steps.Single(step => step.Instance == "later").Handlers);
        Assert.DoesNotContain(flow.Steps, step => step.Step == "tell");
        Queue(harness, layout, clock, "in fact, build only the parser");

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var resumed = Resumed(definition, again, harness, layout, new FakeRunner(), clock);

            Assert.Equal(FlowRunStatus.Paused, resumed.Status);
            Assert.Equal(["update u1, an amendment queued until the run could take it, was taken"], resumed.TakeQueuedUpdates());
            Assert.Equal([("u1", FlowUpdateStates.UnderWay, (string?)null)], UpdatesOf(harness, layout).Updates.Select(update => (update.Id, update.State, update.Why)));
            Assert.Equal(nameof(FlowRunStatus.Paused), harness.OrchestrationStore.ReadSpeltFlow(layout)!.Status);
        }
    }

    /// <summary>A run driven to its last step in flight (<see cref="ToLaterInFlightAsync"/>).</summary>
    /// <param name="Coordinator">The engine.</param>
    /// <param name="Session">Its session under way.</param>
    /// <param name="Later">What holds <c>later</c> open, for the test to end it as it ends.</param>
    /// <param name="Gate">The id of the question of the gate before <c>later</c>: the last a person answered.</param>
    private sealed record InFlight(FlowCoordinator Coordinator, Task<FlowSessionEnd> Session, StepStarts.Gate<FlowStepResult> Later, string Gate);

    /// <summary>
    /// Drives a run of <paramref name="definition"/> to its last step in flight: the first pause answered, the planning
    /// block run, the gate answered, and <c>later</c> started and held open.
    /// </summary>
    private static async Task<InFlight> ToLaterInFlightAsync(WorkflowDefinition definition, FlowRunRecords records, HarnessFactory harness, OrchestratorLayout layout, TimeProvider clock)
    {
        var runner = new FakeRunner();
        var later = runner.Hold("later");
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, inputs: Request, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

        _ = await coordinator.EndsAsync(Token);
        Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
        _ = await coordinator.EndsAsync(Token);
        var gate = coordinator.OpenQuestions.Single().Id;
        Assert.True(coordinator.TryAnswer(gate, "go", null, out _));

        var session = coordinator.RunAsync(Token);
        await runner.StartedAsync("later");
        return new InFlight(coordinator, session, later, gate);
    }

    /// <summary>
    /// An engine built from the run's records, as a command that goes on with the run builds one, before its session;
    /// named <paramref name="runName"/> as the command names the run, where a row reads the name in what it says.
    /// </summary>
    private static FlowCoordinator Resumed(WorkflowDefinition definition, FlowRunRecords records, HarnessFactory harness, OrchestratorLayout layout, FakeRunner runner, TimeProvider clock, string? runName = null)
        => TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, inputs: Request, records: records, resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!), runName: runName, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

    /// <summary>The request every run of these tests is given.</summary>
    internal static Dictionary<string, string> Request => new() { ["request"] = "build the tool" };

    /// <summary>An amendment recorded queued, as amend-orchestrator-request records one where no engine runs the run.</summary>
    private static void Queue(HarnessFactory harness, OrchestratorLayout layout, TimeProvider clock, string text)
    {
        var given = clock.GetUtcNow();
        harness.RunStands(layout);
        _ = harness.OrchestrationStore.AddUpdate(layout, given, id => new FlowUpdateEntry(id, FlowUpdateCauses.Amendment, FlowUpdateStates.Queued, given, Amendment: text, Through: "amend-orchestrator-request"));
    }

    /// <summary>The run's status and the state of one of its instances, as <c>flow.json</c> says them.</summary>
    private static (string Run, string Step) StandingOf(HarnessFactory harness, OrchestratorLayout layout, string instance)
    {
        var flow = harness.OrchestrationStore.ReadSpeltFlow(layout)!;
        return (flow.Status, flow.Steps.Single(step => step.Instance == instance).State);
    }

    /// <summary>
    /// An update that arrives while another is under way is queued, and taken when that one is done, in the order
    /// given: each is planned by its own visit of the planning step, and the check runs again for each.
    /// </summary>
    [Fact]
    public async Task AnUpdateQueuedBehindOneUnderWay_IsTakenWhenThatOneIsDone_InTheOrderGiven()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Lean);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner();

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            _ = await coordinator.EndsAsync(Token);
            var gate = coordinator.OpenQuestions.Single().Id;

            // Two amendments, one behind the other: the first is under way, the second queued behind it.
            Assert.Equal(FlowHandedOver.Taken, coordinator.AmendmentHandedOver("first change", "amend-orchestrator-request", out _));
            Assert.Equal(FlowHandedOver.Taken, coordinator.AmendmentHandedOver("second change", "amend-orchestrator-request", out _));

            var updates = harness.OrchestrationStore.ReadSpeltUpdates(layout)!.Updates;
            Assert.Equal(("u1", FlowUpdateStates.UnderWay), (updates[0].Id, updates[0].State));
            Assert.Equal(("u2", FlowUpdateStates.Queued), (updates[1].Id, updates[1].State));

            Assert.True(coordinator.TryAnswer(gate, "go", null, out _));

            // One session drives both: the first update whole, then - as it is done - the second taken and driven
            // whole, each by its own visit of the planning step and its own re-run of the check.
            var settled = await coordinator.EndsAsync(Token);

            Assert.Equal(FlowRunStatus.Done, settled.Status);

            var taken = harness.OrchestrationStore.ReadSpeltUpdates(layout)!.Updates;
            Assert.Equal([("u1", FlowUpdateStates.Done), ("u2", FlowUpdateStates.Done)], taken.Select(update => (update.Id, update.State)));

            var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps;
            Assert.Equal(["u1", "u2"], steps.Where(step => step.Step == "planning.planupdate").Select(step => step.RaisedByUpdate));
            Assert.Equal(3, steps.Count(step => step.Step == "planning.check"));
        }
    }

    /// <summary>
    /// The hold of a plan update turning asks again the steps it may hold - those their own causes hold on nothing - never
    /// a step a cause of its own holds, whose record says that cause however the run is held: where an update is raised
    /// while a redirect the run owes keeps steps from starting, the asking of what holds the steps after the hold turned
    /// asks as many for ten times those steps as for them. Counted, never by a clock (<see cref="FlowCoordinator.HeldAsked"/>).
    /// Red where the hold's turn has every step kept asked again.
    /// </summary>
    [Fact]
    public async Task AHoldTurning_AsksTheStepsItMayHold_NeverTheStepsACauseOfTheirOwnHolds()
        => Assert.Equal(await AskedAtTheHold(4), await AskedAtTheHold(40));

    /// <summary>
    /// How many steps the askings of what holds them asked while the update's planning step stood, raised and not ended
    /// (<see cref="FlowCoordinator.HeldAsked"/>) - the hold's own turn among them, never the asking of a record made as the
    /// planning step was raised, before the hold stood - in a run of <see cref="Lean"/> one agent at a time runs, beside it <paramref name="size"/> reason steps after
    /// <c>first</c>: the first of them, and <c>slow</c>, run on while <c>source</c>'s failure sends the run back to
    /// <c>first</c>, so the redirect is owed and the rest wait on it.
    /// </summary>
    private static async Task<int> AskedAtTheHold(int size)
    {
        var flow = new System.Text.StringBuilder(Lean.Replace("name: flow\n", "name: flow\nmaxReasoningAgents: 1\n", StringComparison.Ordinal));
        _ = flow.Append(
            """

              - name: first
                type: orient
                dependsOn: [planning]
              - name: slow
                type: orient
                dependsOn: [first]
              - name: source
                type: orient
                dependsOn: [first]
              - name: fix
                type: orient
                on:
                  step: source
                  outcome: failure
                then: first
                maxVisits: 1

            """);

        for (var at = 0; at < size; at++)
        {
            _ = flow.Append($"  - name: think-{at}\n    type: reason\n    agent: builder\n    prompt: think.md\n    outputs: think.json\n    dependsOn: [first]\n");
        }

        using var temp = new TempDirectory();
        var definition = Parse(flow.ToString());
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner()
            .On("source", run => run.Visit == 1
                ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "leg 'native' ended Red (20)")
                : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var (slow, think) = (runner.Hold("slow"), runner.Hold("think-0"));
        FlowCoordinator? coordinator = null;
        var asked = 0;

        using (records)
        {
            // Every asking while the update's planning step stands: the hold's turn as it rises among them.
            coordinator = TestAdvice.Coordinator(
                definition,
                runner,
                new RunnerFacts(),
                new JumpingClock(),
                inputs: Request,
                records: records,
                updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout),
                heldAsked: count => asked += coordinator?.Instances.GetValueOrDefault("planning.planupdate") is { State: not (FlowInstanceState.Done or FlowInstanceState.Failed or FlowInstanceState.Stopped) } ? count : 0);

            _ = await coordinator.EndsAsync(Token);
            coordinator.Takes(coordinator.OpenQuestions.Single().Id, "go", null);

            // The planning ends and `first` with it; source fails, and fix's ending decides the redirect - owed while slow
            // and think-0 run - in the turn that records it done, so what is offered after that finds the redirect keeping the
            // other reason steps from starting.
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("think-0");
            await UntilItIsAsync(harness, layout, "fix", FlowInstanceState.Done);

            Assert.Equal(0, asked);
            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("in fact, build only the parser")));

            _ = think.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            _ = slow.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));

            // The update is planned and its plan stands; the redirect is made, every step after `first` runs again, and
            // the run waits at the gate.
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
            Assert.Equal("held?", coordinator.OpenQuestions.Single().Problem);
            Assert.Equal(
                [("u1", FlowUpdateStates.Done)],
                harness.OrchestrationStore.ReadSpeltUpdates(layout)!.Updates.Select(update => (update.Id, update.State)));
        }

        Assert.NotEqual(0, asked);
        return asked;
    }

    /// <summary>
    /// The hold of a plan update holds every ready step it does not cover whole: as it lifts over what it covered, no step that
    /// room alone holds is asked again, however many wait - each it held back is drawn by the pass that lifts it - so a run
    /// that plans an update for each of its rounds costs what its length does, never its rounds times the steps that wait.
    /// Where ten times as many reason steps wait on the one reasoning agent the run may hold, the askings of what holds the
    /// steps from the planning step's end to the first of them starting ask as many. Counted, never by a clock
    /// (<see cref="FlowCoordinator.HeldAsked"/>). Red where the hold's rise or lift has every step its own causes hold on
    /// nothing asked again.
    /// </summary>
    [Fact]
    public async Task AHoldLifting_AsksNoStepRoomAloneHolds()
        => Assert.Equal(await AskedAsTheHoldLifts(4), await AskedAsTheHoldLifts(40));

    /// <summary>
    /// How many steps the askings of what holds them asked (<see cref="FlowCoordinator.HeldAsked"/>) from the end of the step
    /// that planned an update to the start of the first think step after <c>think-0</c> - the hold's lift among them - in a
    /// run of <see cref="Lean"/> one reasoning agent at a time runs, beside it <paramref name="size"/> reason steps after
    /// <c>first</c>: the first of them runs, the rest wait on room, as the update is handed over, and wait on the hold too
    /// while it is planned.
    /// </summary>
    private static async Task<int> AskedAsTheHoldLifts(int size)
    {
        var flow = new System.Text.StringBuilder(Lean.Replace("name: flow\n", "name: flow\nmaxReasoningAgents: 1\n", StringComparison.Ordinal));
        _ = flow.Append("\n  - name: first\n    type: orient\n    dependsOn: [planning]\n");

        for (var at = 0; at < size; at++)
        {
            _ = flow.Append($"  - name: think-{at}\n    type: reason\n    agent: builder\n    prompt: think.md\n    outputs: think.json\n    dependsOn: [first]\n");
        }

        using var temp = new TempDirectory();
        var definition = Parse(flow.ToString());
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner();
        var think = runner.Hold("think-0");
        FlowCoordinator? coordinator = null;
        var asked = 0;

        using (records)
        {
            // Read on the loop's own thread at each asking: from the planning step's end, read in order with everything else
            // the loop takes, to the start of the next think step - which its runner says as the loop asks it.
            coordinator = TestAdvice.Coordinator(
                definition,
                runner,
                new RunnerFacts(),
                new JumpingClock(),
                inputs: Request,
                records: records,
                updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout),
                heldAsked: count => asked += coordinator?.Instances.GetValueOrDefault("planning.planupdate") is { State: FlowInstanceState.Done }
                    && !runner.Started.Exists(started => started.StartsWith("think-", StringComparison.Ordinal) && !string.Equals(started, "think-0", StringComparison.Ordinal))
                        ? count
                        : 0);

            _ = await coordinator.EndsAsync(Token);
            coordinator.Takes(coordinator.OpenQuestions.Single().Id, "go", null);

            // think-0 holds the one reasoning agent the run may hold; every other think step waits on room alone as the
            // update is handed over, and its planning step waits for think-0 too.
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("think-0");

            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("in fact, build only the parser")));
            Assert.Equal(0, asked);

            _ = think.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));

            // The update is planned and its plan stands; the hold lifts, every think step runs, and the run waits at the gate.
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
            Assert.Equal("held?", coordinator.OpenQuestions.Single().Problem);
            Assert.Equal(
                [("u1", FlowUpdateStates.Done)],
                harness.OrchestrationStore.ReadSpeltUpdates(layout)!.Updates.Select(update => (update.Id, update.State)));
            Assert.Equal(size, harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Count(step => step.Step.StartsWith("think-", StringComparison.Ordinal) && step.State == nameof(FlowInstanceState.Done)));
        }

        return asked;
    }

    /// <summary>
    /// A planning step that fails is decided by its own <c>onFailure</c>, as any step is: <c>continue</c> gives the
    /// update up - <c>failed</c>, nothing placed, nobody told, the hold ended, the run going on with the plan as it
    /// was - and the update's entry says the request is recorded and no plan holds it.
    /// </summary>
    [Fact]
    public async Task AFailedPlanningStepDecidedByItsOnFailure_GivesTheUpdateUp_AndTheRunGoesOnAsItWas()
    {
        using var temp = new TempDirectory();
        var definition = GivingUp;
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner().On("planupdate", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "the agent refused"));

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            _ = await coordinator.EndsAsync(Token);
            var gate = coordinator.OpenQuestions.Single().Id;
            Assert.Equal(FlowHandedOver.Taken, coordinator.AmendmentHandedOver("in fact, build only the parser", "amend-orchestrator-request", out _));
            Assert.True(coordinator.TryAnswer(gate, "go", null, out _));

            var end = await coordinator.EndsAsync(Token);

            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);

            var update = harness.OrchestrationStore.ReadSpeltUpdates(layout)!.Updates.Single();
            Assert.Equal(("u1", FlowUpdateStates.Failed), (update.Id, update.State));
            Assert.Equal("its planning step 'planning.planupdate' ended failed: the request is recorded and no plan holds it", update.Why);

            var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps;
            Assert.Equal(1, steps.Count(step => step.Step == "planning.check"));
            Assert.Contains(runner.Started, started => started == "later");
            Assert.Null(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Hold);
        }
    }

    /// <summary>
    /// The request as one engine reads it goes on with each amendment it takes, from the first reading of it on - before any
    /// was taken: a second amendment is planned over the request as it stood with the first, word for word, and a step that
    /// starts once two were planned and a third's planning failed reads every one, the failed one as held by no plan. Red
    /// where the text the engine keeps of the request is not told what it takes since (FlowCoordinator.TakeUpdates,
    /// FlowAmendedInput.Take).
    /// </summary>
    [Fact]
    public async Task TheRequestOneEngineReads_GoesOnWithEachAmendmentItTakes_AndSaysWhichNoPlanHolds()
    {
        using var temp = new TempDirectory();
        var definition = Deciding(
            Parse(Flow + """

                  - name: last
                    type: pause
                    question: '{input.request}'
                    options: [stay, go]
                    dependsOn: [later]
                """),
            "planupdate",
            "continue");
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var planned = 0;
        var runner = new FakeRunner().On("planupdate", _ => ++planned < 3
            ? FlowStepResult.Ended(passed: true, HarnessExit.Success)
            : FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "the agent refused"));
        var clock = new ManualClock();

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            // The request is read before any amendment of it, and the run goes on to the pause after its planning.
            _ = await coordinator.EndsAsync(Token);
            Assert.Equal("build the tool", coordinator.OpenQuestions.Single().Problem);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            _ = await coordinator.EndsAsync(Token);
            var gate = coordinator.OpenQuestions.Single().Id;

            await PlannedAsync("build only the parser", "build the tool");
            await PlannedAsync("and its tests too", "build the tool\n\namended at 2026-09-30 16:32:14:\nbuild only the parser");

            Assert.Equal(FlowHandedOver.Taken, coordinator.AmendmentHandedOver("and its docs", "amend-orchestrator-request", out _));
            _ = await coordinator.EndsAsync(Token);
            Assert.Equal(
                [FlowUpdateStates.Done, FlowUpdateStates.Done, FlowUpdateStates.Failed],
                harness.OrchestrationStore.ReadSpeltUpdates(layout)!.Updates.Select(update => update.State));

            Assert.True(coordinator.TryAnswer(gate, "go", null, out _));
            _ = await coordinator.EndsAsync(Token);
            Assert.Equal(
                "build the tool\n\namended at 2026-09-30 16:32:14:\nbuild only the parser\n\namended at 2026-09-30 16:33:14:\nand its tests too\n\namended at 2026-09-30 16:34:14, and no plan holds it:\nand its docs",
                coordinator.OpenQuestions.Single().Problem);

            // One amendment planned whole, over the request as it stood, and a minute gone by before the next.
            async Task PlannedAsync(string amendment, string stood)
            {
                Assert.Equal(FlowHandedOver.Taken, coordinator.AmendmentHandedOver(amendment, "amend-orchestrator-request", out _));
                _ = await coordinator.EndsAsync(Token);
                var asked = coordinator.OpenQuestions.Single(question => question.Id != gate);
                Assert.StartsWith($"cause: the request as it stood:\n{stood}\n\namended:{amendment}|since: ", asked.Problem, StringComparison.Ordinal);
                Assert.True(coordinator.TryAnswer(asked.Id, "go", null, out _));
                _ = await coordinator.EndsAsync(Token);
                clock.Advance(TimeSpan.FromMinutes(1));
            }
        }
    }

    /// <summary>
    /// The visit that plans an update, and the check its end sends the run back to, are asked of the cap on the run's
    /// instances as every instance is: the visit past it never runs, and one that ran whose check the cap leaves no room for
    /// sends the run back to nothing - either way the planning step failed at the cap, and the update is given up with it.
    /// </summary>
    /// <param name="most">The run's cap: what it holds as the update is taken, or the planning step's visit more.</param>
    /// <param name="planned">Whether the planning step ran.</param>
    /// <param name="refused">What the refusal says was asked for.</param>
    /// <param name="wouldBring">How many step instances it would bring the run to.</param>
    [Theory]
    [InlineData(5, false, "step 'planning.planupdate'", 6)]
    [InlineData(6, true, "sending the run back to 'check'", 7)]
    public async Task AnUpdatePastTheInstanceCap_IsGivenUp_WithThePlanningStepTheCapRefused(int most, bool planned, string refused, int wouldBring)
    {
        using var temp = new TempDirectory();
        var definition = GivingUp with { MaxInstances = most };
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner();

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            // To the gate: ask, planning, its plan and its check, and the gate are the five the run holds. The gate stays
            // asked: answered, the step after it would be drawn while the run is held, asked of the cap as it is drawn, and
            // refused there would end the run before the planning step could run (the update then waits for the session
            // that goes on).
            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            _ = await coordinator.EndsAsync(Token);
            Assert.Equal("held?", coordinator.OpenQuestions.Single().Problem);
            Assert.Equal(5, coordinator.Instances.Count);
            Assert.Equal(FlowHandedOver.Taken, coordinator.AmendmentHandedOver("in fact, build only the parser", "amend-orchestrator-request", out _));

            _ = await coordinator.EndsAsync(Token);

            var planner = coordinator.Instances["planning.planupdate"];
            Assert.Equal(
                (FlowInstanceState.Failed, HarnessExit.Refused, $"{refused} would bring this run to {wouldBring} step instances, and at most {most} are allowed (maxInstances). A step instance is one run of a step: one for each work item, each iteration and each visit. Raise maxInstances, or lower a loop's bounds"),
                (planner.State, planner.Exit, planner.Error));
            Assert.Equal(planned, runner.Started.Contains("planning.planupdate", StringComparer.Ordinal));
            Assert.DoesNotContain("planning.check+2", coordinator.Instances.Keys, StringComparer.Ordinal);

            var update = UpdatesOf(harness, layout).Updates.Single();
            Assert.Equal((FlowUpdateStates.Failed, "its planning step 'planning.planupdate' ended failed: the request is recorded and no plan holds it"), (update.State, update.Why));
        }
    }

    /// <summary>
    /// A pause step whose answer is changed is visited again for it, and that visit is asked of the cap on the run's instances as
    /// every instance is: past it the visit fails, so nothing reads a change the run had no room for as made.
    /// </summary>
    [Fact]
    public async Task AChangedAnswersVisitPastTheInstanceCap_IsRefused()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Lean) with { MaxInstances = 6 };
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, new FakeRunner(), new RunnerFacts(), new JumpingClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            _ = await coordinator.EndsAsync(Token);
            Assert.Equal(5, coordinator.Instances.Count);

            // The step that plans the change is the sixth, and the pause step's own new visit would be the seventh.
            Assert.True(coordinator.TryChangeAnswer("stay", null, out var problem, "answer-orchestrator"), problem ?? "changed");

            var again = coordinator.Instances["ask+2"];
            Assert.Equal(
                (FlowInstanceState.Failed, HarnessExit.Refused, "step 'ask+2' would bring this run to 7 step instances, and at most 6 are allowed (maxInstances). A step instance is one run of a step: one for each work item, each iteration and each visit. Raise maxInstances, or lower a loop's bounds"),
                (again.State, again.Exit, again.Error));
            Assert.Equal(FlowInstanceState.Done, coordinator.Instances["ask"].State);
        }
    }

    /// <summary>
    /// An update under way survives a crash: the hold and the visit the raise made are read back from the run's own
    /// records, and the session that takes the run up goes on with the update first - what its <c>then</c> set going
    /// ends, the plan stands, and the steps the hold kept back start from there.
    /// </summary>
    [Fact]
    public async Task AnUpdateUnderWay_SurvivesACrash_AndTheResumeGoesOnWithItFirst()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Flow);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner();

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.EndsAsync(Token);
            coordinator.Takes(coordinator.OpenQuestions.Single().Id, "go", null);

            _ = await coordinator.EndsAsync(Token);
            coordinator.Takes(coordinator.OpenQuestions.Single().Id, "go", null);

            _ = await coordinator.EndsAsync(Token);
            var gate = coordinator.OpenQuestions.Single().Id;
            Assert.Equal(FlowHandedOver.Taken, coordinator.AmendmentHandedOver("in fact, build only the parser", "amend-orchestrator-request", out _));
            coordinator.Takes(gate, "go", null);

            // The session begins the update - the planning step ends done, its then decided and made, and the probe
            // the check's resetting drew again asks - and the process dies while the update is under way.
            _ = await coordinator.EndsAsync(Token);

            Assert.Equal(FlowUpdateStates.UnderWay, harness.OrchestrationStore.ReadSpeltUpdates(layout)!.Updates.Single().State);
            Assert.NotNull(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Hold);
        }

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var resumed = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: again, resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!), updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            // The question the probe asked is open, and the run paused beside it with the update under way: the
            // answer drives the update to its end - the scope rests, the plan stands, the hold ends, `later` runs.
            var asked = resumed.OpenQuestions.Single();
            Assert.StartsWith("cause: the request as it stood:", asked.Problem, StringComparison.Ordinal);
            resumed.Takes(asked.Id, "go", null);

            var end = await resumed.EndsAsync(Token);

            Assert.Equal(FlowRunStatus.Done, end.Status);

            var update = harness.OrchestrationStore.ReadSpeltUpdates(layout)!.Updates.Single();
            Assert.Equal(("u1", FlowUpdateStates.Done), (update.Id, update.State));

            var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps;
            Assert.Equal(2, steps.Count(step => step.Step == "planning.check"));
            Assert.Contains(runner.Started, started => started == "later");
            Assert.Null(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Hold);
        }
    }

    /// <summary>
    /// A session that takes up a plan update under way beside a fold cut off as it wrote plans first: the hold keeps the fold's
    /// step from going again, so no step of the planning that reads the main tree waits for it, and once the plan stands the
    /// fold goes again before any other step that takes the main tree. Red where the planning waits for that step: each waits
    /// for the other, and the run ends failed.
    /// </summary>
    [Fact]
    public async Task APlanUpdateUnderWay_NeverWaitsForAFoldCutOff_ThatItsHoldKeepsBack()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Flow.Replace(
            "  - name: gate\n",
            """
                  - name: settled
                    type: orient
                    dependsOn: [probe]
              - name: made
                type: create-agent
                agent: builder
                dependsOn: [planning]
              - name: fold
                type: fold
                of: made
                dependsOn: [made, gate]
              - name: gate

            """.ReplaceLineEndings("\n"),
            StringComparison.Ordinal));
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner();

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.EndsAsync(Token);
            coordinator.Takes(coordinator.OpenQuestions.Single().Id, "go", null);

            _ = await coordinator.EndsAsync(Token);
            coordinator.Takes(coordinator.OpenQuestions.Single().Id, "go", null);

            _ = await coordinator.EndsAsync(Token);
            var gate = coordinator.OpenQuestions.Single().Id;
            Assert.Equal(FlowHandedOver.Taken, coordinator.AmendmentHandedOver("in fact, build only the parser", "amend-orchestrator-request", out _));
            coordinator.Takes(gate, "go", null);

            // The process dies while the update is under way, before the fold's step goes again.
            _ = await coordinator.EndsAsync(Token);

            Assert.NotNull(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Hold);
            Assert.DoesNotContain("fold", runner.Started);
        }

        var before = runner.Started.Count;
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var state = new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!) with { FoldsPartWay = [harness.OrchestrationStore.ReadFlow(layout)!.Steps.Single(step => step.Step == "fold").Instance] };
            var resumed = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: again, resume: state, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            resumed.Takes(resumed.OpenQuestions.Single().Id, "go", null);
            Assert.Equal(FlowRunStatus.Done, (await resumed.EndsAsync(Token)).Status);
        }

        var started = runner.Started.Skip(before).ToList();
        var fold = started.IndexOf("fold");

        Assert.InRange(started.FindIndex(step => step.StartsWith("planning", StringComparison.Ordinal) && step.Contains("settled", StringComparison.Ordinal)), 0, fold - 1);
        Assert.InRange(started.IndexOf("later"), fold + 1, started.Count - 1);
    }

    /// <summary>
    /// The flow of <see cref="Lean"/> whose planning ends with a review that makes an agent of its own after the check: the
    /// redirect an update's <c>then</c> decides, which resets the review with the check, would leave that agent open, and asks.
    /// </summary>
    private const string Reviewed = """
        name: flow
        inputs:
          - name: request
        steps:
          - name: ask
            type: pause
            question: '{input.request}'
            options: [stay, go]
          - name: planning
            dependsOn: [ask]
            gather: [scope]
            steps:
              - name: plan
                type: reason
                agent: planner
                prompt: plan.md
                outputs: plan.json
              - name: planupdate
                type: reason
                agent: planner
                prompt: plan.md
                outputs: plan.json
              - name: check
                type: orient
                dependsOn: [plan]
              - name: review
                dependsOn: [check]
                steps:
                  - name: reviewer
                    type: create-agent
                    agent: reviewer
          - name: gate
            type: pause
            question: held?
            options: [stay, go]
            dependsOn: [planning]
          - name: later
            type: orient
            dependsOn: [gate]
        """;

    /// <summary>
    /// The first session of a run of <paramref name="definition"/> over <paramref name="crashing"/>, until the process ends
    /// where it says: the run is paused at its gate once the planning has run, an amendment is handed over and the gate
    /// answered, and the session begins the update - its planning step ends done, and its <c>then</c> is decided. The
    /// workflow's files are read through <paramref name="workflowFile"/> where it is given, and none are read where not.
    /// </summary>
    private static async Task UntilTheThenIsDecidedAsync(WorkflowDefinition definition, IFlowRecords crashing, HarnessFactory harness, OrchestratorLayout layout, Func<string?, string, string>? workflowFile = null)
    {
        var coordinator = TestAdvice.Coordinator(definition, new FakeRunner(), new RunnerFacts(), new JumpingClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: crashing, workflowFile: workflowFile, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

        _ = await coordinator.EndsAsync(Token);
        Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

        _ = await coordinator.EndsAsync(Token);
        var gate = coordinator.OpenQuestions.Single().Id;
        Assert.Equal(FlowHandedOver.Taken, coordinator.AmendmentHandedOver("in fact, build only the parser", "amend-orchestrator-request", out _));
        Assert.True(coordinator.TryAnswer(gate, "go", null, out _));

        _ = await coordinator.EndsAsync(Token);
    }

    /// <summary>
    /// The decision of an update's <c>then</c> and the redirect it names are one fact, the redirect's own write: whichever
    /// write of the decision the process ends at - the redirect's, or the update's entry naming the then after it - the
    /// session that takes the run up runs the check the then names on the updated plan before its pieces are placed, once,
    /// and the redirect is decided once - never a plan standing on a check that never ran on it. Where the redirect's write
    /// fails and the session goes on to the entry's, the entry waits for it: it never names a then whose redirect no state
    /// holds, so the session that takes the run up decides it (FlowRunRecords.WaitForTheState).
    /// </summary>
    /// <param name="crashAt">The write of the decision the process ends at, and whose records hold it.</param>
    [Theory]
    [InlineData("the redirect")]
    [InlineData("the redirect, never written")]
    [InlineData("the update's then")]
    public async Task TheThenOfAnUpdate_IsDecidedWithItsRedirect_SoTheCheckRunsOnTheNewPlanWhereverTheProcessEnds(string crashAt)
    {
        using var temp = new TempDirectory();
        var definition = Parse(Lean);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var files = RedirectsHeld.State(harness.FileSystem, redirects => redirects.Count > 0);
        var fails = crashAt == "the redirect, never written";

        if (fails)
        {
            records.Dispose();
            records = new FlowRunRecords(files, new OrchestrationStore(files, harness.Output), layout, FlowRunContext.Of("r1", definition));
        }

        var crashing = crashAt == "the update's then"
            ? new CrashingRecords(records, updates => updates.Updates.Any(update => update.Then is not null))
            : new CrashingRecords(records, _ => false, picksRun: run => !fails && run.Redirects?.Any(redirect => redirect.Handler == "planning.planupdate") == true);

        using (records)
        {
            if (fails)
            {
                var met = await Assert.ThrowsAnyAsync<Exception>(() => UntilTheThenIsDecidedAsync(definition, crashing, harness, layout));
                Assert.Contains(files.Failure, KnownCauses.EachKept(met));
            }
            else
            {
                await UntilTheThenIsDecidedAsync(definition, crashing, harness, layout);
                Assert.True(crashing.Ended);
            }
        }

        // On disk: the update under way, its then named only where the entry was written after the redirect.
        Assert.Equal((FlowUpdateStates.UnderWay, crashAt == "the update's then" ? "check" : null), (harness.OrchestrationStore.ReadSpeltUpdates(layout)!.Updates.Single().State, harness.OrchestrationStore.ReadSpeltUpdates(layout)!.Updates.Single().Then));

        // Each run of the check in the session that takes the run up, with where the update stood as it began.
        var checks = new List<(string Instance, string State)>();
        var runner = new FakeRunner().On("check", run =>
        {
            checks.Add((run.Spelling, harness.OrchestrationStore.ReadSpeltUpdates(layout)!.Updates.Single().State));
            return FlowStepResult.Ended(passed: true, HarnessExit.Success);
        });
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var resumed = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: again, resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!), updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));
            Assert.Equal(FlowRunStatus.Done, (await resumed.EndsAsync(Token)).Status);
        }

        // The check ran once more, on the plan the update brought, while the update was still under way - before anything
        // was placed and the update done.
        Assert.Equal([("planning.check+2", FlowUpdateStates.UnderWay)], checks);
        var done = harness.OrchestrationStore.ReadSpeltUpdates(layout)!.Updates.Single();
        Assert.Equal((FlowUpdateStates.Done, "check"), (done.State, done.Then));
        Assert.Contains(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps, step => step.Instance == "planning.check" && step.LeftBy == "planning.planupdate");

        // The redirect was decided once, whichever session decided it.
        Assert.Single(
            SpeltRun.ReadEvents(layout).Events.Select(read => read.Detail),
            detail => detail == "the run is sent to 'check' by 'planning.planupdate'");
    }

    /// <summary>
    /// The decision of an update's <c>then</c> whose redirect asks - it would leave the review's agent open - is the
    /// redirect's own write too, with the question it asks written just before: where the process ended at the question's
    /// write, the question asks of no redirect, the replay withdraws it, and the session that takes the run up decides the
    /// then again, asking anew; where it ended at the redirect's write or the entry's after it, the then stands decided and
    /// the session waits on the question asked, never asking it twice - and a <c>stay</c> answered there gives the redirect
    /// up for good, the plan standing as the stay leaves it, never the then decided again. Never is the plan placed without
    /// the question asked.
    /// </summary>
    /// <param name="crashAt">The write of the decision the process ends at, and whose records hold it.</param>
    [Theory]
    [InlineData("the question")]
    [InlineData("the redirect")]
    [InlineData("the update's then")]
    public async Task TheThenOfAnUpdateThatAsks_IsDecidedWithItsRedirect_AskedOnceWhereverTheProcessEnds(string crashAt)
    {
        using var temp = new TempDirectory();
        var definition = Parse(Reviewed);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var anew = crashAt.StartsWith("the question", StringComparison.Ordinal);
        var crashing = crashAt switch
        {
            "the update's then" => new CrashingRecords(records, updates => updates.Updates.Any(update => update.Then is not null)),
            "the redirect" => new CrashingRecords(records, _ => false, picksRun: run => run.Redirects?.Any(redirect => redirect.Handler == "planning.planupdate") == true),
            _ => new CrashingRecords(records, _ => false, picksQuestions: questions => questions.Any(question => question is { Kind: "openAgents", State: "open" })),
        };

        using (records)
        {
            await UntilTheThenIsDecidedAsync(definition, crashing, harness, layout);
            Assert.True(crashing.Ended);
        }

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            // The session waits on the question the then's redirect asks of the review's agent, the update under way and
            // nothing placed: asked anew where the process ended at the question's own write, or the one asked before.
            var resumed = TestAdvice.Coordinator(definition, new FakeRunner(), new RunnerFacts(), new JumpingClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: again, resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!), updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));
            Assert.Equal(FlowRunStatus.Paused, (await resumed.EndsAsync(Token)).Status);
            var asked = Assert.Single(resumed.OpenQuestions);
            Assert.Equal(("openAgents", "planning.planupdate"), (asked.Kind, asked.AskedBy(resumed)));
            Assert.Equal(FlowUpdateStates.UnderWay, harness.OrchestrationStore.ReadSpeltUpdates(layout)!.Updates.Single().State);
            Assert.Equal(
                anew ? ["withdrawn", "open"] : ["open"],
                harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Questions.Where(question => question.Kind == "openAgents").Select(question => question.State));

            // A stay gives the redirect up, and the then stands decided: the plan stands, the update is done, and nothing
            // asks again.
            Assert.True(resumed.TryAnswer(asked.Id, "no", null, out var problem), problem);
            _ = await resumed.EndsAsync(Token);
        }

        var done = harness.OrchestrationStore.ReadSpeltUpdates(layout)!.Updates.Single();
        Assert.Equal((FlowUpdateStates.Done, "check"), (done.State, done.Then));
        Assert.Equal(
            anew ? ["withdrawn", "answered"] : ["answered"],
            harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Questions.Where(question => question.Kind == "openAgents").Select(question => question.State));
    }

    /// <summary>The flow of <see cref="Reviewed"/> whose workflow answers the question of open agents beforehand: <c>stay</c>, taken at once as it is raised.</summary>
    private const string ReviewedStaying = Reviewed + """

        answers:
          openAgents: 'no'
        """;

    /// <summary>
    /// A <c>stay</c> that gave up the redirect an update's <c>then</c> decided, before the update's entry named the then,
    /// leaves the then decided all the same: no redirect is owed any more and the entry names none, and the question the
    /// redirect asked, answered, is the decision - so the session that takes the run up never decides the then again, never
    /// asking a second time of the agents it would leave open, nor making the redirect the stay gave up. The stay is one the
    /// workflow's <c>answers</c> give, taken at once as the question is raised, the process ending as the entry is written
    /// after it; or a person's, given between two sessions - the process having ended as the entry was written, the
    /// question's recommendation said not obtained, for the bar it is sought by cannot be read - and taken before the next
    /// session's start, whose own writes the process ends before making.
    /// </summary>
    /// <param name="stayBy">Who gave the stay, and when.</param>
    [Theory]
    [InlineData("the configuration, at once")]
    [InlineData("a person, before the next session's start")]
    public async Task TheThenOfAnUpdateAStayGaveUpBeforeItsEntryNamedIt_IsNeverDecidedAgain(string stayBy)
    {
        using var temp = new TempDirectory();
        var configured = stayBy == "the configuration, at once";
        var definition = configured ? Parse(ReviewedStaying) : Parse(Reviewed) with { Recommendations = "bar.md" };
        Func<string?, string, string> workflowFile = (_, named) => named == "bar.md"
            ? throw new HarnessException(HarnessExit.ConfigInvalid, $"'{named}', a workflow file, is not at '.harness-config/workflows/flow/{named}'; write it there, beside the definition that names it")
            : "Plan the work.";
        var inputs = new Dictionary<string, string> { ["request"] = "build the tool" };
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        // The process ends at the update's entry naming the then, before that write lands: the question and the redirect
        // asking it are written, and - where the workflow answers it - the stay that gave the redirect up.
        var crashing = new CrashingRecords(records, updates => updates.Updates.Any(update => update.Then is not null), lands: false);

        using (records)
        {
            await UntilTheThenIsDecidedAsync(definition, crashing, harness, layout, workflowFile);
            Assert.True(crashing.Ended);
        }

        if (!configured)
        {
            // Between two sessions a person answers stay, taken before the next session's start, and the process ends
            // before that start makes its writes.
            var (_, _, between) = Records("r1", temp.Path, definition);

            using (between)
            {
                var answering = TestAdvice.Coordinator(definition, new FakeRunner(), new RunnerFacts(), new JumpingClock(), inputs: inputs, records: between, resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!), workflowFile: workflowFile, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));
                var asked = Assert.Single(answering.OpenQuestions);
                Assert.Equal(("openAgents", "planning.planupdate"), (asked.Kind, asked.AskedBy(answering)));
                Assert.True(answering.TryAnswer(asked.Id, "no", null, out var problem, "answer-orchestrator"), problem);
            }
        }

        // What either way of giving the stay leaves on disk, where only the question says the then was decided: the stay
        // given, the redirect it gave up gone, the update under way and its entry naming no then.
        var stayed = Assert.Single(harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Questions, question => question.Kind == "openAgents");
        Assert.Equal(("answered", "no"), (stayed.State, stayed.Answers[^1].Answer));
        Assert.Empty(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Redirects ?? []);
        Assert.Equal((FlowUpdateStates.UnderWay, (string?)null), (harness.OrchestrationStore.ReadSpeltUpdates(layout)!.Updates.Single().State, harness.OrchestrationStore.ReadSpeltUpdates(layout)!.Updates.Single().Then));

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var resumed = TestAdvice.Coordinator(definition, new FakeRunner(), new RunnerFacts(), new JumpingClock(), inputs: inputs, records: again, resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!), workflowFile: workflowFile, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));
            Assert.Equal(FlowRunStatus.Done, (await resumed.EndsAsync(Token)).Status);
        }

        // The plan stood as the stay left it, the update done naming its then, and nothing asked of the agents again.
        var done = harness.OrchestrationStore.ReadSpeltUpdates(layout)!.Updates.Single();
        Assert.Equal((FlowUpdateStates.Done, "check"), (done.State, done.Then));
        Assert.Equal(
            [stayed.Id],
            harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Questions.Where(question => question.Kind == "openAgents").Select(question => question.Id));
        Assert.DoesNotContain(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps, step => step.LeftBy == "planning.planupdate");
    }

    /// <summary>
    /// The check the <c>amend</c> block's <c>then</c> names refuses an update's plan only by a word it said since the
    /// planning step was raised for the update: a loop that ended at its bound on a check that refused an earlier plan,
    /// accepted as it stood, is not gone round again on that old word when an update reopens it - the update's own check
    /// runs, passes, and the loop ends on it, its bound asked about once, never again before that check has run.
    /// </summary>
    [Fact]
    public async Task AnUpdatesPlan_IsRefusedOnlyByTheCheckItsThenRan_NeverByOneAnEarlierPlanEndedOn()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            inputs:
              - name: request
            steps:
              - name: ask
                type: pause
                question: '{input.request}'
                options: [stay, go]
              - name: planning
                dependsOn: [ask]
                repeat:
                  until: 'check.ok'
                  maxIterations: 1
                steps:
                  - name: plan
                    type: reason
                    agent: planner
                    prompt: plan.md
                    outputs: plan.json
                  - name: planupdate
                    type: reason
                    agent: planner
                    prompt: plan.md
                    outputs: plan.json
                  - name: check
                    type: validate-plan
                    items: 'planning.plan.items'
                    dependsOn: [plan]
              - name: gate
                type: pause
                question: held?
                options: [stay, go]
                dependsOn: [planning]
              - name: later
                type: orient
                dependsOn: [gate]
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var checks = 0;

        // The plan the run began from is refused by its check; every plan after it passes.
        var runner = new FakeRunner()
            .On("plan", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"items": [], "scope": []}""")))
            .On("planupdate", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"items": [], "scope": []}""")))
            .On("check", _ => Interlocked.Increment(ref checks) == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"ok": false, "problems": ["two items own one file"], "items": []}"""))
                : FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"ok": true, "problems": [], "items": []}""")));

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            // The loop ends at its bound on the refusing check, accepted as it stood.
            _ = await coordinator.EndsAsync(Token);
            var bound = coordinator.OpenQuestions.Single();
            Assert.Equal("loopBound", bound.Kind);
            Assert.True(coordinator.TryAnswer(bound.Id, "accept", null, out _));

            _ = await coordinator.EndsAsync(Token);
            var gate = coordinator.OpenQuestions.Single();
            Assert.Equal("held?", gate.Problem);

            // The update reopens the loop's iteration: the planner plans it, and the check its then names runs again.
            Assert.Equal(FlowHandedOver.Taken, coordinator.AmendmentHandedOver("narrow it", "amend-orchestrator-request", out var problem));
            Assert.Null(problem);

            var held = await coordinator.EndsAsync(Token);

            Assert.Equal(FlowRunStatus.Paused, held.Status);
            Assert.Equal([gate.Id], coordinator.OpenQuestions.Select(question => question.Id));
            Assert.Equal(2, Volatile.Read(ref checks));
            Assert.Equal([bound.Id], coordinator.Questions.Where(question => question.Kind == "loopBound").Select(question => question.Id));
        }
    }

    /// <summary>The flow of <see cref="Lean"/> whose planning step goes on with the plan's own conversation, so it waits while the plan is in flight, beside a step outside the planning a failure of which ends the run.</summary>
    private static readonly string Resuming = Lean
        .Replace("      - name: planupdate\n        type: reason\n        agent: planner\n", "      - name: planupdate\n        type: reason\n        resume: plan\n", StringComparison.Ordinal)
        .Replace("  - name: gate\n", "  - name: beside\n    type: orient\n    dependsOn: [ask]\n  - name: gate\n", StringComparison.Ordinal);

    /// <summary><paramref name="flow"/> whose planning group decides a failure it takes by <paramref name="policy"/>, its <c>onFailure</c>.</summary>
    private static string PlanningDecides(string flow, string policy)
        => flow.Replace("  - name: planning\n    dependsOn: [ask]\n", $"  - name: planning\n    dependsOn: [ask]\n    onFailure: {policy}\n", StringComparison.Ordinal);

    /// <summary>
    /// An update whose planning step is never run - it waited for the plan, whose conversation it goes on with, and the plan
    /// failed and its group took the failure - is given up, saying why, as one whose planning step failed is, where that
    /// group's failure is passed over: no visit of it comes that would plan it, and the run is never held for ever on it.
    /// </summary>
    [Fact]
    public async Task AnUpdateWhosePlanningStepIsNeverRun_ForItsGroupTookAFailure_IsGivenUp()
    {
        using var temp = new TempDirectory();
        var definition = Parse(PlanningDecides(Resuming, "continue"));
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner();
        var plan = runner.Hold("plan");

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), inputs: Request, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.EndsAsync(Token);
            coordinator.Takes(coordinator.OpenQuestions.Single().Id, "go", null);

            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("planning.plan");
            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("in fact, build only the parser")));
            plan.TrySetResult(FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "no plan"));

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
            Assert.Equal("held?", coordinator.OpenQuestions.Single().Problem);
        }

        var update = UpdatesOf(harness, layout).Updates.Single();

        Assert.Equal(
            ("u1", FlowUpdateStates.Failed, "its planning step 'planning.planupdate' was never run, for 'planning.plan' failed and its group took the failure: the request is recorded and no plan holds it"),
            (update.Id, update.State, update.Why));
        Assert.Null(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Hold);
        Assert.DoesNotContain("planning.planupdate", runner.Started);
    }

    /// <summary>
    /// An update whose planning group takes a failure of another step while its planning step waits is not given up over it:
    /// it waits, the run held by nothing, for what becomes of that failure, and is planned in the visit the group runs again
    /// in - the one the next session makes where the failure ended the run, the one a person's retry asks for, and the one a
    /// handler or the recovery sends the run back for. Red where the visit that took the failure still stands for the update:
    /// it would be given up, and the visit that then comes would plan without it.
    /// </summary>
    /// <param name="decided">What decides the group's failure: <c>stop</c>, the top level's default; <c>pause</c>, a person asked; <c>handler</c>; or <c>recover</c>.</param>
    [Theory]
    [InlineData("stop")]
    [InlineData("pause")]
    [InlineData("handler")]
    [InlineData("recover")]
    public async Task AnUpdateWhosePlanningGroupTookAFailure_IsPlannedInTheVisitThatComesOfIt(string decided)
    {
        using var temp = new TempDirectory();
        var definition = Parse(decided switch
        {
            "pause" => PlanningDecides(Resuming, "pause"),
            "handler" => Resuming + "\n  - name: mend\n    type: orient\n    on: {step: planning, outcome: failure}\n    then: planning",
            "recover" => PlanningDecides(Resuming, "recover").Replace(
                "steps:\n  - name: ask\n",
                "recover:\n  onSuccess: failed-step\n  onFailure: pause\n  steps:\n    - name: mend\n      type: orient\nsteps:\n  - name: ask\n",
                StringComparison.Ordinal),
            _ => Resuming,
        });
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner();
        var plan = runner.Hold("plan");
        var sendsBack = decided is "handler" or "recover";

        using (records)
        {
            var coordinator = Begun(definition, records, harness, layout, runner);

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("planning.plan");
            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("in fact, build only the parser")));
            await UntilItIsAsync(harness, layout, "planning.planupdate", FlowInstanceState.NotStarted);

            // The plan of the visit that comes, in this session or the next, is one that passes.
            runner.Hold("plan").TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"scope": []}""")));
            plan.TrySetResult(FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "no plan"));

            Assert.Equal(decided == "stop" ? FlowRunStatus.Failed : FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
        }

        Assert.DoesNotContain("planning.planupdate", runner.Started);
        Assert.Null(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Hold);

        var update = UpdatesOf(harness, layout).Updates.Single();

        if (sendsBack)
        {
            Assert.Equal((FlowUpdateStates.Done, "planning+2.planupdate", (string?)null), (update.State, update.Step, update.Why));
            Assert.Equal(["planning+2.plan", "planning+2.planupdate"], runner.Started.Where(started => started.StartsWith("planning+2.plan", StringComparison.Ordinal)));
            return;
        }

        Assert.Equal((FlowUpdateStates.UnderWay, (string?)null, (string?)null), (update.State, update.Step, update.Why));
        await PlannedInTheNextVisitAsync(temp.Path, definition, harness, layout, answer: decided == "pause" ? "retry" : null, visit: decided == "pause" ? "planning+2" : "planning");

        Assert.Contains(
            "a failure it took is still to be decided, by its handlers, the recovery, its policy or a person's `retry` (`FlowCoordinator.FailureUndecided`)",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            "an update whose planning step's group took another step's failure, or is reset by a redirect, waits for what becomes of that group",
            Prose.Document("README.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            "an update whose planning step's group took another step's failure, or is reset by a redirect, waits for what becomes of that group",
            Prose.Words(DssHarness.Core.Help.HelpTopics.Render("orchestrators")),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// An update queued behind one whose own planning step failed is not planned in the group that step's failure failed: it
    /// is taken as the first is given up, and waits for the visit that group runs again in. Red where it is raised in the
    /// failing group, which starts nothing more: it would be given up with it.
    /// </summary>
    [Fact]
    public async Task AnUpdateQueuedBehindOneWhosePlanningStepFailedWithItsGroup_IsPlannedInTheVisitThatGroupRunsAgainIn()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Resuming);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner();
        var planning = runner.Hold("planupdate");

        using (records)
        {
            var coordinator = Begun(definition, records, harness, layout, runner);
            _ = await ToTheGateAsync(coordinator);
            Assert.Equal(FlowHandedOver.Taken, coordinator.AmendmentHandedOver("in fact, build only the parser", "amend-orchestrator-request", out _));

            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("planning.planupdate");
            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("and its tests")));
            planning.TrySetResult(FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "no plan"));

            Assert.Equal(FlowRunStatus.Failed, (await coordinator.Ends(session)).Status);
        }

        Assert.Equal(
            [
                ("u1", FlowUpdateStates.Failed, "its planning step 'planning.planupdate' ended failed: the request is recorded and no plan holds it"),
                ("u2", FlowUpdateStates.UnderWay, null),
            ],
            UpdatesOf(harness, layout).Updates.Select(update => (update.Id, update.State, update.Why)));

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var next = new FakeRunner();
            var resumed = Resumed(definition, again, harness, layout, next, new JumpingClock());

            _ = await resumed.EndsAsync(Token);
            Assert.Single(next.Started, started => started == "planning.planupdate+2");
        }

        Assert.Equal(
            [("u1", FlowUpdateStates.Failed, "planning.planupdate"), ("u2", FlowUpdateStates.Done, "planning.planupdate+2")],
            UpdatesOf(harness, layout).Updates.Select(update => (update.Id, update.State, update.Step!)));
    }

    /// <summary>
    /// An update whose planning step the run ended before - it waited for the plan in flight as a step outside the planning
    /// failed and stopped the run - stays under way, and the session that goes on raises that step anew: the plan stands,
    /// and the run goes on from there, never held for ever on the visit the stop left never run.
    /// </summary>
    [Fact]
    public async Task AnUpdateWhosePlanningStepTheRunEndedBefore_IsPlannedByTheSessionThatGoesOn()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Resuming);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner();
        var plan = runner.Hold("plan");
        var beside = runner.Hold("beside");

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), inputs: Request, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.EndsAsync(Token);
            coordinator.Takes(coordinator.OpenQuestions.Single().Id, "go", null);

            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("planning.plan");
            await runner.StartedAsync("beside");
            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("in fact, build only the parser")));

            // The failure stops the run while the planning step waits for the plan, which then runs to its end.
            beside.TrySetResult(FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "red"));
            await UntilItIsAsync(harness, layout, "planning.planupdate", FlowInstanceState.NotRun);
            plan.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));

            Assert.Equal(FlowRunStatus.Failed, (await coordinator.Ends(session)).Status);
            Assert.Equal(FlowUpdateStates.UnderWay, UpdatesOf(harness, layout).Updates.Single().State);
            Assert.DoesNotContain("planning.planupdate", runner.Started);
        }

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var next = new FakeRunner();
            var resumed = Resumed(definition, again, harness, layout, next, new JumpingClock());

            Assert.Equal(FlowRunStatus.Paused, (await resumed.EndsAsync(Token)).Status);

            var update = UpdatesOf(harness, layout).Updates.Single();

            Assert.Equal(("u1", FlowUpdateStates.Done), (update.Id, update.State));
            Assert.Single(next.Started, started => started == "planning.planupdate");
            Assert.Equal("held?", resumed.OpenQuestions.Single().Problem);
            Assert.Null(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Hold);
        }
    }

    /// <summary>
    /// An amendment given once the failure of the group its plan is made in ended the run - while a step beside it still
    /// ran - raises nothing in the visit that failed, where nothing runs any more: the update is under way, its planning
    /// step still to be raised, and the session that goes on raises it in the visit that group runs again in, once that one
    /// has planned - the plan stands there, and the run goes on.
    /// </summary>
    [Fact]
    public async Task AnUpdateGivenOnceItsPlanningGroupEndedTheRun_IsPlannedInTheVisitThatGroupRunsAgainIn()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Resuming);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner();
        var plan = runner.Hold("plan");
        var beside = runner.Hold("beside");

        using (records)
        {
            var coordinator = Begun(definition, records, harness, layout, runner);

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("planning.plan");
            await runner.StartedAsync("beside");
            plan.TrySetResult(FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "no plan"));
            await UntilItIsAsync(harness, layout, "planning", FlowInstanceState.Failed);

            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("in fact, build only the parser")));
            beside.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));

            Assert.Equal(FlowRunStatus.Failed, (await coordinator.Ends(session)).Status);
        }

        var waiting = UpdatesOf(harness, layout).Updates.Single();

        Assert.Equal(("u1", FlowUpdateStates.UnderWay, null), (waiting.Id, waiting.State, waiting.Step));
        Assert.Null(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Hold);
        Assert.DoesNotContain(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps, step => step.Step == "planning.planupdate");

        await PlannedInTheNextVisitAsync(temp.Path, definition, harness, layout, visit: "planning");
    }

    /// <summary>
    /// An update whose planning step the run ended before is never held for ever by the failure of the group it is in that
    /// came after: that session settles the failure too and ends the run failed over it, the update still under way, and the
    /// next takes the group up where it stood, and plans the update in that visit, where the plan stands.
    /// </summary>
    [Fact]
    public async Task AnUpdateWhosePlanningGroupFailedOnceTheRunHadEnded_IsPlannedInTheVisitThatGroupRunsAgainIn()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Resuming);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner();
        var plan = runner.Hold("plan");
        var beside = runner.Hold("beside");

        using (records)
        {
            var coordinator = Begun(definition, records, harness, layout, runner);

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("planning.plan");
            await runner.StartedAsync("beside");
            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("in fact, build only the parser")));

            beside.TrySetResult(FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "red"));
            await UntilItIsAsync(harness, layout, "planning.planupdate", FlowInstanceState.NotRun);
            plan.TrySetResult(FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "no plan"));

            Assert.Equal(FlowRunStatus.Failed, (await coordinator.Ends(session)).Status);
        }

        // The group's failure is why the planning step never ran, whichever came first, so nothing is left for a session to end over again.
        var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.ToDictionary(step => step.Step, StringComparer.Ordinal);

        Assert.Equal((nameof(FlowInstanceState.Failed), "endedRun"), (steps["planning"].State, steps["planning"].Failure));
        Assert.Equal((nameof(FlowInstanceState.NotRun), nameof(FlowNotRunCause.GroupFailed)), (steps["planning.planupdate"].State, steps["planning.planupdate"].NotRunCause));
        Assert.Equal(FlowUpdateStates.UnderWay, StateOfTheUpdate(harness, layout));

        await PlannedInTheNextVisitAsync(temp.Path, definition, harness, layout, visit: "planning");
    }

    /// <summary>
    /// Goes on with a run whose planning group's failure ended it, or asks a person, who answers <paramref name="answer"/>: the
    /// update under way is planned in the visit that group runs again in - <paramref name="visit"/>: the one that failed, going
    /// on where it stood, where a session takes the run up; a new one where an answer retried it - and its plan stands.
    /// </summary>
    /// <param name="directory">The run's directory.</param>
    /// <param name="definition">The run's workflow.</param>
    /// <param name="harness">The run's harness.</param>
    /// <param name="layout">Where the run's records are.</param>
    /// <param name="answer">The answer given the run's one open question first; null where it asks none.</param>
    /// <param name="inOrder">Whether the planning step goes on with the plan's own conversation, and so runs after it.</param>
    /// <param name="visit">The visit of the planning group the update is planned in.</param>
    /// <param name="runAgain">The steps of its planning the session runs: the plan and the planning step where none is given.</param>
    private static async Task PlannedInTheNextVisitAsync(string directory, WorkflowDefinition definition, HarnessFactory harness, OrchestratorLayout layout, string? answer = null, bool inOrder = true, string visit = "planning+2", string[]? runAgain = null)
    {
        var (_, _, again) = Records("r1", directory, definition);

        using (again)
        {
            var next = new FakeRunner();
            var resumed = Resumed(definition, again, harness, layout, next, new JumpingClock());

            if (answer is not null)
            {
                resumed.Takes(resumed.OpenQuestions.Single().Id, answer, null);
            }

            Assert.Equal(FlowRunStatus.Paused, (await resumed.EndsAsync(Token)).Status);

            var update = UpdatesOf(harness, layout).Updates.Single();
            var planned = next.Started.Where(started => started.StartsWith($"{visit}.plan", StringComparison.Ordinal));

            Assert.Equal(("u1", FlowUpdateStates.Done, $"{visit}.planupdate"), (update.Id, update.State, update.Step));
            Assert.Equal(runAgain ?? [$"{visit}.plan", $"{visit}.planupdate"], inOrder ? planned : planned.Order(StringComparer.Ordinal));
            Assert.Equal("held?", resumed.OpenQuestions.Single().Problem);
            Assert.Null(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Hold);
        }
    }

    /// <summary>
    /// An update whose planning group was to run again is given up where that visit is never run - the group's failure,
    /// asked of a person, answered retry, and its new visit's <c>when</c> read false as the session that went on drew it -
    /// saying so, and the run goes on as that skip has it: nothing waits for a planning that never comes. (A session that
    /// takes a run up goes on in the visit a member's failure ended, never reading its <c>when</c> again: only a retry draws
    /// a new visit.)
    /// </summary>
    [Fact]
    public async Task AnUpdateWhosePlanningGroupIsSkippedWhereItWasToRunAgain_IsGivenUp()
    {
        using var temp = new TempDirectory();
        var definition = Parse(PlanningDecides(Resuming, "pause").Replace("    onFailure: pause\n", "    onFailure: pause\n    when: visit == 1\n", StringComparison.Ordinal));
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner();
        var plan = runner.Hold("plan");
        var beside = runner.Hold("beside");

        using (records)
        {
            var coordinator = Begun(definition, records, harness, layout, runner);

            _ = await coordinator.EndsAsync(Token);
            coordinator.Takes(coordinator.OpenQuestions.Single().Id, "go", null);

            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("planning.plan");
            await runner.StartedAsync("beside");
            plan.TrySetResult(FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "no plan"));
            await TestWaits.UntilAsync(() => coordinator.OpenQuestions.Any(question => question.Kind == "failure"), Token);
            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("in fact, build only the parser")));
            beside.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
        }

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var next = new FakeRunner();
            var resumed = Resumed(definition, again, harness, layout, next, new JumpingClock());

            resumed.Takes(resumed.OpenQuestions.Single().Id, "retry", null);
            Assert.Equal(FlowRunStatus.Paused, (await resumed.EndsAsync(Token)).Status);

            var update = UpdatesOf(harness, layout).Updates.Single();

            Assert.Equal(
                ("u1", FlowUpdateStates.Failed, "'planning+2', the group its planning step 'planning.planupdate' is in, was skipped, for its when read false: the request is recorded and no plan holds it"),
                (update.Id, update.State, update.Why));
            Assert.Empty(next.Started);
            Assert.Equal("held?", resumed.OpenQuestions.Single().Problem);
        }
    }

    /// <summary>
    /// An update whose planning group an earlier iteration of the loop around it skipped, handed over while the loop's newest
    /// iteration has not drawn that group yet, waits for it and is planned there: the newest instance around the planning is
    /// that iteration, whose scope still draws the group, never the visit the earlier iteration skipped. Red where the newest
    /// instance around the planning is looked for among visits alone, which have a scope to stand in: the skipped visit would
    /// read as the planning that never comes, and the update be given up while its group is still to run.
    /// </summary>
    [Fact]
    public async Task AnUpdateWhosePlanningGroupAnEarlierIterationSkipped_WaitsForTheNewestIteration_AndIsPlannedThere()
    {
        using var temp = new TempDirectory();
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            inputs:
              - name: request
            steps:
              - name: rounds
                repeat:
                  until: 'iteration == 2'
                  maxIterations: 2
                steps:
                  - name: first
                    type: orient
                  - name: wait
                    type: orient
                    dependsOn: [first]
                    when: iteration == 2
                  - name: planning
                    dependsOn: [wait]
                    when: iteration == 2
                    steps:
                      - name: plan
                        type: reason
                        agent: planner
                        prompt: plan.md
                        outputs: plan.json
                      - name: planupdate
                        type: reason
                        agent: planner
                        prompt: plan.md
                        outputs: plan.json
                      - name: check
                        type: orient
                        dependsOn: [plan]
              - name: later
                type: orient
                dependsOn: [rounds]
            """) with
        {
            Amend = new FlowAmend("request", 5, null, "rounds.planning.planupdate", "check", "plan.scope", "later", "later", "later", null),
        };
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner();
        var wait = runner.Hold("wait");

        using (records)
        {
            var coordinator = Begun(definition, records, harness, layout, runner);
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("rounds#2.wait");
            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("in fact, build only the parser")));

            await UntilItIsAsync(harness, layout, "rounds#1.planning", FlowInstanceState.Skipped);
            wait.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));

            var end = await coordinator.Ends(session);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        }

        var update = UpdatesOf(harness, layout).Updates.Single();

        Assert.Equal(("u1", FlowUpdateStates.Done, "rounds#2.planning.planupdate", (string?)null), (update.Id, update.State, update.Step, update.Why));

        // What runs before the planning's group is drawn is the loop's alone; what the update set going comes after it.
        Assert.Equal(["rounds#1.first", "rounds#2.first", "rounds#2.wait"], runner.Started.Take(3));
        Assert.Equal("later", runner.Started[^1]);
        Assert.Contains("rounds#2.planning.planupdate", runner.Started);
    }

    /// <summary>
    /// An update raised once this session deleted the read-only agent its planning goes on with - the plan's, deleted as a
    /// group's end found its work over, the first update planned and nothing open that plans again - is planned in a fresh
    /// agent of its own, never in the one deleted: the session's one holder of the agents it deleted says so. Red where the
    /// raise asks no holder of them, and the records alone, which hold every agent live here: the planning would go on in
    /// the agent deleted.
    /// </summary>
    [Fact]
    public async Task AnUpdateRaisedOnceTheSessionDeletedThePlannersAgent_IsPlannedInAFreshAgent()
    {
        using var temp = new TempDirectory();
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            inputs:
              - name: request
            steps:
              - name: planning
                steps:
                  - name: plan
                    type: reason
                    prompt: plan.md
                    outputs: plan.json
                  - name: planupdate
                    type: reason
                    resume: plan
                    prompt: plan.md
                    outputs: plan.json
                  - name: check
                    type: orient
                    dependsOn: [plan]
              - name: later
                dependsOn: [planning]
                steps:
                  - name: wait
                    type: orient
              - name: last
                type: orient
                dependsOn: [later]
            """) with
        {
            Amend = new FlowAmend("request", 5, null, "planning.planupdate", "check", "plan.scope", "last", "last", "last", null),
        };
        var plan = FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"scope": []}"""));
        var planned = new List<string?>();
        var runner = new FakeRunner()
            .On("plan", plan)
            .On("planupdate", run =>
            {
                lock (planned)
                {
                    planned.Add(run.WorksIn);
                }

                return plan;
            });
        var wait = runner.Hold("wait");
        var last = runner.Hold("last");
        var deleted = new List<string>();
        var planDeleted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(
                definition,
                runner,
                new RunnerFacts(),
                new JumpingClock(),
                inputs: Request,
                records: records,
                updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout),
                deleteAgent: (_, agent, _) =>
                {
                    lock (deleted)
                    {
                        deleted.Add(agent);
                    }

                    if (agent == "a1")
                    {
                        planDeleted.TrySetResult();
                    }

                    return Task.FromResult(new CommandOutcome(0, "deleted"));
                });
            var session = coordinator.RunAsync(Token);

            // The first update is planned in the plan's own agent, while the planning's group is over and the next one runs.
            await runner.StartedAsync("later.wait");
            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("in fact, build only the parser")));
            await TestWaits.UntilAsync(() => UpdatesOf(harness, layout).Updates.Any(update => update is { Id: "u1", State: FlowUpdateStates.Done }), Token);

            // The next group's end finds the plan's work over: nothing waits that plans again, so its agent is deleted.
            wait.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            await runner.StartedAsync("last");
            await planDeleted.Task.WaitAsync(Bound, Token);

            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("and the lexer too")));
            await TestWaits.UntilAsync(() => UpdatesOf(harness, layout).Updates.Any(update => update is { Id: "u2", State: FlowUpdateStates.Done }), Token);
            last.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));

            var end = await coordinator.Ends(session);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        }

        Assert.Equal(["planning.planupdate", "planning.planupdate+2"], runner.Started.Where(started => started.StartsWith("planning.planupdate", StringComparison.Ordinal)));
        Assert.Equal(2, planned.Count);
        Assert.Equal("a1", planned[0]);
        Assert.NotNull(planned[1]);
        Assert.NotEqual("a1", planned[1]);
        Assert.Equal("a1", deleted[0]);
        Assert.Equal(1, deleted.Count(agent => agent == "a1"));
    }

    /// <summary>
    /// The always steps of a run a failure ended run however it went, though an update is under way: its planning step, which
    /// the run ended before, is the next session's to run, and no hold of it keeps from starting the steps this one ends with -
    /// nor does the group it is in, which stands open for it, where an always step depends on that group.
    /// </summary>
    /// <param name="after">Whether the always step depends on the group the update is planned in.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheAlwaysStepsOfARunAFailureEnded_RunThoughAnUpdateIsUnderWay(bool after)
    {
        using var temp = new TempDirectory();
        var definition = Parse(Resuming + "\n  - name: tidy\n    type: orient\n    always: true" + (after ? "\n    dependsOn: [planning]" : string.Empty));
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner();
        var plan = runner.Hold("plan");
        var beside = runner.Hold("beside");

        using (records)
        {
            var coordinator = Begun(definition, records, harness, layout, runner);

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("planning.plan");
            await runner.StartedAsync("beside");
            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("in fact, build only the parser")));
            beside.TrySetResult(FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "red"));
            await UntilItIsAsync(harness, layout, "planning.planupdate", FlowInstanceState.NotRun);
            plan.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));

            Assert.Equal(FlowRunStatus.Failed, (await coordinator.Ends(session)).Status);
        }

        var tidied = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Last(step => step.Step == "tidy");

        Assert.Equal(nameof(FlowInstanceState.Done), tidied.State);
        Assert.StartsWith("tidy", runner.Started[^1], StringComparison.Ordinal);
        Assert.Equal(FlowUpdateStates.UnderWay, StateOfTheUpdate(harness, layout));
    }

    /// <summary>
    /// The planning of an update waits for the step whose conversation it goes on with where that step is still to run as it
    /// waits for one in flight - not drawn yet here, for what it depends on still runs - so the plan the update changes is
    /// written first, and never over the update's.
    /// </summary>
    [Fact]
    public async Task ThePlanningOfAnUpdate_WaitsForTheStepItGoesOnWith_WhereThatStepIsStillToRun()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Resuming.Replace(
            "      - name: plan\n        type: reason\n        agent: planner\n",
            "      - name: survey\n        type: orient\n      - name: plan\n        type: reason\n        agent: planner\n        dependsOn: [survey]\n",
            StringComparison.Ordinal));
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner();
        var survey = runner.Hold("survey");

        using (records)
        {
            var coordinator = Begun(definition, records, harness, layout, runner);

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("planning.survey");
            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("in fact, build only the parser")));
            await UntilItIsAsync(harness, layout, "planning.planupdate", FlowInstanceState.NotStarted);
            Assert.Equal(
                ["resumes planning.plan"],
                harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "planning.planupdate").WaitsOn);
            survey.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
        }

        Assert.Equal(["planning.survey", "planning.plan", "planning.planupdate"], runner.Started.Where(started => started is "planning.survey" or "planning.plan" or "planning.planupdate"));
        Assert.Equal(FlowUpdateStates.Done, StateOfTheUpdate(harness, layout));
    }

    /// <summary>
    /// A step of the planning an older issue stopped is run again under the hold of an update, once the issue is fixed: the visit
    /// of the recovery that sends it back stands outside the planning, and what it resets inside it, which is what the hold goes
    /// by; and where the step works in an open agent, so is what has that agent take the main tree in first, though that stands in the
    /// recovery. Red where the hold keeps either waiting: the updated plan waits for it, and it for that plan, for ever.
    /// </summary>
    /// <param name="inAnAgent">Whether the step works in an open agent, which takes the main tree in before the step runs again.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AStepOfThePlanningAnIssueStopped_RunsAgainUnderTheHoldOfAnUpdate_OnceTheIssueIsFixed(bool inAnAgent)
    {
        using var temp = new TempDirectory();
        var definition = Parse(Lean
            .Replace("steps:\n  - name: ask\n", $"recover:\n  onSuccess: failed-step\n  onFailure: pause\n  steps:\n    - name: mend\n      type: orient\n{(inAnAgent ? "    - name: take-in\n      type: refresh\n      of: source\n      all: true\n" : string.Empty)}steps:\n{(inAnAgent ? "  - name: one\n    type: create-agent\n    agent: worker.md\n" : string.Empty)}  - name: ask\n{(inAnAgent ? "    dependsOn: [one]\n" : string.Empty)}", StringComparison.Ordinal)
            .Replace("      - name: planupdate\n", $"      - name: survey\n        type: reason\n{(inAnAgent ? "        in: one\n" : string.Empty)}        prompt: work.md\n        outputs: work.json\n        onPreExisting: triage\n      - name: planupdate\n", StringComparison.Ordinal)
            + "\n  - name: triage\n    type: reason\n    prompt: triage.md\n    outputs: pre-existing.json\n    raised: preExisting\n    onAddress: recover\n");
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner()
            .On("survey", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: run.Spelling == "planning.survey" ? [FlowPreExistingTests.Issue("a hole in the parser", blocks: true)] : null))
            .On("triage", run => FlowPreExistingTests.Course("fix", run.Issue!.Title));
        var mend = runner.Hold("mend");
        var planned = runner.Hold("planupdate");

        using (records)
        {
            var coordinator = Begun(definition, records, harness, layout, runner);
            _ = await coordinator.EndsAsync(Token);
            coordinator.Takes(coordinator.OpenQuestions.Single().Id, "go", null);

            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("recover.mend");
            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("in fact, build only the parser")));
            await runner.StartedAsync("planning.planupdate");
            mend.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            var plan = FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"items": [], "scope": []}"""));

            // The take-in only reads the main tree, as the planning step does: it goes on beside it.
            await runner.StartedAsync("planning.survey+2");
            planned.TrySetResult(plan);

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
            Assert.Equal("held?", coordinator.OpenQuestions.Single().Problem);
        }

        Assert.Equal(FlowUpdateStates.Done, StateOfTheUpdate(harness, layout));
        Assert.Equal(
            ["planning.survey", "planning.planupdate", .. inAnAgent ? ["recover.take-in"] : Array.Empty<string>(), "planning.survey+2"],
            runner.Started.Where(started => started.StartsWith("planning.survey", StringComparison.Ordinal) || started is "planning.planupdate" or "recover.take-in"));
    }

    /// <summary>
    /// What a person decided of one of two issues that stopped a step of the planning is not kept while the fix of the other owes the step
    /// its rerun under the hold of an update: it has not gone on. Red where the hold, under which it waits for none, has it kept.
    /// </summary>
    [Fact]
    public async Task WhatAPersonDecided_OfAStepOfThePlanningThatIsToRunAgain_IsNotKeptUnderTheHoldOfAnUpdate()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Lean
            .Replace("steps:\n  - name: ask\n", "recover:\n  onSuccess: failed-step\n  onFailure: pause\n  steps:\n    - name: mend\n      type: orient\n    - name: take-in\n      type: refresh\n      of: source\n      all: true\nsteps:\n  - name: one\n    type: create-agent\n    agent: worker.md\n  - name: ask\n    dependsOn: [one]\n", StringComparison.Ordinal)
            .Replace("      - name: planupdate\n", "      - name: survey\n        type: reason\n        in: one\n        prompt: work.md\n        outputs: work.json\n        onPreExisting: triage\n      - name: planupdate\n", StringComparison.Ordinal)
            + "\n  - name: triage\n    type: reason\n    prompt: triage.md\n    outputs: pre-existing.json\n    raised: preExisting\n    onAddress: recover\n");
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner()
            .On("survey", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: run.Spelling == "planning.survey" ? [FlowPreExistingTests.Issue("a hole in the parser", blocks: true), FlowPreExistingTests.Issue("a slow reader", blocks: true)] : null))
            .On("triage", run => run.Issue!.Title == "a slow reader" ? FlowPreExistingTests.Course("fix", run.Issue.Title) : FlowPreExistingTests.AsksAbout(run.Issue.Title));
        var mend = runner.Hold("mend");
        var takenIn = runner.Hold("take-in");
        var planned = runner.Hold("planupdate");

        using (records)
        {
            var coordinator = Begun(definition, records, harness, layout, runner);
            _ = await coordinator.EndsAsync(Token);
            coordinator.Takes(coordinator.OpenQuestions.Single().Id, "go", null);

            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("recover.mend");
            await TestWaits.UntilAsync(() => coordinator.OpenQuestions.Any(question => question.Kind == FlowQuestions.OlderIssue), Token);
            await AnsweredAsync(coordinator, coordinator.OpenQuestions.Single(question => question.Kind == FlowQuestions.OlderIssue).Id, "ignore");
            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("in fact, build only the parser")));
            await runner.StartedAsync("planning.planupdate");
            mend.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            await runner.StartedAsync("recover.take-in");
            await coordinator.SettledAsync(Token);

            // The step runs again only once the take-in, held here, has ended.
            Assert.DoesNotContain("planning.survey+2", runner.Started);
            var ignored = coordinator.Instances["triage"].Output!;
            Assert.Equal(("ignore", null), (ignored["course"]!.GetValue<string>(), ignored["decidedFor"]?.GetValue<string>()));

            takenIn.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            planned.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"items": [], "scope": []}""")));
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
            Assert.Equal("held?", coordinator.OpenQuestions.Single().Problem);
        }

        Assert.Contains("planning.survey+2", runner.Started);
    }

    /// <summary>
    /// What a person decided of an issue that stopped a step of the planning is kept as nothing of the step's issues is left to settle, and
    /// not as the hold of an update has the step wait for none. One whose only issue they ignored under the hold went on for that, and is
    /// not run again as the issue is fixed for another after all: red where that is kept as a step stops waiting alone, which the hold
    /// had made it do before. One a second issue stops still waits for that fix: red where the hold's start has it kept.
    /// </summary>
    /// <param name="second">Whether the second issue, open till the updated plan stands, stops the step too, and the first is decided on before the hold; else it stops another step of the planning.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhatAPersonDecided_OfAnIssueThatStoppedAStepOfThePlanning_IsKeptByItsIssues_NotByTheHoldOfAnUpdate(bool second)
    {
        using var temp = new TempDirectory();
        const string Reason = "    type: reason\n    prompt: work.md\n    outputs: work.json\n    onPreExisting: triage\n";
        var inside = Reason.Replace("    ", "        ", StringComparison.Ordinal);
        var definition = Parse(Lean
            .Replace("steps:\n  - name: ask\n", $"recover:\n  onSuccess: failed-step\n  onFailure: pause\n  steps:\n    - name: mend\n      type: orient\nsteps:\n  - name: late\n    dependsOn: [ask]\n{Reason}  - name: ask\n", StringComparison.Ordinal)
            .Replace("      - name: planupdate\n", $"      - name: survey\n{inside}      - name: other\n{inside}      - name: planupdate\n", StringComparison.Ordinal)
            + "\n  - name: triage\n    type: reason\n    prompt: triage.md\n    outputs: pre-existing.json\n    raised: preExisting\n    onAddress: recover\n");
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        static FlowStepResult Stopped(params string[] by) => FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [.. by.Select(title => FlowPreExistingTests.Issue(title, blocks: true))]);
        var urgent = FlowPreExistingTests.Course("duplicate", "a line dropped");
        urgent.Output!["duplicates"] = "triage";
        urgent.Output["blocks"] = true;
        urgent.Output["solution"] = "Read each line whole";
        urgent.Output["days"] = 1;
        var dropped = 0;
        var runner = new FakeRunner()
            .On("survey", run => run.Spelling != "planning.survey" ? Stopped() : second ? Stopped("a hole in the parser", "a slow reader") : Stopped("a hole in the parser"))
            .On("other", _ => second ? Stopped() : Stopped("a slow reader"))
            .On("triage", run => run.Issue!.Title == "a line dropped" ? dropped++ == 0 ? urgent : FlowPreExistingTests.Course("unproven", run.Issue.Title) : FlowPreExistingTests.AsksAbout(run.Issue.Title));
        var late = runner.Hold("late");
        var planned = runner.Hold("planupdate");
        var mend = runner.Hold("mend");

        using (records)
        {
            var coordinator = Begun(definition, records, harness, layout, runner);
            _ = await coordinator.EndsAsync(Token);
            coordinator.Takes(coordinator.OpenQuestions.Single().Id, "go", null);

            async Task IgnoredAsync(string title)
            {
                bool AsksOfIt(FlowQuestion question) => question.Kind == FlowQuestions.OlderIssue && coordinator.Instances.Values.Any(step => step.Spelling == question.AskedBy(coordinator) && step.Issue?.Title == title);
                await TestWaits.UntilAsync(() => coordinator.OpenQuestions.Any(AsksOfIt), Token);
                await AnsweredAsync(coordinator, coordinator.OpenQuestions.Single(AsksOfIt).Id, "ignore");
            }

            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("late");

            if (second)
            {
                await IgnoredAsync("a hole in the parser");
            }

            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("in fact, build only the parser")));
            await runner.StartedAsync("planning.planupdate");

            if (!second)
            {
                await IgnoredAsync("a hole in the parser");
            }

            late.TrySetResult(Stopped("a line dropped"));
            planned.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"items": [], "scope": []}""")));

            // The second issue keeps the planning open till the first is fixed after all, once the updated plan stands. It is decided on
            // while that fix is at work: a session with nothing at work ends over its open question, and takes no answer more.
            await runner.StartedAsync("recover.mend");
            await IgnoredAsync("a slow reader");
            mend.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));

            var end = await coordinator.Ends(session);
            Assert.True(end.Status == FlowRunStatus.Paused, OlderIssueRules.Standing(coordinator));
            Assert.Equal("held?", coordinator.OpenQuestions.Single().Problem);
        }

        // The two that the fix sends back start in either order.
        var started = runner.Started.Where(started => started is "recover.mend" or "late+2" or "planning.survey+2").ToList();
        Assert.Equal("recover.mend", started[0]);
        Assert.Equal(second ? ["late+2", "planning.survey+2"] : ["late+2"], started.Skip(1).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A step of a fix that a circle failed, told to run again while a plan update holds the run, waits for the plan to stand and runs then
    /// for what else was fixed of what stopped it, once. Red where it starts under the hold, or is taken as over while it lasts.
    /// </summary>
    [Fact]
    public async Task AStepACircleFailed_ToldToRunAgainUnderTheHoldOfAnUpdate_RunsOnceThePlanStands()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Lean
            .Replace("steps:\n  - name: ask\n", "recover:\n  onSuccess: failed-step\n  onFailure: pause\n  steps:\n    - name: mend\n      type: reason\n      prompt: work.md\n      outputs: work.json\n      onFailure: pause\n      onPreExisting: triage\n    - name: folded\n      type: orient\n      dependsOn: [mend]\nsteps:\n  - name: long\n    type: orient\n    dependsOn: [ask]\n  - name: think\n    type: reason\n    prompt: work.md\n    outputs: work.json\n    onPreExisting: triage\n  - name: ask\n", StringComparison.Ordinal)
            + "\n  - name: triage\n    type: reason\n    prompt: triage.md\n    outputs: pre-existing.json\n    raised: preExisting\n    onAddress: recover\n");
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        static FlowStepResult Stopped(params string[] by) => FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [.. by.Select(title => FlowPreExistingTests.Issue(title, blocks: true))]);
        var again = FlowPreExistingTests.Course("duplicate", "a line dropped");
        again.Output!["duplicates"] = "triage";
        var runner = new FakeRunner()
            .On("think", run => run.Spelling == "think" ? Stopped("a hole in the parser") : Stopped())
            .On("mend", run => run.Spelling == "recover.mend" ? Stopped("a line dropped", "a word split") : Stopped())
            .On("triage", run => run.Issue!.Title == "a line dropped" ? again : FlowPreExistingTests.Course("fix", run.Issue.Title));
        var longer = runner.Hold("long");
        var planned = runner.Hold("planupdate");

        using (records)
        {
            var coordinator = Begun(definition, records, harness, layout, runner);
            _ = await coordinator.EndsAsync(Token);
            coordinator.Takes(coordinator.OpenQuestions.Single(question => question.Kind == "pause").Id, "go", null);

            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("long");
            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("in fact, build only the parser")));
            await runner.StartedAsync("planning.planupdate");
            await AnsweredAsync(coordinator, coordinator.OpenQuestions.Single(question => question.Kind == "failure").Id, "goOn");
            Assert.DoesNotContain(runner.Started, started => started is "recover.mend+2" or "recover.folded");

            planned.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"items": [], "scope": []}""")));
            await runner.StartedAsync("recover.mend+2");
            longer.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
            Assert.Equal("held?", coordinator.OpenQuestions.Single().Problem);
            Assert.Equal(FlowInstanceState.Done, coordinator.Instances["recover"].State);
        }

        Assert.Equal(["recover.mend", "planning.planupdate", "recover.mend+2", "recover.folded"], runner.Started.Where(started => started is "recover.mend" or "recover.mend+2" or "recover.folded" or "planning.planupdate"));
    }

    /// <summary>
    /// A planning that failed holding a step an issue stopped is in progress again for an update: that step runs again once its issue is
    /// fixed, and only then is what its success raises raised, what waits for it run, and the planning ends - whether that fix is done after the update or was before it, while the
    /// planning stood failed. Red where the half-made work is gone on from, or the planning stays open.
    /// </summary>
    /// <param name="fixedBefore">Whether the issue is fixed before the update is given.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFailedPlanningAnUpdateReopens_EndsOverTheStepAnIssueStoppedInIt_OnceThatRanAgain(bool fixedBefore)
    {
        using var temp = new TempDirectory();
        var definition = Parse(Lean
            .Replace("steps:\n  - name: ask\n", "recover:\n  onSuccess: failed-step\n  onFailure: pause\n  steps:\n    - name: mend\n      type: orient\nsteps:\n  - name: ask\n", StringComparison.Ordinal)
            .Replace("    gather: [scope]\n", "    gather: [scope]\n    onFailure: continue\n", StringComparison.Ordinal)
            .Replace("      - name: planupdate\n", "      - name: survey\n        type: reason\n        prompt: work.md\n        outputs: work.json\n        onPreExisting: triage\n      - name: told\n        type: orient\n        on: {step: survey, outcome: success}\n      - name: uses\n        type: orient\n        dependsOn: [survey]\n      - name: breaks\n        type: orient\n      - name: planupdate\n", StringComparison.Ordinal)
            + "\n  - name: triage\n    type: reason\n    prompt: triage.md\n    outputs: pre-existing.json\n    raised: preExisting\n    onAddress: recover\n");
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner()
            .On("survey", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: run.Spelling == "planning.survey" ? [FlowPreExistingTests.Issue("a hole in the parser", blocks: true)] : null))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"items": [], "scope": []}""")))
            .On("triage", run => FlowPreExistingTests.Course("fix", run.Issue!.Title));
        var mend = runner.Hold("mend");
        var breaks = runner.Hold("breaks");

        using (records)
        {
            var coordinator = Begun(definition, records, harness, layout, runner);
            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("recover.mend");
            await runner.StartedAsync("planning.breaks");
            breaks.TrySetResult(FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "it broke"));
            await UntilItIsAsync(harness, layout, "planning", FlowInstanceState.Failed);

            if (fixedBefore)
            {
                mend.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
                Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
                Assert.Equal(FlowInstanceState.Done, coordinator.Instances["recover"].State);
                Assert.True(coordinator.AmendmentHandedOver("in fact, build only the parser", "amend-orchestrator-request", out var problem) == FlowHandedOver.Taken, problem);
            }
            else
            {
                Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("in fact, build only the parser")));
                await UntilItIsAsync(harness, layout, "planning.planupdate", FlowInstanceState.Done);
                mend.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            }

            var end = fixedBefore ? await coordinator.EndsAsync(Token) : await coordinator.Ends(session);
            Assert.True(end.Status == FlowRunStatus.Paused && coordinator.Instances["planning"].State == FlowInstanceState.Done, OlderIssueRules.Standing(coordinator));
            var told = coordinator.Instances.Values.Single(step => step.Step.Name == "told" && step.State == FlowInstanceState.Done);
            Assert.Equal("planning.survey+2", told.RaisedBy!.Spelling);

            // What the failure left never run is drawn before the group ends, never over a plan still being made: once, after the rerun it depends on.
            Assert.Equal(["planning.survey", "planning.survey+2", "planning.uses+2"], runner.Started.Where(started => started.StartsWith("planning.survey", StringComparison.Ordinal) || started.StartsWith("planning.uses", StringComparison.Ordinal)));
        }

        Assert.Equal(FlowUpdateStates.Done, StateOfTheUpdate(harness, layout));
    }

    /// <summary>Waits, within the test's bound, until the run's records on disk say <paramref name="instance"/> stands as <paramref name="state"/>.</summary>
    internal static Task UntilItIsAsync(HarnessFactory harness, OrchestratorLayout layout, string instance, FlowInstanceState state)
        => TestWaits.UntilAsync(
            () => harness.OrchestrationStore.ReadSpeltFlow(layout) is { } flow && flow.Steps.Any(step => step.Instance == instance && step.State == state.ToString()),
            Token,
            seen: () => $"'{instance}' is waited for to stand {state}, and the run's records hold {string.Join(", ", (harness.OrchestrationStore.ReadSpeltFlow(layout)?.Steps ?? []).Select(step => $"{step.Instance} {step.State}"))}");

    /// <summary>
    /// Hands <paramref name="answer"/> to the running session, whose loop alone changes the run, and waits till it took it and settled: an
    /// answer given by the row's own thread (<see cref="FlowCoordinator.TryAnswer(string, string, out string?)"/>) is for between two
    /// sessions, and beside a running one changes the run under its loop.
    /// </summary>
    private static async Task AnsweredAsync(FlowCoordinator coordinator, string question, string answer)
    {
        Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAnswerAsync(question, answer)));
        await coordinator.SettledAsync(Token);
    }

    /// <summary>
    /// The engine of a run of <paramref name="definition"/> that begins, over the run's records; named
    /// <paramref name="runName"/> as the command that starts it names the run, where a row reads the name in what it says.
    /// </summary>
    private static FlowCoordinator Begun(WorkflowDefinition definition, FlowRunRecords records, HarnessFactory harness, OrchestratorLayout layout, FakeRunner runner, TimeProvider? clock = null, string? runName = null, Func<Func<Task<FlowAdvice>>, Task<FlowAdvice>>? startAsking = null)
        => TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock ?? new JumpingClock(), inputs: Request, records: records, runName: runName, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout), startAsking: startAsking);

    /// <summary>Drives a run to its gate, the first pause answered and the planning run, and answers the gate's question.</summary>
    private static async Task<string> ToTheGateAsync(FlowCoordinator coordinator)
    {
        _ = await coordinator.EndsAsync(Token);
        Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
        _ = await coordinator.EndsAsync(Token);

        var gate = coordinator.OpenQuestions.Single();
        Assert.Equal("held?", gate.Problem);
        return gate.Id;
    }

    /// <summary>How the one update of the run stands, read from its records.</summary>
    private static string StateOfTheUpdate(HarnessFactory harness, OrchestratorLayout layout)
        => UpdatesOf(harness, layout).Updates.Single().State;

    /// <summary><paramref name="flow"/> with a group after the planning's check, which the <c>then</c> that names the check resets with it.</summary>
    private static string Audited(string flow)
        => flow.Replace(
            "        dependsOn: [plan]\n",
            "        dependsOn: [plan]\n      - name: audit\n        dependsOn: [check]\n        steps:\n          - name: read\n            type: orient\n",
            StringComparison.Ordinal);

    /// <summary>
    /// A check the run ended before has passed nothing: where a failure beside the planning stops the run while the
    /// planning step is in flight, that step ends done and the check its <c>then</c> names - with the group after it - is
    /// never run in that session, so the update stays under way with nothing placed, and the session that goes on runs the
    /// check, and the group, on the updated plan before the plan stands and what it held goes on.
    /// </summary>
    /// <param name="grouped">Whether a group after the check is reset with it.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACheckTheRunEndedBefore_IsRunByTheSessionThatGoesOn_BeforeThePlanStands(bool grouped)
    {
        using var temp = new TempDirectory();
        var definition = Parse(grouped ? Audited(Lean) : Lean);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner();
        var later = runner.Hold("later");
        var planning = runner.Hold("planupdate");

        using (records)
        {
            var coordinator = Begun(definition, records, harness, layout, runner);
            coordinator.Takes(await ToTheGateAsync(coordinator), "go", null);

            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("later");
            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("in fact, build only the parser")));
            await runner.StartedAsync("planning.planupdate");

            // The failure stops the run while the planning step is in flight, which then runs to its end.
            later.TrySetResult(FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "red"));
            await UntilItIsAsync(harness, layout, "later", FlowInstanceState.Failed);
            planning.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));

            Assert.Equal(FlowRunStatus.Failed, (await coordinator.Ends(session)).Status);
        }

        var left = UpdatesOf(harness, layout).Updates.Single();

        Assert.Equal(("u1", FlowUpdateStates.UnderWay, (string?)null), (left.Id, left.State, left.Why));
        Assert.Null(left.Pieces);
        Assert.DoesNotContain("planning.check+2", runner.Started);

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var next = new FakeRunner();
            var resumed = Resumed(definition, again, harness, layout, next, new JumpingClock());

            Assert.Equal(FlowRunStatus.Done, (await resumed.EndsAsync(Token)).Status);

            string[] ran = grouped ? ["planning.check+2", "planning.audit+2.read", "later"] : ["planning.check+2", "later"];

            Assert.Equal(ran, next.Started);
            Assert.Equal(FlowUpdateStates.Done, StateOfTheUpdate(harness, layout));
            Assert.Null(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Hold);
        }

        // The architecture says the rule where it says when a plan stands.
        Assert.Contains(
            "so a plan waits for the session that runs its check, and never stands unchecked",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A plan whose check is never run on it, for the group around it took a failure - the plan's own step failed beside
    /// the planning of the update, which had ended - is one that check never passes: the update is given up, saying which
    /// step was never run and why, with nothing placed and the hold ended, never carried out unchecked - where that failure is
    /// passed over, so no visit of the group comes that would plan it anew.
    /// </summary>
    /// <param name="grouped">Whether a group after the check is never run with it.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APlanWhoseCheckIsNeverRun_ForItsGroupTookAFailure_IsGivenUp(bool grouped)
    {
        using var temp = new TempDirectory();
        var definition = Parse(PlanningDecides(grouped ? Audited(Lean) : Lean, "continue"));
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner();
        var plan = runner.Hold("plan");

        using (records)
        {
            var coordinator = Begun(definition, records, harness, layout, runner);

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("planning.plan");
            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("in fact, build only the parser")));

            // The update is planned and its then decided while the plan is in flight, which then fails.
            await TestWaits.UntilAsync(() => UpdatesOf(harness, layout).Updates.Single().Then is not null, Token);
            plan.TrySetResult(FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "no plan"));

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
        }

        var update = UpdatesOf(harness, layout).Updates.Single();

        Assert.Equal(
            ("u1", FlowUpdateStates.Failed, "its plan never passed 'planning.check', which was never run, for 'planning.plan' failed and its group took the failure: the request is recorded and no plan holds it"),
            (update.Id, update.State, update.Why));
        Assert.Null(update.Pieces);
        Assert.Null(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Hold);
        Assert.Equal(["planning.plan", "planning.planupdate"], runner.Started);
    }

    /// <summary>
    /// A check drawn on the updated plan once its group's failure was passed over - the planning step ended after the failure, so its
    /// <c>then</c> is followed in the group in progress again - waits for the step that failure had left never run, which runs now: where that
    /// one passes, the check runs and the plan stands; where it fails, the check is never run any more either, and the update is given up, saying what blocks the check.
    /// </summary>
    /// <param name="passes">Whether the step the failure had left never run passes as it runs.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task APlanWhoseCheckAStepLeftNeverRunBlocks_StandsAsThatStepEnds(bool passes)
    {
        using var temp = new TempDirectory();
        var definition = Parse(PlanningDecides(
            Lean.Replace("        dependsOn: [plan]\n", "        dependsOn: [plan, survey]\n      - name: survey\n        type: orient\n        dependsOn: [plan]\n", StringComparison.Ordinal),
            "continue"));
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner().On("survey", _ => FlowStepResult.Ended(passes, passes ? HarnessExit.Success : HarnessExit.CommandFailed));
        var plan = runner.Hold("plan");
        var planning = runner.Hold("planupdate");

        using (records)
        {
            var coordinator = Begun(definition, records, harness, layout, runner);

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("planning.plan");
            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("in fact, build only the parser")));
            await runner.StartedAsync("planning.planupdate");

            plan.TrySetResult(FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "no plan"));
            await UntilItIsAsync(harness, layout, "planning.check", FlowInstanceState.NotRun);
            planning.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
        }

        var update = UpdatesOf(harness, layout).Updates.Single();

        Assert.Equal(
            passes
                ? ("u1", FlowUpdateStates.Done, null)
                : ("u1", FlowUpdateStates.Failed, "its plan never passed 'planning.check+2', which was never run, for 'planning.survey' failed and its group took the failure: the request is recorded and no plan holds it"),
            (update.Id, update.State, update.Why));
        Assert.Null(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Hold);
        Assert.Equal(["planning.plan", "planning.planupdate", "planning.survey", .. passes ? ["planning.check+2"] : Array.Empty<string>()], runner.Started);
    }

    /// <summary>
    /// A check a failure that ended the run blocks is not given up with it: the session that goes on runs the step that
    /// failed again, which frees the check, so the update stays under way until that session has run both and its plan stands.
    /// </summary>
    [Fact]
    public async Task ACheckAFailureThatEndedTheRunBlocks_WaitsForTheSessionThatRunsThatStepAgain()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Lean.Replace(
            "        dependsOn: [plan]\n",
            "        dependsOn: [plan, survey]\n      - name: survey\n        type: orient\n        dependsOn: [plan]\n        onFailure: stop\n",
            StringComparison.Ordinal));
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner();
        var survey = runner.Hold("survey");

        using (records)
        {
            var coordinator = Begun(definition, records, harness, layout, runner);

            _ = await coordinator.EndsAsync(Token);
            coordinator.Takes(coordinator.OpenQuestions.Single().Id, "go", null);

            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("planning.survey");
            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("in fact, build only the parser")));
            await TestWaits.UntilAsync(() => UpdatesOf(harness, layout).Updates.Single().Then is not null, Token);
            survey.TrySetResult(FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "red"));

            Assert.Equal(FlowRunStatus.Failed, (await coordinator.Ends(session)).Status);
            Assert.Equal(FlowNotRunCause.DependencyFailed, coordinator.Instances["planning.check"].NotRunCause);
        }

        Assert.Equal(FlowUpdateStates.UnderWay, StateOfTheUpdate(harness, layout));

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var next = new FakeRunner();
            var resumed = Resumed(definition, again, harness, layout, next, new JumpingClock());

            Assert.Equal(FlowRunStatus.Paused, (await resumed.EndsAsync(Token)).Status);
            Assert.Equal(["planning.survey", "planning.check"], next.Started);
            Assert.Equal(FlowUpdateStates.Done, StateOfTheUpdate(harness, layout));
        }
    }

    /// <summary>
    /// A check whose failure ended the run (<c>onFailure: stop</c>) has passed nothing and is run again by the session that
    /// goes on: the update stays under way with nothing placed, and the plan stands once that session's attempt of the
    /// check has ended, with the group after it.
    /// </summary>
    /// <param name="grouped">Whether a group after the check waits for it.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACheckWhoseFailureEndedTheRun_IsRunAgain_BeforeThePlanStands(bool grouped)
    {
        using var temp = new TempDirectory();
        var definition = Deciding(Parse(grouped ? Audited(Lean) : Lean), "check", "stop");
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = FailingItsSecondCheck(_ => { });
        string gate;

        using (records)
        {
            var coordinator = Begun(definition, records, harness, layout, runner);
            gate = await ToTheGateAsync(coordinator);
            Assert.Equal(FlowHandedOver.Taken, coordinator.AmendmentHandedOver("in fact, build only the parser", "amend-orchestrator-request", out _));

            Assert.Equal(FlowRunStatus.Failed, (await coordinator.EndsAsync(Token)).Status);
        }

        var left = UpdatesOf(harness, layout).Updates.Single();

        Assert.Equal(("u1", FlowUpdateStates.UnderWay, (string?)null), (left.Id, left.State, left.Why));
        Assert.Null(left.Pieces);
        Assert.Equal("planning.check+2", runner.Started[^1]);

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var next = new FakeRunner();
            var resumed = Resumed(definition, again, harness, layout, next, new JumpingClock());

            Assert.Equal(FlowRunStatus.Paused, (await resumed.EndsAsync(Token)).Status);

            string[] ran = grouped ? ["planning.check+2", "planning.audit+2.read"] : ["planning.check+2"];

            Assert.Equal(ran, next.Started);
            Assert.Equal(FlowUpdateStates.Done, StateOfTheUpdate(harness, layout));
            Assert.Equal([gate], resumed.OpenQuestions.Select(question => question.Id));
        }
    }

    /// <summary>
    /// A check whose failure a person's answer let end the run - its handler at its bound, the answer <c>fail</c> - is run
    /// again by no session: the plan never passes it, and the update is given up, saying so, with nothing placed and the hold
    /// ended. Red where the next session is taken to run it again, as it runs one whose failure alone ended the run: the
    /// update would stay under way for ever.
    /// </summary>
    [Fact]
    public async Task AnUpdateWhoseChecksFailureAnAnswerLetStand_IsGivenUp()
    {
        using var temp = new TempDirectory();
        var definition = Deciding(
            Parse(Lean.Replace(
                "        dependsOn: [plan]\n",
                "        dependsOn: [plan]\n      - name: repair\n        type: orient\n        on: {step: check, outcome: failure}\n        then: check\n        maxVisits: 1\n",
                StringComparison.Ordinal)),
            "check",
            "stop");
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner().On("check", run => run.Visit == 1
            ? FlowStepResult.Ended(passed: true, HarnessExit.Success)
            : FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "red"));

        using (records)
        {
            var coordinator = Begun(definition, records, harness, layout, runner);
            _ = await ToTheGateAsync(coordinator);
            Assert.Equal(FlowHandedOver.Taken, coordinator.AmendmentHandedOver("in fact, build only the parser", "amend-orchestrator-request", out _));
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
            // The check's first ending, a success, passed its handler by: the visit its failure raises is the handler's second.
            Assert.Equal(["planning.planupdate", "planning.check+2", "planning.repair+2", "planning.check+3"], runner.Started.TakeLast(4));
            Assert.Equal(FlowUpdateStates.UnderWay, StateOfTheUpdate(harness, layout));

            var asked = coordinator.OpenQuestions.Single(question => question.Kind == "visitBound");
            Assert.True(coordinator.TryAnswer(asked.Id, "fail", null, out _));
            Assert.Equal(FlowRunStatus.Failed, (await coordinator.EndsAsync(Token)).Status);
        }

        var update = UpdatesOf(harness, layout).Updates.Single();

        Assert.Equal(
            ("u1", FlowUpdateStates.Failed, "its plan never passed 'planning.check+3', which failed and an answer ended the run over it: the request is recorded and no plan holds it"),
            (update.Id, update.State, update.Why));
        Assert.Null(update.Pieces);
        Assert.Null(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Hold);
    }

    /// <summary>
    /// A flow whose planning group ends the run over its failure (<c>onFailure: stop</c>) once <c>again</c>, the handler that
    /// sends the run back to it, has made its one visit, beside a step of its own, <c>survey</c>.
    /// </summary>
    private const string SentBackOnce = """
        name: flow
        inputs:
          - name: request
        steps:
          - name: planning
            onFailure: stop
            gather: [scope]
            steps:
              - name: plan
                type: reason
                agent: planner
                prompt: plan.md
                outputs: plan.json
              - name: planupdate
                type: reason
                agent: planner
                prompt: plan.md
                outputs: plan.json
              - name: check
                type: orient
                dependsOn: [plan]
          - name: again
            type: orient
            on: {step: planning, outcome: failure}
            maxVisits: 1
            then: planning
          - name: survey
            type: orient
          - name: later
            type: orient
            dependsOn: [planning, survey]
        """;

    /// <summary>A check that fails.</summary>
    private static FlowStepResult Red => FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "red");

    /// <summary>
    /// A failure of the planning's own group that a person's <c>fail</c> ended the run over stands, whatever plan update waits
    /// for what becomes of that group: the update is given up, its entry naming the group and the answer, nothing of the
    /// group is put in progress again for it, the run ends naming the group, and a resume stays stopped on it and starts
    /// nothing. Red where the group is read as standing for the update: it would be put in progress again, its failure and the
    /// answer undone, and the run a person ended would go on.
    /// </summary>
    /// <param name="inFlight">Whether the update's own planning step was in flight as another step failed the group, and ended done after; otherwise the update was given while the question stood open.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnAnswerThatEndsTheRunOverThePlanningsGroup_Stands_AndTheUpdateIsGivenUp(bool inFlight)
    {
        using var temp = new TempDirectory();
        var definition = Parse(SentBackOnce);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner();
        var first = runner.Hold("check");
        var planning = runner.Hold("planupdate");

        using (records)
        {
            var coordinator = Begun(definition, records, harness, layout, runner);
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("planning.check");
            var second = runner.Hold("check");
            first.TrySetResult(Red);
            await runner.StartedAsync("planning+2.check");

            if (inFlight)
            {
                Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("in fact, build only the parser")));
                await runner.StartedAsync("planning+2.planupdate");
                second.TrySetResult(Red);
                await UntilItIsAsync(harness, layout, "planning+2.check", FlowInstanceState.Failed);
                planning.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"scope": []}""")));
                Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
            }
            else
            {
                second.TrySetResult(Red);
                Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
                Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("in fact, build only the parser", "amend-orchestrator-request", out var refused), refused ?? "taken");
            }

            Assert.Equal((FlowUpdateStates.UnderWay, (string?)null), (StateOfTheUpdate(harness, layout), UpdatesOf(harness, layout).Updates.Single().Why));
            var started = runner.Started.Count;

            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single(question => question.Kind == "visitBound").Id, "fail", null, out var problem), problem);
            var end = await coordinator.EndsAsync(Token);

            Assert.Equal((FlowRunStatus.Failed, "failed; 1 step failed: planning+2"), (end.Status, end.Summary));
            Assert.Equal(started, runner.Started.Count);
            Stands(coordinator);
        }

        GivenUp();

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var next = new FakeRunner();
            var resumed = Resumed(definition, again, harness, layout, next, new JumpingClock());
            var end = await resumed.EndsAsync(Token);

            Assert.Equal((FlowRunStatus.Failed, "failed; 1 step failed: planning+2"), (end.Status, end.Summary));
            Assert.Empty(next.Started);
            Stands(resumed);
        }

        GivenUp();
        Assert.Contains(
            "So is one whose group's failure a person's `fail` ended the run over, its entry naming the group and that answer: the failure stands, no visit comes, and nothing of the group is put in progress again for an update.",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);

        static void Stands(FlowCoordinator run)
        {
            var group = run.Instances["planning+2"];
            Assert.Equal((FlowInstanceState.Failed, FlowFailure.EndedRun, "visitBound"), (group.State, group.Failure, group.EndedByQuestion));
        }

        void GivenUp()
        {
            var update = UpdatesOf(harness, layout).Updates.Single();

            Assert.Equal(
                (FlowUpdateStates.Failed, (string?)null, "'planning+2', the group its planning step 'planning.planupdate' is in, failed and an answer ended the run over it: the request is recorded and no plan holds it"),
                (update.State, update.Step, update.Why));
            Assert.Null(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Hold);
        }
    }

    /// <summary>
    /// A flow whose planning group's failure a handler, <c>mend</c>, takes with no redirect, beside a step of its own,
    /// <c>survey</c>, that the step after both waits for.
    /// </summary>
    private const string Mended = """
        name: flow
        inputs:
          - name: request
        steps:
          - name: planning
            gather: [scope]
            steps:
              - name: plan
                type: reason
                agent: planner
                prompt: plan.md
                outputs: plan.json
              - name: planupdate
                type: reason
                agent: planner
                prompt: plan.md
                outputs: plan.json
              - name: check
                type: orient
                dependsOn: [plan]
          - name: mend
            type: orient
            on: {step: planning, outcome: failure}
          - name: survey
            type: orient
          - name: later
            type: orient
            dependsOn: [planning, survey]
        """;

    /// <summary>
    /// A group whose failure a handler took, put in progress again to plan an update, keeps that failure handled on the member
    /// that handed it over - by the same handler, read out through every group the failure was handed on to - and the
    /// session's end says it so: handled, never passed over. Red where the reopening passes over every member whose failure
    /// the group had taken, or reads the decision of the innermost group alone: the run would end saying a step failed and
    /// was passed over that a handler took.
    /// </summary>
    /// <param name="nested">Whether the planning group is within another, <c>prep</c>, which took its failure and whose failure the handler took; otherwise the handler took the planning group's own.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFailureAHandlerTook_StaysHandled_AsTheGroupIsPutInProgressAgainForAnUpdate(bool nested)
    {
        using var temp = new TempDirectory();
        var definition = nested
            ? NestedIn(Nested + "\n  - name: mend\n    type: orient\n    on:\n      step: prep\n      outcome: failure")
            : Parse(Mended);
        var group = nested ? "prep.planning" : "planning";
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner()
            .On("check", run => run.Spelling == $"{group}.check" ? Red : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var planning = runner.Hold("planupdate");
        var survey = runner.Hold("survey");

        if (nested)
        {
            _ = runner.On("plan", PlanOf("one"));
        }

        using (records)
        {
            var coordinator = Begun(definition, records, harness, layout, runner);
            var session = coordinator.RunAsync(Token);
            await UntilItIsAsync(harness, layout, "mend", FlowInstanceState.Done);

            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("two items, in fact")));
            await UntilItIsAsync(harness, layout, $"{group}.planupdate", FlowInstanceState.Running);
            planning.TrySetResult(nested ? PlanOf("two") : FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"scope": []}""")));
            survey.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            var end = await coordinator.Ends(session);

            Assert.Equal((FlowRunStatus.Done, "done; 1 failure was handled: check, by mend"), (end.Status, end.Summary));
            var member = coordinator.Instances[$"{group}.check"];
            Assert.Equal((FlowInstanceState.Failed, (FlowFailure?)null, "mend"), (member.State, member.Failure, member.HandledBy));
        }

        Assert.Equal(FlowUpdateStates.Done, StateOfTheUpdate(harness, layout));
        Assert.Contains(
            "a member that handed its failure to one keeps that failure as the group's was decided, handled by the handler or the answer that took it or passed over (`FlowCoordinator.DecidedOver`)",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// An always member of the planning group - run after that group's ending, its failure handed past it to the group
    /// around it, <c>prep</c> - keeps that failure as <c>prep</c>'s was decided as both are put in progress again for an
    /// update: passed over, for <c>prep</c>'s <c>onFailure</c> passed its own failure over, whatever the planning group had
    /// become - done, or failed with its own failure handled by a handler - in the session that plans the update and in one
    /// that takes the run up from its records. Red where the reopening reads the direct members of each group that had
    /// taken a failure alone: the member stays <c>prep</c>'s, and a resume fails the planning group over it; and where the
    /// failed planning group is read as the one that took it: the member would read handled by the handler of a failure
    /// that was not its own.
    /// </summary>
    /// <param name="planningFailed">Whether the planning group failed over its check, a handler taking that failure; otherwise it ended done.</param>
    /// <param name="resumed">Whether another session goes on from the planning of the update.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task AnAlwaysMembersFailureHandedPastItsEndedGroup_StaysAsTheGroupThatTookItDecided_AsBothAreInProgressAgain(bool planningFailed, bool resumed)
    {
        using var temp = new TempDirectory();
        var definition = NestedIn("""
            name: flow
            inputs:
              - name: request
            steps:
              - name: prep
                gather: [items]
                onFailure: continue
                steps:
                  - name: planning
                    gather: [items]
                    steps:
                      - name: plan
                        type: reason
                        agent: planner
                        prompt: plan.md
                        outputs: plan.json
                      - name: planupdate
                        type: reason
                        agent: planner
                        prompt: plan.md
                        outputs: plan.json
                      - name: check
                        type: orient
                        dependsOn: [plan]
                      - name: tidy
                        type: orient
                        always: true
                  - name: mend
                    type: orient
                    on:
                      step: planning
                      outcome: failure
                  - name: hold
                    type: pause
                    question: held?
                    options: [stay, go]
              - name: survey
                type: orient
                dependsOn: [prep]
              - name: work
                type: orient
                dependsOn: [prep, survey]
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var clock = new JumpingClock();
        var passed = FlowStepResult.Ended(passed: true, HarnessExit.Success);
        var runner = new FakeRunner()
            .On("plan", PlanOf("one"))
            .On("check", run => planningFailed && run.Visit == 1 ? Red : passed)
            .On("tidy", run => run.Visit == 1 ? Red : passed);
        var survey = runner.Hold("survey");
        var planning = runner.Hold("planupdate");
        FlowInstance tidy;

        using (records)
        {
            var coordinator = Begun(definition, records, harness, layout, runner, clock);
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);

            // The planning group ended before its always member ran, and the member's failure went on to prep, at work.
            tidy = coordinator.Instances["prep.planning.tidy"];
            Assert.Equal((FlowInstanceState.Failed, (FlowFailure?)FlowFailure.TakenByGroup), (tidy.State, tidy.Failure));
            Assert.Equal(planningFailed ? FlowInstanceState.Failed : FlowInstanceState.Done, coordinator.Instances["prep.planning"].State);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out var problem), problem);

            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("survey");
            Assert.Equal((FlowInstanceState.Failed, (FlowFailure?)FlowFailure.PassedOver), (coordinator.Instances["prep"].State, coordinator.Instances["prep"].Failure));

            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("two items, in fact")));
            await UntilItIsAsync(harness, layout, "prep.planning.planupdate", FlowInstanceState.Running);

            if (resumed)
            {
                coordinator.RequestStop();
                Assert.Equal(FlowRunStatus.Stopped, (await coordinator.Ends(session)).Status);
            }
            else
            {
                planning.TrySetResult(PlanOf("two"));
                survey.TrySetResult(passed);
                Assert.Equal(FlowRunStatus.Done, (await coordinator.Ends(session)).Status);
                tidy = coordinator.Instances["prep.planning.tidy"];
                Assert.Equal(planningFailed ? "mend" : null, coordinator.Instances["prep.planning.check"].HandledBy);
            }
        }

        if (resumed)
        {
            var (_, _, again) = Records("r1", temp.Path, definition);

            using (again)
            {
                var next = new FakeRunner().On("plan", PlanOf("one")).On("planupdate", PlanOf("two"));
                var going = Resumed(definition, again, harness, layout, next, clock);
                Assert.Equal(FlowRunStatus.Done, (await going.EndsAsync(Token)).Status);
                tidy = going.Instances["prep.planning.tidy"];
                Assert.Equal(planningFailed ? "mend" : null, going.Instances["prep.planning.check"].HandledBy);
            }
        }

        Assert.Equal((FlowInstanceState.Failed, (FlowFailure?)FlowFailure.PassedOver, (string?)null), (tidy.State, tidy.Failure, tidy.HandledBy));
        Assert.Equal(FlowUpdateStates.Done, StateOfTheUpdate(harness, layout));
    }

    /// <summary>
    /// Groups nested at any depth around the planning of an update, each of which took the failure of the one within it
    /// and failed, the outermost passing it over, are put in progress again with the update's raise in one walk: each
    /// member under them looked at once, each group's taker and decision read once, so the work grows as the nesting does,
    /// never a walk out to the outermost for each group, nor each group's record written with its whole spelling, which
    /// grows with its depth (FlowRunRecords.WriteStepFiles): a record keeps its link alone. The step whose failure began it
    /// is left passed over, as the outermost decided. As many redirects are owed elsewhere as there are groups, and each group
    /// asks for its own by one look (OwedRedirects.By), never a scan of them all. Counted by the steps the walk takes, at three depths, never by a clock.
    /// </summary>
    [Fact]
    public async Task GroupsNestedAroundThePlanning_AreInProgressAgain_InOneWalk_LinearInTheirDepth()
    {
        const int Size = 10;
        var counted = new Dictionary<int, long>();

        foreach (var depth in new[] { Size, 2 * Size, 3 * Size })
        {
            using var temp = new TempDirectory();
            var names = Enumerable.Range(1, depth).Select(level => "g" + level.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToList();
            var lines = new List<string> { "name: flow", "inputs:", "  - name: request", "steps:" };
            var indent = "  ";

            foreach (var name in names)
            {
                lines.Add($"{indent}- name: {name}");

                if (name == "g1")
                {
                    lines.Add($"{indent}  onFailure: continue");
                }

                lines.Add($"{indent}  steps:");
                indent += "    ";
            }

            var inner = indent + "    ";
            lines.AddRange([
                $"{indent}- name: planning",
                $"{indent}  steps:",
                $"{inner}- name: plan", $"{inner}  type: reason", $"{inner}  agent: planner", $"{inner}  prompt: plan.md", $"{inner}  outputs: plan.json",
                $"{inner}- name: planupdate", $"{inner}  type: reason", $"{inner}  agent: planner", $"{inner}  prompt: plan.md", $"{inner}  outputs: plan.json",
                $"{inner}- name: check", $"{inner}  type: orient", $"{inner}  dependsOn: [plan]",
                "  - name: gate", "    type: pause", "    question: held?", "    options: [stay, go]", "    dependsOn: [g1]",
                "  - name: make", "    steps:", "      - name: worker", "        type: create-agent", "        agent: maker",
            ]);

            // Beside them, as many redirects owed as groups, each by a handler of a failed step and asking of the agent open.
            for (var side = 1; side <= depth; side++)
            {
                lines.AddRange([
                    $"  - name: side{side}", "    type: orient", "    dependsOn: [make]",
                    $"  - name: back{side}", "    type: orient", $"    on: {{step: side{side}, outcome: failure}}", "    then: make",
                ]);
            }

            var path = string.Join('.', names);
            var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", string.Join('\n', lines) + "\n") with
            {
                Amend = new FlowAmend("request", 5, null, $"{path}.planning.planupdate", "check", "plan.scope", "gate", "gate", "gate", null),
            };
            var (harness, layout, records) = Records("r1", temp.Path, definition);
            var runner = new FakeRunner().On("check", Red);

            for (var side = 1; side <= depth; side++)
            {
                _ = runner.On($"side{side}", Red);
            }

            using (records)
            {
                var coordinator = Begun(definition, records, harness, layout, runner);
                Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
                Assert.Equal((FlowFailure?)FlowFailure.TakenByGroup, coordinator.Instances[$"{path}.planning"].Failure);
                Assert.Equal(depth, harness.OrchestrationStore.ReadFlow(layout)!.Redirects!.Count);

                counted[depth] = DssHarness.Core.Work.Counted(() =>
                    Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("in fact, build only the parser", "amend-orchestrator-request", out var problem), problem ?? "taken"));

                Assert.All(
                    names.Select((_, at) => string.Join('.', names.Take(at + 1))),
                    group => Assert.Equal(FlowInstanceState.Running, coordinator.Instances[group].State));
                Assert.Equal(
                    ((FlowFailure?)FlowFailure.PassedOver, (string?)null),
                    (coordinator.Instances[$"{path}.planning.check"].Failure, coordinator.Instances[$"{path}.planning.check"].HandledBy));
            }
        }

        _ = LinearWork.Grows(depth => counted[depth], Size, "the walk that puts the groups around the planning in progress again");
    }

    /// <summary>
    /// A group whose failure a person's <c>accept</c> at its handler's bound took, put in progress again to plan an update,
    /// keeps that failure handled by that answer on the member that handed it over, and the session's end says so beside the
    /// earlier visit's, which the handler took. Red where the reopening passes the member over: the run would end saying a
    /// step failed and was passed over that the answer took.
    /// </summary>
    [Fact]
    public async Task AFailureAnAnswerAcceptedAtItsHandlersBound_StaysHandled_AsTheGroupIsPutInProgressAgainForAnUpdate()
    {
        using var temp = new TempDirectory();
        var definition = Parse(SentBackOnce);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner()
            .On("check", run => run.Spelling is "planning.check" or "planning+2.check" ? Red : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("planupdate", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"scope": []}""")));

        using (records)
        {
            var coordinator = Begun(definition, records, harness, layout, runner);
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("in fact, build only the parser", "amend-orchestrator-request", out var refused), refused ?? "taken");
            var bound = coordinator.OpenQuestions.Single(question => question.Kind == "visitBound");

            Assert.True(coordinator.TryAnswer(bound.Id, "accept", null, out var problem), problem);
            var end = await coordinator.EndsAsync(Token);

            Assert.Equal((FlowRunStatus.Done, $"done; 2 failures were handled: planning, by again, check, by {bound.Id}"), (end.Status, end.Summary));
            var member = coordinator.Instances["planning+2.check"];
            Assert.Equal((FlowInstanceState.Failed, (FlowFailure?)null, bound.Id), (member.State, member.Failure, member.HandledBy));
        }

        Assert.Equal(FlowUpdateStates.Done, StateOfTheUpdate(harness, layout));
    }

    /// <summary>
    /// A question the ending of a group asked - its handler at its bound - is withdrawn as a later plan update puts that group
    /// in progress again, and the group's next ending asks anew: never an old question left open over a group at work, whose
    /// answer would end it while the update is planned in it. Red where the reopening leaves that question open.
    /// </summary>
    [Fact]
    public async Task AQuestionAGroupsEndingAsked_IsWithdrawn_AsAnUpdatePutsTheGroupInProgressAgain()
    {
        using var temp = new TempDirectory();
        var definition = NestedIn(Nested + "\n  - name: tell\n    type: orient\n    maxVisits: 1\n    on:\n      step: prep\n      outcome: success");
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner().On("plan", PlanOf("one")).On("planupdate", PlanOf("two"));
        var survey = runner.Hold("survey");

        using (records)
        {
            var coordinator = Begun(definition, records, harness, layout, runner);
            var session = coordinator.RunAsync(Token);
            await UntilItIsAsync(harness, layout, "tell", FlowInstanceState.Done);

            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("two items, in fact")));
            await TestWaits.UntilAsync(() => AskedOverPrep(1), Token);
            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("two items still")));
            await TestWaits.UntilAsync(() => AskedOverPrep(2), Token);
            survey.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
        }

        Assert.Equal(["withdrawn", "open"], QuestionsOf(harness, layout).Questions.Select(question => question.State));

        bool AskedOverPrep(int times)
            => harness.OrchestrationStore.ReadSpeltQuestions(layout) is { } asked
                && asked.Questions.Count(question => question.Kind == "visitBound") == times;
    }

    /// <summary>A handler's group the planning stands in, whose <c>then</c> goes back over a group that leaves an agent open.</summary>
    private const string ThenOverAnAgent = """
        name: flow
        inputs:
          - name: request
        steps:
          - name: make
            steps:
              - name: worker
                type: create-agent
                agent: maker
          - name: scan
            type: orient
            dependsOn: [make]
          - name: prep
            on: {step: scan, outcome: failure}
            then: make
            steps:
              - name: planning
                steps:
                  - name: plan
                    type: reason
                    agent: planner
                    prompt: plan.md
                    outputs: plan.json
                  - name: planupdate
                    type: reason
                    agent: planner
                    prompt: plan.md
                    outputs: plan.json
                  - name: check
                    type: orient
                    dependsOn: [plan]
          - name: survey
            type: orient
          - name: work
            type: orient
            dependsOn: [scan, survey]
        """;

    /// <summary>
    /// Redirects owed side by side, each asking of an agent it would leave open, cost as much more each as the one before: the
    /// resume that reads them back beside their questions, and the session that carries out an answer to each. Counted by the steps they take, never by a clock, over one flow in which that many of its steps fail.
    /// Red where an answer or the resume looks through every redirect owed for the one it is about
    /// (OwedRedirects.Asking).
    /// </summary>
    [Fact]
    public async Task RedirectsOwedSideBySide_CostALookEach_ToReadBack_AndToAnswer()
    {
        const int Size = 4;
        var readBack = new Dictionary<int, long>();
        var answered = new Dictionary<int, long>();
        var decided = new Dictionary<int, long>();

        foreach (var owed in new[] { Size, 2 * Size, 3 * Size })
        {
            using var temp = new TempDirectory();
            var lines = new List<string>
            {
                "name: flow", "inputs:", "  - name: request", "steps:",
                "  - name: make", "    steps:", "      - name: worker", "        type: create-agent", "        agent: maker",
                "  - name: side00", "    type: pause", "    question: go on?", "    options: [stay, go]",
            };

            // One side after another, so the steps a session takes are the same however its threads run; and one more than may fail,
            // so each that fails has one that waits for it, their names of one width: the place of each is read by its characters.
            for (var at = 1; at <= (3 * Size) + 1; at++)
            {
                var (side, before) = (Side(at), Side(at - 1));
                lines.AddRange([
                    $"  - name: side{side}", "    type: orient", $"    dependsOn: [side{before}]",
                    $"  - name: back{side}", "    type: orient", $"    on: {{step: side{side}, outcome: failure}}", "    then: make",
                ]);
            }

            var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", string.Join('\n', lines) + "\n");
            var (harness, layout, records) = Records("r1", temp.Path, definition);
            var runner = new FakeRunner();

            for (var side = 1; side <= owed; side++)
            {
                _ = runner.On($"side{Side(side)}", Red);
            }

            using (records)
            {
                // Each asking of the advisor ends on the loop's own turn, so no pass is made for its advice alone at one size and not at another.
                var coordinator = Begun(definition, records, harness, layout, runner, startAsking: asking => asking());
                Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
                Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out var refused), refused);
                // Each operation of an ordered set one step: admission's queues deepen with what they hold.
                decided[owed] = await DssHarness.Core.Work.CountedAsync(async () => Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status), operations: true);
            }

            var (_, _, again) = Records("r1", temp.Path, definition);

            using (again)
            {
                FlowCoordinator? resumed = null;
                readBack[owed] = DssHarness.Core.Work.Counted(() => { resumed = Resumed(definition, again, harness, layout, new FakeRunner(), new JumpingClock()); });
                Assert.Equal(owed, resumed!.OpenQuestions.Count);

                answered[owed] = await DssHarness.Core.Work.CountedAsync(async () =>
                {
                    foreach (var asked in resumed.OpenQuestions.ToList())
                    {
                        Assert.True(resumed.TryAnswer(asked.Id, "no", null, out var problem), problem);
                    }

                    Assert.Equal(FlowRunStatus.Done, (await resumed.EndsAsync(Token)).Status);
                });
            }
        }


        // The session that decides them does not grow by exactly as much each time: what it does beside them differs by a few
        // steps from size to size. A look at each redirect owed by each ending would make what it takes grow by Size * Size more, from twice the size to
        // three times it, than from the size to twice it: half of that tells the two apart.
        var uneven = Math.Abs(decided[3 * Size] - 2 * decided[2 * Size] + decided[Size]);
        Assert.True(uneven < Size * Size / 2, $"the session that decides the redirects grows past their number: {string.Join(", ", decided.Values)}");
        _ = LinearWork.Grows(owed => readBack[owed], Size, "the resume that reads the redirects back");
        _ = LinearWork.Grows(owed => answered[owed], Size, "the answers to the redirects' questions");

        static string Side(int at) => at.ToString("D2", System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// A handler's group whose ending asks twice - of its own handler at its bound, then of the agents its <c>then</c> would
    /// leave open - asks one after the other, for the group has ended for the ending it answers only once its own handlers
    /// have. None of its questions outlives the ending that asked it: the answer to the first brings the second, and a plan
    /// update that puts the group in progress again withdraws whichever stands; an answer that ends the group failed brings no
    /// second. Red where a question of an ending that is
    /// over stands open, or an answer brings none of what is still to ask (FlowCoordinator.WithdrawWhatItsEndingAsks,
    /// FlowCoordinator.EndedForItsEnding).
    /// </summary>
    /// <param name="accepted">Whether the first question, asked again, is answered <c>accept</c>; <c>fail</c> where not.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EveryQuestionAGroupsEndingAsked_EndsWithThatEnding(bool accepted)
    {
        using var temp = new TempDirectory();
        var definition = NestedIn(ThenOverAnAgent + "\n  - name: tell\n    type: orient\n    maxVisits: 1\n    on:\n      step: prep\n      outcome: success");
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner().On("scan", Red).On("plan", PlanOf("one")).On("planupdate", PlanOf("two"));
        var survey = runner.Hold("survey");

        using (records)
        {
            var coordinator = Begun(definition, records, harness, layout, runner);
            var session = coordinator.RunAsync(Token);
            await UntilItIsAsync(harness, layout, "tell", FlowInstanceState.Done);

            // The first ending asks of the agent alone; each after it of the handler at its bound, and of the agent once that is answered.
            await TestWaits.UntilAsync(() => Asked("openAgents").Count == 1, Token);
            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("two items, in fact")));
            await TestWaits.UntilAsync(() => Asked("visitBound").Count == 1, Token);
            Assert.Equal(["withdrawn"], Asked("openAgents"));
            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("two items still")));
            await TestWaits.UntilAsync(() => Asked("visitBound").Count == 2, Token);
            Assert.Equal(["withdrawn"], Asked("openAgents"));

            await AnsweredAsync(coordinator, QuestionsOf(harness, layout).Questions.Single(question => question is { Kind: "visitBound", State: "open" }).Id, accepted ? "accept" : "fail");

            if (accepted)
            {
                await TestWaits.UntilAsync(() => Asked("openAgents").Count == 2, Token);
                Assert.Equal(["withdrawn", "answered"], Asked("visitBound"));
                Assert.Equal(["withdrawn", "open"], Asked("openAgents"));
                Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("two items after all")));
                await TestWaits.UntilAsync(() => Asked("visitBound").Count == 3, Token);
            }

            survey.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));

            Assert.NotEqual(FlowRunStatus.Done, (await coordinator.Ends(session)).Status);
        }

        Assert.Equal(accepted ? ["withdrawn", "answered", "open"] : ["withdrawn", "answered"], Asked("visitBound"));
        Assert.Equal(accepted ? ["withdrawn", "withdrawn"] : ["withdrawn"], Asked("openAgents"));

        // Where each question of the kind stands, in the order asked.
        List<string> Asked(string kind)
            => [.. (harness.OrchestrationStore.ReadSpeltQuestions(layout)?.Questions ?? []).Where(question => question.Kind == kind).Select(question => question.State)];
    }

    /// <summary>
    /// A redirect a handler's group decides as it ends again, after a plan update put it in progress again and let go of the one
    /// it had decided, its own question refused by the disk for good, is never said asking the withdrawn question of the one
    /// let go: the state names its own question, which the group's own record holds, so the run is taken up, waits on that
    /// question, and its answer lets the run go on. Red where the question of the redirect before is said for it: the take-up
    /// refuses the run for good (FlowRunRecords.RedirectsOf).
    /// </summary>
    [Fact]
    public async Task ARedirectDecidedAfterOneLetGo_ItsQuestionRefusedByTheDisk_IsTakenUpAskingItsOwn()
    {
        using var temp = new TempDirectory();
        var definition = NestedIn(ThenOverAnAgent);
        var (harness, layout, begun) = Records("r1", temp.Path, definition);
        begun.Dispose();
        var full = new IOException("There is not enough space on the disk.");
        var runner = new FakeRunner().On("scan", Red).On("plan", PlanOf("one")).On("planupdate", PlanOf("two"));

        using (var records = WriteFailsOnce.Records(harness, layout, definition, OrchestratorLayout.QuestionsFileName, "\"q2\"", full, times: int.MaxValue))
        {
            var coordinator = Begun(definition, records, harness, layout, runner);
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
            Assert.Equal([("q1", "open")], Asked());
            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("two items, in fact", "amend-orchestrator-request", out var refused), refused ?? "taken");
            Assert.Contains(full, KnownCauses.EachKept(await Assert.ThrowsAnyAsync<Exception>(async () => await coordinator.EndsAsync(Token))));
        }

        Assert.Equal([("q1", "withdrawn")], Asked());
        Assert.Equal("q2", Assert.Single(harness.OrchestrationStore.ReadFlow(layout)!.Redirects!).Question);

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var resumed = Resumed(definition, again, harness, layout, new FakeRunner(), new JumpingClock());
            Assert.Equal(FlowRunStatus.Paused, (await resumed.EndsAsync(Token)).Status);
            Assert.Equal([("q1", "withdrawn"), ("q2", "open")], Asked());
            Assert.True(resumed.TryAnswer("q2", "no", null, out var problem), problem);
            var end = await resumed.EndsAsync(Token);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
            Assert.Null(resumed.Instances["make"].LeftBy);
        }

        List<(string, string)> Asked()
            => [.. harness.OrchestrationStore.ReadFlowQuestions(layout)!.Questions.Select(question => (question.Id, question.State))];
    }

    /// <summary>
    /// A redirect a handler's group decided, asking whether to leave an agent open, goes with the ending that decided it as a
    /// plan update puts that group in progress again: the redirect is owed no more, its question withdrawn, and the ending the
    /// group was raised for waits on it again, with every handler of it that was done - so the group's next end decides its
    /// <c>then</c> anew and asks anew, whose answer lets the run go on, the failure taken by the first handler as before. In one live session; in a session that took the run up beside the open question; and where
    /// the process ended as the failed step said the ending waits again, which the resume settles, or as the group's own
    /// record said it in progress, which ends again there - the update under way at either, its entry the first write of its raise, so that session plans it. And where the state's
    /// writes fail from the one without the redirect on and the others go through: the question is withdrawn only once a
    /// state without the redirect is written (FlowRunRecords.WaitForTheState), and the update's entry names no visit until then,
    /// so the session that takes the run up finds the redirect beside its question open and the update still to raise, and lets
    /// go of both as it raises it. Red where the
    /// reopening withdraws the question alone: the redirect waits on it for ever, holding everything it would reset for the
    /// rest of the session; and where it drops the redirect alone: the ending settled already, the group's <c>then</c> is
    /// never decided again (FlowCoordinator.PutInProgressAgain, FlowCoordinator.WaitAgainOn).
    /// </summary>
    /// <param name="where">The road the update takes to the group.</param>
    [Theory]
    [InlineData("in the session")]
    [InlineData("in a resumed session")]
    [InlineData("the process ends as the ending waits again")]
    [InlineData("the process ends as the group is in progress again")]
    [InlineData("the state's write fails from there")]
    public async Task ARedirectAHandlersGroupAskedOf_IsDecidedAgainByItsNextEnd_AsAnUpdatePutsTheGroupInProgressAgain(string where)
    {
        using var temp = new TempDirectory();
        // A handler of the same failure, declared before the group and ended done with it: it took the failure.
        var definition = NestedIn(ThenOverAnAgent.Replace("  - name: prep\n", "  - name: note\n    type: orient\n    on: {step: scan, outcome: failure}\n  - name: prep\n", StringComparison.Ordinal));
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = Runner();
        var crashes = where.StartsWith("the process ends", StringComparison.Ordinal);
        var fails = where == "the state's write fails from there";
        var files = RedirectsHeld.OnceNoneAsks(harness.FileSystem);

        if (fails)
        {
            records.Dispose();
            records = new FlowRunRecords(files, new OrchestrationStore(files, harness.Output), layout, FlowRunContext.Of("r1", definition));
        }

        // The process ends at the first write of the run's state that holds the redirect no more once it was owed asking -
        // the failed step's, whose ending waits on the group again - or at the one that says the group in progress.
        var owed = false;
        var crashing = new CrashingRecords(records, _ => false, picksRun: run =>
        {
            var asks = run.Redirects is [{ Handler: "prep", Question: not null }];
            owed |= asks;
            return crashes
                && owed
                && !asks
                && run.Steps.Single(step => step.Instance == "prep").State == (where == "the process ends as the ending waits again" ? FlowInstanceState.Done : FlowInstanceState.Running);
        });

        // Beside the group, a step at work keeps the session live as the group's question stands open.
        var survey = where == "in a resumed session" ? null : runner.Hold("survey");

        FlowCoordinator last;
        using (records)
        {
            last = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), inputs: Request, records: crashing, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));
            var session = last.RunAsync(Token);
            await TestWaits.UntilAsync(() => Asked().Count == 1, Token);

            if (where == "in a resumed session")
            {
                Assert.Equal(FlowRunStatus.Paused, (await last.Ends(session)).Status);
                Assert.Equal(["open"], Asked());
            }
            else if (fails)
            {
                await TestWaits.UntilAsync(() => harness.OrchestrationStore.ReadSpeltFlow(layout)!.Redirects is [{ Question: not null }], Token);
                _ = last.OfferAmendmentAsync("two items, in fact");
                await TestWaits.UntilAsync(() => files.Held, Token);
                survey!.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
                Assert.Contains(files.Failure, KnownCauses.EachKept(await Assert.ThrowsAnyAsync<Exception>(async () => await last.Ends(session))));

                // On disk: the redirect owed still, and the question it asks open.
                Assert.Equal("prep", Assert.Single(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Redirects!).Handler);
                Assert.Equal(["open"], Asked());

                // And the update under way, naming no visit: its entry never says a raise whole whose groups no state holds in progress again.
                Assert.Equal<(string, string?)>((FlowUpdateStates.UnderWay, null), (UpdatesOf(harness, layout).Updates.Single().State, UpdatesOf(harness, layout).Updates.Single().Step));
            }
            else
            {
                Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await last.Weighed(last.OfferAmendmentAsync("two items, in fact")));

                if (crashes)
                {
                    await TestWaits.UntilAsync(() => crashing.Ended, Token);
                }
                else
                {
                    await TestWaits.UntilAsync(() => Asked().Count == 2, Token);
                }

                survey!.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
                Assert.Equal(FlowRunStatus.Paused, (await last.Ends(session)).Status);
            }

            if (where == "in the session")
            {
                await AnsweredAsync(last);
            }
        }

        if (where != "in the session")
        {
            if (crashes)
            {
                // On disk: the redirect gone, its question still open, and the failed step's ending waiting on the group again.
                var left = harness.OrchestrationStore.ReadSpeltFlow(layout)!;
                Assert.True(left.Redirects is null or []);
                Assert.Equal(["open"], Asked());
                var scan = left.Steps.Single(step => step.Instance == "scan");
                Assert.Equal((nameof(FlowInstanceState.Failed), (string?)null, 2), (scan.State, scan.HandledBy, scan.Handlers!.Count(handler => handler.State == "raised")));
            }

            var (_, _, again) = Records("r1", temp.Path, definition);

            using (again)
            {
                last = Resumed(definition, again, harness, layout, Runner(), new JumpingClock());

                if (!crashes && !fails)
                {
                    Assert.True(FlowHandedOver.Taken == last.AmendmentHandedOver("two items, in fact", "amend-orchestrator-request", out var refused), refused ?? "taken");
                }

                Assert.Equal(FlowRunStatus.Paused, (await last.EndsAsync(Token)).Status);
                await AnsweredAsync(last);
            }
        }

        // One update, planned and done, whichever session raised it: its entry is on the disk before its visit is made.
        Assert.Equal(FlowUpdateStates.Done, StateOfTheUpdate(harness, layout));

        return;

        // The step before the group fails once, and the update changes the plan.
        static FakeRunner Runner()
            => new FakeRunner().On("scan", Red).On("plan", PlanOf("one")).On("planupdate", PlanOf("two"));

        // Where each question of the open agents stands, in the order asked.
        List<string> Asked()
            => [.. (harness.OrchestrationStore.ReadSpeltQuestions(layout)?.Questions ?? []).Where(question => question.Kind == "openAgents").Select(question => question.State)];

        // The group's last end asked anew, the question before it withdrawn; and a stay given to it lets the run go on to
        // its end, the group having taken the failure and nothing sent back.
        async Task AnsweredAsync(FlowCoordinator coordinator)
        {
            // Taken up as its ending waited on the group, still done, the start settles that ending first, which asks, and then raises
            // the update, whose reopening withdraws that question too.
            string[] before = where == "the process ends as the ending waits again" ? ["withdrawn", "withdrawn"] : ["withdrawn"];
            Assert.Equal([.. before, "open"], Asked());
            var asked = Assert.Single(coordinator.OpenQuestions);
            Assert.Equal(("openAgents", "prep"), (asked.Kind, asked.AskedBy(coordinator)));
            Assert.True(coordinator.TryAnswer(asked.Id, "no", null, out var problem), problem);

            var end = await coordinator.EndsAsync(Token);
            Assert.Equal((FlowRunStatus.Done, "done; 1 failure was handled: scan, by note"), (end.Status, end.Summary));
            Assert.Equal(FlowInstanceState.Done, coordinator.Instances["work"].State);
            Assert.Null(coordinator.Instances["make"].LeftBy);
        }
    }

    /// <summary>
    /// A visit made failed for its unread <c>when</c> beside a handler at its bound, whose question a group's ending asked,
    /// has its failure decided in the session whose plan update withdraws that question as it puts the group in progress
    /// again - before the group's ending is undone, while the visit still answers its attempt - never left owed to the next
    /// resume: prep's second ending meets tell at its bound and makes note's visit failed for its when, the second amendment
    /// reopens prep, and note's policy (<c>continue</c>) takes that visit's failure there; prep's third ending makes another,
    /// owed while its own question is open. Red where the reopening withdraws the question alone (FlowCoordinator.InProgressAgain,
    /// FlowCoordinator.LetTheBoundGo).
    /// </summary>
    [Fact]
    public async Task AVisitMadeFailedBesideAGroupsBound_IsDecided_AsAnUpdatePutsTheGroupInProgressAgain()
    {
        using var temp = new TempDirectory();
        var definition = NestedIn(Nested
            + "\n  - name: tell\n    type: orient\n    maxVisits: 1\n    on:\n      step: prep\n      outcome: success"
            + "\n  - name: note\n    type: orient\n    when: prep.go\n    onFailure: continue\n    on:\n      step: prep\n      outcome: success");
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner().On("plan", PlanOf("one")).On("planupdate", PlanOf("two"));
        var survey = runner.Hold("survey");

        using (records)
        {
            var coordinator = Begun(definition, records, harness, layout, runner);
            var session = coordinator.RunAsync(Token);
            await UntilItIsAsync(harness, layout, "tell", FlowInstanceState.Done);

            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("two items, in fact")));
            await TestWaits.UntilAsync(() => AskedOverPrep(1), Token);
            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("two items still")));
            await TestWaits.UntilAsync(() => AskedOverPrep(2), Token);
            survey.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);

            // The visit the withdrawn question's ending made was decided in the session; the one the last ending made waits
            // with that ending's question.
            Assert.Equal(
                [(FlowInstanceState.Failed, (FlowFailure?)FlowFailure.PassedOver), (FlowInstanceState.Failed, FlowFailure.PassedOver), (FlowInstanceState.Failed, FlowFailure.Owed)],
                new[] { "note", "note+2", "note+3" }.Select(name => (coordinator.Instances[name].State, coordinator.Instances[name].Failure)));
        }

        Assert.Equal(["withdrawn", "open"], QuestionsOf(harness, layout).Questions.Select(question => question.State));

        bool AskedOverPrep(int times)
            => harness.OrchestrationStore.ReadSpeltQuestions(layout) is { } asked
                && asked.Questions.Count(question => question.Kind == "visitBound") == times;
    }

    /// <summary>
    /// An amendment given after a person's <c>fail</c> ended the run is refused by the gate, naming the step and the answer -
    /// live, while another step is still ending, where nothing of it is recorded; and one queued as the session ended, by the
    /// resume that meets it before its session begins, its entry saying so - and the run stays stopped on that step. Red where
    /// the gate knows no such end: the planning's group would be put in progress again for a plan nothing carries out, and the
    /// run end failed over no step at all.
    /// </summary>
    [Fact]
    public async Task ARequestAmendedAfterAnAnswerEndedTheRun_IsRefused_AndTheRunStaysStopped()
    {
        const string Over = "run 'r1' is over: 'planning+2' failed and an answer ended the run over it, which stands, so no session goes on past it and nothing would carry the change out. Start a run for the request";
        using var temp = new TempDirectory();
        var definition = Parse(SentBackOnce);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner().On("check", Red);
        var survey = runner.Hold("survey");
        var clock = new JumpingClock();

        using (records)
        {
            var coordinator = Begun(definition, records, harness, layout, runner, clock, runName: "r1");
            var session = coordinator.RunAsync(Token);
            await TestWaits.UntilAsync(() => harness.OrchestrationStore.ReadSpeltQuestions(layout) is { } asked && asked.Questions.Any(question => question.Kind == "visitBound"), Token);

            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAnswerAsync(QuestionsOf(harness, layout).Questions.Single().Id, "fail")));
            Assert.Equal(new FlowWeighed(FlowHandedOver.Refused, Over), await coordinator.Weighed(coordinator.OfferAmendmentAsync("in fact, build only the parser")));
            Assert.Empty(harness.OrchestrationStore.ReadSpeltUpdates(layout)?.Updates ?? []);

            survey.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            var end = await coordinator.Ends(session);
            Assert.Equal((FlowRunStatus.Failed, "failed; 1 step failed: planning+2"), (end.Status, end.Summary));
        }

        Queue(harness, layout, clock, "in fact, build only the parser");
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var next = new FakeRunner();
            var resumed = Resumed(definition, again, harness, layout, next, clock, runName: "r1");

            Assert.Equal([$"update u1 was not taken: {Over}"], resumed.TakeQueuedUpdates());
            var end = await resumed.EndsAsync(Token);

            Assert.Equal((FlowRunStatus.Failed, "failed; 1 step failed: planning+2"), (end.Status, end.Summary));
            Assert.Empty(next.Started);
        }

        var update = UpdatesOf(harness, layout).Updates.Single();
        Assert.Equal((FlowUpdateStates.Refused, Over), (update.State, update.Why));
        Assert.Equal(nameof(FlowInstanceState.Failed), StandingOf(harness, layout, "planning+2").Step);
    }

    /// <summary>
    /// An update under way as a person's <c>fail</c> ends the run over a step outside its planning is given up once nothing of
    /// the run is at work, its entry naming that step and the answer: its planning step, or the check its <c>then</c> names,
    /// is never run, and no session goes on past that failure. What is in flight goes on to its end first, and the plan it
    /// brings never stands - with no <c>then</c> to wait for, nothing else would keep it from standing. Red where it waits for
    /// a session that never goes on: it would be under way for ever in a run that is over; and where the plan the planning
    /// step brings after the answer stands: the update would be done, and its pieces placed, in a run nothing carries on.
    /// </summary>
    /// <param name="inFlight">Whether the planning step was in flight as the answer came; otherwise it had not started.</param>
    /// <param name="then">Whether the <c>amend</c> block names a <c>then</c>, the check the plan goes to next.</param>
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public async Task AnUpdateUnderWayAsAnAnswerEndsTheRunOverAnotherStep_IsGivenUpOnceNothingIsAtWork(bool inFlight, bool then)
    {
        using var temp = new TempDirectory();
        var parsed = Parse("""
            name: flow
            inputs:
              - name: request
            steps:
              - name: planning
                gather: [scope]
                steps:
                  - name: plan
                    type: reason
                    agent: planner
                    prompt: plan.md
                    outputs: plan.json
                  - name: planupdate
                    type: reason
                    agent: planner
                    prompt: plan.md
                    outputs: plan.json
                  - name: check
                    type: orient
                    dependsOn: [plan]
              - name: beside
                type: orient
              - name: again
                type: orient
                on: {step: beside, outcome: failure}
                maxVisits: 1
                then: beside
              - name: later
                type: orient
                dependsOn: [planning, beside]
            """);
        var definition = then ? parsed : parsed with { Amend = parsed.Amend! with { Then = null } };
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner().On("beside", Red);
        var planning = runner.Hold("planupdate");

        using (records)
        {
            var coordinator = Begun(definition, records, harness, layout, runner);
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
            var asked = coordinator.OpenQuestions.Single(question => question.Kind == "visitBound").Id;
            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("in fact, build only the parser", "amend-orchestrator-request", out var refused), refused ?? "taken");

            if (inFlight)
            {
                var session = coordinator.RunAsync(Token);
                await runner.StartedAsync("planning.planupdate");
                Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAnswerAsync(asked, "fail")));
                Assert.Equal(FlowUpdateStates.UnderWay, StateOfTheUpdate(harness, layout));
                planning.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"scope": []}""")));
                Assert.Equal(FlowRunStatus.Failed, (await coordinator.Ends(session)).Status);
            }
            else
            {
                Assert.True(coordinator.TryAnswer(asked, "fail", null, out var problem), problem);
                Assert.Equal(FlowRunStatus.Failed, (await coordinator.EndsAsync(Token)).Status);
                Assert.DoesNotContain("planning.planupdate", runner.Started);
            }

            Assert.DoesNotContain("planning.check+2", runner.Started);
        }

        var update = UpdatesOf(harness, layout).Updates.Single();

        Assert.Equal(
            (FlowUpdateStates.Failed, "'beside+2' failed and an answer ended the run over it, and nothing of the run goes on past it: the request is recorded and no plan holds it"),
            (update.State, update.Why));
        Assert.Null(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Hold);
        Assert.Contains(
            "an update that takes nothing more by itself then is given up, its entry naming that step (`FlowCoordinator.GiveUpWhatNothingPlans`)",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            "No plan stands in such a run, whenever its planning step made it: one brought after the answer is never placed, and its update is given up so too (`FlowCoordinator.NextOfTheUpdate`).",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A failure a person answered <c>fail</c> that the member's group took, and whose <c>stop</c> carried on to the run's
    /// end, stands as the member's own would: the group ends with the question that ended its member, so the run ended for
    /// good, and the session that takes it up runs nothing - the group is never tried again as a new visit. Red where the
    /// group ends without that question: the resume would run the group again, and the person's <c>fail</c> be undone.
    /// </summary>
    [Fact]
    public async Task AFailureAPersonAnsweredFail_ThatItsGroupCarriedToTheRunsEnd_StandsAtTheResume()
    {
        using var temp = new TempDirectory();
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            inputs:
              - name: request
            steps:
              - name: work
                onFailure: stop
                steps:
                  - name: beside
                    type: orient
                  - name: again
                    type: orient
                    on: {step: beside, outcome: failure}
                    maxVisits: 1
                    then: beside
              - name: later
                type: orient
                dependsOn: [work]
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var clock = new JumpingClock();

        using (records)
        {
            var coordinator = Begun(definition, records, harness, layout, new FakeRunner().On("beside", Red), clock);
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
            var asked = coordinator.OpenQuestions.Single(question => question.Kind == "visitBound").Id;

            Assert.True(coordinator.TryAnswer(asked, "fail", null, out var problem), problem);
            Assert.Equal(FlowRunStatus.Failed, (await coordinator.EndsAsync(Token)).Status);
            var work = coordinator.Instances["work"];
            Assert.Equal((FlowInstanceState.Failed, FlowFailure.EndedRun, "visitBound"), (work.State, work.Failure, work.EndedByQuestion));
        }

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var next = new FakeRunner();
            var end = await Resumed(definition, again, harness, layout, next, clock).EndsAsync(Token);

            Assert.Equal((FlowRunStatus.Failed, "failed; 1 step failed: work"), (end.Status, end.Summary));
            Assert.Empty(next.Started);
        }
    }

    /// <summary>
    /// A planning loop a redirect was to reset, and no longer is - the group whose handler decided it was itself left first -
    /// holds the run again at once: a person's approval in its iteration, kept from being drawn by that redirect, is drawn,
    /// asked and answered before the plan stands. Red where what the update takes next is read before the run is held again:
    /// the approval would be read as a step outside the hold, and the plan stand with nobody asked; and red where a step of
    /// the held iteration not drawn yet, though nothing it waits on is left, is read as at rest: the update would end done
    /// as the approval is drawn, and it would be asked after.
    /// </summary>
    [Fact]
    public async Task AnApprovalDrawnAsARedirectWasToResetThePlanning_IsAskedBeforeThePlanStands_OnceThatRedirectIsDropped()
    {
        using var temp = new TempDirectory();
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            inputs:
              - name: request
            steps:
              - name: cycle
                repeat:
                  until: "check.ok && approval.answer == 'go'"
                  maxIterations: 3
                steps:
                  - name: plan
                    type: reason
                    agent: planner
                    prompt: plan.md
                    outputs: plan.json
                  - name: planupdate
                    type: reason
                    agent: planner
                    prompt: plan.md
                    outputs: plan.json
                  - name: check
                    type: validate-plan
                    items: 'plan.items'
                    dependsOn: [plan]
                  - name: approval
                    type: pause
                    dependsOn: [check]
                    when: 'check.ok'
                    question: build it?
                    options: [go, again]
                  - name: items
                    dependsOn: [approval]
                    when: 'check.ok'
                    forEach: 'plan.items'
                    steps:
                      - name: build
                        type: orient
                      - name: redo
                        type: orient
                      - name: undo
                        type: orient
              - name: aside
                steps:
                  - name: probe
                    type: orient
                  - name: mend
                    type: orient
                    on: {step: probe, outcome: failure}
                    then: cycle
                  - name: survey
                    type: orient
                  - name: note
                    type: orient
                    dependsOn: [survey]
              - name: tick
                type: orient
              - name: back
                type: orient
                on: {step: tick, outcome: failure}
                then: aside
            """) with
        {
            Amend = new FlowAmend("request", 5, null, "cycle.planupdate", "check", "plan.scope", "cycle.items.build", "cycle.items.redo", "cycle.items.undo", null),
        };
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var planned = FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"items": [{"name": "one"}], "scope": []}"""));
        var passes = FlowStepResult.Ended(passed: true, HarnessExit.Success);
        var runner = new FakeRunner()
            .On("plan", planned)
            .On("planupdate", planned)
            .On("tick", Red)
            .On("probe", run => run.Spelling == "aside.probe" ? Red : passes);
        var mend = runner.Hold("mend");
        var back = runner.Hold("back");
        var survey = runner.Hold("survey");
        var checks = runner.Hold("check");

        using (records)
        {
            var coordinator = Begun(definition, records, harness, layout, runner);
            var session = coordinator.RunAsync(Token);

            // The plan passes its check and is asked about; the handlers of both failures, and the survey, are in flight.
            await runner.StartedAsync("cycle#1.check");
            checks.TrySetResult(Checked(ok: true));
            await UntilItIsAsync(harness, layout, "cycle#1.approval", FlowInstanceState.Paused);
            await runner.StartedAsync("aside.mend");
            await runner.StartedAsync("back");
            await runner.StartedAsync("aside.survey");

            // The update's plan is refused, and the loop plans it again.
            checks = runner.Hold("check");
            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("in fact, build only the parser")));
            await runner.StartedAsync("cycle#1.check+2");
            var last = runner.Hold("check");
            checks.TrySetResult(Checked(ok: false));
            await runner.StartedAsync("cycle#2.check");

            // The redirect of 'aside' is owed first, waiting for its survey, and then the one of 'cycle', which keeps the
            // approval it would reset from being drawn.
            back.TrySetResult(passes);
            await UntilItIsAsync(harness, layout, "back", FlowInstanceState.Done);
            mend.TrySetResult(passes);
            await UntilItIsAsync(harness, layout, "aside.mend", FlowInstanceState.Done);
            last.TrySetResult(Checked(ok: true));
            await UntilItIsAsync(harness, layout, "cycle#2.check", FlowInstanceState.Done);
            Assert.Null(UpdatesOf(harness, layout).Updates.Single().Step);
            Assert.DoesNotContain(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps, step => step.Instance == "cycle#2.approval");

            // The redirect of 'aside' is made, and what its handler decided goes with it.
            survey.TrySetResult(passes);
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);

            Assert.Equal(("build it?", "cycle#2.approval"), (coordinator.OpenQuestions.Single().Problem, coordinator.OpenQuestions.Single().AskedBy(coordinator)));
            Assert.Equal(nameof(FlowInstanceState.Skipped), StandingOf(harness, layout, "aside").Step);
            Assert.DoesNotContain(runner.Started, started => started.StartsWith("cycle+2", StringComparison.Ordinal));
            Assert.Equal(FlowUpdateStates.UnderWay, StateOfTheUpdate(harness, layout));
            Assert.Equal("cycle#1.planupdate", UpdatesOf(harness, layout).Updates.Single().Step);

            coordinator.Takes(coordinator.OpenQuestions.Single().Id, "go", null);
            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        }

        Assert.Equal(FlowUpdateStates.Done, StateOfTheUpdate(harness, layout));
        Assert.Contains("cycle#2.items[0].build", runner.Started);

        static FlowStepResult Checked(bool ok)
            => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output($$"""{"ok": {{(ok ? "true" : "false")}}, "problems": [], "items": []}"""));
    }

    /// <summary>
    /// A plan whose check failed and handed its failure to its group, which starts nothing more, is one that check never
    /// passes: the update is given up, saying so, with nothing placed and the hold ended - never carried out over the
    /// failure, nor the group held open for ever over it - where that failure is passed over, so no visit of the group comes.
    /// </summary>
    [Fact]
    public async Task APlanWhoseCheckFailedWithItsGroup_IsGivenUp()
    {
        using var temp = new TempDirectory();
        var definition = Parse(PlanningDecides(Lean, "continue"));
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = FailingItsSecondCheck(_ => { });

        using (records)
        {
            var coordinator = Begun(definition, records, harness, layout, runner);
            _ = await ToTheGateAsync(coordinator);
            Assert.Equal(FlowHandedOver.Taken, coordinator.AmendmentHandedOver("in fact, build only the parser", "amend-orchestrator-request", out _));

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
            Assert.Equal(FlowInstanceState.Failed, coordinator.Instances["planning"].State);
        }

        var update = UpdatesOf(harness, layout).Updates.Single();

        Assert.Equal(
            ("u1", FlowUpdateStates.Failed, "its plan never passed 'planning.check+2', which failed and its group took the failure: the request is recorded and no plan holds it"),
            (update.Id, update.State, update.Why));
        Assert.Null(update.Pieces);
        Assert.Null(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Hold);
    }

    /// <summary>
    /// An update whose check never passes its plan for the group around it took a failure - the check's own, or another
    /// step's before the check had run - is not given up over it where that group runs again: the session that goes on
    /// makes the group's next visit, and the update is planned and checked there. Red where the visit that failed still
    /// stands for it: the update would be given up, its request told to the next visit's planner as one no plan holds.
    /// </summary>
    /// <param name="failed">Whether the check itself failed; otherwise the plan did, the check never run.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnUpdateWhoseCheckNeverPassesWithItsGroup_IsPlannedInTheVisitThatGroupRunsAgainIn(bool failed)
    {
        using var temp = new TempDirectory();
        var definition = Parse(Lean);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = failed ? FailingItsSecondCheck(_ => { }) : new FakeRunner();
        var plan = failed ? null : runner.Hold("plan");

        using (records)
        {
            var coordinator = Begun(definition, records, harness, layout, runner);

            if (failed)
            {
                _ = await ToTheGateAsync(coordinator);
            }
            else
            {
                _ = await coordinator.EndsAsync(Token);
                Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            }

            var session = failed ? null : coordinator.RunAsync(Token);

            if (!failed)
            {
                await runner.StartedAsync("planning.plan");
            }

            // Between sessions the amendment is handed over to the engine; to a session that runs, it is offered to the loop
            // that alone weighs it.
            if (session is null)
            {
                Assert.Equal(FlowHandedOver.Taken, coordinator.AmendmentHandedOver("in fact, build only the parser", "amend-orchestrator-request", out _));
                session = coordinator.RunAsync(Token);
            }
            else
            {
                Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("in fact, build only the parser")));
            }

            // The update is planned and its then decided, and then the check fails, or the plan before it.
            await TestWaits.UntilAsync(() => UpdatesOf(harness, layout).Updates.Single().Then is not null, Token);
            _ = plan?.TrySetResult(FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "no plan"));

            Assert.Equal(FlowRunStatus.Failed, (await coordinator.Ends(session)).Status);
        }

        var waiting = UpdatesOf(harness, layout).Updates.Single();

        Assert.Equal((FlowUpdateStates.UnderWay, (string?)null, (string?)null), (waiting.State, waiting.Step, waiting.Why));
        Assert.Null(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Hold);

        // The session goes on in the visit that failed, where it stood: the planning that ran there stands, and only the step
        // that failed runs again - the check, or the plan before it.
        await PlannedInTheNextVisitAsync(temp.Path, definition, harness, layout, inOrder: false, visit: "planning", runAgain: failed ? [] : ["planning.plan"]);
    }

    /// <summary>
    /// A person who amends the request while the recovery of the plan's failed check asks them has that question taken back: the
    /// update's plan is checked anew, the failure the recovery was for is over, and the run goes on to its gate with nothing else
    /// asked. The shape of the shipped flow's planning, its check and the direction its recovery asks for. Red where the recovery's
    /// question stands, and the planning is held open by it.
    /// </summary>
    [Fact]
    public async Task ARequestAmendedWhileTheRecoveryOfThePlansCheckAsks_TakesThatQuestionBack()
    {
        using var temp = new TempDirectory();
        var definition = Deciding(
            Parse(Lean + """

                recover:
                  onSuccess: failed-step
                  onFailure: pause
                  steps:
                    - name: diagnose
                      type: orient
                    - name: direction
                      type: pause
                      dependsOn: [diagnose]
                      question: what now?
                      options: [retry, continue]
                """),
            "check",
            "recover");
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner().On("check", run => run.Visit == 1 ? Red : FlowStepResult.Ended(passed: true, HarnessExit.Success));

        using (records)
        {
            var coordinator = Begun(definition, records, harness, layout, runner);
            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            _ = await coordinator.EndsAsync(Token);
            Assert.Equal("what now?", coordinator.OpenQuestions.Single().Problem);

            Assert.Equal(FlowHandedOver.Taken, coordinator.AmendmentHandedOver("in fact, build only the parser", "amend-orchestrator-request", out _));
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
            Assert.Equal("held?", coordinator.OpenQuestions.Single().Problem);
        }

        Assert.Equal(FlowUpdateStates.Done, StateOfTheUpdate(harness, layout));
        Assert.Equal(["answered", "withdrawn", "open"], QuestionsOf(harness, layout).Questions.Select(question => question.State));
    }

    /// <summary>
    /// A plan stands only once the failure of its check is settled: while the handler that takes it, or a visit of the
    /// recovery, puts it right, the update stays under way with nothing placed; the check that then runs again passes the
    /// plan, and only its ending lets the plan stand.
    /// </summary>
    /// <param name="recovered">Whether the recovery settles the failure (<c>onFailure: recover</c>), or a handler whose <c>then</c> names the check.</param>
    /// <param name="grouped">Whether a group after the check waits for it.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task APlanStandsOnlyOnceTheFailureOfItsCheckIsSettled(bool recovered, bool grouped)
    {
        using var temp = new TempDirectory();
        var flow = grouped ? Audited(Lean) : Lean;
        var definition = recovered
            ? Deciding(
                Parse(flow + """

                    recover:
                      onSuccess: failed-step
                      onFailure: pause
                      steps:
                        - name: mend
                          type: orient
                    """),
                "check",
                "recover")
            : Parse(flow.Replace(
                "  - name: gate\n",
                "      - name: mend\n        type: orient\n        on: {step: check, outcome: failure}\n        then: check\n  - name: gate\n",
                StringComparison.Ordinal));
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var stood = new List<(string Step, string Update)>();

        // How the update stands as each check of its plan starts, and as what puts the failed one right does.
        var runner = FailingItsSecondCheck(run => stood.Add((run.Step.Name, StateOfTheUpdate(harness, layout))))
            .On("mend", run =>
            {
                stood.Add((run.Step.Name, StateOfTheUpdate(harness, layout)));
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });

        using (records)
        {
            var coordinator = Begun(definition, records, harness, layout, runner);
            var gate = await ToTheGateAsync(coordinator);
            Assert.Equal(FlowHandedOver.Taken, coordinator.AmendmentHandedOver("in fact, build only the parser", "amend-orchestrator-request", out _));

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
            Assert.Equal([gate], coordinator.OpenQuestions.Select(question => question.Id));
        }

        Assert.Equal([("check", FlowUpdateStates.UnderWay), ("mend", FlowUpdateStates.UnderWay), ("check", FlowUpdateStates.UnderWay)], stood);
        Assert.Equal(["planning.check", "planning.check+2", "planning.check+3"], runner.Started.Where(started => started.StartsWith("planning.check", StringComparison.Ordinal)));
        Assert.Equal(FlowUpdateStates.Done, StateOfTheUpdate(harness, layout));
    }

    /// <summary>
    /// A plan stands over no redirect owed in its scope: the handler that took its check's failure sends the planning back
    /// further than the check, and that redirect waits for a step it resets that is in flight - the update stays under way
    /// until it is made and what it reset has run again, the check among it.
    /// </summary>
    [Fact]
    public async Task APlanWaitsForTheRedirectTheHandlerOfItsCheckDecided()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Lean.Replace(
            "  - name: gate\n",
            "      - name: survey\n        type: orient\n        dependsOn: [plan]\n"
                + "      - name: mend\n        type: orient\n        on: {step: check, outcome: failure}\n        then: plan\n  - name: gate\n",
            StringComparison.Ordinal));
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        string? stood = null;
        var runner = FailingItsSecondCheck(_ => { })
            .On("plan", run =>
            {
                stood = run.Visit == 2 ? StateOfTheUpdate(harness, layout) : null;
                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"scope": []}"""));
            });
        var survey = runner.Hold("survey");

        using (records)
        {
            var coordinator = Begun(definition, records, harness, layout, runner);

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("planning.survey");
            await UntilItIsAsync(harness, layout, "planning.check", FlowInstanceState.Done);
            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("in fact, build only the parser")));

            // The handler has ended, its redirect owed while the survey it resets is in flight: its second visit, for the
            // first check's success passed it by in a visit of its own.
            await UntilItIsAsync(harness, layout, "planning.mend+2", FlowInstanceState.Done);
            survey.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
        }

        Assert.Contains("planning.check+3", runner.Started);
        Assert.Equal((FlowUpdateStates.UnderWay, FlowUpdateStates.Done), (stood, StateOfTheUpdate(harness, layout)));
    }

    /// <summary>
    /// The iteration an update is planned in is not at rest over a failure a safe pause left owed: what that failure comes
    /// to is the next session's to decide, so the plan its check passed stands only there, never as the run pauses.
    /// </summary>
    [Fact]
    public async Task AnUpdatesIterationIsNotAtRest_OverAFailureAPauseLeftOwed()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Lean
            .Replace("    gather: [scope]\n", "    gather: [scope]\n    repeat:\n      until: 'true'\n      maxIterations: 1\n", StringComparison.Ordinal)
            .Replace(
                "  - name: gate\n",
                "      - name: survey\n        type: orient\n        dependsOn: [plan]\n        onFailure: continue\n  - name: gate\n",
                StringComparison.Ordinal));
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner();
        var survey = runner.Hold("survey");

        using (records)
        {
            var coordinator = Begun(definition, records, harness, layout, runner);

            _ = await coordinator.EndsAsync(Token);
            coordinator.Takes(coordinator.OpenQuestions.Single().Id, "go", null);

            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("planning#1.survey");
            await UntilItIsAsync(harness, layout, "planning#1.check", FlowInstanceState.Done);
            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("in fact, build only the parser")));
            await UntilItIsAsync(harness, layout, "planning#1.check+2", FlowInstanceState.Done);

            coordinator.RequestPause("command");
            survey.TrySetResult(FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "red"));

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
        }

        Assert.Equal(FlowUpdateStates.UnderWay, StateOfTheUpdate(harness, layout));

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var next = new FakeRunner();
            var resumed = Resumed(definition, again, harness, layout, next, new JumpingClock());

            Assert.Equal(FlowRunStatus.Paused, (await resumed.EndsAsync(Token)).Status);
            Assert.Empty(next.Started);
            Assert.Equal("held?", resumed.OpenQuestions.Single().Problem);
            Assert.Equal(FlowUpdateStates.Done, StateOfTheUpdate(harness, layout));
        }
    }

    /// <summary>
    /// A handler of its check's ending a safe pause left owed - the check ended done while the pause recorded what it left
    /// running, when nothing is raised - is still to settle that ending: the update stays under way as the run pauses, and
    /// the session that goes on raises the handler before the plan stands.
    /// </summary>
    [Fact]
    public async Task APlanWaitsForTheHandlerOfItsCheckAPauseLeftOwed()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Lean.Replace(
            "  - name: gate\n",
            "      - name: tell\n        type: orient\n        on: {step: check, outcome: success}\n  - name: gate\n",
            StringComparison.Ordinal));
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner();

        using (records)
        {
            var coordinator = Begun(definition, records, harness, layout, runner);
            _ = await ToTheGateAsync(coordinator);
            Assert.Equal(FlowHandedOver.Taken, coordinator.AmendmentHandedOver("in fact, build only the parser", "amend-orchestrator-request", out _));

            var checking = runner.Hold("check");
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("planning.check+2");
            coordinator.RequestPause("command");
            checking.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
        }

        Assert.Equal([new FlowHandlerState("tell", "owed")], harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "planning.check+2").Handlers);
        Assert.Equal(FlowUpdateStates.UnderWay, StateOfTheUpdate(harness, layout));

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            string? stood = null;
            var next = new FakeRunner().On("tell", _ =>
            {
                stood = StateOfTheUpdate(harness, layout);
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });
            var resumed = Resumed(definition, again, harness, layout, next, new JumpingClock());

            Assert.Equal(FlowRunStatus.Paused, (await resumed.EndsAsync(Token)).Status);
            Assert.Equal(["planning.tell+2"], next.Started);
            Assert.Equal((FlowUpdateStates.UnderWay, FlowUpdateStates.Done), (stood, StateOfTheUpdate(harness, layout)));
        }
    }

    /// <summary>
    /// An update whose planning step's own failure ended the run (<c>onFailure: stop</c>) is not given up over it: the
    /// session that goes on runs that step again, the update it plans under way still, and its plan stands once checked.
    /// </summary>
    [Fact]
    public async Task AnUpdateWhosePlanningStepsFailureEndedTheRun_IsPlannedByTheSessionThatGoesOn()
    {
        using var temp = new TempDirectory();
        var definition = Deciding(Parse(Lean), "planupdate", "stop");
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner().On("planupdate", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "no plan"));

        using (records)
        {
            var coordinator = Begun(definition, records, harness, layout, runner);
            _ = await ToTheGateAsync(coordinator);
            Assert.Equal(FlowHandedOver.Taken, coordinator.AmendmentHandedOver("in fact, build only the parser", "amend-orchestrator-request", out _));

            Assert.Equal(FlowRunStatus.Failed, (await coordinator.EndsAsync(Token)).Status);
        }

        var left = UpdatesOf(harness, layout).Updates.Single();

        Assert.Equal(("u1", FlowUpdateStates.UnderWay, (string?)null), (left.Id, left.State, left.Why));

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var next = new FakeRunner();
            var resumed = Resumed(definition, again, harness, layout, next, new JumpingClock());

            Assert.Equal(FlowRunStatus.Paused, (await resumed.EndsAsync(Token)).Status);
            Assert.Equal(["planning.planupdate", "planning.check+2"], next.Started);
            Assert.Equal(FlowUpdateStates.Done, StateOfTheUpdate(harness, layout));
        }
    }

    /// <summary>
    /// A plan whose check its loop's decision leaves never run - the loop decides at the plan's own step
    /// (<c>decideAfter</c>), before the check - is one the check never passes: the update is given up, saying so, where what
    /// the decision leaves after the check is over. Nothing of it is placed unchecked.
    /// </summary>
    [Fact]
    public async Task APlanWhoseCheckItsLoopEndedBefore_IsGivenUp()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Lean.Replace(
            "    gather: [scope]\n",
            "    gather: [scope]\n    repeat:\n      until: 'true'\n      maxIterations: 2\n      decideAfter: plan\n",
            StringComparison.Ordinal));
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner();

        using (records)
        {
            var coordinator = Begun(definition, records, harness, layout, runner);
            var gate = await ToTheGateAsync(coordinator);
            Assert.Equal(FlowHandedOver.Taken, coordinator.AmendmentHandedOver("in fact, build only the parser", "amend-orchestrator-request", out _));

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
            Assert.Equal([gate], coordinator.OpenQuestions.Select(question => question.Id));
        }

        var update = UpdatesOf(harness, layout).Updates.Single();

        Assert.Equal(
            ("u1", FlowUpdateStates.Failed, "its plan never passed 'planning#1.check+2', which was never run, for the loop ended at 'plan' (decideAfter) before it started: the request is recorded and no plan holds it"),
            (update.Id, update.State, update.Why));
        Assert.Equal(["planning#1.plan", "planning#1.planupdate"], runner.Started);
    }

    /// <summary>
    /// An update planned in a group of an iteration that holds more than the planning waits for what is in flight there and
    /// never for what its own hold keeps from going on: the group the planning step is in, open for it, and a step of the
    /// iteration not started - here one drawn as the step in flight ended. The plan stands, and that step then starts. Red
    /// where the iteration is read as ended only once they are: the run would be held for ever.
    /// </summary>
    [Fact]
    public async Task AnUpdatePlannedInAGroupOfALargerIteration_Stands_ThoughTheHoldKeepsTheRestOfItFromStarting()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            inputs:
              - name: request
            steps:
              - name: rounds
                repeat:
                  until: 'true'
                  maxIterations: 1
                steps:
                  - name: planning
                    steps:
                      - name: plan
                        type: reason
                        agent: planner
                        prompt: plan.md
                        outputs: plan.json
                      - name: planupdate
                        type: reason
                        agent: planner
                        prompt: plan.md
                        outputs: plan.json
                      - name: check
                        type: orient
                        dependsOn: [plan]
                  - name: build
                    type: orient
                    dependsOn: [planning]
                  - name: proof
                    type: orient
                    dependsOn: [build]
              - name: later
                type: orient
                dependsOn: [rounds]
            """) with
        {
            Amend = new FlowAmend("request", 5, null, "rounds.planning.planupdate", "check", "plan.scope", "later", "later", "later", null),
        };
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner();
        var build = runner.Hold("build");

        using (records)
        {
            var coordinator = Begun(definition, records, harness, layout, runner);
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("rounds#1.build");
            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("in fact, build only the parser")));

            await UntilItIsAsync(harness, layout, "rounds#1.planning.check+2", FlowInstanceState.Done);
            build.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));

            var end = await coordinator.Ends(session);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        }

        Assert.Equal(FlowUpdateStates.Done, StateOfTheUpdate(harness, layout));
        Assert.Equal(
            ["rounds#1.planning.plan", "rounds#1.planning.check", "rounds#1.build", "rounds#1.planning.planupdate", "rounds#1.planning.check+2", "rounds#1.proof", "later"],
            runner.Started);
    }

    /// <summary>
    /// The shipped workflow's own planning, by the names of its steps and what each waits for: a run that stops while
    /// <c>plan-update</c> is in flight never carries its plan out unchecked, unaudited and unapproved - the check, the audit
    /// and the approval the run ended before are the next session's, the person asked to approve the updated plan, and only
    /// that approval lets it stand and the work go on.
    /// </summary>
    [Fact]
    public async Task TheShippedPlansCheckAuditAndApproval_AreRunByTheSessionThatGoesOn_WhereTheRunStoppedBeforeThem()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            inputs:
              - name: request
            steps:
              - name: planning
                repeat:
                  until: "check.ok && empty(plan-audit.findings) && approval.answer == 'approve'"
                  maxIterations: 3
                steps:
                  - name: plan
                    type: reason
                    agent: planner
                    prompt: plan.md
                    outputs: plan.json
                  - name: check
                    type: validate-plan
                    dependsOn: [plan]
                    items: 'plan.latest.items'
                  - name: plan-audit
                    type: reason
                    agent: plan-auditor
                    dependsOn: [check]
                    prompt: plan-audit.md
                    outputs: plan-audit.json
                  - name: approval
                    type: pause
                    dependsOn: [check, plan-audit]
                    when: 'check.ok && empty(plan-audit.findings)'
                    question: build it?
                    options: [approve, revise]
                  - name: plan-update
                    type: reason
                    resume: plan
                    prompt: plan-update.md
                    outputs: plan.json
              - name: build
                type: orient
                dependsOn: [planning]
            """) with
        {
            Amend = new FlowAmend("request", 5, null, "planning.plan-update", "check", "plan.latest.scope", "build", "build", "build", null),
        };

        // The planning of the shipped workflow, step by step, is this one.
        var shipped = WorkflowTemplates.ShippedDefinition();
        Assert.Equal(("planning.plan-update", "check", "plan.latest.scope"), (shipped.Amend!.Step, shipped.Amend.Then, shipped.Amend.Scope));
        Assert.Equal(PlanningOf(shipped), PlanningOf(definition));

        var plan = FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"items": [], "scope": []}"""));
        FakeRunner Answering() => new FakeRunner()
            .On("plan", plan)
            .On("check", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"ok": true, "problems": [], "items": []}""")))
            .On("plan-audit", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"findings": []}""")));

        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = Answering();
        var build = runner.Hold("build");
        var planning = runner.Hold("plan-update");

        using (records)
        {
            var coordinator = Begun(definition, records, harness, layout, runner);
            _ = await coordinator.EndsAsync(Token);
            Assert.Equal("build it?", coordinator.OpenQuestions.Single().Problem);
            coordinator.Takes(coordinator.OpenQuestions.Single().Id, "approve", null);

            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("build");
            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("in fact, build only the parser")));
            await runner.StartedAsync("planning#1.plan-update");

            build.TrySetResult(FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "red"));
            await UntilItIsAsync(harness, layout, "build", FlowInstanceState.Failed);
            planning.TrySetResult(plan);

            Assert.Equal(FlowRunStatus.Failed, (await coordinator.Ends(session)).Status);
        }

        Assert.Equal(FlowUpdateStates.UnderWay, StateOfTheUpdate(harness, layout));
        Assert.Equal(["planning#1.plan", "planning#1.check", "planning#1.plan-audit", "build", "planning#1.plan-update"], runner.Started);

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var next = Answering();
            var resumed = Resumed(definition, again, harness, layout, next, new JumpingClock());

            // The updated plan is checked, audited and put to the person, and waits for that answer.
            Assert.Equal(FlowRunStatus.Paused, (await resumed.EndsAsync(Token)).Status);
            Assert.Equal(["planning#1.check+2", "planning#1.plan-audit+2"], next.Started);
            Assert.Equal("build it?", resumed.OpenQuestions.Single().Problem);
            Assert.Equal(FlowUpdateStates.UnderWay, StateOfTheUpdate(harness, layout));

            resumed.Takes(resumed.OpenQuestions.Single().Id, "approve", null);
            Assert.Equal(FlowRunStatus.Done, (await resumed.EndsAsync(Token)).Status);
            Assert.Equal(FlowUpdateStates.Done, StateOfTheUpdate(harness, layout));
            Assert.Equal("build", next.Started[^1]);
        }

        static (string? Until, string Steps) PlanningOf(WorkflowDefinition workflow)
        {
            var planning = workflow.Steps.Single(step => step.Name == "planning");
            return (planning.Repeat!.Until, string.Join("; ", planning.Steps.Select(step => $"{step.Name} ({step.Type}) after [{string.Join(", ", step.DependsOn)}] when [{step.When}] resuming [{(step.Name == step.Resume ? null : step.Resume)}]")));
        }
    }

    /// <summary>A runner whose second check, the first of an updated plan, fails, every other step of it ending done; <paramref name="checking"/> sees each check of an updated plan as it starts.</summary>
    private static FakeRunner FailingItsSecondCheck(Action<FlowStepRun> checking)
    {
        var checks = 0;

        return new FakeRunner().On("check", run =>
        {
            if (Interlocked.Increment(ref checks) > 1)
            {
                checking(run);
            }

            return Volatile.Read(ref checks) == 2
                ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "red")
                : FlowStepResult.Ended(passed: true, HarnessExit.Success);
        });
    }

    /// <summary>
    /// An update is planned in an iteration its loop ended at its deciding step (<c>decideAfter</c>) as in any other: the
    /// planning step it raised there runs, never ended with the rest of the iteration the loop left, the deciding step its
    /// then names is decided anew on the new plan, and the plan stands though what comes after it in the iteration - a
    /// group here, which the then reset too - is never run, for nothing runs it any more. Red where the planning step is
    /// ended with the iteration, or where the plan waits on that group: the update would stay under way and the run be held
    /// for ever.
    /// </summary>
    [Fact]
    public async Task AnUpdatePlannedInAnIterationItsLoopEndedAtItsDecidingStep_IsPlanned_AndStandsOverWhatIsNeverRun()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            inputs:
              - name: request
            steps:
              - name: ask
                type: pause
                question: '{input.request}'
                options: [stay, go]
              - name: planning
                dependsOn: [ask]
                gather: [scope]
                repeat:
                  until: 'check.ok'
                  maxIterations: 2
                  decideAfter: check
                steps:
                  - name: plan
                    type: reason
                    agent: planner
                    prompt: plan.md
                    outputs: plan.json
                  - name: planupdate
                    type: reason
                    agent: planner
                    prompt: plan.md
                    outputs: plan.json
                  - name: check
                    type: validate-plan
                    items: 'planning.plan.items'
                    dependsOn: [plan]
                  - name: mend
                    dependsOn: [check]
                    steps:
                      - name: rework
                        type: orient
              - name: gate
                type: pause
                question: held?
                options: [stay, go]
                dependsOn: [planning]
              - name: later
                type: orient
                dependsOn: [gate]
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner()
            .On("plan", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"items": [], "scope": []}""")))
            .On("planupdate", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"items": [], "scope": []}""")))
            .On("check", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"ok": true, "problems": [], "items": []}""")));

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            // The loop ends where its check passed: the rest of its one iteration is never run.
            _ = await coordinator.EndsAsync(Token);
            var gate = coordinator.OpenQuestions.Single();

            Assert.Equal("held?", gate.Problem);
            Assert.Equal([(FlowInstanceState.NotRun, (FlowNotRunCause?)FlowNotRunCause.LoopDecided)], MendsOf(coordinator));
            Assert.Equal(["planning#1.plan", "planning#1.check"], runner.Started);

            // The update reopens that iteration: its planning step runs, and the check runs again on the new plan.
            Assert.Equal(FlowHandedOver.Taken, coordinator.AmendmentHandedOver("narrow it", "amend-orchestrator-request", out var problem));
            Assert.Null(problem);

            var held = await coordinator.EndsAsync(Token);

            Assert.Equal(FlowRunStatus.Paused, held.Status);
            Assert.Equal(["planning#1.plan", "planning#1.check", "planning#1.planupdate", "planning#1.check+2"], runner.Started);

            // The loop ended at its deciding step again, the group after it never run again - and the plan stands over it.
            Assert.Equal(
                [(FlowInstanceState.NotRun, (FlowNotRunCause?)FlowNotRunCause.LoopDecided), (FlowInstanceState.NotRun, FlowNotRunCause.LoopDecided)],
                MendsOf(coordinator));

            var update = UpdatesOf(harness, layout).Updates.Single();

            Assert.Equal(("u1", FlowUpdateStates.Done), (update.Id, update.State));
            Assert.Equal(FlowInstanceState.Done, coordinator.Instances["planning"].State);

            Assert.Equal([gate.Id], coordinator.OpenQuestions.Select(question => question.Id));
            Assert.True(coordinator.TryAnswer(gate.Id, "go", null, out _));
            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
            Assert.Equal("later", runner.Started[^1]);
        }

        static IEnumerable<(FlowInstanceState State, FlowNotRunCause? Cause)> MendsOf(FlowCoordinator coordinator)
            => coordinator.Instances.Values.Where(instance => instance.Step.Name == "mend").Select(instance => (instance.State, instance.NotRunCause));
    }

    /// <summary>
    /// An update whose plan the check its <c>then</c> names refuses, where the loop around the planning is accepted at its
    /// bound as it stood, is given up - failed, with why, nothing placed, the hold ended - and the run goes on with the
    /// plan as it was: no plan of it will ever stand, and the run is never held for ever on it.
    /// </summary>
    [Fact]
    public async Task AnUpdateWhosePlanIsRefused_WhenTheLoopAroundItsPlanningIsAcceptedAtItsBound_IsGivenUp()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            inputs:
              - name: request
            steps:
              - name: ask
                type: pause
                question: '{input.request}'
                options: [stay, go]
              - name: planning
                dependsOn: [ask]
                repeat:
                  until: 'check.ok'
                  maxIterations: 1
                steps:
                  - name: plan
                    type: reason
                    agent: planner
                    prompt: plan.md
                    outputs: plan.json
                  - name: planupdate
                    type: reason
                    agent: planner
                    prompt: plan.md
                    outputs: plan.json
                  - name: check
                    type: validate-plan
                    items: 'planning.plan.items'
                    dependsOn: [plan]
              - name: gate
                type: pause
                question: held?
                options: [stay, go]
                dependsOn: [planning]
              - name: later
                type: orient
                dependsOn: [gate]
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        // The plan the run began from passes its check; the update's plan never does.
        var checks = 0;
        var runner = new FakeRunner()
            .On("plan", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"items": [], "scope": []}""")))
            .On("planupdate", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"items": [], "scope": []}""")))
            .On("check", _ => Interlocked.Increment(ref checks) == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"ok": true, "problems": [], "items": []}"""))
                : FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"ok": false, "problems": ["two items own one file"], "items": []}""")));

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            _ = await coordinator.EndsAsync(Token);
            var gate = coordinator.OpenQuestions.Single();
            Assert.Equal("held?", gate.Problem);

            // The update's check refuses its plan: the loop around the planning asks at its bound, and is accepted.
            Assert.Equal(FlowHandedOver.Taken, coordinator.AmendmentHandedOver("narrow it", "amend-orchestrator-request", out var problem));
            Assert.Null(problem);
            _ = await coordinator.EndsAsync(Token);
            var bound = coordinator.OpenQuestions.Single(question => question.Kind == "loopBound");
            Assert.True(coordinator.TryAnswer(bound.Id, "accept", null, out _));

            var held = await coordinator.EndsAsync(Token);
            Assert.Equal(FlowRunStatus.Paused, held.Status);
            Assert.Equal([gate.Id], coordinator.OpenQuestions.Select(question => question.Id));

            var update = harness.OrchestrationStore.ReadSpeltUpdates(layout)!.Updates.Single();
            Assert.Equal(
                (FlowUpdateStates.Failed, "'check' refused its plan, and nothing around its planning step 'planning#1.planupdate' plans it again: the request is recorded and no plan holds it"),
                (update.State, update.Why));
            Assert.Null(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Hold);

            // The run goes on with the plan as it was.
            Assert.True(coordinator.TryAnswer(gate.Id, "go", null, out _));
            var end = await coordinator.EndsAsync(Token);
            Assert.Equal(FlowRunStatus.Done, end.Status);
            Assert.Contains(runner.Started, started => started == "later");
        }

        // The architecture says it where it says how a refused plan is settled.
        Assert.Contains(
            "where nothing around the planning plans it again - the loop accepted at its bound as it stood, or no loop there is - the update is given up",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A changed answer that arrives while an update is under way is queued behind it, as an amendment is: the answer
    /// is not applied until its turn, and when the first update is done the change is applied and planned - the set's
    /// one change, both answers kept, the second naming the update that took it.
    /// </summary>
    [Fact]
    public async Task AChangedAnswerArrivingWhileAnUpdateIsUnderWay_IsQueuedBehindIt_AndAppliedAtItsTurn()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Lean);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner();

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.EndsAsync(Token);
            var ask = coordinator.OpenQuestions.Single().Id;
            Assert.True(coordinator.TryAnswer(ask, "go", null, out _));

            _ = await coordinator.EndsAsync(Token);
            var gate = coordinator.OpenQuestions.Single().Id;

            // The amendment is under way, and the change of the last answer a person gave is queued behind it.
            Assert.Equal(FlowHandedOver.Taken, coordinator.AmendmentHandedOver("first change", "amend-orchestrator-request", out _));
            Assert.True(coordinator.TryChangeAnswer("stay", null, out var notTaken, "answer-orchestrator"), notTaken ?? "changed");
            Assert.Null(notTaken);

            var updates = harness.OrchestrationStore.ReadSpeltUpdates(layout)!.Updates;
            Assert.Equal(("u1", FlowUpdateStates.UnderWay), (updates[0].Id, updates[0].State));
            Assert.Equal(("u2", FlowUpdateStates.Queued, "changedAnswer", ask, "go", "stay"), (updates[1].Id, updates[1].State, updates[1].Cause, updates[1].Question, updates[1].FromAnswer, updates[1].ToAnswer));
            Assert.Single(QuestionsOf(harness, layout).Questions.First(question => question.Id == ask).Answers);

            // The session drives the first whole, then the change at its turn: applied - both answers kept, the new
            // one naming its update - and planned by its own visit of the planning step, whole in turn. The set it
            // changes is still the last a person answered at its turn: the gate is answered only after, for an answer
            // given before the turn would be the last set, and the change refused.
            var held = await coordinator.EndsAsync(Token);

            Assert.Equal(FlowRunStatus.Paused, held.Status);
            Assert.Equal([gate], coordinator.OpenQuestions.Select(question => question.Id));

            Assert.True(coordinator.TryAnswer(gate, "go", null, out _));
            var settled = await coordinator.EndsAsync(Token);

            Assert.Equal(FlowRunStatus.Done, settled.Status);

            var taken = harness.OrchestrationStore.ReadSpeltUpdates(layout)!.Updates;
            Assert.Equal([("u1", FlowUpdateStates.Done), ("u2", FlowUpdateStates.Done)], taken.Select(update => (update.Id, update.State)));

            var answers = QuestionsOf(harness, layout).Questions.First(question => question.Id == ask).Answers;
            Assert.Equal(2, answers.Count);
            Assert.Equal(("go", "stay", "u2"), (answers[0].Answer, answers[1].Answer, answers[1].Update));

            var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps;
            Assert.Equal(["u1", "u2"], steps.Where(step => step.Step == "planning.planupdate").Select(step => step.RaisedByUpdate));
            Assert.Equal(3, steps.Count(step => step.Step == "planning.check"));
        }
    }

    /// <summary>
    /// A changed answer given while no update is under way and an amendment given before it still waits in the queue is queued
    /// behind that one: the amendment is taken first, and planned first, and the change at its turn.
    /// </summary>
    [Fact]
    public async Task AChangedAnswerGivenBehindAQueuedAmendment_IsPlannedAfterIt()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Lean);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var clock = new JumpingClock();

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, new FakeRunner(), new RunnerFacts(), clock, inputs: Request, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));
            _ = await coordinator.EndsAsync(Token);
            coordinator.Takes(coordinator.OpenQuestions.Single().Id, "go", null);
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
        }

        Queue(harness, layout, clock, "first change");
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var resumed = Resumed(definition, again, harness, layout, new FakeRunner(), clock);

            Assert.True(resumed.TryChangeAnswer("stay", null, out var notTaken, "answer-orchestrator"), notTaken);
            Assert.Equal(
                [("u1", FlowUpdateCauses.Amendment, FlowUpdateStates.UnderWay), ("u2", FlowUpdateCauses.ChangedAnswer, FlowUpdateStates.Queued)],
                UpdatesOf(harness, layout).Updates.Select(update => (update.Id, update.Cause, update.State)));

            Assert.Equal(FlowRunStatus.Paused, (await resumed.EndsAsync(Token)).Status);
            Assert.Equal([("u1", FlowUpdateStates.Done), ("u2", FlowUpdateStates.Done)], UpdatesOf(harness, layout).Updates.Select(update => (update.Id, update.State)));
            Assert.Equal(["u1", "u2"], harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Where(step => step.Step == "planning.planupdate").Select(step => step.RaisedByUpdate));
        }
    }

    /// <summary>
    /// An amendment a running engine queued behind the update under way keeps the inbox entry it was handed over under,
    /// and is taken at its turn all the same - the entry that holds that inbox id is the one being taken, not one weighed
    /// before - by the session that goes on with the run after a crash, which drives both whole and ends.
    /// </summary>
    [Fact]
    public async Task AnAmendmentQueuedUnderItsInboxEntry_IsTakenAtItsTurn_AcrossACrash()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Lean);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner();
        string gate;

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.EndsAsync(Token);
            coordinator.Takes(coordinator.OpenQuestions.Single().Id, "go", null);
            _ = await coordinator.EndsAsync(Token);
            gate = coordinator.OpenQuestions.Single().Id;

            // Both handed over through the inbox: the first under way, the second queued behind it under its own entry.
            Assert.Equal(FlowHandedOver.Taken, coordinator.AmendmentHandedOver("first change", "amend-orchestrator-request", out _, inbox: "e1"));
            Assert.Equal(FlowHandedOver.Taken, coordinator.AmendmentHandedOver("second change", "amend-orchestrator-request", out _, inbox: "e2"));
            Assert.Equal(
                [("u1", FlowUpdateStates.UnderWay, "e1"), ("u2", FlowUpdateStates.Queued, "e2")],
                UpdatesOf(harness, layout).Updates.Select(update => (update.Id, update.State, update.Inbox)));
        }

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var resumed = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: again, resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!), updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            resumed.Takes(gate, "go", null);
            var end = await resumed.Ends(Task.Run(() => resumed.RunAsync(Token), Token));

            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
            Assert.Equal(
                [("u1", FlowUpdateStates.Done, "e1"), ("u2", FlowUpdateStates.Done, "e2")],
                UpdatesOf(harness, layout).Updates.Select(update => (update.Id, update.State, update.Inbox)));
            Assert.Equal(["u1", "u2"], harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Where(step => step.Step == "planning.planupdate").Select(step => step.RaisedByUpdate));
        }
    }

    /// <summary>
    /// An amendment handed over between two drives whose entry a full disk refuses is never answered recorded while the disk
    /// holds none of it - so it stays in the inbox - and is once the write made again is whole, one update of it on the disk;
    /// and the next session, whose inbox still holds it, answers it recorded and takes none more. Red where the engine
    /// answers by what it holds in memory alone: the inbox lets it go, and a process ended then loses what the person asked
    /// (FlowCoordinator.WriteWhatIsOwed).
    /// </summary>
    [Fact]
    public async Task AnAmendmentWhoseEntryIsNotWritten_IsNeverAnsweredRecorded_AndIsTakenOnce()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Lean);
        var (harness, layout, begun) = Records("r1", temp.Path, definition);
        begun.Dispose();
        var full = new IOException("There is not enough space on the disk.");
        var runner = new FakeRunner();

        using (var records = WriteFailsOnce.Records(harness, layout, definition, OrchestratorLayout.UpdatesFileName, "first change", full, times: 2))
        {
            var coordinator = Begun(definition, records, harness, layout, runner);
            _ = await coordinator.EndsAsync(Token);

            for (var attempt = 1; attempt <= 2; attempt++)
            {
                Assert.Contains(full, KnownCauses.EachKept(Assert.ThrowsAny<Exception>(() => Handed(coordinator))));
                Assert.True(harness.OrchestrationStore.ReadFlowUpdates(layout) is null or { Updates: [] });
            }

            Assert.Equal(FlowHandedOver.RecordedAlready, Handed(coordinator));
            Assert.Equal("e1", Assert.Single(UpdatesOf(harness, layout).Updates).Inbox);
        }

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            Assert.Equal(FlowHandedOver.RecordedAlready, Handed(Resumed(definition, again, harness, layout, runner, new JumpingClock())));
            _ = Assert.Single(UpdatesOf(harness, layout).Updates);
        }

        static FlowHandedOver Handed(FlowCoordinator coordinator)
            => coordinator.AmendmentHandedOver("first change", "amend-orchestrator-request", out _, inbox: "e1");
    }

    /// <summary>
    /// A queued change the run cannot take at its turn - its set is no longer the last a person answered - is recorded
    /// <c>refused</c> with why, under its own id, as a queued amendment the run cannot take is: the taking that met it
    /// settles it, the answer it would have changed stands, and the session goes on to its end.
    /// </summary>
    [Fact]
    public async Task AQueuedChangeTheRunCannotTakeAtItsTurn_IsRecordedRefusedWithWhy_AndTheSessionGoesOn()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Lean);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner();
        var clock = new JumpingClock();

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.EndsAsync(Token);
            var ask = coordinator.OpenQuestions.Single().Id;
            Assert.True(coordinator.TryAnswer(ask, "go", null, out _));
            _ = await coordinator.EndsAsync(Token);
            var gate = coordinator.OpenQuestions.Single().Id;

            // The amendment is under way and the change of the last answer queued behind it; then a later answer makes
            // another set the last a person answered.
            Assert.Equal(FlowHandedOver.Taken, coordinator.AmendmentHandedOver("first change", "amend-orchestrator-request", out _));
            Assert.True(coordinator.TryChangeAnswer("stay", null, out var notTaken, "answer-orchestrator"), notTaken ?? "changed");
            clock.Advance(TimeSpan.FromMinutes(1));
            Assert.True(coordinator.TryAnswer(gate, "go", null, out _));

            var end = await coordinator.Ends(Task.Run(() => coordinator.RunAsync(Token), Token));

            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
            var updates = UpdatesOf(harness, layout).Updates;
            Assert.Equal(
                [("u1", FlowUpdateStates.Done, null), ("u2", FlowUpdateStates.Refused, $"question '{ask}' is not the last a person answered any more: '{gate}' is")],
                updates.Select(update => (update.Id, update.State, update.Why)));
            Assert.Equal(["go"], QuestionsOf(harness, layout).Questions.First(question => question.Id == ask).Answers.Select(answer => answer.Answer));
            Assert.Equal(["u1"], harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Where(step => step.Step == "planning.planupdate").Select(step => step.RaisedByUpdate));
        }
    }

    /// <summary>
    /// A changed answer whose update was written before the change itself - a crash between the two - is finished by the
    /// session that goes on with the run, from the update's entry: both answers kept, the new one naming the update, and
    /// the pause step that asked visited again with the new answer, once.
    /// </summary>
    [Fact]
    public async Task AChangedAnswerWrittenButNotCarriedOutBeforeACrash_IsFinishedByTheNextSession()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Lean);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner();
        var crashing = new CrashingRecords(records, update => update.Updates.Any(entry => entry.Cause == FlowUpdateCauses.ChangedAnswer));
        string ask;

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: crashing, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.EndsAsync(Token);
            ask = coordinator.OpenQuestions.Single().Id;
            coordinator.Takes(ask, "go", null);
            _ = await coordinator.EndsAsync(Token);

            // The change's entry is written - under way, for the plan has begun - and the process dies before the
            // answer is changed: nothing after the entry reaches the disk.
            Assert.True(coordinator.TryChangeAnswer("stay", null, out var notTaken, "answer-orchestrator"), notTaken ?? "changed");
            Assert.Equal(("u1", FlowUpdateStates.UnderWay), UpdatesOf(harness, layout).Updates.Select(update => (update.Id, update.State)).Single());
            Assert.Equal(["go"], QuestionsOf(harness, layout).Questions.First(question => question.Id == ask).Answers.Select(answer => answer.Answer));
            Assert.Single(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps, step => step.Step == "ask");
        }

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var resumed = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: again, resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!), updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            resumed.Takes(resumed.OpenQuestions.Single().Id, "go", null);
            var end = await resumed.EndsAsync(Token);

            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
            var answers = QuestionsOf(harness, layout).Questions.First(question => question.Id == ask).Answers;
            Assert.Equal([("go", (string?)null), ("stay", "u1")], answers.Select(answer => (answer.Answer, answer.Update)));
            var asked = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Where(step => step.Step == "ask").ToList();
            Assert.Equal(2, asked.Count);
            Assert.Equal((nameof(FlowInstanceState.Done), "stay"), (asked[^1].State, (string?)asked[^1].Output!["answer"]));
        }
    }

    /// <summary>The run's updates, read whole from the store.</summary>
    private static FlowUpdatesFile UpdatesOf(HarnessFactory harness, OrchestratorLayout layout)
        => harness.OrchestrationStore.ReadSpeltUpdates(layout)!;

    /// <summary>The run's questions, read whole from the store.</summary>
    private static FlowQuestionsFile QuestionsOf(HarnessFactory harness, OrchestratorLayout layout)
        => harness.OrchestrationStore.ReadSpeltQuestions(layout)!;

    /// <summary>The flow of the tests of a planning loop at its bound: its until never true, the loop asks at its second iteration, and what <paramref name="after"/> says is declared after its check.</summary>
    private static string NeverSettled(string after = "")
        => $$"""
            name: flow
            inputs:
              - name: request
            steps:
              - name: ask
                type: pause
                question: '{input.request}'
                options: [stay, go]
              - name: planning
                dependsOn: [ask]
                repeat:
                  until: 'false'
                  maxIterations: 2
                steps:
                  - name: plan
                    type: reason
                    agent: planner
                    prompt: plan.md
                    outputs: plan.json
                  - name: planupdate
                    type: reason
                    agent: planner
                    prompt: plan.md
                    outputs: plan.json
                  - name: check
                    type: orient
                    dependsOn: [plan]
            {{after}}  - name: gate
                type: pause
                question: held?
                options: [stay, go]
                dependsOn: [planning]
            """;

    /// <summary>A runner whose planner says <c>one</c> is the plan's item, and which tells <paramref name="standing"/> what <paramref name="read"/> reads as the loop's third iteration plans.</summary>
    private static FakeRunner ReadingAsTheThirdIterationPlans(Func<string> read, Action<string> standing)
        => new FakeRunner().On("plan", run =>
        {
            if (run.Spelling == "planning#3.plan")
            {
                standing(read());
            }

            return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"items": [{"name": "one"}], "scope": []}"""));
        });

    /// <summary>
    /// A loop that plans alone judges the plan an update brings: the update given while that loop asks at its bound has the
    /// question withdrawn - it was asked of the plan as it was - and is planned in the loop's last iteration; its until
    /// still false, the loop's next iteration plans again under the hold, the update under way still, and at the bound
    /// counted since the update it asks anew. The plan stands once the loop ends, here accepted as it stood.
    /// </summary>
    [Fact]
    public async Task TheLoopThatJudgesAnUpdatedPlan_GoesRoundUnderTheHold_AndThePlanStandsOnceItEnds()
    {
        using var temp = new TempDirectory();
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", NeverSettled()) with
        {
            Amend = new FlowAmend("request", 5, null, "planning.planupdate", "check", "plan.scope", "gate", "gate", "gate", null),
        };
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        string? stood = null;
        var runner = ReadingAsTheThirdIterationPlans(() => StateOfTheUpdate(harness, layout), standing => stood = standing);

        using (records)
        {
            var coordinator = Begun(definition, records, harness, layout, runner);

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            _ = await coordinator.EndsAsync(Token);

            // Both iterations have run, and the loop asks at its bound.
            var asked = coordinator.OpenQuestions.Single();
            Assert.Equal("loopBound", asked.Kind);

            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("in fact, build only the parser", "amend-orchestrator-request", out var problem), problem ?? "taken");
            Assert.Empty(coordinator.OpenQuestions);
            Assert.Equal("withdrawn", QuestionsOf(harness, layout).Questions.Single(question => question.Id == asked.Id).State);

            _ = await coordinator.EndsAsync(Token);

            Assert.Equal(["planning#2.planupdate", "planning#2.check+2", "planning#3.plan", "planning#3.check"], runner.Started.Skip(4));
            Assert.Equal((FlowUpdateStates.UnderWay, FlowUpdateStates.UnderWay), (stood, StateOfTheUpdate(harness, layout)));

            var bound = coordinator.OpenQuestions.Single();
            Assert.Equal(
                "'planning' has run 2 iterations since plan update u1 was planned in it and its until still reads false; at most 2 are allowed (maxIterations)",
                bound.Problem);
            Assert.True(coordinator.TryAnswer(bound.Id, "accept", null, out _));
            _ = await coordinator.EndsAsync(Token);

            Assert.Equal(FlowUpdateStates.Done, StateOfTheUpdate(harness, layout));
            Assert.Equal("held?", coordinator.OpenQuestions.Single().Problem);
        }
    }

    /// <summary>
    /// A loop the work is done in too judges the work, not the plan: an update planned in it stands between its iterations,
    /// whatever its until says, so the next iteration is drawn on the plan as it now is. Red where that loop is taken to
    /// judge the plan: the update would wait for an until that waits for what it places.
    /// </summary>
    [Fact]
    public async Task AnUpdatePlannedInTheLoopItsWorkIsDoneIn_StandsBetweenThatLoopsIterations()
    {
        using var temp = new TempDirectory();
        var definition = WorkflowFileParser.Parse(
            "workflows/flow/flow.yml",
            NeverSettled("""
                      - name: items
                        dependsOn: [plan]
                        forEach: 'plan.items'
                        steps:
                          - name: build
                            type: orient
                          - name: redo
                            type: orient
                          - name: undo
                            type: orient

                """)) with
        {
            Amend = new FlowAmend("request", 5, null, "planning.planupdate", "check", "plan.scope", "planning.items.build", "planning.items.redo", "planning.items.undo", null),
        };
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        string? stood = null;
        var runner = ReadingAsTheThirdIterationPlans(() => StateOfTheUpdate(harness, layout), standing => stood = standing);

        using (records)
        {
            var coordinator = Begun(definition, records, harness, layout, runner);

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            _ = await coordinator.EndsAsync(Token);
            Assert.Equal("loopBound", coordinator.OpenQuestions.Single().Kind);

            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("in fact, build only the parser", "amend-orchestrator-request", out var problem), problem ?? "taken");
            _ = await coordinator.EndsAsync(Token);

            Assert.Equal(FlowUpdateStates.Done, stood);
            Assert.Equal("loopBound", coordinator.OpenQuestions.Single().Kind);
        }
    }

    /// <summary>
    /// An updated plan refused once, whose work is done in the planning's own loop, is planned again in that loop's next
    /// iteration under the hold, and stands only once that iteration has come to rest - a person's approval there answered -
    /// as it would in the iteration the update was raised in. Red where the next iteration is read as outside the hold: the
    /// approval, drawn and not yet asked, would be taken for a step the hold keeps from starting, and the plan stand before
    /// the person is asked.
    /// </summary>
    [Fact]
    public async Task APlanMadeAgainInThePlanningsOwnLoop_StandsOnlyOnceItIsApprovedThere()
    {
        using var temp = new TempDirectory();
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            inputs:
              - name: request
            steps:
              - name: cycle
                repeat:
                  until: "check.ok && approval.answer == 'go'"
                  maxIterations: 3
                steps:
                  - name: plan
                    type: reason
                    agent: planner
                    prompt: plan.md
                    outputs: plan.json
                  - name: planupdate
                    type: reason
                    agent: planner
                    prompt: plan.md
                    outputs: plan.json
                  - name: check
                    type: validate-plan
                    items: 'plan.items'
                    dependsOn: [plan]
                  - name: approval
                    type: pause
                    dependsOn: [check]
                    when: 'check.ok'
                    question: build it?
                    options: [go, again]
                  - name: items
                    dependsOn: [approval]
                    when: 'check.ok'
                    forEach: 'plan.items'
                    steps:
                      - name: build
                        type: orient
                      - name: redo
                        type: orient
                      - name: undo
                        type: orient
            """) with
        {
            Amend = new FlowAmend("request", 5, null, "cycle.planupdate", "check", "plan.scope", "cycle.items.build", "cycle.items.redo", "cycle.items.undo", null),
        };
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var planned = FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"items": [{"name": "one"}], "scope": []}"""));
        var runner = new FakeRunner()
            .On("plan", planned)
            .On("planupdate", planned)
            .On("check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output($$"""{"ok": {{(run.Visit == 1 ? "true" : "false")}}, "problems": [], "items": []}""")));

        using (records)
        {
            var coordinator = Begun(definition, records, harness, layout, runner);
            _ = await coordinator.EndsAsync(Token);
            Assert.Equal("build it?", coordinator.OpenQuestions.Single().Problem);

            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("in fact, build only the parser", "amend-orchestrator-request", out var problem), problem ?? "taken");
            _ = await coordinator.EndsAsync(Token);

            // The check refused the update's plan, the next iteration planned it again, and the person is asked about that one.
            Assert.Equal(["cycle#1.planupdate", "cycle#1.check+2", "cycle#2.plan", "cycle#2.check"], runner.Started.Skip(2));
            Assert.Equal("build it?", coordinator.OpenQuestions.Single().Problem);
            Assert.Equal(FlowUpdateStates.UnderWay, StateOfTheUpdate(harness, layout));

            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        }

        Assert.Equal(FlowUpdateStates.Done, StateOfTheUpdate(harness, layout));
        Assert.Equal("cycle#2.items[0].build", runner.Started[^1]);
        Assert.Contains(
            "So a person's approval drawn in the iteration that plans a refused plan again is answered before that plan stands - and so is one not drawn yet",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>The flow of the tests of a planning loop that decides at <paramref name="after"/> (<c>decideAfter</c>) and asks there at its one iteration, a step declared after the check.</summary>
    private static WorkflowDefinition DecidingAfter(string after, string until)
        => Parse($"""
            name: flow
            inputs:
              - name: request
            steps:
              - name: planning
                gather: [scope]
                repeat:
                  until: '{until}'
                  maxIterations: 1
                  decideAfter: {after}
                steps:
                  - name: plan
                    type: reason
                    agent: planner
                    prompt: plan.md
                    outputs: plan.json
                  - name: planupdate
                    type: reason
                    agent: planner
                    prompt: plan.md
                    outputs: plan.json
                  - name: check
                    type: validate-plan
                    items: 'plan.items'
                    dependsOn: [plan]
                  - name: mend
                    type: orient
                    dependsOn: [check]
              - name: later
                type: orient
                dependsOn: [planning]
            """);

    /// <summary>
    /// The planning of an update raised in an iteration whose loop decides anew - its bound's question asked at the deciding
    /// step and withdrawn for the update - waits for the step whose conversation it goes on with, still to run after that
    /// deciding step, and the hold of the loop lets that step run first: never the iteration held for a planning that waits
    /// on it. Red where the loop holds that step for the planning too: neither would ever start, and the update never be
    /// planned.
    /// </summary>
    [Fact]
    public async Task ThePlanningOfAnUpdateInAnIterationDecidedAnew_WaitsForTheStepItGoesOnWith_WhichTheLoopLetsRunFirst()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            inputs:
              - name: request
            steps:
              - name: planning
                gather: [scope]
                repeat:
                  until: 'check.ok'
                  maxIterations: 1
                  decideAfter: check
                steps:
                  - name: plan
                    type: reason
                    agent: planner
                    prompt: plan.md
                    outputs: plan.json
                  - name: check
                    type: validate-plan
                    items: 'plan.items'
                    dependsOn: [plan]
                  - name: mend
                    type: reason
                    agent: planner
                    prompt: mend.md
                    outputs: plan.json
                    dependsOn: [check]
                  - name: planupdate
                    type: reason
                    resume: mend
                    prompt: plan.md
                    outputs: plan.json
              - name: later
                type: orient
                dependsOn: [planning]
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner()
            .On("check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output($$"""{"ok": {{(run.Visit == 1 ? "false" : "true")}}, "problems": [], "items": []}""")));

        using (records)
        {
            var coordinator = Begun(definition, records, harness, layout, runner);
            _ = await coordinator.EndsAsync(Token);
            Assert.Equal("loopBound", coordinator.OpenQuestions.Single().Kind);

            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("in fact, build only the parser", "amend-orchestrator-request", out var problem), problem ?? "taken");
            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        }

        Assert.Equal(["planning#1.plan", "planning#1.check", "planning#1.mend", "planning#1.planupdate", "planning#1.check+2", "later"], runner.Started);
        Assert.Equal(FlowUpdateStates.Done, StateOfTheUpdate(harness, layout));
    }

    /// <summary>
    /// The question a handler of a loop's deciding step asks at its bound, which holds the rest of the iteration, never holds the
    /// planning of an update raised there: the update is planned - here in vain, so it is given up - while that question
    /// stands open, and the answer to it then has the loop decide. Red where the question holds the planning step too
    /// (FlowCoordinator.HeldByItsLoop): the run, held for the update, would wait on a person asked of something else.
    /// </summary>
    [Fact]
    public async Task AQuestionAskedOfTheDecidingStep_NeverHoldsThePlanningOfAnUpdateInThatIteration()
    {
        using var temp = new TempDirectory();
        var definition = Deciding(
            Parse("""
                name: flow
                inputs:
                  - name: request
                steps:
                  - name: planning
                    gather: [scope]
                    repeat:
                      until: 'check.ok'
                      maxIterations: 2
                      decideAfter: check
                    steps:
                      - name: plan
                        type: reason
                        agent: planner
                        prompt: plan.md
                        outputs: plan.json
                      - name: planupdate
                        type: reason
                        agent: planner
                        prompt: plan.md
                        outputs: plan.json
                      - name: check
                        type: validate-plan
                        items: 'plan.items'
                        dependsOn: [plan]
                      - name: again
                        type: orient
                        on: {step: check, outcome: success}
                        then: check
                        maxVisits: 1
                  - name: later
                    type: orient
                    dependsOn: [planning]
                """),
            "planupdate",
            "continue");
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner()
            .On("check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output($$"""{"ok": {{(run.Visit == 1 ? "false" : "true")}}, "problems": [], "items": []}""")))
            .On("planupdate", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "no plan"));

        using (records)
        {
            var coordinator = Begun(definition, records, harness, layout, runner);
            _ = await coordinator.EndsAsync(Token);
            var asked = coordinator.OpenQuestions.Single();
            Assert.Equal("visitBound", asked.Kind);

            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("in fact, build only the parser", "amend-orchestrator-request", out var problem), problem ?? "taken");
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);

            Assert.Equal(["planning#1.plan", "planning#1.check", "planning#1.again", "planning#1.check+2", "planning#1.planupdate"], runner.Started);
            Assert.Equal(FlowUpdateStates.Failed, StateOfTheUpdate(harness, layout));
            Assert.Equal([asked.Id], coordinator.OpenQuestions.Select(question => question.Id));

            Assert.True(coordinator.TryAnswer(asked.Id, "accept", null, out var refused), refused);
            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
            Assert.Equal("later", runner.Started[^1]);
        }
    }

    /// <summary>
    /// A bound's question asked at the loop's deciding step, which the <c>then</c> runs again, is withdrawn for the update
    /// planned there: what the question kept from starting is never started for the plan as it was, and the loop decides anew
    /// at the updated plan's check. Red where the question stands: the planning step would wait for the answer to a question
    /// asked of the plan the person has just had changed.
    /// </summary>
    [Fact]
    public async Task ABoundAskedAtTheDecidingStepTheThenRunsAgain_IsWithdrawnForAnUpdatePlannedThere()
    {
        using var temp = new TempDirectory();
        var definition = DecidingAfter("check", "check.ok");
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner()
            .On("check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output($$"""{"ok": {{(run.Visit == 1 ? "false" : "true")}}, "problems": [], "items": []}""")));

        using (records)
        {
            var coordinator = Begun(definition, records, harness, layout, runner);
            _ = await coordinator.EndsAsync(Token);
            Assert.Equal("loopBound", coordinator.OpenQuestions.Single().Kind);

            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("in fact, build only the parser", "amend-orchestrator-request", out var problem), problem ?? "taken");
            Assert.Empty(coordinator.OpenQuestions);
            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        }

        Assert.Equal(["planning#1.plan", "planning#1.check", "planning#1.planupdate", "planning#1.check+2", "later"], runner.Started);
        Assert.Equal(FlowUpdateStates.Done, StateOfTheUpdate(harness, layout));
    }

    /// <summary>
    /// A bound's question withdrawn for an update is nobody's acceptance of the plan it was asked about: where the update is
    /// given up before the deciding step has run again, the loop asks again - the rest of the iteration never started
    /// meanwhile, nor what depends on the loop - in the session that took the update and in one that takes the run up from
    /// its records alike. Red where the withdrawal is written as a decision that ends the loop: the step after it would start
    /// over the refused plan, with nobody asked.
    /// </summary>
    /// <param name="resumed">Whether another session goes on from the update's raise.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ABoundAskedAtTheDecidingStep_WithdrawnForAnUpdateGivenUp_IsAskedAgain(bool resumed)
    {
        using var temp = new TempDirectory();
        var definition = Deciding(DecidingAfter("check", "check.ok"), "planupdate", "continue");
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner()
            .On("check", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"ok": false, "problems": [], "items": []}""")))
            .On("planupdate", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "no plan"));

        async Task AskedAgainAsync(FlowCoordinator coordinator)
        {
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
            Assert.Equal(["planning#1.plan", "planning#1.check", "planning#1.planupdate"], runner.Started);
            Assert.Equal(FlowUpdateStates.Failed, StateOfTheUpdate(harness, layout));

            var asked = coordinator.OpenQuestions.Single();
            Assert.Equal("loopBound", asked.Kind);
            coordinator.Takes(asked.Id, "accept", null);
            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
            Assert.Equal("later", runner.Started[^1]);
        }

        using (records)
        {
            var coordinator = Begun(definition, records, harness, layout, runner);
            _ = await coordinator.EndsAsync(Token);
            Assert.Equal("loopBound", coordinator.OpenQuestions.Single().Kind);

            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("in fact, build only the parser", "amend-orchestrator-request", out var problem), problem ?? "taken");
            Assert.Empty(coordinator.OpenQuestions);

            if (!resumed)
            {
                await AskedAgainAsync(coordinator);
            }
        }

        if (resumed)
        {
            var (_, _, again) = Records("r1", temp.Path, definition);

            using (again)
            {
                await AskedAgainAsync(Resumed(definition, again, harness, layout, runner, new JumpingClock()));
            }
        }

        Assert.Equal(["withdrawn", "answered"], QuestionsOf(harness, layout).Questions.Select(question => question.State));
        Assert.Contains(
            "where the update is given up before then the question is asked again, for nobody accepted the plan it asked about.",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);

        // The loop's own paragraph says the same: the question withdrawn, the decision standing, asked again.
        Assert.Contains(
            "the decision stands `asks` meanwhile, and its question is asked again where the update is given up, or a person's `no` gives the redirect up, before that step has run (`DecidesAnewFor`).",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            "the decision stands meanwhile, and the question is asked again where the update is given up, or a person's `no` gives the redirect up, before that step has run.",
            Prose.Document("README.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A bound's question asked at the deciding step and withdrawn for an update is asked again where a person's
    /// <c>stay</c> gives up the redirect of its <c>then</c>, which would have run that step again over agents it leaves open:
    /// nothing decides the loop anew any more, so what that step decided still asks - nothing of the iteration starts
    /// meanwhile - and once it is answered the loop ends and the plan stands, the check never run on it, as the run goes on
    /// where a handler names no <c>then</c>. Red where the loop is held for the planning still: it would never ask, nor end,
    /// and the update wait on it for ever.
    /// </summary>
    [Fact]
    public async Task ABoundAskedAtTheDecidingStep_WithdrawnForAnUpdate_IsAskedAgainWhereAStayGivesItsRedirectUp()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            inputs:
              - name: request
            steps:
              - name: planning
                gather: [scope]
                repeat:
                  until: 'false'
                  maxIterations: 1
                  decideAfter: review
                steps:
                  - name: plan
                    type: reason
                    agent: planner
                    prompt: plan.md
                    outputs: plan.json
                  - name: planupdate
                    type: reason
                    agent: planner
                    prompt: plan.md
                    outputs: plan.json
                  - name: check
                    type: orient
                    dependsOn: [plan]
                  - name: review
                    dependsOn: [check]
                    steps:
                      - name: reviewer
                        type: create-agent
                        agent: reviewer
              - name: later
                type: orient
                dependsOn: [planning]
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner();

        using (records)
        {
            var coordinator = Begun(definition, records, harness, layout, runner);
            _ = await coordinator.EndsAsync(Token);
            var bound = coordinator.OpenQuestions.Single();
            Assert.Equal("loopBound", bound.Kind);

            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("in fact, build only the parser", "amend-orchestrator-request", out var problem), problem ?? "taken");
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
            var agents = coordinator.OpenQuestions.Single();
            Assert.Equal("openAgents", agents.Kind);
            Assert.True(coordinator.TryAnswer(agents.Id, "no", null, out var stayed), stayed);

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
            var again = coordinator.OpenQuestions.Single();
            Assert.Equal("loopBound", again.Kind);
            Assert.NotEqual(bound.Id, again.Id);
            Assert.DoesNotContain("planning#1.check+2", runner.Started);
            Assert.DoesNotContain("later", runner.Started);
            Assert.Equal(FlowUpdateStates.UnderWay, StateOfTheUpdate(harness, layout));

            Assert.True(coordinator.TryAnswer(again.Id, "accept", null, out var accepted), accepted);
            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        }

        Assert.Equal("later", runner.Started[^1]);
        Assert.DoesNotContain("planning#1.check+2", runner.Started);
        Assert.Equal(FlowUpdateStates.Done, StateOfTheUpdate(harness, layout));
        Assert.Equal(
            [("loopBound", "withdrawn"), ("openAgents", "answered"), ("loopBound", "answered")],
            QuestionsOf(harness, layout).Questions.Select(question => (question.Kind, question.State)));
    }

    /// <summary>
    /// An iteration held for the planning of an update, its loop's question withdrawn for it, is held no more where a failure
    /// ends the run: the run plans nothing more in this session, and the iteration's always step runs in the always phase
    /// as the run winds down. Red where the loop holds it still: the always step would never run, for nothing of the
    /// iteration is drawn while the loop waits for a planning the session that goes on makes.
    /// </summary>
    [Fact]
    public async Task AnIterationHeldForThePlanning_RunsItsAlwaysStep_WhereAFailureEndsTheRun()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            inputs:
              - name: request
            steps:
              - name: planning
                gather: [scope]
                repeat:
                  until: 'check.ok'
                  maxIterations: 1
                  decideAfter: check
                steps:
                  - name: plan
                    type: reason
                    agent: planner
                    prompt: plan.md
                    outputs: plan.json
                  - name: planupdate
                    type: reason
                    agent: planner
                    prompt: plan.md
                    outputs: plan.json
                  - name: check
                    type: validate-plan
                    items: 'plan.items'
                    dependsOn: [plan]
                  - name: tidy
                    type: orient
                    always: true
                    dependsOn: [check]
              - name: beside
                type: orient
              - name: later
                type: orient
                dependsOn: [planning, beside]
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner()
            .On("check", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"ok": false, "problems": [], "items": []}""")));
        var beside = runner.Hold("beside");
        var planning = runner.Hold("planupdate");

        using (records)
        {
            var coordinator = Begun(definition, records, harness, layout, runner);
            var session = coordinator.RunAsync(Token);
            await TestWaits.UntilAsync(() => harness.OrchestrationStore.ReadSpeltQuestions(layout) is { } asked && asked.Questions.Any(question => question.Kind == "loopBound"), Token);

            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("in fact, build only the parser")));
            await runner.StartedAsync("planning#1.planupdate");
            beside.TrySetResult(Red);
            await UntilItIsAsync(harness, layout, "beside", FlowInstanceState.Failed);
            Assert.DoesNotContain("planning#1.tidy", runner.Started);

            planning.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"scope": []}""")));
            Assert.Equal(FlowRunStatus.Failed, (await coordinator.Ends(session)).Status);
        }

        Assert.Equal("planning#1.tidy", runner.Started[^1]);
        Assert.DoesNotContain("later", runner.Started);
    }

    /// <summary>
    /// A bound's question asked at a deciding step the <c>then</c> leaves as it ended stands though an update is planned
    /// there, for the decision it asks about stands: the planning waits for the answer, and one that accepts the loop as it
    /// stood leaves the check never run on the updated plan, so the update is given up, saying so.
    /// </summary>
    [Fact]
    public async Task ABoundAskedAtADecidingStepTheThenLeaves_IsAnsweredBeforeAnUpdateIsPlannedThere()
    {
        using var temp = new TempDirectory();
        var definition = DecidingAfter("plan", "false");
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner();

        using (records)
        {
            var coordinator = Begun(definition, records, harness, layout, runner);
            _ = await coordinator.EndsAsync(Token);
            var bound = coordinator.OpenQuestions.Single();
            Assert.Equal("loopBound", bound.Kind);

            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("in fact, build only the parser", "amend-orchestrator-request", out var problem), problem ?? "taken");
            _ = await coordinator.EndsAsync(Token);
            Assert.Equal([bound.Id], coordinator.OpenQuestions.Select(question => question.Id));
            Assert.Equal(["planning#1.plan"], runner.Started);

            Assert.True(coordinator.TryAnswer(bound.Id, "accept", null, out _));
            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        }

        var update = UpdatesOf(harness, layout).Updates.Single();

        Assert.Equal(
            (FlowUpdateStates.Failed, "its plan never passed 'planning#1.check+2', which was never run, for the loop ended at 'plan' (decideAfter) before it started: the request is recorded and no plan holds it"),
            (update.State, update.Why));
        Assert.Equal(["planning#1.plan", "planning#1.planupdate", "later"], runner.Started);
    }

    /// <summary>
    /// The loop that judges an updated plan may end before the plan stands, where a loop further out is in the middle of its
    /// iteration: until the plan stands, no group around the planning ends, and nothing that depends on one is drawn - the
    /// work of the plan is still to be placed. Red where either reads the ended loop alone.
    /// </summary>
    /// <param name="beside">Whether what depends on the planning stands beside that loop, waiting for it alone; or outside the group around both, waiting for that group, which holds nothing else.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhatIsAroundThePlanning_WaitsForThePlanToStand_ThoughTheLoopThatJudgesItHasEnded(bool beside)
    {
        using var temp = new TempDirectory();
        var follow = beside
            ? "          - name: follow\n            type: orient\n            dependsOn: [planning]\n"
            : "      - name: follow\n        type: orient\n        dependsOn: [around]\n";
        var following = beside ? "cycle#1.around.follow" : "cycle#1.follow";
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", $$"""
            name: flow
            inputs:
              - name: request
            steps:
              - name: cycle
                repeat:
                  until: 'true'
                  maxIterations: 1
                steps:
                  - name: around
                    steps:
                      - name: planning
                        repeat:
                          until: 'check.ok'
                          maxIterations: 2
                        steps:
                          - name: plan
                            type: reason
                            agent: planner
                            prompt: plan.md
                            outputs: plan.json
                          - name: planupdate
                            type: reason
                            agent: planner
                            prompt: plan.md
                            outputs: plan.json
                          - name: check
                            type: validate-plan
                            items: 'plan.items'
                            dependsOn: [plan]
            {{follow}}      - name: survey
                    type: orient
                  - name: tick
                    type: orient
              - name: later
                type: orient
                dependsOn: [cycle]
            """) with
        {
            Amend = new FlowAmend("request", 5, null, "cycle.around.planning.planupdate", "check", "plan.scope", "later", "later", "later", null),
        };
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner();
        var checking = runner.Hold("check");
        var survey = runner.Hold("survey");
        var tick = runner.Hold("tick");

        using (records)
        {
            var coordinator = Begun(definition, records, harness, layout, runner);
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("cycle#1.around.planning#1.check");

            // Taken while the first plan is checked, so the loop has never ended before the update's plan passes.
            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("in fact, build only the parser")));
            await UntilItIsAsync(harness, layout, "cycle#1.around.planning#1.planupdate", FlowInstanceState.Done);
            checking.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"ok": true, "problems": [], "items": []}""")));
            await UntilItIsAsync(harness, layout, "cycle#1.around.planning", FlowInstanceState.Done);

            // Another step's ending is read after everything that followed from the loop's.
            tick.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            await UntilItIsAsync(harness, layout, "cycle#1.tick", FlowInstanceState.Done);

            var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps;
            Assert.Equal(FlowUpdateStates.UnderWay, StateOfTheUpdate(harness, layout));
            Assert.DoesNotContain(steps, step => step.Instance == following);
            Assert.Equal(nameof(FlowInstanceState.Running), steps.Single(step => step.Instance == "cycle#1.around").State);

            survey.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            Assert.Equal(FlowRunStatus.Done, (await coordinator.Ends(session)).Status);
        }

        Assert.Equal(FlowUpdateStates.Done, StateOfTheUpdate(harness, layout));
        Assert.Equal([following, "later"], runner.Started.TakeLast(2));
    }

    /// <summary>
    /// A flow whose planning is a group of another, <c>prep</c>, with the steps after it waiting for that one and for a step
    /// beside it, <c>survey</c>: a plan update finds both groups ended and the run going on.
    /// </summary>
    private const string Nested = """
        name: flow
        inputs:
          - name: request
        steps:
          - name: prep
            gather: [items]
            steps:
              - name: planning
                gather: [items]
                steps:
                  - name: plan
                    type: reason
                    agent: planner
                    prompt: plan.md
                    outputs: plan.json
                  - name: planupdate
                    type: reason
                    agent: planner
                    prompt: plan.md
                    outputs: plan.json
                  - name: check
                    type: orient
                    dependsOn: [plan]
          - name: survey
            type: orient
          - name: work
            type: orient
            dependsOn: [prep, survey]
        """;

    /// <summary>The definition <paramref name="flow"/> says, the flow of <see cref="Nested"/>, its plans updated in the group within the other.</summary>
    private static WorkflowDefinition NestedIn(string flow)
        => WorkflowFileParser.Parse("workflows/flow/flow.yml", flow) with
        {
            Amend = new FlowAmend("request", 5, null, "prep.planning.planupdate", "check", "plan.scope", "work", "work", "work", null),
        };

    /// <summary>What a planner of <see cref="Nested"/> answers: its plan's one item, and nothing changed of the work.</summary>
    private static FlowStepResult PlanOf(string item)
        => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output($$"""{"items": ["{{item}}"], "scope": []}"""));

    /// <summary>
    /// Every group around the step that plans an update is in progress again while it is planned, not the innermost alone:
    /// the one further out, which had ended too, reads running, and ends again once the planning has - what it gathers read
    /// anew, with what the update's plan holds, its handler raised anew, and what depends on it waiting until then. Red where
    /// the innermost alone is put in progress again: the outer one would keep what it gathered of the plan as it was.
    /// </summary>
    [Fact]
    public async Task EveryGroupAroundThePlanningOfAnUpdate_IsInProgressAgain_AndEndsAgainOverTheUpdatedPlan()
    {
        using var temp = new TempDirectory();
        var definition = NestedIn(Nested + "\n  - name: tell\n    type: orient\n    on:\n      step: prep\n      outcome: success");
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner().On("plan", PlanOf("one"));
        var planning = runner.Hold("planupdate");
        var survey = runner.Hold("survey");

        using (records)
        {
            var coordinator = Begun(definition, records, harness, layout, runner);
            var session = coordinator.RunAsync(Token);
            await UntilItIsAsync(harness, layout, "tell", FlowInstanceState.Done);
            Assert.Equal(nameof(FlowInstanceState.Done), StandingOf(harness, layout, "prep").Step);
            var before = runner.Started.Count;

            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("two items, in fact")));
            await UntilItIsAsync(harness, layout, "prep.planning.planupdate", FlowInstanceState.Running);
            Assert.Equal(nameof(FlowInstanceState.Running), StandingOf(harness, layout, "prep").Step);
            Assert.Equal(nameof(FlowInstanceState.Running), StandingOf(harness, layout, "prep.planning").Step);

            // The survey is let go once the outer group has ended again and its handler has run: what depends on the group
            // then starts by that end alone, never in the same pass as the handler, where the order of the steps the pass
            // frees would rank it.
            planning.TrySetResult(PlanOf("two"));
            await UntilItIsAsync(harness, layout, "tell+2", FlowInstanceState.Done);
            Assert.DoesNotContain("work", runner.Started);
            survey.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            var end = await coordinator.Ends(session);

            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
            Assert.Equal(["prep.planning.planupdate", "prep.planning.check+2", "tell+2", "work"], runner.Started.Skip(before));
            Assert.Equal("""["one","two"]""", coordinator.Instances["prep"].Output!["items"]!.ToJsonString());
        }

        Assert.Equal(FlowUpdateStates.Done, StateOfTheUpdate(harness, layout));
        Assert.Contains(
            "A group around the work a plan update puts back - its planning, the work it owes a loop, a round it added - never reads ended while that work goes on, as a group's always steps alone run after its end (`FlowCoordinator.RunsAfterItsGroup`): the one owner of putting every ended group around a scope in progress again, from the innermost out (`FlowCoordinator.InProgressAgainAround`)",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A failure of the planning of an update, in a group whose own outer group had ended, is decided as one of the first
    /// planning is: the visit a person's retry asks for is drawn in the outer group, and the outer group takes a failure
    /// handed to it, which the session that goes on takes up where it stood - and what depends on the outer group waits for either.
    /// Red where the outer group stays ended: it draws no visit, and the step after it starts over a planning that failed.
    /// </summary>
    /// <param name="retried">Whether the planning asks a person over its failure, who answers retry; otherwise the outer group takes it, and it ends the run.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AFailureOfAnUpdatesPlanning_InAGroupThatHadEnded_IsDecidedThere(bool retried)
    {
        using var temp = new TempDirectory();
        var definition = NestedIn(retried ? Nested.Replace("      - name: planning\n", "      - name: planning\n        onFailure: pause\n", StringComparison.Ordinal) : Nested);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner()
            .On("plan", PlanOf("one"))
            .On("planupdate", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "no plan"));
        var survey = runner.Hold("survey");

        using (records)
        {
            var coordinator = Begun(definition, records, harness, layout, runner);
            var session = coordinator.RunAsync(Token);
            await UntilItIsAsync(harness, layout, "prep", FlowInstanceState.Done);

            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("two items, in fact")));

            // The planning's failure decided, as it stands from then on: asked of a person, the planning is paused on the
            // question - its failure written a moment before, and gone over at once - else failed, the group around it
            // taking that failure.
            await UntilItIsAsync(harness, layout, "prep.planning", retried ? FlowInstanceState.Paused : FlowInstanceState.Failed);
            survey.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            var end = await coordinator.Ends(session);

            Assert.DoesNotContain("work", runner.Started);
            Assert.Equal(
                retried ? (FlowRunStatus.Paused, nameof(FlowInstanceState.Running)) : (FlowRunStatus.Failed, nameof(FlowInstanceState.Failed)),
                (end.Status, StandingOf(harness, layout, "prep").Step));

            if (retried)
            {
                coordinator.Takes(coordinator.OpenQuestions.Single().Id, "retry", null);
                Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
                Assert.Equal(["prep.planning+2.plan", "prep.planning+2.check", "work"], runner.Started.TakeLast(3));
            }
        }

        var update = UpdatesOf(harness, layout).Updates.Single();
        Assert.Equal(
            (FlowUpdateStates.Failed, "its planning step 'prep.planning.planupdate' ended failed: the request is recorded and no plan holds it"),
            (update.State, update.Why));

        if (retried)
        {
            return;
        }

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var next = new FakeRunner();
            var resumed = Resumed(definition, again, harness, layout, next, new JumpingClock());

            Assert.Equal(FlowRunStatus.Done, (await resumed.EndsAsync(Token)).Status);
            // The outer group goes on where it stood: the planning step that failed plans nothing more, its update given up,
            // and every step of the group that finished stands - only what depends on the outer group runs.
            Assert.Equal(["work"], next.Started);
        }
    }

    /// <summary>
    /// A plan its check refuses is planned again by the loop that judges it though a step after the check is never run over
    /// the refused plan - here one whose agent the iteration never made: that step is the refused plan's, and the next
    /// iteration runs every step anew. Red where such a step keeps the iteration from ending: the loop would neither go
    /// round nor end, and the run would be held for ever.
    /// </summary>
    [Fact]
    public async Task ARefusedPlan_IsPlannedAgain_ThoughAStepAfterItsCheckIsNeverRun()
    {
        using var temp = new TempDirectory();
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            inputs:
              - name: request
            steps:
              - name: ask
                type: pause
                question: '{input.request}'
                options: [stay, go]
              - name: planning
                dependsOn: [ask]
                repeat:
                  until: 'check.ok'
                  maxIterations: 2
                steps:
                  - name: plan
                    type: reason
                    agent: planner
                    prompt: plan.md
                    outputs: plan.json
                  - name: planupdate
                    type: reason
                    agent: planner
                    prompt: plan.md
                    outputs: plan.json
                  - name: check
                    type: validate-plan
                    items: 'plan.items'
                    dependsOn: [plan]
                  - name: auditor
                    type: create-agent
                    agent: auditor
                    when: 'iteration != 1'
                    dependsOn: [check]
                  - name: audit
                    type: reason
                    agent: auditor
                    in: auditor
                    dependsOn: [auditor]
                    prompt: plan-audit.md
                    outputs: plan-audit.json
              - name: gate
                type: pause
                question: held?
                options: [stay, go]
                dependsOn: [planning]
              - name: later
                type: orient
                dependsOn: [gate]
            """) with
        {
            Amend = new FlowAmend("request", 5, null, "planning.planupdate", "check", "plan.scope", "later", "later", "later", null),
        };
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner()
            .On("check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output($$"""{"ok": {{(run.Visit == 2 ? "false" : "true")}}, "problems": [], "items": []}""")));

        using (records)
        {
            var coordinator = Begun(definition, records, harness, layout, runner);
            _ = await ToTheGateAsync(coordinator);
            Assert.Equal(FlowHandedOver.Taken, coordinator.AmendmentHandedOver("in fact, build only the parser", "amend-orchestrator-request", out _));

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
        }

        Assert.Equal(FlowInstanceState.NotRun.ToString(), StandingOf(harness, layout, "planning#1.audit+2").Step);
        Assert.Equal(
            ["planning#1.planupdate", "planning#1.check+2", "planning#2.plan", "planning#2.check", "planning#2.auditor", "planning#2.audit"],
            runner.Started.TakeLast(6));
        Assert.Equal(FlowUpdateStates.Done, StateOfTheUpdate(harness, layout));
    }

    /// <summary>
    /// A plan its check refuses, planned in a group of a larger loop, is given up: that loop draws no next iteration while
    /// the run is held, so it never plans the update again, and the update that waited for it would hold the run for ever.
    /// The loop then goes round again as it always does, and plans the amended request anew.
    /// </summary>
    [Fact]
    public async Task AnUpdateWhosePlanIsRefused_InAGroupOfALargerLoop_IsGivenUp_AndThatLoopGoesOn()
    {
        using var temp = new TempDirectory();
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            inputs:
              - name: request
            steps:
              - name: ask
                type: pause
                question: '{input.request}'
                options: [stay, go]
              - name: rounds
                dependsOn: [ask]
                repeat:
                  until: 'planning.check.ok'
                  maxIterations: 2
                steps:
                  - name: planning
                    steps:
                      - name: plan
                        type: reason
                        agent: planner
                        prompt: plan.md
                        outputs: plan.json
                      - name: planupdate
                        type: reason
                        agent: planner
                        prompt: plan.md
                        outputs: plan.json
                      - name: check
                        type: validate-plan
                        items: 'plan.items'
                        dependsOn: [plan]
              - name: gate
                type: pause
                question: held?
                options: [stay, go]
                dependsOn: [rounds]
              - name: later
                type: orient
                dependsOn: [gate]
            """) with
        {
            Amend = new FlowAmend("request", 5, null, "rounds.planning.planupdate", "check", "plan.scope", "later", "later", "later", null),
        };
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner()
            .On("check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output($$"""{"ok": {{(run.Spelling == "rounds#1.planning.check+2" ? "false" : "true")}}, "problems": [], "items": []}""")));

        using (records)
        {
            var coordinator = Begun(definition, records, harness, layout, runner);
            var gate = await ToTheGateAsync(coordinator);
            Assert.Equal(FlowHandedOver.Taken, coordinator.AmendmentHandedOver("in fact, build only the parser", "amend-orchestrator-request", out _));

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
            Assert.Equal([gate], coordinator.OpenQuestions.Select(question => question.Id));
        }

        var update = UpdatesOf(harness, layout).Updates.Single();

        Assert.Equal(
            (FlowUpdateStates.Failed, "'check' refused its plan, and nothing around its planning step 'rounds#1.planning.planupdate' plans it again: the request is recorded and no plan holds it"),
            (update.State, update.Why));
        Assert.Null(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Hold);
        Assert.Equal(
            ["rounds#1.planning.planupdate", "rounds#1.planning.check+2", "rounds#2.planning.plan", "rounds#2.planning.check"],
            runner.Started.TakeLast(4));
    }

    /// <summary>
    /// A plan its check refuses is not refused for good while a handler of that check is at work, which may have the plan
    /// made again in the same scope, nor while the redirect that handler decided waits for a step in flight it resets: here
    /// it sends the run back to the planner, whose next plan passes, and the update stands on it. Red where the refusal alone
    /// gives the update up: no loop is around this planning.
    /// </summary>
    [Fact]
    public async Task AnUpdatesPlanAHandlerOfItsCheckHasMadeAgain_IsNotGivenUpOverTheRefusal()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Lean.Replace(
            "        type: orient\n        dependsOn: [plan]\n",
            "        type: validate-plan\n        items: 'plan.items'\n        dependsOn: [plan]\n"
                + "      - name: survey\n        type: orient\n        dependsOn: [plan]\n"
                + "      - name: mend\n        type: orient\n        on: {step: check, outcome: success}\n        when: '!check.ok'\n        then: plan\n",
            StringComparison.Ordinal));
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        string? stood = null;
        var runner = new FakeRunner()
            .On("check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output($$"""{"ok": {{(run.Visit == 2 ? "false" : "true")}}, "problems": [], "items": []}""")))
            .On("plan", run =>
            {
                stood = run.Visit == 2 ? StateOfTheUpdate(harness, layout) : null;
                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"items": [], "scope": []}"""));
            });
        var survey = runner.Hold("survey");
        var mend = runner.Hold("mend");

        using (records)
        {
            var coordinator = Begun(definition, records, harness, layout, runner);

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("planning.survey");
            await UntilItIsAsync(harness, layout, "planning.check", FlowInstanceState.Done);
            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("in fact, build only the parser")));

            // The check has refused the plan, and its handler is at work on that - its second visit, for the first check's
            // pass was its first, skipped by its when; then the redirect it decided waits for the survey, in flight, that
            // it resets.
            await runner.StartedAsync("planning.mend+2");
            Assert.Equal(FlowUpdateStates.UnderWay, StateOfTheUpdate(harness, layout));
            mend.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            await UntilItIsAsync(harness, layout, "planning.mend+2", FlowInstanceState.Done);
            survey.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
        }

        Assert.Equal(FlowUpdateStates.UnderWay, stood);
        Assert.Contains("planning.check+3", runner.Started);
        Assert.Equal((FlowUpdateStates.Done, (string?)null), (UpdatesOf(harness, layout).Updates.Single().State, UpdatesOf(harness, layout).Updates.Single().Why));
    }

    /// <summary>
    /// The flow of the tests of a redirect decided outside the planning: what is built on the plan may fail, and the handler
    /// of that failure sends the run back to the whole planning, beside a step of its own that depends on the planning too.
    /// </summary>
    private const string SentBackToThePlanning = """
        name: flow
        inputs:
          - name: request
        steps:
          - name: planning
            gather: [scope]
            steps:
              - name: plan
                type: reason
                agent: planner
                prompt: plan.md
                outputs: plan.json
              - name: planupdate
                type: reason
                agent: planner
                resume: plan
                prompt: plan.md
                outputs: plan.json
              - name: check
                type: orient
                dependsOn: [plan]
          - name: work
            type: orient
            dependsOn: [planning]
          - name: aside
            type: orient
            dependsOn: [planning]
          - name: mend
            type: orient
            on: {step: work, outcome: failure}
            then: planning
          - name: later
            type: orient
            dependsOn: [work, aside]
        """;

    /// <summary>The runner of <see cref="SentBackToThePlanning"/> whose first visit of <c>work</c> fails.</summary>
    private static FakeRunner FailingItsWorkOnce()
        => new FakeRunner().On("work", run => run.Visit == 1
            ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "red")
            : FlowStepResult.Ended(passed: true, HarnessExit.Success));

    /// <summary>Asserts the run ended with its one update planned in the planning's second visit alone, or after a first try in <paramref name="left"/>, and everything after the planning done on that plan.</summary>
    private static void PlannedInTheVisitTheRedirectMade(FlowSessionEnd end, FakeRunner runner, FlowUpdateEntry update, params string[] left)
    {
        Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        Assert.Equal((FlowUpdateStates.Done, "planning+2.planupdate", "check", (string?)null), (update.State, update.Step, update.Then, update.Why));
        Assert.Equal([.. left, "planning+2.planupdate"], runner.Started.Where(started => started.EndsWith(".planupdate", StringComparison.Ordinal)));
        Assert.True(runner.Started.IndexOf("planning+2.planupdate") < runner.Started.IndexOf("planning+2.check+2"), string.Join(", ", runner.Started));
        Assert.Equal("later", runner.Started[^1]);
    }

    /// <summary>
    /// An update taken while a redirect the run owes is to reset the whole planning - a handler outside it decided it, and it
    /// waits for a step in flight - is planned in the visit that redirect makes, and holds nothing meanwhile. Red where it is
    /// raised in the visit to be left: the redirect keeps that visit from starting anything and the hold keeps the redirect
    /// from being made, so neither ever goes on.
    /// </summary>
    [Fact]
    public async Task AnUpdateTakenWhileARedirectIsToResetThePlanning_IsPlannedInTheVisitThatRedirectMakes()
    {
        using var temp = new TempDirectory();
        var definition = Parse(SentBackToThePlanning);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = FailingItsWorkOnce();
        var aside = runner.Hold("aside");

        using (records)
        {
            var coordinator = Begun(definition, records, harness, layout, runner);
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("aside");
            await UntilItIsAsync(harness, layout, "mend", FlowInstanceState.Done);

            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("in fact, build only the parser")));
            await TestWaits.UntilAsync(() => harness.OrchestrationStore.ReadSpeltUpdates(layout) is { Updates.Count: 1 }, Token);

            var taken = UpdatesOf(harness, layout).Updates.Single();
            Assert.Equal((FlowUpdateStates.UnderWay, (string?)null), (taken.State, taken.Step));
            Assert.Null(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Hold);

            aside.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            PlannedInTheVisitTheRedirectMade(await coordinator.Ends(session), runner, UpdatesOf(harness, layout).Updates.Single());
        }
    }

    /// <summary>
    /// An update whose planning step is at work, the run held for it, when a handler outside the planning - in flight as the
    /// update was taken - decides a redirect that is to reset the whole planning, holds the run no more: the visit it plans
    /// in stands no more, read anew as the redirect is owed (<c>FlowCoordinator.StandingTurned</c>, told through the
    /// schedule's door for a member's turn), and the update is planned again in the visit that redirect makes once the step
    /// at work has ended. Red where whether that visit stands is kept as first read: the run stays held for the visit to be
    /// left, the redirect waits for the hold, and the plan stands in the visit it then takes out.
    /// </summary>
    [Fact]
    public async Task AnUpdateWhosePlanningIsAtWork_AsARedirectIsDecidedToResetIt_IsPlannedAgainInTheVisitThatRedirectMakes()
    {
        using var temp = new TempDirectory();
        var definition = Parse(SentBackToThePlanning);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = FailingItsWorkOnce();
        var mending = runner.Hold("mend");
        var planning = runner.Hold("planupdate");

        using (records)
        {
            var coordinator = Begun(definition, records, harness, layout, runner);
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("mend");

            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("in fact, build only the parser")));
            await runner.StartedAsync("planning.planupdate");
            Assert.Equal("u1", harness.OrchestrationStore.ReadSpeltFlow(layout)!.Hold?.Update);

            // The handler ends and decides its redirect: the run is held no more, while the planning step is still at work.
            mending.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            await TestWaits.UntilAsync(() => harness.OrchestrationStore.ReadSpeltFlow(layout)!.Hold is null, Token);
            Assert.Equal(FlowInstanceState.Running, coordinator.Instances["planning.planupdate"].State);

            planning.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            PlannedInTheVisitTheRedirectMade(await coordinator.Ends(session), runner, UpdatesOf(harness, layout).Updates.Single(), "planning.planupdate");
        }
    }

    /// <summary>
    /// A redirect that is to reset the whole planning and still asks, of an agent the planning made that it would leave open,
    /// takes nothing out until it is answered: an update given meanwhile is raised in the visit that stands, and holds the run
    /// from there, its planning waiting for the answer as everything the redirect would reset does. An answer that leaves the
    /// agent open has it ask again, and one that gives it up has the update planned there and the run go on from that plan.
    /// Red where the visit is read as left already: the update would wait for a visit no answer has promised, holding nothing.
    /// </summary>
    /// <param name="first">What is answered first: the redirect given up, or tried again with the agent still open.</param>
    [Theory]
    [InlineData("no")]
    [InlineData("yes")]
    public async Task AnUpdateGivenWhileARedirectAsksWhetherItResetsThePlanning_IsPlannedInTheVisitThatStands(string first)
    {
        using var temp = new TempDirectory();
        var definition = Parse(SentBackToThePlanning.Replace(
            "      - name: check\n",
            "      - name: reviewer\n        type: create-agent\n        agent: reviewer\n      - name: check\n",
            StringComparison.Ordinal));
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = FailingItsWorkOnce();

        using (records)
        {
            var coordinator = Begun(definition, records, harness, layout, runner);
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
            var asked = coordinator.OpenQuestions.Single();
            Assert.Equal(("openAgents", "mend"), (asked.Kind, asked.AskedBy(coordinator)));
            var before = runner.Started.Count;

            Assert.Equal(FlowHandedOver.Taken, coordinator.AmendmentHandedOver("in fact, build only the parser", "amend-orchestrator-request", out _));
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);

            var update = UpdatesOf(harness, layout).Updates.Single();
            Assert.Equal((FlowUpdateStates.UnderWay, "planning.planupdate"), (update.State, update.Step));
            Assert.Equal("u1", harness.OrchestrationStore.ReadSpeltFlow(layout)!.Hold?.Update);
            Assert.Equal(before, runner.Started.Count);
            Assert.Equal([asked.Id], coordinator.OpenQuestions.Select(question => question.Id));

            if (first == "yes")
            {
                Assert.True(coordinator.TryAnswer(asked.Id, "yes", null, out _));
                Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
                var again = coordinator.OpenQuestions.Single();
                Assert.Equal(("openAgents", "mend"), (again.Kind, again.AskedBy(coordinator)));
                Assert.NotEqual(asked.Id, again.Id);
                Assert.Equal(before, runner.Started.Count);
                Assert.Equal("u1", harness.OrchestrationStore.ReadSpeltFlow(layout)!.Hold?.Update);
                asked = again;
            }

            Assert.True(coordinator.TryAnswer(asked.Id, "no", null, out _));
            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
            Assert.Equal(["planning.planupdate", "planning.check+2", "later"], runner.Started.Skip(before));
            Assert.Equal(FlowUpdateStates.Done, StateOfTheUpdate(harness, layout));
        }

        Assert.Contains(
            "a redirect still asking of agents it would leave open takes nothing out until it is answered",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A redirect that resets the whole planning, decided outside it while an update is planned there, is made once nothing
    /// it resets runs: the hold lets go of the visit it resets - what that visit planned is planned again - and the update is
    /// planned in the visit it makes, its check run there too, whatever of both had run in the visit left. Red where the hold
    /// stands: the redirect is passed over while it does, and it stands for a check that redirect keeps from being drawn.
    /// </summary>
    /// <param name="atWork">The step at work as the redirect is decided: the one that plans the update, or the check its then names.</param>
    /// <param name="visit">That step's visit.</param>
    [Theory]
    [InlineData("planupdate", "planning.planupdate")]
    [InlineData("check", "planning.check+2")]
    public async Task ARedirectThatResetsThePlanning_DecidedWhileAnUpdateIsPlanned_IsMade_AndTheUpdatePlannedAnew(string atWork, string visit)
    {
        using var temp = new TempDirectory();
        var definition = Parse(SentBackToThePlanning);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = FailingItsWorkOnce();
        var mend = runner.Hold("mend");

        using (records)
        {
            var coordinator = Begun(definition, records, harness, layout, runner);
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("mend");
            var held = runner.Hold(atWork);

            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("in fact, build only the parser")));
            await runner.StartedAsync(visit);
            Assert.Equal("u1", harness.OrchestrationStore.ReadSpeltFlow(layout)!.Hold?.Update);

            // The handler ends, and sends the run back to the planning while the update is planned in it.
            mend.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            await TestWaits.UntilAsync(() => harness.OrchestrationStore.ReadSpeltFlow(layout) is { Hold: null }, Token);
            held.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));

            PlannedInTheVisitTheRedirectMade(await coordinator.Ends(session), runner, UpdatesOf(harness, layout).Updates.Single(), "planning.planupdate");
        }

        Assert.Contains(
            "a redirect the run owes is to take that visit out",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A safe pause finds an update under way as it finds any other work: the planning step in flight hands off, the
    /// hold and what the update owes are in <c>flow.json</c>, and the resume goes on with the update first - the
    /// handed-off step asked again with its handoff, the plan standing and the run going on from there.
    /// </summary>
    [Fact]
    public async Task ASafePauseFindsAnUpdateUnderWay_AndTheResumeGoesOnWithItFirst()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Lean);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner();
        var planning = runner.Hold("planupdate");

        // A clock whose timers fire only when the test moves it: the planning step's handoff turn passes its bound when
        // the test says, at once, never after the real seconds it names.
        var clock = new TimerClock();

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.EndsAsync(Token);
            coordinator.Takes(coordinator.OpenQuestions.Single().Id, "go", null);

            _ = await coordinator.EndsAsync(Token);
            var gate = coordinator.OpenQuestions.Single().Id;
            Assert.Equal(FlowHandedOver.Taken, coordinator.AmendmentHandedOver("in fact, build only the parser", "amend-orchestrator-request", out _));
            coordinator.Takes(gate, "go", null);

            // The session starts the planning step - held open by the test - and a pause is asked of the engine.
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("planning.planupdate");
            var armed = clock.Waiting;
            coordinator.RequestPause("command");

            // The held planner answers no turn: once the turn's bound is armed, the clock is moved past it - the 180 s a
            // step that declares no handoffSeconds is given - and the attempt is ended, handed off.
            await clock.WaitingAsync(armed + 1).WaitAsync(Bound, Token);
            clock.Advance(TimeSpan.FromSeconds(180));
            var paused = await coordinator.Ends(session);

            Assert.Equal(FlowRunStatus.Paused, paused.Status);
            Assert.Equal(FlowUpdateStates.UnderWay, harness.OrchestrationStore.ReadSpeltUpdates(layout)!.Updates.Single().State);
            Assert.NotNull(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Hold);
        }

        planning.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var resumed = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: again, resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!), updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            var end = await resumed.EndsAsync(Token);

            Assert.Equal(FlowRunStatus.Done, end.Status);

            var update = harness.OrchestrationStore.ReadSpeltUpdates(layout)!.Updates.Single();
            Assert.Equal(("u1", FlowUpdateStates.Done), (update.Id, update.State));

            // The handed-off planning step was asked again - the same visit, a new attempt - and its update went on
            // to stand.
            Assert.Equal(2, runner.Started.Count(started => started == "planning.planupdate"));
            Assert.Contains(runner.Started, started => started == "later");
            Assert.Null(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Hold);
        }
    }

    /// <summary>
    /// An updated plan stands only once what its <c>then</c> set going has ended: a step of it a pause stopped - here
    /// <c>pause --all</c> stopping the machine step the then reset - is left of the run, to run again at the resume
    /// (<see cref="FlowInstance.IsLeft"/>), so the update stays under way and nothing of it is placed while that step has
    /// not ended, where the plan stood over it at once; and the resume runs the step again, and the plan stands once it ends.
    /// </summary>
    [Fact]
    public async Task APlanStandsOnlyOnceWhatItsThenSetGoingHasEnded_NeverOverAStepAPauseStopped()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Lean);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner();
        StepStarts.Gate<FlowStepResult> checking;

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.EndsAsync(Token);
            coordinator.Takes(coordinator.OpenQuestions.Single().Id, "go", null);

            _ = await coordinator.EndsAsync(Token);
            var gate = coordinator.OpenQuestions.Single().Id;
            Assert.Equal(FlowHandedOver.Taken, coordinator.AmendmentHandedOver("in fact, build only the parser", "amend-orchestrator-request", out _));
            coordinator.Takes(gate, "go", null);

            // The check the then resets is held open by the test from here on, and a pause that stops the machine steps
            // too is asked once its new visit runs.
            checking = runner.Hold("check");
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("planning.check+2");
            coordinator.RequestPause("command", all: true);

            var paused = await coordinator.Ends(session);

            Assert.Equal(FlowRunStatus.Paused, paused.Status);
            Assert.Equal(FlowInstanceState.Stopped, coordinator.Instances["planning.check+2"].State);
            Assert.Equal(FlowUpdateStates.UnderWay, harness.OrchestrationStore.ReadSpeltUpdates(layout)!.Updates.Single().State);
            Assert.NotNull(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Hold);
        }

        checking.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var resumed = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: again, resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!), updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            var end = await resumed.EndsAsync(Token);

            Assert.Equal(FlowRunStatus.Done, end.Status);
            var update = harness.OrchestrationStore.ReadSpeltUpdates(layout)!.Updates.Single();
            Assert.Equal(("u1", FlowUpdateStates.Done), (update.Id, update.State));

            // The stopped check ran again - the same visit, a new attempt - and only then did the plan stand.
            Assert.Equal(2, runner.Started.Count(started => started == "planning.check+2"));
            Assert.Null(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Hold);
        }
    }

    /// <summary>
    /// An engine made for a run that begins stands paused, never done, before its first session and as that session's
    /// start is shown - what its top declares and has not drawn yet is left of the run - so an amendment weighed then is
    /// taken, never refused as given to a run that is done and has nothing to go back to.
    /// </summary>
    [Fact]
    public async Task AnEngineForARunThatBegins_StandsPausedBeforeAndAsItsFirstSessionBegins_AndTakesAnAmendmentThen()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Lean);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        FlowCoordinator? coordinator = null;
        var shownAsTheSessionBegins = new List<FlowRunStatus>();
        var driven = false;

        using (records)
        {
            // Read as the session's first write is made, before that write is shown: what the session's start is shown.
            var looked = new Looked(records, () =>
            {
                if (driven && shownAsTheSessionBegins.Count == 0)
                {
                    shownAsTheSessionBegins.Add(coordinator!.Status);
                }
            });
            coordinator = TestAdvice.Coordinator(definition, new FakeRunner(), new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: looked, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            Assert.Equal(FlowRunStatus.Paused, coordinator.Status);
            Assert.Equal(FlowHandedOver.Taken, coordinator.AmendmentHandedOver("in fact, build only the parser", "amend-orchestrator-request", out var problem));
            Assert.Null(problem);

            driven = true;
            var end = await coordinator.EndsAsync(Token);

            Assert.Equal(FlowRunStatus.Paused, end.Status);
            Assert.Equal([FlowRunStatus.Paused], shownAsTheSessionBegins);
        }

        // Taken before the plan's scope began, the amendment is done at once: every step that starts reads it.
        var update = harness.OrchestrationStore.ReadSpeltUpdates(layout)!.Updates.Single();
        Assert.Equal(("u1", FlowUpdateStates.DoneAtOnce), (update.Id, update.State));
    }

    /// <summary>The run's records, each write passed on after a look the test takes at the engine as it is made.</summary>
    private sealed class Looked(IFlowRecords inner, Action looking) : RecordsOver(inner)
    {
        /// <inheritdoc/>
        public override void Write(FlowChangeKind kind, FlowSnapshot snapshot, string? instance = null, string? from = null, string? to = null, int? attempt = null, string? detail = null)
        {
            looking();
            base.Write(kind, snapshot, instance, from, to, attempt, detail);
        }
    }
}
