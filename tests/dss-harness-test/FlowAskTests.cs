using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// The asking of a reason step that may ask, and the endings that pause the run safely: the step waits on its agent's
/// questions and goes on with the answer in the same attempt, what its agents assumed is kept, and every account at a
/// limit or a provider's service failing resumes that very step - all over fake step runners, in memory.
/// </summary>
public sealed class FlowAskTests
{
    /// <summary>Parses a definition, refusing a file that does not read: these tests run one that does.</summary>
    private static WorkflowDefinition Parse(string text)
        => WorkflowFileParser.Parse("workflows/flow/flow.yml", text);

    /// <summary>A step's output, read from JSON text.</summary>
    private static JsonNode? Output(string json)
        => JsonNode.Parse(json);

    /// <summary>The question an agent asked, in the envelope's own shape.</summary>
    private static AgentQuestion Asked(string what, string recommended)
        => new(what, "two ways stand", "the map", "the route", ["left", "right"], recommended, "it is shorter");

    /// <summary>A runner that answers each step as its test scripted it.</summary>
    private sealed class FakeRunner : IFlowStepRunner, IHoldsStepStarts
    {
        private readonly Dictionary<string, Func<FlowStepRun, CancellationToken, Task<FlowStepResult>>> _scripts = new(StringComparer.Ordinal);

        /// <summary>Every run asked, whole.</summary>
        public List<FlowStepRun> Runs { get; } = [];

        /// <summary>Answers <paramref name="step"/> by its script, which sees the whole run.</summary>
        public FakeRunner On(string step, Func<FlowStepRun, FlowStepResult> script)
        {
            _scripts[step] = (run, _) => Task.FromResult(script(run));
            return this;
        }

        /// <summary>Answers <paramref name="step"/> with one result, every time it is asked.</summary>
        public FakeRunner On(string step, FlowStepResult result)
            => On(step, _ => result);

        /// <summary>Holds <paramref name="step"/> until <paramref name="gate"/> answers, or a stop ends it.</summary>
        public FakeRunner Holds(string step, StepStarts.Gate<FlowStepResult> gate)
        {
            _scripts[step] = (_, token) => gate.Hand(token);
            return this;
        }

        /// <inheritdoc/>
        public StepStarts Starts { get; } = new();

        /// <inheritdoc/>
        public Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
        {
            lock (Runs)
            {
                Runs.Add(run);
            }

            var script = _scripts.GetValueOrDefault(run.Step.Name, (_, _) => Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success)));

            Starts.Made(DssHarness.Core.Work.Uncounted(() => run.Spelling));

            return script(run, cancellationToken);
        }

        /// <inheritdoc/>
        public Task<string?> HandoffAsync(FlowStepRun run, CancellationToken cancellationToken)
            => Task.FromResult<string?>(null);
    }

    /// <summary>The runners a workflow names, as a test answers them.</summary>
    private sealed class RunnerFacts : IFlowRunnerFacts
    {
        /// <inheritdoc/>
        public bool WritesTree(string runner) => false;
    }

    /// <summary>
    /// A reason step that may ask is paused on its agent's questions, whatever else depends on it waiting alone: the
    /// question shows each of them with the answer its agent recommends, and the answer a person gives - a text, read
    /// by the agent as a person wrote it - goes on in the same attempt.
    /// </summary>
    [Fact]
    public async Task AStepThatMayAsk_WaitsOnItsAgentsQuestions_AndGoesOnWithTheAnswerInTheSameAttempt()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: think
                type: reason
                ask: true
                prompt: work.md
                outputs: work.json
              - name: after
                type: orient
                dependsOn: [think]
            """);
        var runner = new FakeRunner().On("think", run => run.Answers.Count == 0
            ? FlowStepResult.Asking(new FlowQuestion("q0", "ask", "think", "the agent asked", ["decide", "abort"])
            {
                AgentQuestions = [Asked("which way?", "left")],
            })
            : FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"plan": "left"}""")));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        var open = coordinator.OpenQuestions.Single();

        Assert.Equal("ask", open.Kind);
        Assert.Equal(["decide", "abort"], open.Options);
        Assert.Equal("which way?", open.AgentQuestions.Single().Question);
        Assert.Equal("agent", open.Recommendation.By);
        Assert.Equal(FlowInstanceState.Paused, coordinator.Instances["think"].State);

        Assert.True(coordinator.TryAnswer(open.Id, "idea", "take the left way", out var problem));

        Assert.Null(problem);

        end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        var think = coordinator.Instances["think"];

        Assert.Equal(FlowInstanceState.Done, think.State);
        Assert.Equal(1, think.Attempt);
        var answers = runner.Runs.Where(run => run.Step.Name == "think").Skip(1).Single().Answers;

        Assert.Equal("answer", answers.Single().Answer);
        Assert.Equal("take the left way", answers.Single().Text);
        Assert.Equal("ask", answers.Single().Kind);
    }

    /// <summary>
    /// <c>decide</c> leaves the questions to the agent: it goes on in the same attempt as an answer does, told to take
    /// what it recommended and to record each under its assumptions.
    /// </summary>
    [Fact]
    public async Task DecideLeavesTheQuestionsToTheAgent_GoingOnInTheSameAttempt()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: think
                type: reason
                ask: true
                prompt: work.md
                outputs: work.json
            """);
        var runner = new FakeRunner().On("think", run => run.Answers.Count == 0
            ? FlowStepResult.Asking(new FlowQuestion("q0", "ask", "think", "the agent asked", ["decide", "abort"])
            {
                AgentQuestions = [Asked("which way?", "left")],
            })
            : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);
        var open = coordinator.OpenQuestions.Single();

        Assert.True(coordinator.TryAnswer(open.Id, "decide", null, out _));

        end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(1, coordinator.Instances["think"].Attempt);
        Assert.Equal("decide", runner.Runs.Where(run => run.Step.Name == "think").Skip(1).Single().Answers.Single().Answer);
    }

    /// <summary>
    /// What a step's agent assumed is kept whatever the attempt ended by, read as the step's own fact and written into
    /// the run's text of everything its agents assumed without asking.
    /// </summary>
    [Fact]
    public async Task WhatTheAgentsAssumed_IsKeptAndReadAsTheStepsFactAndTheRunsOwn()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
              - name: told
                type: pause
                dependsOn: [think]
                question: '{run.assumptions} and {think.assumptions}'
                options: [go]
            """);
        var runner = new FakeRunner().On(
            "think",
            FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"plan": "short"}""")) with
            {
                Assumptions = [new AgentAssumption("the framework", "the newest", "the plan names none")],
            });
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Single(coordinator.Instances["think"].Assumptions);

        var open = coordinator.OpenQuestions.Single();

        Assert.Equal(
            """'think' assumed about the framework: the newest (the plan names none) and [{"about":"the framework","assumed":"the newest","why":"the plan names none"}]""",
            open.Problem);
    }

    /// <summary>
    /// A value of the run that a template reads twice is made once for that template's fill: a pause step's question naming
    /// <c>{run.assumptions}</c> twice costs what naming it once does, beside the text it fills, after ten times the steps
    /// that assumed as after them. Counted, never by a clock (<see cref="DssHarness.Core.Work"/>). Red where each name of
    /// the template makes its value again.
    /// </summary>
    [Fact]
    public async Task AValueOfTheRunATemplateNamesTwice_IsMadeOnceForItsFill()
    {
        Assert.Equal(await Cost(10, twice: true) - await Cost(10, twice: false), await Cost(100, twice: true) - await Cost(100, twice: false));

        // What a run costs whose chain of steps each assumed one thing, to the question that reads what they assumed.
        static async Task<long> Cost(int steps, bool twice)
        {
            var flow = new System.Text.StringBuilder("name: flow\nsteps:\n");
            var runner = new FakeRunner();

            for (var at = 0; at < steps; at++)
            {
                _ = flow.Append($"  - name: think-{at}\n    type: reason\n    prompt: work.md\n    outputs: work.json\n{(at == 0 ? string.Empty : $"    dependsOn: [think-{at - 1}]\n")}");
                _ = runner.On($"think-{at}", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"plan": "short"}""")) with
                {
                    Assumptions = [new AgentAssumption("the framework", "the newest", "the plan names none")],
                });
            }

            _ = flow.Append($"  - name: told\n    type: pause\n    dependsOn: [think-{steps - 1}]\n    question: '{(twice ? "{run.assumptions} and {run.assumptions}" : "{run.assumptions}")}'\n    options: [go]\n");

            var coordinator = TestAdvice.Coordinator(Parse(flow.ToString()), runner, new RunnerFacts(), new JumpingClock());
            FlowSessionEnd? end = null;
            var cost = await DssHarness.Core.Work.CountedAsync(async () => end = await coordinator.EndsAsync(TestContext.Current.CancellationToken), operations: true);

            Assert.Equal(FlowRunStatus.Paused, end?.Status);
            return cost;
        }
    }

    /// <summary>
    /// Every account a reason step could use at its limit pauses the run safely, and the resume runs that very step:
    /// never a failure, never a question, the step stopped where it stands and begun again as a new attempt.
    /// </summary>
    [Fact]
    public async Task EveryAccountAtItsLimit_PausesTheRunSafely_AndTheResumeRunsThatVeryStep()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
              - name: after
                type: orient
                dependsOn: [think]
            """);
        var runner = new FakeRunner();
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        runner.On("think", FlowStepResult.SafelyPausing("still limited after 4 tries: every account is at its limit"));

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);
        var think = coordinator.Instances["think"];

        // The run is paused by the cause the step's limits are, the step stopped incomplete with why, and the engine's
        // handoff written for its next attempt, saying what the attempt met.
        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Equal("limits", end.Pause!.Cause);
        Assert.Empty(coordinator.OpenQuestions);
        Assert.Equal(
            (FlowInstanceState.Stopped, HarnessExit.Incomplete, "still limited after 4 tries: every account is at its limit"),
            (think.State, think.Exit, think.Error));
        Assert.Equal(
            new FlowHandoff("Written by the engine: still limited after 4 tries: every account is at its limit.", "engine", "still limited after 4 tries: every account is at its limit"),
            think.Handoff);

        // The resume runs that very step: a new attempt of the same visit, given the handoff, which this time finishes.
        runner.On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"plan": "short"}""")));

        end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["think"].State);
        Assert.Equal(2, coordinator.Instances["think"].Attempt);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["after"].State);
        Assert.Equal("Written by the engine: still limited after 4 tries: every account is at its limit.", runner.Runs.Last(run => run.Step.Name == "think").Handoff);
    }

    /// <summary>
    /// A step at its limits asks for the pause while a person's own ask waits for the loop to take it: the two are one
    /// pause - the cause the first asker's, the machine steps stopped because the person said all - and neither is lost.
    /// </summary>
    [Fact]
    public async Task AStepsLimitsBesideAPersonsPauseAll_AreOnePause_TheFirstCauseAndAllKept()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
              - name: gate
                type: build
            """);
        var runner = new FakeRunner();
        var gate = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner
            .Holds("gate", gate)
            .On("think", FlowStepResult.SafelyPausing("every account is at its limit"));
        FlowCoordinator? coordinator = null;

        // The person's pause --all is asked on the run's own thread the moment the step's handoff is recorded - before
        // the step asks for its own pause, and before the loop can take the person's.
        var records = new HandoffWatch(() => coordinator!.RequestPause("command", all: true));
        coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: records);

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);
        gate.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Equal(("command", true), (end.Pause!.Cause, end.Pause.All));
        Assert.Equal(FlowInstanceState.Stopped, coordinator.Instances["gate"].State);
    }

    /// <summary>A run's records that keep nothing, and do one thing the first time a handoff is recorded, on the run's own thread.</summary>
    private sealed class HandoffWatch(Action atTheFirstHandoff) : IFlowRecords
    {
        private bool _done;

        public void Write(FlowChangeKind kind, FlowSnapshot snapshot, string? instance = null, string? from = null, string? to = null, int? attempt = null, string? detail = null)
        {
            if (kind == FlowChangeKind.Handoff && !_done)
            {
                _done = true;
                atTheFirstHandoff();
            }
        }

        /// <inheritdoc/>
        public bool Owes(string instance) => false;

        public void Question(IReadOnlyList<FlowQuestionEntry> questions, IReadOnlyList<FlowRefusedAnswer>? refused)
        {
        }

        public void Updates(FlowUpdatesFile updates)
        {
        }

        public void AffectedTests(FlowInstanceTree ids, IReadOnlyList<FlowAffectedTests> entries, bool beganSchema1, IReadOnlyList<string> unknownsSaid)
        {
        }
    }

    /// <summary>
    /// A provider's service failing past the client's own tries pauses the run the same way every account at its limit
    /// does: the step runs again at the resume, for every model it could move to is reached through the same service.
    /// </summary>
    [Fact]
    public async Task AProvidersServiceFailing_PausesTheRunTheSameWay()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        var runner = new FakeRunner();
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        runner.On("think", FlowStepResult.SafelyPausing("the provider's service failed past its 4 tries: unreachable"));

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Empty(coordinator.OpenQuestions);
        Assert.Equal(FlowInstanceState.Stopped, coordinator.Instances["think"].State);

        runner.On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success));

        end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);
    }
}
