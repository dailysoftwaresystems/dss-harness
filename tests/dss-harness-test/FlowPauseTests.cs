using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// The safe pause, the hard stop and the budget, over fake agents and fake builds: handoffs first, builds left
/// running, the pause complete at the last handoff, what <c>--all</c> stops, and the run's budget pausing before it
/// is spent.
/// </summary>
public sealed class FlowPauseTests
{
    /// <summary>Parses a definition, refusing a file that does not read: these tests run one that does.</summary>
    private static WorkflowDefinition Parse(string text)
        => WorkflowFileParser.Parse("workflows/flow/flow.yml", text);

    /// <summary>A step's output, read from JSON text.</summary>
    private static JsonNode? Output(string json)
        => JsonNode.Parse(json);

    /// <summary>A runner that answers each step as its test scripted it, holding open the steps the test wants to time.</summary>
    private sealed class FakeRunner : IFlowStepRunner, IHoldsStepStarts
    {
        private readonly Dictionary<string, Func<FlowStepRun, FlowStepResult>> _scripts = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Func<FlowStepRun, CancellationToken, Task<string?>>> _handoffs = new(StringComparer.Ordinal);
        private readonly Dictionary<string, StepStarts.Gate<FlowStepResult>> _gates = new(StringComparer.Ordinal);
        private readonly StepStarts _starts = new();

        /// <summary>Every instance asked, in the order the coordinator started it.</summary>
        public List<string> Started { get; } = [];

        /// <summary>Every run asked, in the order the coordinator started it: what each attempt was given.</summary>
        public List<FlowStepRun> Runs { get; } = [];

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

        /// <summary>Answers <paramref name="step"/> by its script, which sees the whole run and may report usage.</summary>
        public FakeRunner On(string step, Func<FlowStepRun, FlowStepResult> script)
        {
            _scripts[step] = script;
            return this;
        }

        /// <summary>
        /// Answers <paramref name="step"/> by its script, which sees the whole run and may report usage - or, where the script
        /// answers none, leaves it at work until its handoff is asked or a stop ends it, as an agent that has reported a turn
        /// and takes another is.
        /// </summary>
        public FakeRunner Works(string step, Func<FlowStepRun, FlowStepResult?> script)
        {
            _works[step] = script;
            _ = Hold(step);
            return this;
        }

        private readonly Dictionary<string, Func<FlowStepRun, FlowStepResult?>> _works = new(StringComparer.Ordinal);

        /// <summary>Ends <paramref name="step"/>'s attempt with <paramref name="made"/> once its handoff turn is asked, as a client that ends the attempt with what it made would.</summary>
        public FakeRunner EndsItsHandoffWith(string step, FlowStepResult made)
        {
            _handedOff[step] = made;
            return this;
        }

        private readonly Dictionary<string, FlowStepResult> _handedOff = new(StringComparer.Ordinal);

        /// <summary>Answers <paramref name="step"/>'s handoff turn with one account, as its record holds it once the turn has ended the attempt.</summary>
        public FakeRunner HandsOff(string step, string? account)
        {
            _handoffs[step] = (_, _) => Task.FromResult(account);
            return this;
        }

        /// <summary>Fails <paramref name="step"/>'s handoff turn with <paramref name="message"/>, as a client that ended would.</summary>
        public FakeRunner HandoffFails(string step, string message)
        {
            _handoffs[step] = (_, _) => Task.FromException<string?>(new InvalidOperationException(message));
            return this;
        }

        /// <summary>
        /// Ends the read of <paramref name="step"/>'s handoff turn with its stop, which left <paramref name="left"/> - as a
        /// read whose stop could not take back what it made would.
        /// </summary>
        public FakeRunner HandoffStopLeaves(string step, string left)
        {
            _handoffs[step] = (_, token) => Task.FromException<string?>(new StoppedLeavingException(left, token));
            return this;
        }

        /// <summary>Raises <paramref name="untold"/> from <paramref name="step"/>'s handoff turn, as a read of its record that met a place it could not see past would.</summary>
        public FakeRunner HandoffMeets(string step, UntoldPathException untold)
        {
            _handoffs[step] = (_, _) => Task.FromException<string?>(untold);
            return this;
        }

        /// <summary>
        /// Holds <paramref name="step"/>'s handoff turn open - its agent asked, and answering nothing - until a stop or
        /// its bound ends the attempt; answers the signal that the turn has begun.
        /// </summary>
        public Task HandoffHeld(string step)
        {
            var begun = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _heldTurns[step] = begun;
            _handoffs[step] = (_, _) => Task.FromResult<string?>(null);
            return begun.Task;
        }

        private readonly Dictionary<string, TaskCompletionSource> _heldTurns = new(StringComparer.Ordinal);

        /// <summary>
        /// Holds <paramref name="step"/> open until the test completes it, or - where it hears the stop - a stop cancels
        /// it; one that does not hear it runs on until the test ends it, as a build that ignores its token would; and one
        /// that answers it ends failed, incomplete, in words of its own: <c>stopped</c>.
        /// </summary>
        public HeldStep Hold(string step, bool hearsTheStop = true, bool answersTheStop = false)
        {
            var gate = new StepStarts.Gate<FlowStepResult>(_starts);
            _gates[step] = gate;

            if (!hearsTheStop)
            {
                _deaf.Add(step);
            }

            if (answersTheStop)
            {
                _answering.Add(step);
            }

            return new HeldStep(gate);
        }

        private readonly HashSet<string> _deaf = new(StringComparer.Ordinal);

        private readonly HashSet<string> _answering = new(StringComparer.Ordinal);

        /// <inheritdoc/>
        /// <inheritdoc/>
        public Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
        {
            Started.Add(run.Spelling);

            lock (Runs)
            {
                Runs.Add(run);
            }

            var script = _scripts.GetValueOrDefault(run.Step.Name);
            var works = _works.GetValueOrDefault(run.Step.Name);
            var gate = _gates.GetValueOrDefault(run.Step.Name);
            var deaf = _deaf.Contains(run.Step.Name);
            var answering = _answering.Contains(run.Step.Name);
            var turning = _heldTurns.GetValueOrDefault(run.Step.Name);

            _starts.Made(run.Spelling);

            if (script is not null)
            {
                return Task.FromResult(script(run));
            }

            if (works?.Invoke(run) is { } answered)
            {
                return Task.FromResult(answered);
            }

            if (gate is null)
            {
                return Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            }

            if (deaf)
            {
                return gate.Hand();
            }

            // The stop ends the step's task in the stop's own thread, before anything else the runner does: registered
            // where the run begins, with no await before it, so no load on the machine leaves it to be attached late.
            // An engine whose clock makes its drain pass at once then still finds the runner ended.
            var ended = new TaskCompletionSource<FlowStepResult>();
            _ = cancellationToken.Register(() => ended.TrySetResult(FlowStepResult.Ended(passed: false, HarnessExit.Incomplete, "stopped")), useSynchronizationContext: false);

            if (answering || turning is not null)
            {
                // Held on the test's hand until it opens or the stop ends the step: no longer held once the stop has. What the
                // hand opens with reaches the step; the stop ends it "stopped", by the registration above.
                _ = gate.Hand(cancellationToken).ContinueWith(done => ended.TrySetFromTask(done), cancellationToken, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            }

            if (turning is not null)
            {
                // The turn stays open until the run is stopped or the test ends it; the held turn is said to begin once
                // the engine has asked for the handoff, as a client that took the question would say it.
                _ = run.Telling?.Handoff.WhenAsked.ContinueWith(_ => turning.TrySetResult(), cancellationToken, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                return ended.Task;
            }

            return answering ? ended.Task : AnswersAsync(run, gate, cancellationToken);
        }

        /// <summary>
        /// A step that hears the run answers the handoff the engine asks for, as a client does: the turn is answered and
        /// the attempt ends, unless the test ends the step first or a stop ends the run.
        /// </summary>
        private Task<FlowStepResult> AnswersAsync(FlowStepRun run, StepStarts.Gate<FlowStepResult> gate, CancellationToken cancellationToken)
            => gate.HandAsync(
                run.Telling?.Handoff,
                _ => _handedOff.TryGetValue(run.Step.Name, out var made) ? made : FlowStepResult.Ended(passed: false, HarnessExit.Incomplete, "handed off") with { AnswersTheStop = true },
                cancellationToken);

        /// <summary>Every handoff turn asked, with what it was asked with.</summary>
        public List<FlowStepRun> HandoffRuns { get; } = [];

        /// <inheritdoc/>
        public Task<string?> HandoffAsync(FlowStepRun run, CancellationToken cancellationToken)
        {
            lock (HandoffRuns)
            {
                HandoffRuns.Add(run);
            }

            return _handoffs.TryGetValue(run.Step.Name, out var account)
                ? account(run, cancellationToken)
                : Task.FromResult<string?>(null);
        }
    }

    /// <summary>A held step's completion, in the test's hand.</summary>
    private sealed class HeldStep(StepStarts.Gate<FlowStepResult> gate)
    {
        /// <summary>Ends the step as asked.</summary>
        public void Done(JsonNode? output = null)
            => _ = gate.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: output));

        /// <summary>Ends the step failed, with its code.</summary>
        public void Fail(int exit, string? error = null)
            => _ = gate.TrySetResult(FlowStepResult.Ended(passed: false, exit, error));
    }

    /// <summary>The runners a workflow names, as a test answers them.</summary>
    private sealed class RunnerFacts : IFlowRunnerFacts
    {
        /// <inheritdoc/>
        public bool WritesTree(string runner) => false;
    }

    /// <summary>
    /// A run's records that keep nothing - or what <paramref name="inner"/> keeps, written first - but signal each change
    /// as the coordinator writes it - the run's own signal, on its own thread - and, where the test asks, what each
    /// change says.
    /// </summary>
    private sealed class RecordsWatch(Action<FlowChangeKind, FlowSnapshot, string?, string?> written, Action<FlowChangeKind, string?>? said = null, IFlowRecords? inner = null) : RecordsOver(inner)
    {
        /// <inheritdoc/>
        public override void Write(FlowChangeKind kind, FlowSnapshot snapshot, string? instance = null, string? from = null, string? to = null, int? attempt = null, string? detail = null)
        {
            base.Write(kind, snapshot, instance, from, to, attempt, detail);
            written(kind, snapshot.Said(), snapshot.Said(instance), to);
            said?.Invoke(kind, detail);
        }
    }

    /// <summary>The run's records, kept on disk in <paramref name="directory"/> as a session keeps them, on <paramref name="clock"/>.</summary>
    private static (HarnessFactory Harness, OrchestratorLayout Layout, FlowRunRecords Records) Kept(string directory, WorkflowDefinition definition, TimeProvider clock)
    {
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(directory, directory), "r1");

        return (harness, layout, new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition), clock));
    }

    /// <summary>A safe pause writes every reason step in flight a handoff, leaves the machine steps to finish and be recorded, and starts nothing more.</summary>
    [Fact]
    public async Task ASafePause_HandsOffFirst_LeavesBuildsRunning_StartsNothingMore()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: gate
                type: build
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
              - name: after
                type: orient
                dependsOn: [think, gate]
            """);
        var runner = new FakeRunner()
            .HandsOff("think", "what I did, what is left, what I was in the middle of")
            .On("after", FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var thinking = runner.Hold("think");
        var gate = runner.Hold("gate");
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var session = coordinator.RunAsync(TestContext.Current.CancellationToken);
        await runner.StartedAsync("think");
        await runner.StartedAsync("gate");
        coordinator.RequestPause("interrupt");
        gate.Done();

        var end = await coordinator.Ends(session);

        // The reason step handed off and is stopped; the build was left to finish and is recorded; nothing more
        // started - 'after' waits for the resume, and the session says what the pause did.
        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Equal(FlowRunStatus.Paused, coordinator.Status);
        var think = coordinator.Instances["think"];
        Assert.Equal(FlowInstanceState.Stopped, think.State);
        Assert.Equal("agent", think.Handoff!.By);
        Assert.Equal("what I did, what is left, what I was in the middle of", think.Handoff.Text);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["gate"].State);

        Assert.Equal(["think"], end.Pause!.Handoffs.Select(coordinator.Said));
        Assert.Equal("interrupt", end.Pause.Cause);
        Assert.Equal("paused; 1 handoff written", end.Summary);

        // The resume goes on: the stopped step runs again, and what waited runs.
        thinking.Done(output: Output("""{"plan": "done"}"""));

        end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(2, runner.Started.Count(started => started == "think"));
        Assert.Contains("after", runner.Started);
    }

    /// <summary>
    /// A safe pause asks no handoff of a reason step whose runner has answered, the loop not having read the answer yet: the
    /// answer is read and ends the step as a machine step's ends one - done here, its output kept - and the pause writes no
    /// handoff for it, nor starts what waits on it. The runner asks for the pause as it answers, on the loop's own thread, so
    /// the wake that asks it stands in the loop's channel ahead of the answer, and the loop takes the pause before it reads
    /// the answer. Red where the pause asks the step for its handoff turn and stops it, its answer then dropped.
    /// </summary>
    [Fact]
    public async Task AReasonStepWhoseAnswerTheLoopHasNotReadYet_IsAskedForNoHandoffByASafePause_AndEndsByItsAnswer()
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
        FlowCoordinator? coordinator = null;
        var runner = new FakeRunner()
            .HandsOff("think", "what I did, what is left, what I was in the middle of")
            .On("think", _ =>
            {
                coordinator!.RequestPause("command");
                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"plan": "done"}"""));
            });
        coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);
        var think = coordinator.Instances["think"];

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Equal<(FlowInstanceState, string?, string?)>((FlowInstanceState.Done, null, """{"plan":"done"}"""), (think.State, think.Handoff?.By, think.Output?.ToJsonString()));
        Assert.Empty(runner.HandoffRuns);
        Assert.Empty(end.Pause!.Handoffs);
        Assert.Equal(["think"], runner.Started);
    }

    /// <summary>
    /// A reason step whose last turn's spend brings the budget's pause, its answer given and not yet handed back, ends by that
    /// answer: the pause, which finds its runner still at work and asks for its handoff, completes and writes none for it, and
    /// the resume runs - and pays for - nothing of it again. The runner answers only once it is asked. Red where the handoff
    /// ends the step whatever its runner answers.
    /// </summary>
    [Fact]
    public async Task AReasonStepThatAnswersItsWorkAsTheBudgetsPauseAsksItsHandoff_EndsByItsAnswer_AndIsNeverPaidTwice()
    {
        FlowSnapshot? last = null;
        var (runner, coordinator) = SpendsToThePause(new RecordsWatch((_, snapshot, _, _) => last = snapshot), FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"plan": "done"}""")));

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);
        var think = coordinator.Instances["think"];

        Assert.Equal((FlowRunStatus.Paused, "budget"), (end.Status, end.Pause!.Cause));
        Assert.NotNull(end.Pause.CompletedAt);
        Assert.Empty(end.Pause.Handoffs);
        Assert.Equal<(FlowInstanceState, string?, string?)>((FlowInstanceState.Done, null, """{"plan":"done"}"""), (think.State, think.Handoff?.By, think.Output?.ToJsonString()));

        Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "yes", out var problem), problem);
        Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(TestContext.Current.CancellationToken)).Status);
        Assert.Equal(["think"], runner.Started);
        Assert.Equal((45.10, 1_000L), (last!.Spent.Usd, last.Spent.Tokens));
    }

    /// <summary>
    /// A reason step whose agent answers the handoff question, and not its work, is handed off, whatever output its runner made
    /// of it: the step is stopped with the agent's account and runs again at the resume. Red where any answer of a runner
    /// that ended in its handoff turn is taken for the step's work.
    /// </summary>
    [Fact]
    public async Task AReasonStepWhoseAgentAnswersTheHandoffAlone_IsHandedOff_AndRunsAgain()
    {
        FlowSnapshot? last = null;
        var (runner, coordinator) = SpendsToThePause(
            new RecordsWatch((_, snapshot, _, _) => last = snapshot),
            FlowStepResult.Ended(passed: false, HarnessExit.Incomplete, "handed off", Output("""{"plan": "half"}""")) with { AnswersTheStop = true });

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);
        var think = coordinator.Instances["think"];

        Assert.Equal((FlowRunStatus.Paused, "budget"), (end.Status, end.Pause!.Cause));
        Assert.NotNull(end.Pause.CompletedAt);
        Assert.Equal([think.Id], end.Pause.Handoffs);
        Assert.Equal((FlowInstanceState.Stopped, new FlowHandoff("what I did", "agent")), (think.State, think.Handoff));
        Assert.Equal((45.10, 1_000L), (last!.Spent.Usd, last.Spent.Tokens));

        _ = runner.On("think", FlowStepResult.Ended(passed: true, HarnessExit.Success));
        Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "yes", out var problem), problem);
        Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(TestContext.Current.CancellationToken)).Status);
        Assert.Equal(["think", "think"], runner.Started);
    }

    /// <summary>A run of one reason step whose turn spends the budget past its reserve, its runner answering <paramref name="made"/> once the pause asks for its handoff.</summary>
    private static (FakeRunner Runner, FlowCoordinator Coordinator) SpendsToThePause(RecordsWatch records, FlowStepResult made)
    {
        var definition = Parse("""
            name: flow
            budget:
              usd: 50
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        var runner = new FakeRunner()
            .Works("think", run =>
            {
                run.Events.Used(new FlowTurnSpend(new DssHarness.Core.Agents.AgentUsage(1_000, 0, 0, 0, 0, 0), 45.10));
                return null;
            })
            .HandsOff("think", "what I did")
            .EndsItsHandoffWith("think", made);

        // A clock that passes no bound of its own: the turn ends only as the step's runner answers it.
        return (runner, TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), records: records));
    }

    /// <summary>
    /// A reason step a safe pause hands off keeps what its attempt made as its runner answers, once the handoff has ended the
    /// attempt: the account its runner gave on the attempt's entry - ended stopped, as the step stands - its first error,
    /// what its agent assumed and the skills it was given, the step stopped by the pause all the same, what the stop of its
    /// turn left said once after that ending, in the step and on its entry. Red where the answer of an attempt a handoff
    /// ended is dropped, and where what its stop left is.
    /// </summary>
    [Fact]
    public async Task AReasonStepASafePauseHandsOff_KeepsWhatItsAttemptMade_AsItsRunnerAnswers()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        var assumed = new AgentAssumption("the base", "it builds", "nothing said otherwise");
        var skill = new AgentSkill("review", ".harness-config/skills", "SKILL.md", "digest", "folder digest", "skills/review");
        var runner = new FakeRunner()
            .HandsOff("think", "what I did")
            .EndsItsHandoffWith("think", FlowStepResult.Ended(passed: false, HarnessExit.Incomplete, "handed off", Output("""{"red":[{"leg":"native","tail":["error CS1002: ; expected"],"digest":null}]}""")) with
            {
                RedDigests = [ResultDigest.Of([new Diagnostic("msbuild", "error", "CS1002", "; expected")], [], [])],
                Attempt = new FlowStepAttempt(1) { Model = "model-one", Turns = 3 },
                Assumptions = [assumed],
                Skills = [skill],
                AnswersTheStop = true,
                StopLeft = "the part-made copy 'copies/one' is still there",
            });
        _ = runner.Hold("think");

        // A clock that passes no bound of its own: the turn ends only as the step's runner answers it.
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock());

        var session = coordinator.RunAsync(TestContext.Current.CancellationToken);
        await runner.StartedAsync("think");
        coordinator.RequestPause("command");
        var end = await coordinator.Ends(session);

        var think = coordinator.Instances["think"];
        var entry = Assert.Single(think.Measure!.Attempts!);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Equal<(FlowInstanceState, string?)>((FlowInstanceState.Stopped, "agent"), (think.State, think.Handoff?.By));
        Assert.Equal(
            (nameof(FlowInstanceState.Stopped), "model-one", (int?)3, "; expected"),
            (entry.Outcome, entry.Model, entry.Turns, entry.FirstError?["message"]?.GetValue<string>()));
        Assert.Equal([assumed], think.Assumptions);
        Assert.Equal([skill], think.Skills);

        const string Left = "the step was handed off. Then, met beside it: the part-made copy 'copies/one' is still there.";
        Assert.Equal<(string?, string?)>((Left, Left), (think.Error, entry.Error));
    }

    /// <summary>
    /// A handoff turn is asked with every fact the attempt it hands off was asked with - where the run works and the agent
    /// the step works in among them, by which a runner finds the conversation it goes on with - and no handoff of its own.
    /// </summary>
    [Fact]
    public async Task AHandoffTurn_IsAskedWithEveryFactItsAttemptWasAskedWith()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: make
                type: create-agent
                agent: worker.md
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                in: make
                dependsOn: [make]
            """);
        var place = new FlowRunPlace("repository", "r1", null, definition);
        var runner = new FakeRunner().HandsOff("think", "what I did");
        _ = runner.Hold("think");
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), place: place);

        var session = coordinator.RunAsync(TestContext.Current.CancellationToken);
        await runner.StartedAsync("think");
        coordinator.RequestPause("command");
        _ = await coordinator.Ends(session);

        var asked = runner.Runs.Single(run => run.Spelling == "think");
        var handedOff = Assert.Single(runner.HandoffRuns);

        Assert.Same(place, handedOff.Place);
        Assert.Equal("a1", handedOff.WorksIn);
        Assert.Equal(
            (asked.Spelling, asked.Attempt, asked.Visit, asked.Place, asked.WorksIn, asked.Made, asked.Target, asked.Issue),
            (handedOff.Spelling, handedOff.Attempt, handedOff.Visit, handedOff.Place, handedOff.WorksIn, handedOff.Made, handedOff.Target, handedOff.Issue));
        Assert.Equal(asked.Read, handedOff.Read);
        Assert.Null(handedOff.Handoff);
    }

    /// <summary>An agent that gives no account still leaves a handoff: the engine writes it, saying that the agent's answer held none.</summary>
    [Fact]
    public async Task AnAgentThatGivesNoAccount_LeavesAHandoffTheEngineWrites()
    {
        var definition = Parse("""
            name: flow
            handoffSeconds: 60
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        var runner = new FakeRunner();
        _ = runner.Hold("think");
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock());

        var session = coordinator.RunAsync(TestContext.Current.CancellationToken);
        await runner.StartedAsync("think");
        coordinator.RequestPause("command");

        var end = await coordinator.Ends(session);

        var think = coordinator.Instances["think"];
        Assert.Equal(FlowInstanceState.Stopped, think.State);
        Assert.Equal("engine", think.Handoff!.By);
        Assert.Equal("Written by the engine: the agent's answer to its handoff turn held no account.", think.Handoff.Text);
        Assert.Equal("the agent's answer to its handoff turn held no account", think.Handoff.Why);
        Assert.Equal(["think"], end.Pause!.Handoffs.Select(coordinator.Said));
    }

    /// <summary>
    /// The handoff the engine writes carries the account of the attempt's stored stream - what the stream shows and no
    /// more - read through the run's own runner, under its first line that says why the engine wrote it.
    /// </summary>
    [Fact]
    public async Task TheHandoffTheEngineWrites_CarriesTheAccountOfTheAttemptsStoredStream()
    {
        var definition = Parse("""
            name: flow
            handoffSeconds: 60
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        var runner = new FakeRunner();
        _ = runner.Hold("think");
        var account = new StreamAccount("- src/one.cs (create_file)");
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), streamAccount: account);

        var session = coordinator.RunAsync(TestContext.Current.CancellationToken);
        await runner.StartedAsync("think");
        coordinator.RequestPause("command");

        _ = await coordinator.Ends(session);

        var think = coordinator.Instances["think"];
        Assert.Equal("engine", think.Handoff!.By);
        Assert.Equal("Written by the engine: the agent's answer to its handoff turn held no account.\n- src/one.cs (create_file)", think.Handoff.Text);
        var asked = Assert.Single(account.Asked);
        Assert.Equal(("think", runner.Runs.Single().Attempt), (asked.Spelling, asked.Attempt));
    }

    /// <summary>
    /// The handoff a limit writes - the engine's, for the agent's run had ended and cannot answer - carries the account
    /// of the attempt's stored stream under its first line, as a pause's does.
    /// </summary>
    [Fact]
    public async Task TheHandoffALimitWrites_CarriesTheAccountOfTheAttemptsStoredStream()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        var account = new StreamAccount("The files the attempt wrote: none.");
        var runner = new FakeRunner().On("think", FlowStepResult.AtLimit("turns"));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), streamAccount: account);

        var session = coordinator.RunAsync(TestContext.Current.CancellationToken);
        var end = await coordinator.Ends(session);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        var think = coordinator.Instances["think"];
        Assert.Equal("Written by the engine: 'think' reached its turns.\nThe files the attempt wrote: none.", think.Handoff!.Text);
        Assert.Single(account.Asked);
    }

    /// <summary>
    /// A handoff turn past its bound whose read the stop ended, leaving something on its way out, is written by the engine
    /// saying the bound, then what the stop left - never dropped with the stop. Red where the handoff's stop answers in its
    /// own words alone (FlowCoordinator.HandoffTurnAsync).
    /// </summary>
    [Fact]
    public async Task AHandoffTurnWhoseReadsStopLeftSomething_IsWrittenSayingWhatItLeft()
    {
        const string Left = "'think.part-1', the temporary copy made for 'think', could not be removed: it is held";
        var definition = Parse("""
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new FakeRunner();
        _ = runner.Hold("think");
        _ = runner.HandoffHeld("think");
        _ = runner.HandoffStopLeaves("think", Left);
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var session = coordinator.RunAsync(cancel);
        await runner.StartedAsync("think");
        coordinator.RequestPause("command");

        var end = await coordinator.Ends(session);
        var think = coordinator.Instances["think"];

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Equal(
            ("engine", $"Written by the engine: the agent's handoff turn passed its 180 s. Then, met beside it: {Left}.", $"the agent's handoff turn passed its 180 s. Then, met beside it: {Left}"),
            (think.Handoff!.By, think.Handoff.Text, think.Handoff.Why));
    }

    /// <summary>An account of a stored stream, as a run's runner answers one for the engine's handoff to carry.</summary>
    private sealed class StreamAccount(string body) : IFlowStreamAccount
    {
        /// <summary>Every run the account was asked of, in order.</summary>
        public List<FlowStepRun> Asked { get; } = [];

        public string? Account(FlowStepRun run)
        {
            Asked.Add(run);
            return body;
        }

        public Task<FlowCutAttempt?> AttemptOf(FlowStepRun run, CancellationToken cancellationToken)
            => Task.FromResult<FlowCutAttempt?>(null);
    }

    /// <summary>A handoff turn that runs past its bound - the workflow's handoffSeconds, or 180 where it says none - is ended there, and the engine writes the handoff, saying the bound it passed.</summary>
    [Theory]
    [InlineData("", 180)]
    [InlineData("handoffSeconds: 60", 60)]
    public async Task AHandoffTurnPastItsBound_IsEndedThere_AndTheEngineWritesTheHandoff(string bound, int seconds)
    {
        var definition = Parse($"""
            name: flow
            {bound}
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new FakeRunner();
        _ = runner.Hold("think");
        _ = runner.HandoffHeld("think");
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var session = coordinator.RunAsync(cancel);
        await runner.StartedAsync("think");
        coordinator.RequestPause("command");

        var end = await coordinator.Ends(session);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        var think = coordinator.Instances["think"];
        Assert.Equal("engine", think.Handoff!.By);
        Assert.Equal($"Written by the engine: the agent's handoff turn passed its {seconds} s.", think.Handoff.Text);
        Assert.Equal($"the agent's handoff turn passed its {seconds} s", think.Handoff.Why);
    }

    /// <summary>A handoff turn whose client fails still leaves a handoff: the engine writes it, saying what the turn failed with - never that a bound passed.</summary>
    [Fact]
    public async Task AHandoffTurnThatFails_LeavesAHandoffSayingWhatItFailedWith()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new FakeRunner().HandoffFails("think", "the client's process ended");
        _ = runner.Hold("think");
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock());

        var session = coordinator.RunAsync(cancel);
        await runner.StartedAsync("think");
        coordinator.RequestPause("command");

        _ = await coordinator.Ends(session);

        var think = coordinator.Instances["think"];
        Assert.Equal("engine", think.Handoff!.By);
        Assert.Equal("Written by the engine: the agent's handoff turn failed: the client's process ended.", think.Handoff.Text);
        Assert.Equal("the agent's handoff turn failed: the client's process ended", think.Handoff.Why);
    }

    /// <summary>
    /// The handoff stays the step's until an attempt given it says the prompt that holds it is written: the attempt's
    /// start leaves it in the record, one that fails before its prompt is written leaves it for the retry, and it is
    /// spent - its file with it - only once the runner says so.
    /// </summary>
    [Fact]
    public async Task TheHandoffStaysTheSteps_UntilAnAttemptSaysItsPromptHoldsIt()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                onFailure: pause
            """);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new FakeRunner().HandsOff("think", "half way through");
        _ = runner.Hold("think");
        var seen = new List<string>();
        var records = new RecordsWatch((kind, snapshot, instance, to) =>
        {
            if (kind == FlowChangeKind.Step && instance == "think")
            {
                var think = snapshot.Steps.Single(step => step.Instance == "think");

                lock (seen)
                {
                    seen.Add($"{to} {think.Attempt} {(think.Handoff is null ? "none" : "held")}");
                }
            }
        });
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: records);

        var session = coordinator.RunAsync(cancel);
        await runner.StartedAsync("think");
        coordinator.RequestPause("interrupt");
        _ = await coordinator.Ends(session);

        // The next attempt fails before its prompt is written, and never says it took the handoff; the retry after it
        // is given the same handoff, and says so.
        var given = new List<string?>();
        _ = runner.On("think", run =>
        {
            lock (given)
            {
                given.Add(run.Handoff);
            }

            if (run.Attempt == 2)
            {
                return FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "the client ended before its prompt");
            }

            run.Events.HandoffTaken();
            return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"plan": "done"}"""));
        });

        lock (seen)
        {
            seen.Clear();
        }

        var end = await coordinator.EndsAsync(cancel);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "retry", out var problem), problem);

        end = await coordinator.EndsAsync(cancel);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(["half way through", "half way through"], given);
        Assert.Null(coordinator.Instances["think"].Handoff);
        Assert.Equal(
            ["NotStarted 2 held", "Running 2 held", "Failed 2 held", "Paused 2 held", "NotStarted 3 held", "Running 3 held", "Running 3 none", "Done 3 none"],
            seen);
    }

    /// <summary>A pause that says all stops the machine steps it would have left running; a later request that says all stops what an earlier one left.</summary>
    [Fact]
    public async Task APauseThatSaysAll_StopsTheMachineStepsItWouldHaveLeft()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: gate
                type: build
              - name: wait
                type: ci-wait
                dependsOn: [gate]
            """);
        var runner = new FakeRunner();
        var gate = runner.Hold("gate");
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var session = coordinator.RunAsync(TestContext.Current.CancellationToken);
        await runner.StartedAsync("gate");
        coordinator.RequestPause("frontEnd", all: true);

        var end = await coordinator.Ends(session);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Equal(FlowInstanceState.Stopped, coordinator.Instances["gate"].State);
        // A ci-wait was never reached: nothing more started.
        Assert.DoesNotContain("wait", runner.Started);
        gate.Fail(HarnessExit.Incomplete, "stopped where it stands");
        runner.On("gate", FlowStepResult.Ended(passed: true, HarnessExit.Success));

        // A second session goes on with the stopped build.
        end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Contains("wait", runner.Started);
    }

    /// <summary>A hard stop cancels everything in flight, writes no handoff, runs no always step, and the run stands stopped.</summary>
    [Fact]
    public async Task AHardStop_CancelsEverythingInFlight_AndRunsNoAlwaysStep()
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
                always: true
            """);
        var runner = new FakeRunner();
        _ = runner.Hold("think");
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var session = coordinator.RunAsync(TestContext.Current.CancellationToken);
        await runner.StartedAsync("think");
        coordinator.RequestStop();

        var end = await coordinator.Ends(session);

        Assert.Equal(FlowRunStatus.Stopped, end.Status);
        Assert.Equal("stopped", end.Summary);
        var think = coordinator.Instances["think"];
        Assert.Equal(FlowInstanceState.Stopped, think.State);
        Assert.Null(think.Handoff);
        // A hard stop runs no always step.
        Assert.DoesNotContain("gate", runner.Started);
    }

    /// <summary>
    /// A hard stop keeps no handoff its own pause would have written, but one an earlier pause wrote that no prompt holds
    /// yet stays the step's: the attempt the stop cut off never said it took it, so the resume gives it again rather
    /// than a note of the engine's.
    /// </summary>
    [Fact]
    public async Task AHardStop_KeepsAHandoffNoPromptHoldsYet_ForTheResume()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new FakeRunner().HandsOff("think", "half way through");
        _ = runner.Hold("think");

        // The stop is asked on the run's own thread as the resume's attempt is recorded running: before its runner
        // can say anything of its prompt.
        var stopAtTheStart = false;
        FlowCoordinator? coordinator = null;
        var records = new RecordsWatch((kind, _, instance, to) =>
        {
            if (stopAtTheStart && kind == FlowChangeKind.Step && instance == "think" && to == "Running")
            {
                coordinator!.RequestStop();
            }
        });
        coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: records);

        var session = coordinator.RunAsync(cancel);
        await runner.StartedAsync("think");
        coordinator.RequestPause("interrupt");
        _ = await coordinator.Ends(session);

        // The resume's attempt is given the handoff and stopped before it says its prompt holds it.
        var given = new List<string?>();
        _ = runner.On("think", run =>
        {
            lock (given)
            {
                given.Add(run.Handoff);
            }

            if (run.Attempt == 2)
            {
                return FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "cut off by the stop");
            }

            run.Events.HandoffTaken();
            return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"plan": "done"}"""));
        });
        stopAtTheStart = true;

        var stopped = await coordinator.EndsAsync(cancel);

        Assert.Equal(FlowRunStatus.Stopped, stopped.Status);
        Assert.Equal("half way through", coordinator.Instances["think"].Handoff!.Text);
        Assert.Equal("agent", coordinator.Instances["think"].Handoff!.By);

        stopAtTheStart = false;
        var end = await coordinator.EndsAsync(cancel);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(["half way through", "half way through"], given);
    }

    /// <summary>
    /// A hard stop leaves what never started as it was - not NotRun for good - so the resume runs the stopped step again
    /// and then what waited on it.
    /// </summary>
    [Fact]
    public async Task AHardStop_LeavesWhatNeverStartedAsItWas_SoTheResumeRunsIt()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: one
                type: orient
              - name: two
                type: build
                dependsOn: [one]
              - name: three
                type: orient
                dependsOn: [two]
            """);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new FakeRunner();
        _ = runner.Hold("two");
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new TimerClock());

        var session = coordinator.RunAsync(cancel);
        await runner.StartedAsync("two");
        coordinator.RequestStop();

        var end = await coordinator.Ends(session);

        Assert.Equal(FlowRunStatus.Stopped, end.Status);
        Assert.Equal(FlowInstanceState.Stopped, coordinator.Instances["two"].State);
        Assert.False(coordinator.Instances.ContainsKey("three"));

        runner.On("two", FlowStepResult.Ended(passed: true, HarnessExit.Success));

        end = await coordinator.EndsAsync(cancel);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(["one", "two", "two", "three"], runner.Started);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["three"].State);
    }

    /// <summary>
    /// A hard stop cancels what is in flight and nothing that waits: a question open at the stop - recommended already -
    /// is open still, its recommendation as it was given and its step waiting on it, and the resume goes on with it
    /// answered.
    /// </summary>
    [Fact]
    public async Task AHardStop_LeavesAnOpenQuestionOpen_ForTheResumeToGoOnWith()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: ask
                type: pause
                question: may it go ahead?
                options: [approve]
              - name: gate
                type: build
              - name: after
                type: orient
                dependsOn: [ask]
            """);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new FakeRunner();
        _ = runner.Hold("gate");
        var advised = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var records = new RecordsWatch((_, _, _, _) => { }, (kind, detail) => { if (kind == FlowChangeKind.Advised && detail == "q1 left without a recommendation") { advised.TrySetResult(); } });
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new TimerClock(), records: records);

        // The stop comes once the question is recommended - the test's advisor obtaining nothing - so it leaves no
        // recommendation owed: the answer between sessions is taken, as an answer to an open question is.
        var session = coordinator.RunAsync(cancel);
        await runner.StartedAsync("gate");
        await advised.Task.WaitAsync(TestBound.Hang, cancel);
        coordinator.RequestStop();

        var end = await coordinator.Ends(session);

        Assert.Equal(FlowRunStatus.Stopped, end.Status);
        var asked = Assert.Single(coordinator.OpenQuestions);
        Assert.Equal(
            ("q1", new FlowRecommendation("notObtained", Why: $"no recommendation: one was sought and not obtained ({TestAdvice.NotObtained})")),
            (asked.Id, asked.Recommendation));
        Assert.Equal(FlowInstanceState.Paused, coordinator.Instances["ask"].State);
        Assert.Equal("q1", coordinator.Instances["ask"].WaitingQuestion);

        Assert.True(coordinator.TryAnswer("q1", "approve", out _));
        runner.On("gate", FlowStepResult.Ended(passed: true, HarnessExit.Success));

        end = await coordinator.EndsAsync(cancel);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(["gate", "gate", "after"], runner.Started);
    }

    /// <summary>A hard stop waits for the runners it cancelled to end before it records them stopped: a step's ending is never said while its work still runs.</summary>
    [Fact]
    public async Task AHardStop_WaitsForTheRunnersItCancelledToEnd_BeforeItRecordsThemStopped()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: gate
                type: build
            """);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new FakeRunner();
        var gate = runner.Hold("gate", hearsTheStop: false);
        var clock = new TimerClock();
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock);

        var session = coordinator.RunAsync(cancel);
        await runner.StartedAsync("gate");
        coordinator.RequestStop();

        // The stop is applied - its drain's bound is armed - and the build runs on: the session waits for it.
        await clock.WaitingAsync().WaitAsync(TestBound.Hang, cancel);
        Assert.False(session.IsCompleted);
        gate.Done();

        var end = await coordinator.Ends(session);

        Assert.Equal(FlowRunStatus.Stopped, end.Status);
        var stopped = coordinator.Instances["gate"];
        Assert.Equal(FlowInstanceState.Stopped, stopped.State);
        Assert.Null(stopped.Error);
    }

    /// <summary>A runner that does not end after a stop is waited for no longer than the drain's 90 s: then it is recorded stopped, saying so.</summary>
    [Fact]
    public async Task AHardStop_RecordsARunnerThatDoesNotEnd_StoppedOnceItsDrainBoundPasses()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: gate
                type: build
            """);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new FakeRunner();
        var gate = runner.Hold("gate", hearsTheStop: false);
        var clock = new TimerClock();
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock);

        var session = coordinator.RunAsync(cancel);
        await runner.StartedAsync("gate");
        coordinator.RequestStop();
        await clock.WaitingAsync().WaitAsync(TestBound.Hang, cancel);
        clock.Advance(TimeSpan.FromSeconds(90));

        var end = await coordinator.Ends(session);

        Assert.Equal(FlowRunStatus.Stopped, end.Status);
        var stopped = coordinator.Instances["gate"];
        Assert.Equal(FlowInstanceState.Stopped, stopped.State);
        Assert.Equal("its runner did not end within 90 s of the stop", stopped.Error);
        gate.Done();
    }

    /// <summary>
    /// A hard stop is recorded as it is applied: while a runner that does not hear it runs on and its drain waits - before
    /// the clock has moved at all - the run's state on disk says Stopped, the step still running under it, and the
    /// stop's own event is the last the run wrote.
    /// </summary>
    [Fact]
    public async Task AHardStop_IsRecordedAsItIsApplied_TheRunsStateSayingStoppedWhileItsDrainWaits()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: gate
                type: build
            """);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new FakeRunner();
        var gate = runner.Hold("gate", hearsTheStop: false);
        var clock = new TimerClock();
        using var temp = new TempDirectory();
        var (harness, layout, records) = Kept(temp.Path, definition, clock);
        using var disposed = records;
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: records);

        var session = coordinator.RunAsync(cancel);
        await runner.StartedAsync("gate");
        coordinator.RequestStop();

        // The stop is applied - its drain's bound is armed - and nothing has moved the clock.
        await clock.WaitingAsync().WaitAsync(TestBound.Hang, cancel);
        var flow = harness.OrchestrationStore.ReadSpeltFlow(layout)!;
        var (events, _) = SpeltRun.ReadEvents(layout);

        Assert.Equal(nameof(FlowRunStatus.Stopped), flow.Status);
        Assert.Equal(nameof(FlowInstanceState.Running), Assert.Single(flow.Steps).State);
        Assert.Equal((FlowEvent.KindOf(FlowChangeKind.StopApplied), "stop"), (events[^1].Kind, events[^1].Detail));
        Assert.False(session.IsCompleted);

        clock.Advance(TimeSpan.FromSeconds(90));
        var end = await coordinator.Ends(session);

        Assert.Equal(FlowRunStatus.Stopped, end.Status);
        Assert.Equal(nameof(FlowInstanceState.Stopped), Assert.Single(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps).State);
        gate.Done();
    }

    /// <summary>A session cancelled while a retry waits its turn ends cancelled - said as a cancellation - and never as a fault of the engine.</summary>
    [Fact]
    public async Task ASessionCancelledWhileARetryWaits_EndsCancelled()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: gate
                type: build
            """);
        var cancel = TestContext.Current.CancellationToken;

        // Incomplete each time: again at once, then after 5 s - a wait this clock never ends unless moved.
        var runner = new FakeRunner().On("gate", FlowStepResult.Ended(passed: false, HarnessExit.Incomplete, "not settled yet"));
        var clock = new TimerClock();
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock);

        var session = coordinator.RunAsync(ending.Token);
        await clock.WaitingAsync().WaitAsync(TestBound.Hang, cancel);
        await ending.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.WaitAsync(TestBound.Hang, cancel));
        Assert.Equal(["gate", "gate"], runner.Started);
    }

    /// <summary>The always steps that are machine steps run once the machine steps a pause left running have ended; a reason step among them does not.</summary>
    [Fact]
    public async Task TheMachineAlwaysStepsRunAfterThePause_WhileAReasonOneWaitsForTheNextSession()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: gate
                type: build
              - name: sweep
                type: orient
                always: true
                dependsOn: [gate]
              - name: report
                type: reason
                prompt: work.md
                outputs: work.json
                always: true
                dependsOn: [gate]
            """);
        var runner = new FakeRunner();
        var gate = runner.Hold("gate");
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var session = coordinator.RunAsync(TestContext.Current.CancellationToken);
        await runner.StartedAsync("gate");
        coordinator.RequestPause("interrupt");
        gate.Done();

        var paused = await coordinator.Ends(session);

        // The machine always step runs once the machine step the pause left running has ended; the reason one among
        // them does not run - it is not even drawn, and runs in the next session.
        Assert.Equal(FlowRunStatus.Paused, paused.Status);
        Assert.Contains("sweep", runner.Started);
        Assert.DoesNotContain("report", runner.Started);
        Assert.False(coordinator.Instances.ContainsKey("report"));

        var resumed = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, resumed.Status);
        Assert.Contains("report", runner.Started);
    }

    /// <summary>
    /// A step of an always group that stands open runs once more in the session that goes on, though it ended in the one
    /// before, and what may still come says so: the group and the step the pause stopped in it, and the step that had ended
    /// again - which is what the run then makes. Red where the steps of an always group are counted as any group's
    /// (FlowComing.EachSessionRuns).
    /// </summary>
    [Fact]
    public async Task AStepOfAnAlwaysGroupAPauseLeftOpen_RunsAgainAtTheResume_AsTheMostSaidToBeLeftHolds()
    {
        using var temp = new TempDirectory();
        var cancel = TestContext.Current.CancellationToken;
        var definition = Parse("""
            name: flow
            steps:
              - name: tidy
                always: true
                steps:
                  - name: sweep
                    type: orient
                  - name: report
                    type: reason
                    prompt: work.md
                    outputs: work.json
                    dependsOn: [sweep]
            """);
        var runner = new FakeRunner();
        // The fake holds a step by its declaration's name, as it answers one: the step the pause is to find at work.
        _ = runner.Hold("report");
        var clock = new JumpingClock();
        var (harness, layout, records) = Kept(temp.Path, definition, clock);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: records);
            var session = coordinator.RunAsync(cancel);
            await runner.StartedAsync("tidy.report");
            coordinator.RequestPause("command");

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
        }

        var paused = harness.OrchestrationStore.ReadFlow(layout)!;

        Assert.Equal(3, paused.Steps.Count);
        Assert.Equal(
            "left      at least 2 step instances, at most 3 step instances (the engine's bounds)",
            FlowStatus.Facts(paused.PlacedIn(definition), questions: null, updates: null, new FlowEngineState(FlowEngineState.None, null, []), clock.GetUtcNow()).First(fact => fact.StartsWith("left", StringComparison.Ordinal)));

        using (var again = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition), clock))
        {
            var resumed = TestAdvice.Coordinator(definition, new FakeRunner(), new RunnerFacts(), clock, records: again, resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!));

            Assert.Equal(FlowRunStatus.Done, (await resumed.EndsAsync(cancel)).Status);
        }

        Assert.Equal(
            ["tidy", "tidy.report", "tidy.sweep", "tidy.sweep+2"],
            harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Select(step => step.Instance).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A session says the run running in every record it writes while it drives the run, between two steps as well: the
    /// record of a step's end, written before the step after it starts, says running - never done over the step still to
    /// start - and the run is said done once nothing of it is left, the session's end saying so.
    /// </summary>
    [Fact]
    public async Task ASessionBetweenTwoSteps_SaysTheRunRunning_NeverDoneOverTheStepStillToStart()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: one
                type: build
              - name: two
                type: build
                dependsOn: [one]
            """);
        var ended = new List<(string? Instance, FlowRunStatus Status)>();
        var records = new RecordsWatch((kind, snapshot, instance, to) =>
        {
            if (kind == FlowChangeKind.Step && to == nameof(FlowInstanceState.Done))
            {
                lock (ended)
                {
                    ended.Add((instance, snapshot.Status));
                }
            }
        });
        var coordinator = TestAdvice.Coordinator(definition, new FakeRunner(), new RunnerFacts(), new JumpingClock(), records: records);

        Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(TestContext.Current.CancellationToken)).Status);

        lock (ended)
        {
            Assert.Equal([("one", FlowRunStatus.Running), ("two", FlowRunStatus.Done)], ended);
        }
    }

    /// <summary>
    /// A session driven after one a pause ended, on the same engine with nothing answered between, says how it stands
    /// itself - running while its step runs, in its status and in every record it writes - never how the session before it
    /// ended, for the last session's end says that session only.
    /// </summary>
    [Fact]
    public async Task ASessionAfterOneAPauseEnded_SaysItsOwnStanding_NeverTheLastSessionsEnd()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: gate
                type: build
              - name: report
                type: reason
                prompt: work.md
                outputs: work.json
                always: true
                dependsOn: [gate]
            """);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new FakeRunner();
        var gate = runner.Hold("gate");
        var said = new List<FlowRunStatus>();
        var second = false;
        var records = new RecordsWatch((kind, snapshot, instance, to) =>
        {
            if (Volatile.Read(ref second) && kind == FlowChangeKind.Step && instance == "report" && to == "Running")
            {
                lock (said)
                {
                    said.Add(snapshot.Status);
                }
            }
        });
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: records);

        var session = coordinator.RunAsync(cancel);
        await runner.StartedAsync("gate");
        coordinator.RequestPause("interrupt");
        gate.Done();

        var paused = await coordinator.Ends(session);

        Assert.Equal(FlowRunStatus.Paused, paused.Status);
        Assert.Equal(FlowRunStatus.Paused, coordinator.Status);
        Assert.Empty(coordinator.OpenQuestions);

        var report = runner.Hold("report");
        Volatile.Write(ref second, true);
        var resumed = coordinator.RunAsync(cancel);
        await runner.StartedAsync("report");

        Assert.Equal(FlowRunStatus.Running, coordinator.Status);
        lock (said)
        {
            Assert.Equal([FlowRunStatus.Running], said);
        }

        report.Done();

        Assert.Equal(FlowRunStatus.Done, (await coordinator.Ends(resumed)).Status);
        Assert.Equal(FlowRunStatus.Done, coordinator.Status);
    }

    /// <summary>
    /// An always step a pause stopped in one session's always phase waits for the next session's always phase: the
    /// work the answer freed runs first, and the always step runs after it, once - never at the session's start.
    /// </summary>
    [Fact]
    public async Task AnAlwaysStepThePauseStopped_RunsInTheNextSessionsAlwaysPhase_AfterTheRest()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: notes
                type: reason
                prompt: work.md
                outputs: work.json
                always: true
              - name: approve
                type: pause
                question: go on?
                options: [go]
              - name: work
                type: orient
                dependsOn: [approve]
            """);
        var runner = new FakeRunner();
        var notes = runner.Hold("notes");
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        // The question leaves the rest quiescent: the always phase begins, and the pause stops notes in it.
        var session = coordinator.RunAsync(TestContext.Current.CancellationToken);
        await runner.StartedAsync("notes");
        coordinator.RequestPause("command");
        var paused = await coordinator.Ends(session);

        Assert.Equal(FlowRunStatus.Paused, paused.Status);
        Assert.Equal(FlowInstanceState.Stopped, coordinator.Instances["notes"].State);
        notes.Done();

        var asked = Assert.Single(coordinator.OpenQuestions);
        Assert.True(coordinator.TryAnswer(asked.Id, "go", out _));

        var resumed = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, resumed.Status);
        Assert.Equal(["notes", "work", "notes"], runner.Started);
        Assert.Equal(2, coordinator.Instances["notes"].Attempt);
    }

    /// <summary>A machine step the pause left running that ends incomplete with retries left is stopped where it stands, and runs again at the resume.</summary>
    [Fact]
    public async Task ALeftRunningStepThatEndsIncomplete_IsStoppedAndRunsAgainAtTheResume()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: gate
                type: build
              - name: after
                type: orient
                dependsOn: [gate]
            """);
        var runner = new FakeRunner();
        var gate = runner.Hold("gate");
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var session = coordinator.RunAsync(TestContext.Current.CancellationToken);
        await runner.StartedAsync("gate");
        coordinator.RequestPause("interrupt");
        // The build ends incomplete while the pause records it: it is not tried again now.
        gate.Fail(HarnessExit.Incomplete, "stopped between attempts");

        var end = await coordinator.Ends(session);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        var stopped = coordinator.Instances["gate"];
        Assert.Equal(FlowInstanceState.Stopped, stopped.State);
        Assert.Equal(HarnessExit.Incomplete, stopped.Exit);
        Assert.DoesNotContain("after", runner.Started);

        // The resume runs it again from the retry it was owed.
        runner.On("gate", FlowStepResult.Ended(passed: true, HarnessExit.Success));

        end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(2, runner.Started.Count(started => started == "gate"));
        Assert.Contains("after", runner.Started);
    }

    /// <summary>A machine step the pause left running that ends failed is recorded as it ended, and its policy waits for the resume: nothing is asked while the run records.</summary>
    [Fact]
    public async Task ALeftRunningStepThatFails_IsRecorded_AndItsPolicyWaitsForTheResume()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: gate
                type: build
                onFailure: pause
              - name: after
                type: orient
                dependsOn: [gate]
            """);
        var runner = new FakeRunner();
        var gate = runner.Hold("gate");
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var session = coordinator.RunAsync(TestContext.Current.CancellationToken);
        await runner.StartedAsync("gate");
        coordinator.RequestPause("interrupt");
        // The build ends failed - past what its retries would take - while the pause records it.
        gate.Fail(HarnessExit.CommandFailed, "a leg failed");

        var end = await coordinator.Ends(session);

        // It is recorded as it ended, and no question is asked while the run records what it left: the failure's
        // policy is owed to the resume.
        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Empty(coordinator.OpenQuestions);
        Assert.Equal(FlowInstanceState.Failed, coordinator.Instances["gate"].State);

        // At the resume the policy applies: it asks.
        end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Equal("failure", coordinator.OpenQuestions.Single().Kind);
        Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "retry", out _));
        runner.On("gate", FlowStepResult.Ended(passed: true, HarnessExit.Success));

        end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Contains("after", runner.Started);
    }

    /// <summary>A pause under way starts nothing new once the steps it left running have ended - not even in its always phase.</summary>
    [Fact]
    public async Task APauseUnderWay_StartsNothingNewOnceWhatItLeftRunningHasEnded()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: gate
                type: build
              - name: after
                type: orient
                dependsOn: [gate]
              - name: sweep
                type: orient
                always: true
            """);
        var runner = new FakeRunner();
        var gate = runner.Hold("gate");
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var session = coordinator.RunAsync(TestContext.Current.CancellationToken);
        await runner.StartedAsync("gate");
        coordinator.RequestPause("interrupt");
        gate.Done();

        var end = await coordinator.Ends(session);

        // The machine step was recorded and the machine always step ran; what only waited - 'after' - never started,
        // for the pause had begun.
        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.DoesNotContain("after", runner.Started);
        Assert.Contains("sweep", runner.Started);

        end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Contains("after", runner.Started);
    }

    /// <summary>
    /// In a pause's always phase only the always steps that are machine steps start: a step held behind a limit the
    /// handoffs freed - a reason step, which would then never hand off - waits for the resume like every other.
    /// </summary>
    [Fact]
    public async Task APausesAlwaysPhase_StartsNoStepHeldBehindALimit()
    {
        var definition = Parse("""
            name: flow
            maxReasoningAgents: 1
            steps:
              - name: first
                type: reason
                prompt: work.md
                outputs: work.json
              - name: second
                type: reason
                prompt: work.md
                outputs: work.json
              - name: sweep
                type: orient
                always: true
            """);
        var runner = new FakeRunner();
        _ = runner.Hold("first");
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var session = coordinator.RunAsync(TestContext.Current.CancellationToken);
        await runner.StartedAsync("first");
        coordinator.RequestPause("interrupt");

        var end = await coordinator.Ends(session);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Contains("sweep", runner.Started);
        Assert.DoesNotContain("second", runner.Started);
        Assert.Equal(FlowInstanceState.NotStarted, coordinator.Instances["second"].State);
    }

    /// <summary>
    /// A machine step the pause left running that ends done raises no handler while the pause records: what its ending
    /// owes is owed, and the resume raises it.
    /// </summary>
    [Fact]
    public async Task ASuccessWhileThePauseRecords_OwesItsHandler_AndTheResumeRaisesIt()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: gate
                type: build
              - name: tell
                type: orient
                on:
                  step: gate
                  outcome: success
              - name: sweep
                type: orient
                always: true
            """);
        var runner = new FakeRunner();
        var gate = runner.Hold("gate");
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var session = coordinator.RunAsync(TestContext.Current.CancellationToken);
        await runner.StartedAsync("gate");
        coordinator.RequestPause("interrupt");
        gate.Done();

        var end = await coordinator.Ends(session);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Contains("sweep", runner.Started);
        Assert.DoesNotContain("tell", runner.Started);

        end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Contains("tell", runner.Started);
    }

    /// <summary>A block whose member failed while the pause recorded it does not end done over the failure: its policy is owed to the resume.</summary>
    [Fact]
    public async Task ABlockWhoseMemberFailedWhileThePauseRecords_DoesNotEndDoneOverIt()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: work
                onFailure: stop
                steps:
                  - name: gate
                    type: build
                  - name: side
                    type: orient
              - name: after
                type: orient
                dependsOn: [work]
            """);
        var runner = new FakeRunner();
        var gate = runner.Hold("gate");
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var session = coordinator.RunAsync(TestContext.Current.CancellationToken);
        await runner.StartedAsync("work.gate");
        await runner.StartedAsync("work.side");
        coordinator.RequestPause("interrupt");
        // The build fails - past its retries - while the pause records it; its sibling has ended.
        gate.Fail(HarnessExit.CommandFailed, "a leg failed");

        var end = await coordinator.Ends(session);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        var work = coordinator.Instances["work"];
        Assert.Equal(FlowInstanceState.Running, work.State);

        // At the resume the owed policy applies: the run stops over the group's failure.
        end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Failed, end.Status);
        Assert.Equal(FlowInstanceState.Failed, coordinator.Instances["work.gate"].State);
        Assert.Contains("work", end.Failed);
    }

    /// <summary>A later pause request that says all, after one that did not, stops the machine steps the first left running - and the pause's record says so.</summary>
    [Fact]
    public async Task ALaterPauseRequestThatSaysAll_StopsWhatTheFirstLeftRunning()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: gate
                type: build
            """);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new FakeRunner();
        _ = runner.Hold("gate");
        var complete = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var records = new RecordsWatch((kind, _, _, _) =>
        {
            if (kind == FlowChangeKind.PauseCompleted)
            {
                complete.TrySetResult();
            }
        });
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new TimerClock(), records: records);

        var session = coordinator.RunAsync(cancel);
        await runner.StartedAsync("gate");
        coordinator.RequestPause("interrupt");

        // The pause is complete - it had no agent to hand off - and the build runs on; a later request says all.
        await complete.Task.WaitAsync(TestBound.Hang, cancel);
        coordinator.RequestPause("command", all: true);

        var end = await coordinator.Ends(session);

        // The pause is the first request's, and the later one stopped what it left running.
        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Equal(FlowInstanceState.Stopped, coordinator.Instances["gate"].State);
        Assert.Equal("interrupt", end.Pause!.Cause);
        Assert.True(end.Pause.All);
    }

    /// <summary>
    /// A later pause request that says all is recorded as it is applied: while the build it stops runs on, not hearing
    /// the stop, and its drain waits - before the clock has moved at all - the pause's record on disk says all, and the
    /// run stands paused.
    /// </summary>
    [Fact]
    public async Task ALaterPauseRequestThatSaysAll_IsRecordedAsItIsApplied_WhileTheBuildItStopsDrains()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: gate
                type: build
            """);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new FakeRunner();
        var gate = runner.Hold("gate", hearsTheStop: false);
        var clock = new TimerClock();
        using var temp = new TempDirectory();
        var (harness, layout, kept) = Kept(temp.Path, definition, clock);
        using var disposed = kept;
        var complete = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var records = new RecordsWatch(
            (kind, _, _, _) =>
            {
                if (kind == FlowChangeKind.PauseCompleted)
                {
                    complete.TrySetResult();
                }
            },
            inner: kept);
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: records);

        var session = coordinator.RunAsync(cancel);
        await runner.StartedAsync("gate");
        coordinator.RequestPause("interrupt");
        await complete.Task.WaitAsync(TestBound.Hang, cancel);
        coordinator.RequestPause("command", all: true);

        // The later request is applied - the build's drain's bound is armed - and nothing has moved the clock.
        await clock.WaitingAsync().WaitAsync(TestBound.Hang, cancel);
        var flow = harness.OrchestrationStore.ReadSpeltFlow(layout)!;

        Assert.Equal(nameof(FlowRunStatus.Paused), flow.Status);
        Assert.Equal(("interrupt", true), (flow.Pause!.Cause, flow.Pause.All));
        Assert.Equal(nameof(FlowInstanceState.Running), Assert.Single(flow.Steps).State);

        clock.Advance(TimeSpan.FromSeconds(90));
        var end = await coordinator.Ends(session);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        gate.Done();
    }

    /// <summary>A hard stop while the handoffs are being written cancels the turns and keeps no handoff.</summary>
    [Fact]
    public async Task AHardStopWhileTheHandoffsAreWritten_CancelsTheTurnsAndKeepsNoHandoff()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new FakeRunner();
        _ = runner.Hold("think");
        var turning = runner.HandoffHeld("think");

        // A clock that never fires the turn's bound unless moved: only the stop ends the turn.
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new TimerClock());

        var session = coordinator.RunAsync(cancel);
        await runner.StartedAsync("think");
        coordinator.RequestPause("interrupt");

        // The pause is writing its handoff; the stop lands while the turn is open, and cancels it.
        await turning.WaitAsync(TestBound.Hang, cancel);
        coordinator.RequestStop();

        var end = await coordinator.Ends(session);

        Assert.Equal(FlowRunStatus.Stopped, end.Status);
        var think = coordinator.Instances["think"];
        Assert.Equal(FlowInstanceState.Stopped, think.State);
        Assert.Null(think.Handoff);
        Assert.Null(end.Pause);
    }

    /// <summary>A stop that lands as the pause begins - before the handoff turns are under way - still ends them: no turn runs out its bound after a stop.</summary>
    [Fact]
    public async Task AStopAsThePauseBegins_StillEndsTheHandoffTurns()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new FakeRunner();
        _ = runner.Hold("think");
        _ = runner.HandoffHeld("think");
        FlowCoordinator? coordinator = null;

        // The stop is asked on the run's own thread the moment the pause is recorded: before any turn has begun.
        var records = new RecordsWatch((kind, _, _, _) =>
        {
            if (kind == FlowChangeKind.PauseBegan)
            {
                coordinator!.RequestStop();
            }
        });
        coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new TimerClock(), records: records);

        var session = coordinator.RunAsync(cancel);
        await runner.StartedAsync("think");
        coordinator.RequestPause("interrupt");

        var end = await coordinator.Ends(session);

        Assert.Equal(FlowRunStatus.Stopped, end.Status);
        Assert.Null(coordinator.Instances["think"].Handoff);
        Assert.Null(end.Pause);
    }

    /// <summary>
    /// A stop that comes once the pause is complete - every agent handed off - is what <c>--all</c> is: the machine steps
    /// the engine records are stopped, every handoff is kept, and the run stays paused.
    /// </summary>
    [Fact]
    public async Task AStopOnceThePauseIsComplete_StopsWhatItRecords_AndTheRunStaysPaused()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: gate
                type: build
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new FakeRunner().HandsOff("think", "what I did, what is left");
        _ = runner.Hold("gate");
        _ = runner.Hold("think");
        var complete = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var records = new RecordsWatch((kind, _, _, _) =>
        {
            if (kind == FlowChangeKind.PauseCompleted)
            {
                complete.TrySetResult();
            }
        });
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new TimerClock(), records: records);

        var session = coordinator.RunAsync(cancel);
        await runner.StartedAsync("gate");
        await runner.StartedAsync("think");
        coordinator.RequestPause("interrupt");
        await complete.Task.WaitAsync(TestBound.Hang, cancel);
        coordinator.RequestStop();

        var end = await coordinator.Ends(session);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Equal("paused; 1 handoff written", end.Summary);
        Assert.True(end.Pause!.All);
        Assert.Equal(["think"], end.Pause.Handoffs.Select(coordinator.Said));
        Assert.Equal(FlowInstanceState.Stopped, coordinator.Instances["gate"].State);
        Assert.Equal("what I did, what is left", coordinator.Instances["think"].Handoff!.Text);
    }

    /// <summary>
    /// A later <c>--all</c> stops the machine steps and never a group: the group stands open over its stopped member, and
    /// the resume runs the member again, ends the group done and runs what waited on it.
    /// </summary>
    [Fact]
    public async Task ALaterAll_LeavesTheGroupsOpen_AndTheResumeEndsThem()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: work
                steps:
                  - name: gate
                    type: build
              - name: after
                type: orient
                dependsOn: [work]
            """);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new FakeRunner();
        _ = runner.Hold("gate");
        var complete = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var records = new RecordsWatch((kind, _, _, _) =>
        {
            if (kind == FlowChangeKind.PauseCompleted)
            {
                complete.TrySetResult();
            }
        });
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new TimerClock(), records: records);

        var session = coordinator.RunAsync(cancel);
        await runner.StartedAsync("work.gate");
        coordinator.RequestPause("interrupt");
        await complete.Task.WaitAsync(TestBound.Hang, cancel);
        coordinator.RequestPause("command", all: true);

        var end = await coordinator.Ends(session);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Equal(FlowInstanceState.Stopped, coordinator.Instances["work.gate"].State);
        Assert.Equal(FlowInstanceState.Running, coordinator.Instances["work"].State);

        runner.On("gate", FlowStepResult.Ended(passed: true, HarnessExit.Success));

        end = await coordinator.EndsAsync(cancel);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(["work.gate", "work.gate", "after"], runner.Started);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["work"].State);
    }

    /// <summary>The answer abort ends the run as a hard stop: what is in flight is cancelled and ends stopped, not left to finish.</summary>
    [Fact]
    public async Task AnAbortAnswer_CancelsWhatIsInFlight()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: ask
                type: pause
                question: may it go ahead?
                options: [approve]
              - name: gate
                type: build
            """);
        var runner = new FakeRunner();
        var gate = runner.Hold("gate");
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var session = coordinator.RunAsync(TestContext.Current.CancellationToken);
        await runner.StartedAsync("gate");

        // The pause step's question is open while the build runs; abort, offered to the loop under way, ends both.
        Assert.Equal(FlowHandedOver.Taken, (await coordinator.Weighed(coordinator.OfferAnswerAsync(coordinator.OpenQuestions.Single().Id, "abort"))).How);
        gate.Fail(HarnessExit.Incomplete, "stopped");

        var end = await coordinator.Ends(session);

        Assert.Equal(FlowRunStatus.Stopped, end.Status);
        Assert.Equal(FlowInstanceState.Stopped, coordinator.Instances["gate"].State);
    }

    /// <summary>A run granted more reaches its new reserve and asks again: the budget's question is asked once per pause, not once per run.</summary>
    [Fact]
    public async Task ABudgetGrantedMore_AsksAgainAtItsNewReserve()
    {
        var definition = Parse("""
            name: flow
            budget:
              usd: 50
              reservePercent: 10
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        var at = 0;
        var runner = new FakeRunner().Works("think", run =>
        {
            // Each attempt reports what the whole conversation has spent so far, and goes on: one that had answered would
            // end by its answer, and leave the run nothing to ask more for.
            at++;
            run.Events.Used(new FlowTurnSpend(new AgentUsage(1_000, 0, 0, 0, 0, 0), 45.10 * at));
            return null;
        });
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "yes", out _));

        // The amounts allowed once again: the run goes on, and the re-run spends past the doubled reserve, which
        // pauses and asks a second time.
        end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Equal("runBudget", coordinator.OpenQuestions.Single().Kind);
        Assert.Contains("of 100.00 USD", coordinator.OpenQuestions.Single().Problem);
    }

    /// <summary>Several reason steps hand off at once, and the pause's record names them in the order they were declared.</summary>
    [Fact]
    public async Task SeveralReasonStepsHandOffAtOnce_NamedInOrder()
    {
        var definition = Parse("""
            name: flow
            maxReasoningAgents: 2
            steps:
              - name: first
                type: reason
                prompt: work.md
                outputs: work.json
              - name: second
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        var runner = new FakeRunner()
            .HandsOff("first", "first's account")
            .HandsOff("second", "second's account");
        _ = runner.Hold("first");
        _ = runner.Hold("second");
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var session = coordinator.RunAsync(TestContext.Current.CancellationToken);
        await runner.StartedAsync("first");
        await runner.StartedAsync("second");
        coordinator.RequestPause("interrupt");

        var end = await coordinator.Ends(session);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Equal(["first", "second"], end.Pause!.Handoffs.Select(coordinator.Said));
        Assert.Equal("agent", coordinator.Instances["first"].Handoff!.By);
        Assert.Equal("second's account", coordinator.Instances["second"].Handoff!.Text);
    }

    /// <summary>
    /// A handoff turn whose answer cannot be read past a place the walk could not see past still leaves its handoff -
    /// the engine's, saying so - and every other turn leaves its own, before the place is raised, ending the session 13
    /// naming it.
    /// </summary>
    [Fact]
    public async Task AHandoffTurnWhoseAnswerMeetsAnUntoldPlace_LeavesEveryHandoff_BeforeThePlaceIsRaised()
    {
        var definition = Parse("""
            name: flow
            maxReasoningAgents: 2
            steps:
              - name: first
                type: reason
                prompt: work.md
                outputs: work.json
              - name: second
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        var untold = new UntoldPathException("/repo/.orchestrators/r1/steps/first/x", "/repo/.orchestrators/r1/steps/first", "is a directory this process may not look in");
        var runner = new FakeRunner()
            .HandoffMeets("first", untold)
            .HandsOff("second", "second's account");
        _ = runner.Hold("first");
        _ = runner.Hold("second");
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock());

        var session = coordinator.RunAsync(TestContext.Current.CancellationToken);
        await runner.StartedAsync("first");
        await runner.StartedAsync("second");
        coordinator.RequestPause("interrupt");

        var raised = await Assert.ThrowsAsync<UntoldPathException>(async () => await coordinator.Ends(session));

        Assert.Same(untold, raised);
        var first = coordinator.Instances["first"].Handoff!;
        Assert.Equal(("engine", $"the agent's answer to its handoff turn could not be read: {untold.Message.TrimEnd('.')}"), (first.By, first.Why));
        var second = coordinator.Instances["second"].Handoff!;
        Assert.Equal(("agent", "second's account"), (second.By, second.Text));
    }

    /// <summary>
    /// Where the record of one step a pause handed off meets a full disk, every other step's handoff turn is taken all the
    /// same: the session ends on the disk's failure with each step's handoff its agent's own words, in the records too, so the
    /// run taken up gives each the account its agent was paid for. Red where a write that fails keeps the writes after it in
    /// its change from being made (FlowCoordinator.Write).
    /// </summary>
    [Fact]
    public async Task TheHandoffsOfAPause_OneOfWhichMetAFullDisk_AreEachTheirAgentsOwnWords()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            maxReasoningAgents: 2
            steps:
              - name: first
                type: reason
                prompt: work.md
                outputs: work.json
              - name: second
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var full = new IOException("There is not enough space on the disk.");
        var runner = new FakeRunner()
            .HandsOff("first", "first's account")
            .HandsOff("second", "second's account");
        _ = runner.Hold("first");
        _ = runner.Hold("second");

        using (var records = WriteFailsOnce.Records(harness, layout, definition, OrchestratorLayout.StepRecordFileName, "\"handoff\"", full))
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), records: records);
            var session = coordinator.RunAsync(TestContext.Current.CancellationToken);
            await runner.StartedAsync("first");
            await runner.StartedAsync("second");
            coordinator.RequestPause("interrupt");

            Assert.Same(full, await Assert.ThrowsAsync<IOException>(async () => await coordinator.Ends(session)));
        }

        var taken = new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!);
        var resumed = TestAdvice.Coordinator(definition, new FakeRunner(), new RunnerFacts(), new ManualClock(), resume: taken);
        Assert.Equal(
            [("agent", "first's account"), ("agent", "second's account")],
            new[] { "first", "second" }.Select(step => (resumed.Instances[step].Handoff!.By, resumed.Instances[step].Handoff!.Text!)));
    }

    /// <summary>A run's budget at its reserve pauses the run before it is spent, hands off what is reasoning, leaves the machine steps, and asks.</summary>
    [Fact]
    public async Task ABudgetAtItsReserve_PausesTheRunAndAsks()
    {
        var definition = Parse("""
            name: flow
            budget:
              usd: 50
              reservePercent: 10
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                dependsOn: [gate]
              - name: gate
                type: build
            """);
        var runner = new FakeRunner()
            .Works("think", run =>
            {
                run.Events.Used(new FlowTurnSpend(new AgentUsage(1_000, 0, 0, 0, 0, 0), 45.10));
                return null;
            })
            .HandsOff("think", "half way through");
        var gate = runner.Hold("gate");
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), runName: "r7");

        var session = coordinator.RunAsync(TestContext.Current.CancellationToken);
        await runner.StartedAsync("gate");
        gate.Done();

        var end = await coordinator.Ends(session);

        // The reserve was reached while the reason step ran: the run paused before its budget was spent, the step
        // handed off, the build was left to finish and recorded, and the run holds its question.
        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Equal("budget", end.Pause!.Cause);
        Assert.Equal(["think"], end.Pause.Handoffs.Select(coordinator.Said));
        var think = coordinator.Instances["think"];
        Assert.Equal(FlowInstanceState.Stopped, think.State);
        Assert.Equal("half way through", think.Handoff!.Text);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["gate"].State);

        var question = coordinator.OpenQuestions.Single();
        Assert.Equal("runBudget", question.Kind);
        Assert.Equal(["yes", "no"], question.Options);
        Assert.Equal("run 'r7' has spent 45.10 of 50.00 USD (its reserve of 10% was reached)", question.Problem);
        Assert.Equal("paused; 1 handoff written, waiting on q1", end.Summary);
    }

    /// <summary>
    /// A part whose cost could not be counted, in a run budgeted in dollars, reaches the reserve for the grant that
    /// stands: dollars not all counted are not known to be short of it, so the run pauses and asks, saying at least what
    /// was counted and why the rest is not known. A grant of more lets the run go on - each agent held to what is left as
    /// far as the dollars were counted - and is not asked again until another such part comes.
    /// </summary>
    [Fact]
    public async Task APartNotCounted_InARunBudgetedInDollars_AsksOnce_AndAGrantGoesOn()
    {
        const string Why = "no price for 'glm-5.3' (providers 'z', model 'glm-5.3': priceOutput)";
        var definition = Parse("""
            name: flow
            budget:
              usd: 50
              reservePercent: 10
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
              - name: after
                type: reason
                prompt: work.md
                outputs: work.json
                dependsOn: [think]
            """);
        var runner = new FakeRunner()
            .Works("think", run =>
            {
                // Only the first attempt reports this spend, and is at work as it does: the re-run goes on with the same
                // conversation.
                if (run.Attempt == 1)
                {
                    run.Events.Used(new FlowTurnSpend(new AgentUsage(1_000, 0, 0, 0, 0, 0), 2.0));
                    run.Events.Used(new FlowTurnSpend(new AgentUsage(500, 0, 0, 0, 0, 0), null, Uncounted: Why));
                    return null;
                }

                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"plan": "short"}"""));
            })
            .On("after", run =>
            {
                run.Events.Used(new FlowTurnSpend(new AgentUsage(1_000, 0, 0, 0, 0, 0), 1.0));
                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"plan": "short"}"""));
            });
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), runName: "r7");
        var cancel = TestContext.Current.CancellationToken;

        var end = await coordinator.EndsAsync(cancel);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Equal("budget", end.Pause!.Cause);
        var asked = Assert.Single(coordinator.OpenQuestions);
        Assert.Equal(
            "run 'r7' has spent at least 2.00 of 50.00 USD (the rest is not known: no price for 'glm-5.3' (providers 'z', model 'glm-5.3': priceOutput)) (its reserve of 10% was reached)",
            asked.Problem);

        Assert.True(coordinator.TryAnswer(asked.Id, "yes", out var problem), problem);

        end = await coordinator.EndsAsync(cancel);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(["think", "think", "after"], runner.Started);
        Assert.Single(coordinator.Questions);

        lock (runner.Runs)
        {
            Assert.Equal(new double?[] { 45.0, 88.0, 88.0 }, runner.Runs.Select(run => run.BudgetLeftUsd));
        }
    }

    /// <summary>
    /// A part counted as far as it was said - an answer a stop cut - is short of the whole by that answer alone: the run's dollars
    /// say they are at least what was counted, its budget asks nobody for it, and the run goes on. Red where it is counted as
    /// nothing, or asked about as a part no price counts.
    /// </summary>
    [Fact]
    public async Task APartCountedAsFarAsItWasSaid_IsSaid_AndAsksNobody()
    {
        const string Why = "an answer of 'claude-opus-5-5' was cut before Claude Code said all it used";
        var definition = Parse("""
            name: flow
            budget:
              usd: 50
              reservePercent: 10
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        var runner = new FakeRunner().On("think", run =>
        {
            run.Events.Used(new FlowTurnSpend(new AgentUsage(1_000, 0, 0, 0, 0, 0), 2.0, Uncounted: Why));
            run.Events.Used(new FlowTurnSpend(AgentUsage.None, 0, Uncounted: "a later reason"));
            return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"plan": "short"}"""));
        });
        FlowSnapshot? last = null;
        var records = new RecordsWatch((_, snapshot, _, _) => last = snapshot);
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: records, runName: "r7");

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Empty(coordinator.Questions);
        Assert.Equal((2.0, 1_000L, Why), (last!.Spent.Usd, last.Spent.Tokens, last.Spent.Uncounted));
        Assert.Equal((2.0, Why), (coordinator.Instances["think"].Measure!.Totals!.Usd, coordinator.Instances["think"].Measure!.Spent.Dollars.Uncounted));
    }

    /// <summary>
    /// What is left of the run's dollars before its reserve, each grant of more allowing budget.usd once again, may pass the
    /// largest number a cost is counted in though budget.usd is within it: the reason step that share would hold is refused
    /// (12) naming budget.usd, asked of no runner, and the bound it would be held to is refused so too, never cast past a
    /// decimal's range as a defect. A part not counted reaches the reserve with nothing spent, so the grant doubles the
    /// share past it. Red where the share is handed on past that range (FlowCoordinator's start of a reason step,
    /// FlowRunBudget.ShareProblem) or cast so (FlowRunBudget.Bound).
    /// </summary>
    [Fact]
    public async Task AShareTheGrantsMovePastTheLargestNumberACostIsCountedIn_RefusesTheStepItWouldHold_NamingTheKey()
    {
        const string Why = "no price for 'glm-5.3' (providers 'z', model 'glm-5.3': priceOutput)";
        const string Past = "what is left of budget.usd before its reserve, the amount allowed once again by each grant of more, is past the largest number a cost is counted in (about 7.9e28), found 1.26E+29; a reason step is held to no share no cost can be counted against: start the run again with a smaller budget.usd; where it still stands, stop it or answer its open question with abort first";
        var definition = Parse("""
            name: flow
            budget:
              usd: 7e28
              reservePercent: 10
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
              - name: after
                type: reason
                prompt: work.md
                outputs: work.json
                dependsOn: [think]
            """);
        var runner = new FakeRunner()
            .On("think", run =>
            {
                run.Events.Used(new FlowTurnSpend(new AgentUsage(500, 0, 0, 0, 0, 0), null, Uncounted: Why));
                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"plan": "short"}"""));
            })
            .On("after", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"plan": "short"}""")));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), runName: "r7");
        var cancel = TestContext.Current.CancellationToken;

        var end = await coordinator.EndsAsync(cancel);

        Assert.Equal((FlowRunStatus.Paused, "budget"), (end.Status, end.Pause!.Cause));
        var asked = Assert.Single(coordinator.OpenQuestions);
        Assert.True(coordinator.TryAnswer(asked.Id, "yes", out var problem), problem);

        _ = await coordinator.EndsAsync(cancel);

        Assert.Equal(["think"], runner.Started);
        Assert.Equal(
            (FlowInstanceState.Failed, HarnessExit.ConfigInvalid, Past),
            (coordinator.Instances["after"].State, coordinator.Instances["after"].Exit, coordinator.Instances["after"].Error));

        var bound = Assert.Throws<HarnessException>(() => FlowRunBudget.Bound(own: null, left: 1.26e29));
        Assert.Equal((HarnessExit.ConfigInvalid, Past), (bound.ExitCode, bound.Message));
        Assert.Equal(7.9e28m, FlowRunBudget.Bound(own: null, left: 7.9e28));
        Assert.Equal(2.1m, FlowRunBudget.Bound(own: null, left: 2.1));
    }

    /// <summary>
    /// The minutes a reason step runs count while it runs: a step that runs past the reserve pauses the run on a tick of
    /// the clock, before its budget is spent, rather than only when its attempt ends.
    /// </summary>
    [Fact]
    public async Task AReasonStepRunningPastTheReserve_PausesTheRunOnATickOfTheClock()
    {
        var definition = Parse("""
            name: flow
            budget:
              minutes: 30
              reservePercent: 10
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new FakeRunner().HandsOff("think", "half way through");
        _ = runner.Hold("think");
        var clock = new TimerClock();
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, runName: "r7");

        var session = coordinator.RunAsync(cancel);
        await runner.StartedAsync("think");
        await clock.WaitingAsync().WaitAsync(TestBound.Hang, cancel);
        clock.Advance(TimeSpan.FromMinutes(27));

        var end = await coordinator.Ends(session);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Equal("budget", end.Pause!.Cause);
        Assert.Equal("half way through", coordinator.Instances["think"].Handoff!.Text);
        Assert.Equal("run 'r7' has spent 27.0 of 30.0 minutes (its reserve of 10% was reached)", coordinator.OpenQuestions.Single().Problem);
    }

    /// <summary>
    /// The workflow's own answer abort, given the budget's question beforehand, answers it at the reserve and the run
    /// stops; as every abort, it settles nothing - the question is open again, asked once, and holds the run until a
    /// person answers it.
    /// </summary>
    [Fact]
    public async Task AConfiguredAbort_AnswersTheBudgetsQuestion_AndStopsTheRun()
    {
        var definition = Parse("""
            name: flow
            budget:
              usd: 50
              reservePercent: 10
            answers:
              runBudget: 'no'
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
              - name: after
                type: orient
                dependsOn: [think]
            """);
        var runner = new FakeRunner().On("think", run =>
        {
            // Only the first attempt reports this spend: the re-run goes on with the same conversation.
            if (run.Attempt == 1)
            {
                run.Events.Used(new FlowTurnSpend(new AgentUsage(1_000, 0, 0, 0, 0, 0), 45.10));
            }

            return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"plan": "short"}"""));
        });
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), runName: "r7");
        var cancel = TestContext.Current.CancellationToken;

        var end = await coordinator.EndsAsync(cancel);

        Assert.Equal(FlowRunStatus.Stopped, end.Status);
        var asked = Assert.Single(coordinator.Questions);
        Assert.Equal("runBudget", asked.Kind);
        Assert.Equal("open", asked.State);
        var given = Assert.Single(asked.Given);
        Assert.Equal("abort", given.Answer);
        Assert.Equal("configuration", given.By);
        Assert.Equal("the orchestrator's answers", given.Where);
        Assert.Equal("the run ends stopped", given.Did);
        Assert.Equal(FlowInstanceState.Stopped, coordinator.Instances["think"].State);
        Assert.Equal(["think"], runner.Started);

        // The next session is held by the question: nothing starts, and it is not asked a second time.
        end = await coordinator.EndsAsync(cancel);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Equal("budget", end.Pause!.Cause);
        Assert.Equal(asked.Id, Assert.Single(coordinator.OpenQuestions).Id);
        Assert.Single(coordinator.Questions);
        Assert.Equal(["think"], runner.Started);

        // A person's more allows each amount once again, and the run goes on to its end.
        Assert.True(coordinator.TryAnswer(asked.Id, "yes", out var problem), problem);
        Assert.Equal("each amount is allowed once again", asked.Given[^1].Did);

        end = await coordinator.EndsAsync(cancel);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(["think", "think", "after"], runner.Started);
    }

    /// <summary>
    /// What an attempt's conversation reports it spent after the attempt was stopped still counts against the budget,
    /// for it was spent: a late report of the attempt before reaches the reserve while the next one runs.
    /// </summary>
    [Fact]
    public async Task WhatAnEarlierAttemptSpent_StillCountsAgainstTheBudget()
    {
        var definition = Parse("""
            name: flow
            budget:
              tokens: 10000
              reservePercent: 10
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new FakeRunner().HandsOff("think", "half way through");
        _ = runner.Hold("think");
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var session = coordinator.RunAsync(cancel);
        await runner.StartedAsync("think");
        coordinator.RequestPause("interrupt");
        _ = await coordinator.Ends(session);

        // The first attempt's conversation says what it spent once its attempt is over; the resume's attempt runs.
        FlowStepRun first;

        lock (runner.Runs)
        {
            first = runner.Runs.Single();
        }

        first.Events.Used(new FlowTurnSpend(new AgentUsage(9_000, 0, 0, 0, 0, 0), 0));

        var end = await coordinator.EndsAsync(cancel);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Equal("budget", end.Pause!.Cause);
        Assert.Equal("the run has spent 9000 of 10000 tokens (its reserve of 10% was reached)", Assert.Single(coordinator.OpenQuestions).Problem);
    }

    /// <summary>The tokens a reason step reports count against the run's budget as its dollars do, and an amount exactly at its reserve has reached it.</summary>
    [Fact]
    public async Task TokensExactlyAtTheReserve_PauseTheRunAndAsk()
    {
        var definition = Parse("""
            name: flow
            budget:
              tokens: 10000
              reservePercent: 10
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
              - name: after
                type: orient
                dependsOn: [think]
            """);
        var runner = new FakeRunner().On("think", run =>
        {
            run.Events.Used(new FlowTurnSpend(new AgentUsage(9_000, 0, 0, 0, 0, 0), 0));
            return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"plan": "short"}"""));
        });
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Equal("the run has spent 9000 of 10000 tokens (its reserve of 10% was reached)", Assert.Single(coordinator.OpenQuestions).Problem);
        Assert.Equal(["think"], runner.Started);
    }

    /// <summary>The minutes budget counts reason steps alone: a machine step that runs past it spends none of it.</summary>
    [Fact]
    public async Task AMachineStepRunningPastTheMinutes_SpendsNoneOfThem()
    {
        var definition = Parse("""
            name: flow
            budget:
              minutes: 30
              reservePercent: 10
            steps:
              - name: compile
                type: build
              - name: after
                type: orient
                dependsOn: [compile]
            """);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new FakeRunner();
        var compile = runner.Hold("compile");
        var clock = new TimerClock();
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock);

        var session = coordinator.RunAsync(cancel);
        await runner.StartedAsync("compile");
        clock.Advance(TimeSpan.FromMinutes(40));
        compile.Done();

        var end = await coordinator.Ends(session);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Empty(coordinator.Questions);
        Assert.Equal(["compile", "after"], runner.Started);
    }

    /// <summary>A budget answered more - by a person, or beforehand by the workflow's own answers - allows each amount once again and the run goes on.</summary>
    [Fact]
    public async Task ABudgetAnsweredMore_AllowsEachAmountOnceAgain()
    {
        var definition = Parse("""
            name: flow
            budget:
              usd: 50
              reservePercent: 10
            answers:
              runBudget:
                answer: 'yes'
                times: 1
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        var runner = new FakeRunner()
            .On("think", run =>
            {
                // Only the first attempt reports this spend: the re-run goes on with the same conversation.
                if (run.Attempt == 1)
                {
                    run.Events.Used(new FlowTurnSpend(new AgentUsage(1_000, 0, 0, 0, 0, 0), 45.10));
                }

                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"plan": "short"}"""));
            });
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        // The workflow's own answers gave more: the run was not paused, and the question is recorded answered by the
        // configuration.
        Assert.Equal(FlowRunStatus.Done, end.Status);
        var question = coordinator.Questions.Single();
        Assert.Equal("runBudget", question.Kind);
        Assert.Equal("answered", question.State);
        Assert.Equal("yes", question.Given[0].Answer);
        Assert.Equal("configuration", question.Given[0].By);

        // A person's more, on a run the budget paused: the same spend no longer reaches the reserve, and the run
        // goes on to its end.
        var asked = Parse("""
            name: flow
            budget:
              usd: 50
              reservePercent: 10
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                dependsOn: [gate]
              - name: gate
                type: build
            """);
        var gateRunner = new FakeRunner()
            .On("think", run =>
            {
                // The re-run continues the same conversation: only its first attempt reports this spend.
                if (run.Attempt == 1)
                {
                    run.Events.Used(new FlowTurnSpend(new AgentUsage(1_000, 0, 0, 0, 0, 0), 45.10));
                }

                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"plan": "short"}"""));
            })
            .HandsOff("think", "stopped mid-thought");
        var gate = gateRunner.Hold("gate");
        var paused = TestAdvice.Coordinator(asked, gateRunner, new RunnerFacts(), new JumpingClock());

        var session = paused.RunAsync(TestContext.Current.CancellationToken);
        await gateRunner.StartedAsync("gate");
        gate.Done();

        end = await paused.Ends(session);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.True(paused.TryAnswer(paused.OpenQuestions.Single().Id, "yes", out _));

        end = await paused.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);
    }

    /// <summary>A person answers the budget's question more and the run goes on; abort ends it stopped.</summary>
    [Fact]
    public async Task APersonAnswersTheBudgetsQuestion_AndTheRunGoesOnOrEnds()
    {
        var definition = Parse("""
            name: flow
            budget:
              usd: 50
              reservePercent: 10
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        var runner = new FakeRunner()
            .On("think", run =>
            {
                // Only the first attempt reports this spend: the re-run goes on with the same conversation.
                if (run.Attempt == 1)
                {
                    run.Events.Used(new FlowTurnSpend(new AgentUsage(1_000, 0, 0, 0, 0, 0), 45.10));
                }

                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"plan": "short"}"""));
            });
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        var question = coordinator.OpenQuestions.Single();
        Assert.Equal("the run has spent 45.10 of 50.00 USD (its reserve of 10% was reached)", question.Problem);
        Assert.True(coordinator.TryAnswer(question.Id, "yes", out _));

        // Each amount is allowed once again: the same spend no longer reaches the reserve, and the run goes on.
        end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);

        // The minutes a run's reasoning ran are counted as they pass, and reach the reserve as the dollars do.
        var timed = Parse("""
            name: flow
            budget:
              minutes: 30
              reservePercent: 10
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        var clock = new ManualClock();
        var timedRunner = new FakeRunner();
        var thinking = timedRunner.Hold("think");
        var run = TestAdvice.Coordinator(timed, timedRunner, new RunnerFacts(), clock);

        var timedSession = run.RunAsync(TestContext.Current.CancellationToken);
        await timedRunner.StartedAsync("think");
        clock.Advance(TimeSpan.FromMinutes(27.5));
        thinking.Done(output: Output("""{"plan": "short"}"""));

        end = await run.Ends(timedSession);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Contains("27.5 of 30.0 minutes", run.OpenQuestions.Single().Problem);
        Assert.True(run.TryAnswer(run.OpenQuestions.Single().Id, "abort", out _));

        end = await run.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Stopped, end.Status);
    }

    /// <summary>
    /// A pause meets a reasoning step its time limit has stopped already: it gives it no handoff turn and stops it no
    /// second time. The step ends as the limit's stop ends it - failed, once its runner answers or once the drain's bound
    /// passes - and its failure is owed to the next session, as every failure a pause records is.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task APauseMeetingAStepItsTimeLimitStopped_LeavesItToEndAsThatStopEndsIt(bool runnerAnswers)
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                timeoutMinutes: 1
            """);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new FakeRunner().HandsOff("think", "an account no turn was asked for");
        var thinking = runner.Hold("think", hearsTheStop: false);
        var limitStopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pauseCompleted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var records = new RecordsWatch(
            (kind, _, _, _) => { if (kind == FlowChangeKind.PauseCompleted) { pauseCompleted.TrySetResult(); } },
            (_, detail) => { if (detail == "passed its timeoutMinutes (1): stopped") { limitStopped.TrySetResult(); } });
        var clock = new TimerClock();
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: records);

        var session = coordinator.RunAsync(cancel);
        await runner.StartedAsync("think");
        clock.Advance(TimeSpan.FromMinutes(1));
        await limitStopped.Task.WaitAsync(TestBound.Hang, cancel);
        coordinator.RequestPause("command");
        await pauseCompleted.Task.WaitAsync(TestBound.Hang, cancel);

        if (runnerAnswers)
        {
            thinking.Done(output: Output("""{"plan": "late"}"""));
        }
        else
        {
            clock.Advance(TimeSpan.FromSeconds(90));
        }

        var end = await coordinator.Ends(session);
        var think = coordinator.Instances["think"];

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Empty(end.Pause!.Handoffs);
        Assert.Null(think.Handoff);
        Assert.Equal((FlowInstanceState.Failed, HarnessExit.Incomplete, FlowFailure.Owed), (think.State, think.Exit, think.Failure));
        Assert.Equal(
            runnerAnswers ? "passed its timeoutMinutes (1)" : "passed its timeoutMinutes (1), and its runner did not end within 90 s of the stop",
            think.Error);
        thinking.Done();
    }

    /// <summary>
    /// A pause meets a machine step its time limit has stopped already, with a retry left: once its runner answers, the
    /// step ends incomplete and is recorded as the pause records such an ending - stopped, to run again at the resume.
    /// </summary>
    [Fact]
    public async Task APauseMeetingAMachineStepItsTimeLimitStopped_WithARetryLeft_LeavesItStoppedForTheResume()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: gate
                type: build
                timeoutMinutes: 1
                retries: 1
            """);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new FakeRunner();
        var gate = runner.Hold("gate", hearsTheStop: false);
        var limitStopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pauseCompleted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var records = new RecordsWatch(
            (kind, _, _, _) => { if (kind == FlowChangeKind.PauseCompleted) { pauseCompleted.TrySetResult(); } },
            (_, detail) => { if (detail == "passed its timeoutMinutes (1): stopped") { limitStopped.TrySetResult(); } });
        var clock = new TimerClock();
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: records);

        var session = coordinator.RunAsync(cancel);
        await runner.StartedAsync("gate");
        clock.Advance(TimeSpan.FromMinutes(1));
        await limitStopped.Task.WaitAsync(TestBound.Hang, cancel);
        coordinator.RequestPause("command");
        await pauseCompleted.Task.WaitAsync(TestBound.Hang, cancel);
        gate.Done();

        var end = await coordinator.Ends(session);
        var stopped = coordinator.Instances["gate"];

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Equal((FlowInstanceState.Stopped, HarnessExit.Incomplete, "passed its timeoutMinutes (1)"), (stopped.State, stopped.Exit, stopped.Error));
    }

    /// <summary>
    /// A machine step a safe pause left running that passes its time limit is stopped and ends incomplete as it would
    /// outside a pause, recorded as a pause records an ending: with a retry left it stands stopped, to run again at the
    /// resume; with its retries spent it fails, its failure owed to the next session.
    /// </summary>
    [Theory]
    [InlineData(1, FlowInstanceState.Stopped)]
    [InlineData(0, FlowInstanceState.Failed)]
    public async Task AMachineStepAPauseLeftRunning_PastItsTimeLimit_EndsIncompleteAsThePauseRecordsIt(int retries, FlowInstanceState state)
    {
        var definition = Parse($"""
            name: flow
            steps:
              - name: gate
                type: build
                timeoutMinutes: 1
                retries: {retries}
            """);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new FakeRunner();
        _ = runner.Hold("gate", answersTheStop: true);
        var pauseCompleted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var records = new RecordsWatch((kind, _, _, _) => { if (kind == FlowChangeKind.PauseCompleted) { pauseCompleted.TrySetResult(); } });
        var clock = new TimerClock();
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: records);

        var session = coordinator.RunAsync(cancel);
        await runner.StartedAsync("gate");
        coordinator.RequestPause("command");
        await pauseCompleted.Task.WaitAsync(TestBound.Hang, cancel);
        clock.Advance(TimeSpan.FromMinutes(1));

        var end = await coordinator.Ends(session);
        var gate = coordinator.Instances["gate"];

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        // What its runner answered once its time limit stopped it is said after the time limit's words, never dropped.
        Assert.Equal((state, HarnessExit.Incomplete, "passed its timeoutMinutes (1). Then, met beside it: stopped."), (gate.State, gate.Exit, gate.Error));
        Assert.Equal(retries == 0 ? FlowFailure.Owed : null, gate.Failure);
    }

    /// <summary>
    /// A pause that says all, asked after one that did not, stops the machine steps the first left running - but no second
    /// time one its time limit stopped already: that step ends as the limit's stop ends it, failed and owed to the next
    /// session, never stopped to run again.
    /// </summary>
    [Fact]
    public async Task APauseThatSaysAllLater_StopsNoSecondTimeAStepItsTimeLimitStopped()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: other
                type: ci-read
              - name: gate
                type: build
                timeoutMinutes: 1
                retries: 0
            """);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new FakeRunner();
        var other = runner.Hold("other", hearsTheStop: false);
        var gate = runner.Hold("gate", hearsTheStop: false);
        var limitStopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pauseCompleted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var records = new RecordsWatch(
            (kind, _, _, _) => { if (kind == FlowChangeKind.PauseCompleted) { pauseCompleted.TrySetResult(); } },
            (_, detail) => { if (detail == "passed its timeoutMinutes (1): stopped") { limitStopped.TrySetResult(); } });
        var clock = new TimerClock();
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: records);

        var session = coordinator.RunAsync(cancel);
        await runner.StartedAsync("other");
        await runner.StartedAsync("gate");
        clock.Advance(TimeSpan.FromMinutes(1));
        await limitStopped.Task.WaitAsync(TestBound.Hang, cancel);
        coordinator.RequestPause("command");
        await pauseCompleted.Task.WaitAsync(TestBound.Hang, cancel);

        // The later request stops 'other', arming its own drain beside the limit's; 'gate' is left as its limit left it.
        coordinator.RequestPause("frontEnd", all: true);
        await clock.WaitingAsync(2).WaitAsync(TestBound.Hang, cancel);
        clock.Advance(TimeSpan.FromSeconds(90));

        var end = await coordinator.Ends(session);
        var limited = coordinator.Instances["gate"];

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Equal(FlowInstanceState.Stopped, coordinator.Instances["other"].State);
        Assert.Equal((FlowInstanceState.Failed, HarnessExit.Incomplete, FlowFailure.Owed), (limited.State, limited.Exit, limited.Failure));
        Assert.Equal("passed its timeoutMinutes (1), and its runner did not end within 90 s of the stop", limited.Error);
        other.Done();
        gate.Done();
    }

    /// <summary>
    /// A reasoning step's minutes are counted once, at its time limit: up to the moment the limit passed, though the clock
    /// moved a minute past it before the loop took the limit's message, and the wait for its runner after the stop spends
    /// none of the run's budget, whatever the runner answers then.
    /// </summary>
    [Fact]
    public async Task AReasonStepPastItsTimeLimit_CountsItsMinutesOnce_AtTheLimit()
    {
        var definition = Parse("""
            name: flow
            budget:
              minutes: 100
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                timeoutMinutes: 5
            """);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new FakeRunner();
        var thinking = runner.Hold("think", hearsTheStop: false);
        var limitStopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        FlowBudgetRecord? spent = null;
        var records = new RecordsWatch(
            (_, snapshot, _, _) => spent = snapshot.Spent,
            (_, detail) => { if (detail == "passed its timeoutMinutes (5): stopped") { limitStopped.TrySetResult(); } });
        var clock = new TimerClock();
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: records);

        var session = coordinator.RunAsync(cancel);
        await runner.StartedAsync("think");

        // One move past the limit: the clock reads six minutes before the limit's timer fires, so wherever the loop
        // takes its message, the step's own five are all its minutes.
        clock.Advance(TimeSpan.FromMinutes(6));
        await limitStopped.Task.WaitAsync(TestBound.Hang, cancel);
        clock.Advance(TimeSpan.FromSeconds(60));
        thinking.Done(output: Output("""{"plan": "late"}"""));

        var end = await coordinator.Ends(session);

        Assert.Equal(FlowRunStatus.Failed, end.Status);
        Assert.Equal(5.0, spent!.Minutes, 6);
    }

    /// <summary>
    /// A pause that says all stops a machine step with a time limit, and the limit's timer with it: what waits on the
    /// clock is the stop's drain alone, and the step stands stopped once its runner ends.
    /// </summary>
    [Fact]
    public async Task APauseThatSaysAll_EndsTheTimeLimitOfAStepItStops()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: gate
                type: build
                timeoutMinutes: 1
            """);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new FakeRunner();
        var gate = runner.Hold("gate", hearsTheStop: false);
        var pauseCompleted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var records = new RecordsWatch((kind, _, _, _) => { if (kind == FlowChangeKind.PauseCompleted) { pauseCompleted.TrySetResult(); } });
        var clock = new TimerClock();
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: records);

        var session = coordinator.RunAsync(cancel);
        await runner.StartedAsync("gate");
        coordinator.RequestPause("frontEnd", all: true);
        await pauseCompleted.Task.WaitAsync(TestBound.Hang, cancel);

        Assert.Equal(1, clock.Waiting);
        gate.Done();

        var end = await coordinator.Ends(session);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Equal(FlowInstanceState.Stopped, coordinator.Instances["gate"].State);
    }

    /// <summary>
    /// A reasoning step a pause handed off counts its time limit anew at the resume, from the start of its run there: the
    /// minutes it ran before the pause are not the next run's.
    /// </summary>
    [Fact]
    public async Task AReasonStepPausedAndResumed_CountsItsTimeLimitAnewFromTheResume()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                timeoutMinutes: 2
            """);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new FakeRunner().HandsOff("think", "half way through");

        // Its agent answers the handoff and its attempt ends: the pause has ended the limit's timer before it.
        var thinking = runner.Hold("think");
        var clock = new TimerClock();
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock);

        var session = coordinator.RunAsync(cancel);
        await runner.StartedAsync("think");
        clock.Advance(TimeSpan.FromSeconds(90));
        coordinator.RequestPause("command");

        var end = await coordinator.Ends(session);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Equal(0, clock.Waiting);

        session = coordinator.RunAsync(cancel);
        await clock.WaitingAsync().WaitAsync(TestBound.Hang, cancel);
        clock.Advance(TimeSpan.FromSeconds(90));
        thinking.Done(output: Output("""{"plan": "done"}"""));
        end = await coordinator.Ends(session);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal((FlowInstanceState.Done, null), (coordinator.Instances["think"].State, coordinator.Instances["think"].Error));
        Assert.Equal(2, runner.Runs.Count);
    }

    /// <summary>
    /// Each attempt is handed what is left of the run's dollars before its reserve as it starts - what was spent by the
    /// steps before it taken off - so its agent's launch is held to it; a run that budgets no dollars hands none.
    /// </summary>
    [Fact]
    public async Task EachAttempt_IsHandedWhatIsLeftOfTheRunsDollarsBeforeItsReserve()
    {
        var definition = Parse("""
            name: flow
            budget:
              usd: 50
              reservePercent: 10
            steps:
              - name: first
                type: reason
                prompt: work.md
                outputs: work.json
              - name: second
                type: reason
                prompt: work.md
                outputs: work.json
                dependsOn: [first]
            """);
        var runner = new FakeRunner().On("first", run =>
        {
            run.Events.Used(new FlowTurnSpend(new AgentUsage(1_000, 0, 0, 0, 0, 0), 5.0));
            return FlowStepResult.Ended(passed: true, HarnessExit.Success);
        });

        var end = await TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock()).EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(new double?[] { 45.0, 40.0 }, runner.Runs.Select(run => run.BudgetLeftUsd));

        var unbudgeted = new FakeRunner();
        _ = await TestAdvice.Coordinator(Parse("name: flow\nsteps:\n  - name: think\n    type: reason\n    prompt: work.md\n    outputs: work.json\n"), unbudgeted, new RunnerFacts(), new JumpingClock()).EndsAsync(TestContext.Current.CancellationToken);

        Assert.Null(unbudgeted.Runs.Single().BudgetLeftUsd);
    }

    /// <summary>
    /// An attempt whose launch the run's share ended - the client stopped at what was left before the reserve, at its own
    /// reckoning - reaches the run's reserve, never the step's own budget: the step stops where it stands with the
    /// engine's handoff, the run pauses for its budget, and its question is asked once the pause has ended.
    /// </summary>
    [Fact]
    public async Task ALaunchTheRunsShareEnded_PausesTheRunForItsBudget()
    {
        var definition = Parse("""
            name: flow
            budget:
              usd: 50
              reservePercent: 10
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        var runner = new FakeRunner().On("think", run =>
        {
            run.Events.Used(new FlowTurnSpend(new AgentUsage(1_000, 0, 0, 0, 0, 0), 44.0));
            return FlowStepResult.AtTheRunsReserve("'think' spent what was left of the run's budget before its reserve");
        });
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), runName: "r7");

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);
        var think = coordinator.Instances["think"];

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Equal("budget", end.Pause!.Cause);
        Assert.Equal((FlowInstanceState.Stopped, HarnessExit.Incomplete), (think.State, think.Exit));
        Assert.Equal("Written by the engine: 'think' spent what was left of the run's budget before its reserve.", think.Handoff!.Text);
        var question = coordinator.OpenQuestions.Single();
        Assert.Equal(("runBudget", "run 'r7' has spent 44.00 of 50.00 USD (its reserve of 10% was reached)"), (question.Kind, question.Problem));
    }

    /// <summary>
    /// Where the workflow's own answers allow the budget once again, an attempt the run's share ended runs again at once,
    /// given its handoff - the run is not paused - and the question is recorded answered by the configuration.
    /// </summary>
    [Fact]
    public async Task ALaunchTheRunsShareEnded_RunsAgainAtOnce_WhereTheWorkflowAllowsMore()
    {
        var definition = Parse("""
            name: flow
            budget:
              usd: 50
              reservePercent: 10
            answers:
              runBudget:
                answer: 'yes'
                times: 1
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        var runner = new FakeRunner().On("think", run => run.Attempt == 1
            ? FlowStepResult.AtTheRunsReserve("'think' spent what was left of the run's budget before its reserve")
            : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Null(end.Pause);
        Assert.Equal(("yes", "configuration"), (coordinator.Questions.Single().Given.Single().Answer, coordinator.Questions.Single().Given.Single().By));
        Assert.Equal(
            "Written by the engine: 'think' spent what was left of the run's budget before its reserve.",
            runner.Runs.Single(run => run.Attempt == 2).Handoff);
    }

    /// <summary>
    /// Two launches whose shares were reckoned under one grant both end at the run's reserve: the first reaches it and the
    /// workflow allows more; the second's share was reckoned before that grant, so it reaches no reserve of the grant that
    /// stands - it runs again at once, given its handoff, and neither a second <c>more</c> nor a question is spent on it.
    /// </summary>
    [Fact]
    public async Task ALaunchWhoseShareWasReckonedBeforeMoreWasGranted_RunsAgain_AndReachesNoReserveOfTheNewGrant()
    {
        var definition = Parse("""
            name: flow
            budget:
              usd: 100
              reservePercent: 10
            answers:
              runBudget:
                answer: 'yes'
                times: 1
            steps:
              - name: one
                type: reason
                prompt: work.md
                outputs: work.json
              - name: two
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        var runner = new FakeRunner()
            .On("one", run => run.Attempt == 1
                ? FlowStepResult.AtTheRunsReserve("'one' spent what was left of the run's budget before its reserve")
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("two", run => run.Attempt == 1
                ? FlowStepResult.AtTheRunsReserve("'two' spent what was left of the run's budget before its reserve")
                : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        // Both launched under the first grant, before either ended.
        Assert.Equal(new double?[] { 90.0, 90.0 }, runner.Runs.Where(run => run.Attempt == 1).Select(run => run.BudgetLeftUsd));
        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Null(end.Pause);
        var asked = Assert.Single(coordinator.Questions);
        Assert.Equal(("runBudget", "yes", "configuration"), (asked.Kind, asked.Given.Single().Answer, asked.Given.Single().By));
        Assert.Equal(
            [
                ("one", "Written by the engine: 'one' spent what was left of the run's budget before its reserve."),
                ("two", "Written by the engine: 'two' spent what was left of the run's budget before its reserve."),
            ],
            runner.Runs.Where(run => run.Attempt == 2).Select(run => (run.Spelling, run.Handoff)).OrderBy(run => run.Spelling, StringComparer.Ordinal));
    }

    /// <summary>
    /// A reason step whose runner outlives the pause's handoff turn - past the turn's bound and the drain's - keeps what it
    /// claimed until it answers: an always step of the pause's always phase that works in the same agent's tree waits on
    /// that claim and starts only once the old runner has answered, so two never write one worktree at once.
    /// </summary>
    [Fact]
    public async Task AReasonStepsRunnerThatOutlivesThePausesHandoffTurn_KeepsItsTreeHeldUntilItAnswers()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: make
                type: create-agent
                agent: builder
              - name: think
                type: reason
                agent: builder
                in: make
                access: write
                prompt: work.md
                outputs: work.json
                dependsOn: [make]
              - name: tidy
                type: build
                in: make
                always: true
                dependsOn: [make]
            """);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new FakeRunner();
        var thinking = runner.Hold("think", hearsTheStop: false);
        var tidyWaits = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var records = new RecordsWatch((_, snapshot, _, _) =>
        {
            if (snapshot.Steps.Any(step => step.Instance == "tidy" && step.WaitsOn.Contains(FlowWaits.Claim)))
            {
                tidyWaits.TrySetResult();
            }
        });
        var clock = new TimerClock();
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: records);

        var session = coordinator.RunAsync(cancel);
        await runner.StartedAsync("think");
        coordinator.RequestPause("command");

        // The agent gives no answer: the turn's bound passes, then the drain's, its runner still going.
        await clock.WaitingAsync().WaitAsync(TestBound.Hang, cancel);
        clock.Advance(TimeSpan.FromSeconds(180));
        await clock.WaitingAsync().WaitAsync(TestBound.Hang, cancel);
        clock.Advance(TimeSpan.FromSeconds(90));

        // The always step is drawn, and waits on the claim the old runner still holds - never started beside it.
        Assert.Null(await runner.Starts.EitherAsync("tidy", tidyWaits.Task, "'tidy' was never started, nor kept waiting"));
        Assert.DoesNotContain("tidy", runner.Started);

        // The old runner answers and gives its claim back: the always step runs, and the run stands paused.
        thinking.Done();
        var end = await coordinator.Ends(session);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Contains("tidy", runner.Started);
        Assert.Equal(
            (FlowInstanceState.Stopped, "engine"),
            (coordinator.Instances["think"].State, coordinator.Instances["think"].Handoff!.By));

        // Its attempt ended as its turn was over, and the answer that came after leaves that ending as it stands.
        var attempt = Assert.Single(coordinator.Instances["think"].Measure!.Attempts!);
        Assert.Equal<(string?, string?)>((nameof(FlowInstanceState.Stopped), "its runner did not end within 90 s of the stop"), (attempt.Outcome, attempt.Error));
    }

    /// <summary>
    /// A reason step a safe pause hands off whose runner never answers ends as its handoff turn is over - the turn's bound
    /// passed, then the drain's - in the step's own record and on its attempt's entry: stopped, its run closed there, saying
    /// its runner did not end, as a stop's drain says it. The resume's attempt is one more, beside it. Red where only the
    /// runner's answer ends such an attempt: its entry says no outcome and its run stays open, so every reader of the
    /// record - the run's report, its times - reads an attempt that runs for ever.
    /// </summary>
    [Fact]
    public async Task AHandedOffAttemptWhoseRunnerNeverAnswers_EndsAsItsTurnIsOver_SayingSo()
    {
        const string Deaf = "its runner did not end within 90 s of the stop";

        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        var cancel = TestContext.Current.CancellationToken;
        var clock = new TimerClock();
        var began = clock.GetUtcNow();
        var (harness, layout, records) = Kept(temp.Path, definition, clock);
        var runner = new FakeRunner();
        var thinking = runner.Hold("think", hearsTheStop: false);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: records);

            var session = coordinator.RunAsync(cancel);
            await runner.StartedAsync("think");
            coordinator.RequestPause("command");

            await clock.WaitingAsync().WaitAsync(TestBound.Hang, cancel);
            clock.Advance(TimeSpan.FromSeconds(180));
            await clock.WaitingAsync().WaitAsync(TestBound.Hang, cancel);
            clock.Advance(TimeSpan.FromSeconds(90));

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
        }

        var ended = began + TimeSpan.FromSeconds(270);
        var left = harness.OrchestrationStore.ReadStepRecord(layout.OwnStepRecordFile("think"))!;
        var entry = Assert.Single(left.Measure!.Attempts!);

        Assert.Equal((nameof(FlowInstanceState.Stopped), Deaf, (DateTimeOffset?)ended), (left.State, left.Error, left.FinishedAt));
        Assert.Equal((nameof(FlowInstanceState.Stopped), (int?)null, Deaf, (DateTimeOffset?)ended), (entry.Outcome, entry.Exit, entry.Error, entry.FinishedAt));
        Assert.Equal([new FlowStepSpan(began, ended)], entry.Runs!);

        var (_, _, again) = Kept(temp.Path, definition, clock);

        using (again)
        {
            var resumed = TestAdvice.Coordinator(
                definition,
                new FakeRunner(),
                new RunnerFacts(),
                clock,
                records: again,
                resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!));

            Assert.Equal(FlowRunStatus.Done, (await resumed.EndsAsync(cancel)).Status);
            Assert.Equal(
                new (int, string?, string?)[] { (1, nameof(FlowInstanceState.Stopped), Deaf), (2, nameof(FlowInstanceState.Done), null) },
                resumed.Instances["think"].Measure!.Attempts!.Select(attempt => (attempt.N, attempt.Outcome, attempt.Error)));
        }

        thinking.Done();
    }

    /// <summary>
    /// What an agent spends after the last record of the session that told it to end - it did not within the drain's bound of a
    /// pause, a stop or its time limit - is charged by the session that takes the run up, from its stored stream, once: not
    /// again by the one after. Until then its attempt says it owed, and the run's report that it may be missing. Red where such
    /// an attempt's session is taken to have been told every turn: the run's budget never counts what came after.
    /// </summary>
    /// <param name="ends">What told the agent to end.</param>
    [Theory]
    [InlineData("pause")]
    [InlineData("stop")]
    [InlineData("limit")]
    public async Task WhatAnAgentSpendsAfterItsSessionsLastRecord_IsChargedOnce_ByTheSessionThatTakesTheRunUp(string ends)
    {
        using var temp = new TempDirectory();
        var definition = Parse(Outliving("budget:\n  usd: 500\n"));
        var (harness, layout, clock) = await OutlivedAsync(temp.Path, definition, ends);

        var left = harness.OrchestrationStore.ReadSpeltFlow(layout)!;
        Assert.Equal((10, (bool?)true), (left.Spent.Usd, Think(left).SpendOwed));
        Assert.Contains(
            "think attempt 1: what it spent after its stop may be missing: it is counted as its runner ends, or as the run is resumed",
            FlowRunReport.Of(new FlowRunReportSource(layout, left, Definition: definition))["signals"]!.AsArray().Where(signal => signal!["kind"]!.GetValue<string>() == "spendOwed").Select(signal => signal!["said"]!.GetValue<string>()));

        foreach (var _ in new[] { 1, 2 })
        {
            await TakenUpAsync(harness, layout, temp.Path, definition, clock);

            var flow = harness.OrchestrationStore.ReadSpeltFlow(layout)!;
            Assert.Equal((50, 200L, null, 2), (flow.Spent.Usd, flow.Spent.Tokens, Think(flow).SpendOwed, Think(flow).Reports));
        }

        static FlowStepAttempt Think(FlowFile flow) => flow.Steps.Single(step => step.Instance == "think").Measure!.EntryOf(1)!;
    }

    /// <summary>
    /// What such an agent spent takes the run past its budget's reserve as if its session had counted it: the session that
    /// takes the run up asks of the budget before it starts the step again. Red where it is not charged, or charged once the
    /// step has started: the agent is paid for again past the reserve.
    /// </summary>
    [Fact]
    public async Task WhatAnAgentSpendsAfterItsSessionsLastRecord_PastTheReserve_IsAskedOfBeforeItsStepStartsAgain()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Outliving("budget:\n  usd: 55\n"));
        var (harness, layout, clock) = await OutlivedAsync(temp.Path, definition, "pause");
        var (started, asked) = await TakenUpAsync(harness, layout, temp.Path, definition, clock);

        Assert.Empty(started);
        Assert.Equal(["runBudget"], asked);
    }

    /// <summary>
    /// The handoff a later attempt's agent wrote stands, though the step's record says an earlier attempt, which failed, owes
    /// what it spent: that is charged at the resume, and the agent that goes on is given the later one's words. The record is
    /// marked by the row: in one session a later attempt waits on the tree of the agent the earlier one's runner still holds, and
    /// that runner's answer pays what is owed. Red where any attempt that owes takes back the handoff its step holds, whose it is
    /// not asked: the engine's own account then stands in the place of the agent's, which is lost.
    /// </summary>
    [Fact]
    public async Task TheHandoffOfALaterAttempt_Stands_AsAnEarlierOneIsChargedWhatItOwes()
    {
        using var temp = new TempDirectory();
        var cancel = TestContext.Current.CancellationToken;
        var definition = Parse(Outliving("budget:\n  usd: 500\n") + "    onFailure: pause\n");
        var clock = new TimerClock();
        var (harness, layout, records) = Kept(temp.Path, definition, clock);
        var second = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var runner = new FakeRunner()
            .Works("think", run =>
            {
                if (run.Attempt == 1)
                {
                    run.Events.Used(Turn(10));
                    return FlowStepResult.Ended(passed: false, HarnessExit.Incomplete, "it broke");
                }

                second.TrySetResult(run.Attempt);
                return null;
            })
            .HandsOff("think", "half way through");

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: records);
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(cancel)).Status);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "retry", null, out var refused), refused);

            var session = coordinator.RunAsync(cancel);
            Assert.Equal(2, await runner.Starts.Until(second.Task, "the second attempt never started"));
            coordinator.RequestPause("command");
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
        }

        var think = Assert.Single(harness.OrchestrationStore.ReadFlow(layout)!.Steps);
        var file = Path.Combine(layout.InstanceDirectory(harness.FileSystem, think.Instance, think.Agent), OrchestratorLayout.StepRecordFileName);
        var left = harness.OrchestrationStore.ReadStepRecord(file)!;
        Assert.Equal<(string, string?, string?, string?)>(
            (nameof(FlowInstanceState.Stopped), nameof(FlowInstanceState.Failed), nameof(FlowInstanceState.Stopped), "agent"),
            (left.State, left.Measure!.EntryOf(1)!.Outcome, left.Measure.EntryOf(2)!.Outcome, left.Handoff?.By));
        harness.OrchestrationStore.WriteStepRecord(file, left with { Measure = left.Measure.SpendStillOwed(1) });

        var (_, _, again) = Kept(temp.Path, definition, clock);
        var resumed = new FakeRunner();

        using (again)
        {
            var stream = new FlowCutAttempt(new FlowStepAttempt(0, Turns: 2), [Turn(10), Turn(40)], clock.GetUtcNow()) { LaunchBeganAt = clock.GetUtcNow() };
            var coordinator = TestAdvice.Coordinator(
                definition,
                resumed,
                new RunnerFacts(),
                clock,
                records: again,
                resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!),
                streamAccount: new Stored(stream));
            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(cancel)).Status);
        }

        Assert.Equal("half way through", Assert.Single(resumed.Runs).Handoff);
        var flow = harness.OrchestrationStore.ReadSpeltFlow(layout)!;
        Assert.Equal((50, null), (flow.Spent.Usd, flow.Steps.Single(step => step.Instance == "think").Measure!.EntryOf(1)!.SpendOwed));
    }

    /// <summary>An agent that answers after its stop, in the session that stopped it, owes nothing: every turn was told before its answer.</summary>
    [Fact]
    public async Task AnAgentThatAnswersAfterItsStop_InTheSessionThatStoppedIt_OwesNothing()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Outliving("budget:\n  usd: 500\n") + "  - name: tidy\n    type: build\n    always: true\n");
        var clock = new TimerClock();
        var (harness, layout, records) = Kept(temp.Path, definition, clock);
        var runner = new FakeRunner();
        var thinking = runner.Hold("think", hearsTheStop: false);
        var tidying = runner.Hold("tidy");

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: records);
            var session = coordinator.RunAsync(TestContext.Current.CancellationToken);
            await runner.StartedAsync("think");
            coordinator.RequestPause("command");
            await clock.WaitingAsync(TimeSpan.FromSeconds(180)).WaitAsync(TestBound.Hang, TestContext.Current.CancellationToken);
            await clock.AdvanceAsync(TimeSpan.FromSeconds(180));
            await clock.WaitingAsync(PointOfNoReturn.SafePauseDrain).WaitAsync(TestBound.Hang, TestContext.Current.CancellationToken);
            await clock.AdvanceAsync(PointOfNoReturn.SafePauseDrain);
            runner.Runs[0].Events.Used(Turn(40));
            thinking.Done();
            await runner.StartedAsync("tidy");
            tidying.Done();
            _ = await coordinator.Ends(session);
        }

        var flow = harness.OrchestrationStore.ReadSpeltFlow(layout)!;
        Assert.Equal((40, null), (flow.Spent.Usd, flow.Steps.Single(step => step.Instance == "think").Measure!.EntryOf(1)!.SpendOwed));
    }

    /// <summary>A run of one agent, <c>think</c>, that a pause, a stop or its time limit ends, with <paramref name="more"/> of the run's own keys.</summary>
    private static string Outliving(string more)
        => $"name: flow\n{more}steps:\n  - name: think\n    type: reason\n    prompt: work.md\n    outputs: work.json\n    timeoutMinutes: 1\n";

    /// <summary>One turn of 100 tokens that cost <paramref name="usd"/> dollars.</summary>
    private static FlowTurnSpend Turn(double usd) => new(new DssHarness.Core.Agents.AgentUsage(100, 0, 0, 0, 0, 0), usd);

    /// <summary>A session whose agent spent one turn, was told to end by <paramref name="ends"/>, and outlived it and the session.</summary>
    private static async Task<(HarnessFactory Harness, OrchestratorLayout Layout, TimerClock Clock)> OutlivedAsync(string directory, WorkflowDefinition definition, string ends)
    {
        var cancel = TestContext.Current.CancellationToken;
        var clock = new TimerClock();
        var (harness, layout, records) = Kept(directory, definition, clock);
        var runner = new FakeRunner();
        _ = runner.Hold("think", hearsTheStop: false);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: records);
            var session = coordinator.RunAsync(cancel);
            await runner.StartedAsync("think");
            runner.Runs[0].Events.Used(Turn(10));
            TimeSpan[] bounds = ends switch
            {
                "pause" => [TimeSpan.FromSeconds(180), PointOfNoReturn.SafePauseDrain],
                "stop" => [PointOfNoReturn.SafePauseDrain],
                _ => [TimeSpan.FromMinutes(1), PointOfNoReturn.SafePauseDrain],
            };

            if (ends == "pause")
            {
                coordinator.RequestPause("command");
            }
            else if (ends == "stop")
            {
                coordinator.RequestStop();
            }

            foreach (var bound in bounds)
            {
                await clock.WaitingAsync(bound).WaitAsync(TestBound.Hang, cancel);
                await clock.AdvanceAsync(bound);
            }

            _ = await coordinator.Ends(session);
        }

        return (harness, layout, clock);
    }

    /// <summary>The run taken up again, its agent's stored stream holding the turn its session counted and one of 40 dollars after it: the steps started, and the kinds of the questions open.</summary>
    private static async Task<(IReadOnlyList<string> Started, IReadOnlyList<string> Asked)> TakenUpAsync(
        HarnessFactory harness,
        OrchestratorLayout layout,
        string directory,
        WorkflowDefinition definition,
        TimerClock clock)
    {
        var (_, _, records) = Kept(directory, definition, clock);
        var runner = new FakeRunner();

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(
                definition,
                runner,
                new RunnerFacts(),
                clock,
                records: records,
                resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!),
                streamAccount: new Stored(new FlowCutAttempt(new FlowStepAttempt(0, Turns: 2), [Turn(10), Turn(40)], clock.GetUtcNow())));
            _ = await coordinator.EndsAsync(TestContext.Current.CancellationToken);
            return ([.. runner.Started], [.. coordinator.OpenQuestions.Select(question => question.Kind)]);
        }
    }

    /// <summary>The account of an agent's stored stream, as a row gives it.</summary>
    private sealed class Stored(FlowCutAttempt cut) : IFlowStreamAccount
    {
        /// <inheritdoc/>
        public string? Account(FlowStepRun run) => null;

        /// <inheritdoc/>
        public Task<FlowCutAttempt?> AttemptOf(FlowStepRun run, CancellationToken cancellationToken) => Task.FromResult<FlowCutAttempt?>(cut);
    }

    /// <summary>
    /// A reason step a pause was handing off as a stop came is stopped in its own record, its attempt ended there: the
    /// resume takes it up as one a stop ended, and its handoff says the run was stopped. Red where the stop leaves that
    /// record saying the step runs: the resume reads a step a crash cut off, and tells its agent the engine's process ended.
    /// </summary>
    [Fact]
    public async Task AHardStopWhileAHandoffIsWritten_LeavesTheStepsOwnRecordStopped_NeverOneACrashCutOff()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        var cancel = TestContext.Current.CancellationToken;

        // A clock that never fires the turn's bound unless moved: only the stop ends the turn.
        var clock = new TimerClock();
        var (harness, layout, records) = Kept(temp.Path, definition, clock);
        var runner = new FakeRunner();
        _ = runner.Hold("think");
        var turning = runner.HandoffHeld("think");

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: records);

            var session = coordinator.RunAsync(cancel);
            await runner.StartedAsync("think");
            coordinator.RequestPause("interrupt");
            await turning.WaitAsync(TestBound.Hang, cancel);
            coordinator.RequestStop();

            Assert.Equal(FlowRunStatus.Stopped, (await coordinator.Ends(session)).Status);
        }

        var left = harness.OrchestrationStore.ReadStepRecord(layout.OwnStepRecordFile("think"))!;

        Assert.Equal<(string, string?, FlowHandoffRecord?)>(
            (nameof(FlowInstanceState.Stopped), nameof(FlowInstanceState.Stopped), null),
            (left.State, Assert.Single(left.Measure!.Attempts!).Outcome, left.Handoff));

        var (_, _, again) = Kept(temp.Path, definition, clock);

        using (again)
        {
            var second = new FakeRunner();
            var resumed = TestAdvice.Coordinator(
                definition,
                second,
                new RunnerFacts(),
                clock,
                records: again,
                resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!));

            Assert.Equal(FlowRunStatus.Done, (await resumed.EndsAsync(cancel)).Status);
            Assert.Equal("Written by the engine: the run was stopped.", Assert.Single(second.Runs).Handoff);
        }
    }
}
