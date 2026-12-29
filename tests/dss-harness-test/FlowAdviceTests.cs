using System.Text.Json.Nodes;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Results;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>
/// The run's advisor: every question the engine raises is recommended on before a person is asked it - never in the
/// person's way - the budget's own among them; an answer, a pause and a stop each end an advice still running, what it
/// spent counted all the same. Over a fake advisor, in memory - and, where what an advice is given to spend is the
/// question, over the advisor runner itself and a fake client that holds each launch to its bound as a client does.
/// </summary>
public sealed class FlowAdviceTests
{
    /// <summary>Every bound a test of a session waits for: a session that hangs fails the test rather than the run's minutes.</summary>
    private static readonly TestBound Bound = TestBound.Hang;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>Parses a definition, refusing a file that does not read: these tests run one that does.</summary>
    private static WorkflowDefinition Parse(string text)
        => WorkflowFileParser.Parse("workflows/flow/flow.yml", text);

    /// <summary>The starts of the row's run, which everything it holds, and every wait of it, is of.</summary>
    private readonly StepStarts _starts = new();

    /// <summary>Waits until <paramref name="signal"/>, which the run's own work gives - a step or an asking begun, a step left waiting -, has come (<see cref="StepStarts.Until(Task, string)"/>).</summary>
    private RunWait<bool> Comes(TaskCompletionSource signal, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(signal))] string said = "")
        => _starts.Until(signal.Task, $"'{said}' never came");

    /// <summary>Waits until <paramref name="advisor"/> has been asked <paramref name="count"/> times.</summary>
    private RunWait<bool> AskedAsync(Advisor advisor, int count = 1)
        => _starts.Until(advisor.Reaches(count), $"the advisor was never asked {count} times");

    /// <summary>
    /// Waits until <paramref name="holds"/> holds, looked at now and as each change and each writing of the questions reaches
    /// <paramref name="records"/>, on the loop's own thread. One that reads the engine is begun before what brings it.
    /// </summary>
    private RunWait<bool> OnceAsync(Records records, Func<bool> holds, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(holds))] string said = "")
        => _starts.Until(records.Once(holds), $"no record written came with {said}");

    /// <summary>Waits until <paramref name="count"/> timers wait on <paramref name="clock"/>.</summary>
    private RunWait<bool> ArmedAsync(TimerClock clock, int count = 1)
        => _starts.Until(clock.WaitingAsync(count), $"{count} waits of the clock were never armed at once");

    /// <summary>Holds a call until its token ends, as the test's hand does (<see cref="StepStarts.Gate"/>), and goes on then, raising nothing.</summary>
    private async Task HeldUntilEndedAsync(CancellationToken token)
        => await ((Task)new StepStarts.Gate(_starts).Hand(token)).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

    /// <summary>A runner that answers each step as its test scripted it, saying each start to <paramref name="starts"/>.</summary>
    private sealed class FakeRunner(StepStarts starts) : IFlowStepRunner, IHoldsStepStarts
    {
        private readonly Dictionary<string, Func<FlowStepRun, Task<FlowStepResult>>> _scripts = new(StringComparer.Ordinal);

        /// <summary>Answers <paramref name="step"/> with one result, every time it is asked.</summary>
        public FakeRunner On(string step, FlowStepResult result)
        {
            _scripts[step] = _ => Task.FromResult(result);
            return this;
        }

        /// <summary>Answers <paramref name="step"/> by its script, which sees the whole run.</summary>
        public FakeRunner On(string step, Func<FlowStepRun, FlowStepResult> script)
        {
            _scripts[step] = run => Task.FromResult(script(run));
            return this;
        }

        /// <summary>Answers <paramref name="step"/> by its script, which sees the whole run and ends when the test lets it.</summary>
        public FakeRunner OnAsync(string step, Func<FlowStepRun, Task<FlowStepResult>> script)
        {
            _scripts[step] = script;
            return this;
        }

        /// <inheritdoc/>
        public StepStarts Starts => starts;

        /// <inheritdoc/>
        public Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
        {
            var script = _scripts.GetValueOrDefault(run.Step.Name, _ => Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success)));

            starts.Made(DssHarness.Core.Work.Uncounted(() => run.Spelling));

            return script(run);
        }

        /// <inheritdoc/>
        public Task<string?> HandoffAsync(FlowStepRun run, CancellationToken cancellationToken)
            => Task.FromResult<string?>(null);
    }

    /// <summary>The advisor as a fake: each asking answered as the test says, and every call kept with the token it was given.</summary>
    private sealed class Advisor : IFlowAdvisorRunner
    {
        private readonly Func<FlowAdvisorCall, int, CancellationToken, Task<FlowAdvice>> _answer;
        private readonly List<(int Count, TaskCompletionSource Reached)> _waits = [];

        /// <summary>Every asking, in order.</summary>
        public List<FlowAdvisorCall> Asked { get; } = [];

        /// <summary>The token of every asking, in order.</summary>
        public List<CancellationToken> Tokens { get; } = [];

        public Advisor(Func<FlowAdvisorCall, Task<FlowAdvice>> answer) => _answer = (call, _, _) => answer(call);

        public Advisor(Func<FlowAdvisorCall, CancellationToken, Task<FlowAdvice>> answer) => _answer = (call, _, token) => answer(call, token);

        /// <summary>
        /// An advisor whose answer turns on which asking it is, from 1: its place in <see cref="Asked"/>, taken as the asking is
        /// kept there and so before anything is told it was made. An answer that counted for itself would count only as its own
        /// thread of the pool came to it - where the session lets go of the first asking, after the next session's was made.
        /// </summary>
        public Advisor(Func<FlowAdvisorCall, int, CancellationToken, Task<FlowAdvice>> answer) => _answer = answer;

        /// <summary>Ends once <paramref name="count"/> askings were made.</summary>
        public Task Reaches(int count)
        {
            lock (Asked)
            {
                if (Asked.Count >= count)
                {
                    return Task.CompletedTask;
                }

                var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _waits.Add((count, reached));
                return reached.Task;
            }
        }

        /// <inheritdoc/>
        public Task<FlowAdvice> AdviseAsync(FlowAdvisorCall call, CancellationToken cancellationToken)
        {
            int at;

            lock (Asked)
            {
                Asked.Add(call);
                at = Asked.Count;
                Tokens.Add(cancellationToken);

                foreach (var (_, reached) in _waits.Where(wait => wait.Count <= Asked.Count))
                {
                    _ = reached.TrySetResult();
                }
            }

            return _answer(call, at, cancellationToken);
        }
    }

    /// <summary>
    /// An advisor that runs until its token ends it, as the real one does - spending as it goes - and answers then with
    /// what it spent, once the test lets its runner end.
    /// </summary>
    private sealed class HeldAdvisor(StepStarts starts)
    {
        /// <summary>Lets an ended asking's runner end: until then it is still being torn down.</summary>
        public StepStarts.Gate TornDown { get; } = new(starts);

        /// <summary>Completes once an asking's token has ended it.</summary>
        public TaskCompletionSource Ended { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Whether an asking's runner has ended.</summary>
        public bool RunnerEnded { get; private set; }

        public async Task<FlowAdvice> AdviseAsync(CancellationToken token)
        {
            try
            {
                await new StepStarts.Gate(starts).Hand(token);
            }
            catch (OperationCanceledException)
            {
                Ended.TrySetResult();
            }

            await TornDown.Hand();
            RunnerEnded = true;
            return new FlowAdvice(null, null, null, Directory: "steps/think/advice/1", NotObtained: "the asking was ended before the advisor answered", Usd: 0.02, Tokens: 1500);
        }
    }

    /// <summary>The runners a workflow names, as a test answers them.</summary>
    private sealed class RunnerFacts : IFlowRunnerFacts
    {
        /// <inheritdoc/>
        public bool WritesTree(string runner) => false;
    }

    /// <summary>
    /// The run's records as a test reads them: the last snapshot written, every change in order with what its record said
    /// and when the run's state said it began stopping, the answers refused as last written, and a
    /// signal for the first of them that leaves what a row waits for (<see cref="Once"/>).
    /// </summary>
    private sealed class Records : IFlowRecords
    {
        private readonly List<FlowChangeKind> _kinds = [];
        private readonly List<(FlowChangeKind Kind, string? Detail, DateTimeOffset? StoppingSince)> _writes = [];
        private readonly List<(FlowChangeKind Kind, string? To)> _states = [];
        private readonly List<(Func<bool> Holds, TaskCompletionSource Held)> _waits = [];

        /// <summary>The run as the last change wrote it.</summary>
        public FlowSnapshot? Last { get; private set; }

        /// <summary>Every change written, in order: its kind, what its record said, and the stop its state said was in force.</summary>
        public IReadOnlyList<(FlowChangeKind Kind, string? Detail, DateTimeOffset? StoppingSince)> Writes
        {
            get
            {
                lock (_kinds)
                {
                    return [.. _writes];
                }
            }
        }

        /// <summary>Every change written, in order: its kind, and the state it says its step went to, where it says one.</summary>
        public IReadOnlyList<(FlowChangeKind Kind, string? To)> States
        {
            get
            {
                lock (_kinds)
                {
                    return [.. _states];
                }
            }
        }

        /// <summary>Ends once <paramref name="holds"/> holds: looked at now, and after each change and each writing of the questions, on the thread that writes it.</summary>
        public Task Once(Func<bool> holds)
        {
            lock (_kinds)
            {
                if (holds())
                {
                    return Task.CompletedTask;
                }

                var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _waits.Add((holds, held));
                return held.Task;
            }
        }

        /// <summary>Ends each wait whose condition holds now (<see cref="Once"/>), none looked at again.</summary>
        private void Look()
        {
            lock (_kinds)
            {
                _ = _waits.RemoveAll(wait => wait.Holds() && wait.Held.TrySetResult());
            }
        }

        /// <summary>Every answer handed over that the run refused, as the questions were last written.</summary>
        public IReadOnlyList<FlowRefusedAnswer> Refused { get; private set; } = [];

        /// <summary>Whether a change of <paramref name="kind"/> was written.</summary>
        public bool Saw(FlowChangeKind kind) => Count(kind) > 0;

        /// <summary>How many changes of <paramref name="kind"/> were written.</summary>
        public int Count(FlowChangeKind kind)
        {
            lock (_kinds)
            {
                return _kinds.Count(written => written == kind);
            }
        }

        /// <summary>What a write of a change raises instead of being written, by its kind; null writes it.</summary>
        public Func<FlowChangeKind, Exception?>? Fails { get; init; }

        private readonly StepsOwed _owed = new();

        /// <inheritdoc/>
        public bool Owes(string instance) => _owed.Owes(instance);

        public void Write(FlowChangeKind kind, FlowSnapshot snapshot, string? instance = null, string? from = null, string? to = null, int? attempt = null, string? detail = null)
        {
            if (Fails?.Invoke(kind) is { } failure)
            {
                throw _owed.Refused(instance, failure);
            }

            _owed.Written(instance);

            lock (_kinds)
            {
                _kinds.Add(kind);
                _writes.Add((kind, detail, snapshot.StoppingSince));
                _states.Add((kind, to));
            }

            Last = snapshot.Said();
            Writing?.Invoke(kind, snapshot.Said(instance), to);
            Look();
        }

        /// <summary>What a test does as each change is written, on the loop's thread: its kind, the instance it is about, by its spelling, and the state it says that went to; null for nothing.</summary>
        public Action<FlowChangeKind, string?, string?>? Writing { get; init; }

        public void Question(IReadOnlyList<FlowQuestionEntry> questions, IReadOnlyList<FlowRefusedAnswer>? refused)
        {
            if (QuestionFails?.Invoke() is { } failure)
            {
                throw failure;
            }

            Refused = refused ?? [];
            Look();
        }

        /// <summary>What a write of the questions raises instead of being written; null, or none given, writes them.</summary>
        public Func<Exception?>? QuestionFails { get; init; }

        public void Updates(FlowUpdatesFile updates)
        {
        }

        public void AffectedTests(FlowInstanceTree ids, IReadOnlyList<FlowAffectedTests> entries, IReadOnlyList<string> unknownsSaid)
        {
        }
    }

    /// <summary>
    /// One reason step under the run's advisor, with <paramref name="budget"/> where one is given, and the input the
    /// advisor runner's prompt reads (<c>request</c>) where <paramref name="input"/> says so.
    /// </summary>
    private static WorkflowDefinition Advised(string? budget = null, bool input = false)
        => Parse($"""
            name: flow
            advisor:
              agent: advisor
              prompt: prompts/recommend.md
              tier: best{(budget is null ? string.Empty : $"\nbudget:\n  {budget}")}{(input ? "\ninputs:\n  - name: request" : string.Empty)}
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
            """);

    /// <summary>The step's first attempt reaches its turns, a question the engine raises; every later one passes.</summary>
    private FakeRunner AtItsTurnsFirst()
        => new FakeRunner(_starts).On("think", run => run.Attempt == 1
            ? FlowStepResult.AtLimit("turns", "12 turns") with { StoredConversation = true }
            : FlowStepResult.Ended(passed: true, HarnessExit.Success));

    /// <summary>
    /// A question the engine raises is recommended on before a person is left with it: the recommendation marked
    /// sought while the advisor runs, then given with the answer it recommends, who wrote it and where its records
    /// are - and the person's answer still settles the question, whatever was recommended.
    /// </summary>
    [Fact]
    public async Task AQuestionTheEngineRaises_IsRecommendedOn_BeforeAPersonIsLeftWithIt()
    {
        var gate = new StepStarts.Gate<FlowAdvice>(_starts);
        var advisor = new Advisor(_ => gate.Hand());
        var coordinator = TestAdvice.Coordinator(Advised(), AtItsTurnsFirst(), new RunnerFacts(), new JumpingClock(), advisor: advisor);

        var session = coordinator.RunAsync(Token);

        // The question is raised at once, its recommendation marked sought; the session does not end while the
        // advisor runs.
        await AskedAsync(advisor);

        var open = coordinator.OpenQuestions.Single();
        var call = advisor.Asked.Single();

        Assert.Equal("sought", open.Recommendation.State);
        Assert.Equal(("think", "turnLimit", "a1"), (call.Spelling, call.Kind, call.Agent));
        Assert.Equal("(orchestrator 'flow' has no recommendations file: no bar was written for this repository)", call.Bar);
        Assert.False(session.IsCompleted);

        gate.SetResult(new FlowAdvice("more", "the step was nearly done", null, Model: "claude-opus-5-5", Directory: "steps/think/advice/1", Usd: 0.01, Tokens: 900));

        var end = await coordinator.Ends(session);
        var advised = coordinator.OpenQuestions.Single();

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Equal(
            new FlowRecommendation("given", "more", null, "the step was nearly done", "advisor", "advisor", "claude-opus-5-5", "steps/think/advice/1"),
            advised.Recommendation);

        // The person's answer settles it, whatever was recommended.
        Assert.True(coordinator.TryAnswer(advised.Id, "fail", null, out _));
        end = await coordinator.EndsAsync(Token);

        Assert.Equal(FlowRunStatus.Failed, end.Status);
    }

    /// <summary>
    /// An advisor is given the run's own values its prompt reads, and no other: its prompt is read where the question is
    /// raised, and each <c>run.&lt;name&gt;</c> it reads is made there once, however often it is read - so a prompt that
    /// never names <c>run.ran</c> never has every check the run ran spelt for it. A prompt that reads <c>run</c> with no
    /// name after it - one changed after the check, which refuses it - is given none: its fill refuses it. Red where the
    /// run's values are made whole for every advisor, whatever its prompt reads.
    /// </summary>
    [Fact]
    public async Task TheRunsValuesAnAdvisorIsGiven_AreThoseItsPromptReads_EachMadeOnce()
    {
        var named = (await AskedWith("red: {run.red}; run {run.name}; red again: {run.red}")).Prompt.Values;

        Assert.Equal(["red", "name"], named.Made);
        Assert.Equal(FlowChecks.None, named.Of("red")!.GetValue<string>());
        Assert.Empty((await AskedWith("the run: {run}")).Prompt.Values.Made);

        // The asking of a run whose advisor's prompt is the text given, as the advisor was handed it.
        async Task<FlowAdvisorCall> AskedWith(string prompt)
        {
            var advisor = new Advisor(_ => Task.FromResult(new FlowAdvice("more", "the step was nearly done", null, Model: "claude-opus-5-5", Directory: "steps/think/advice/1", Usd: 0.01, Tokens: 900)));
            var coordinator = TestAdvice.Coordinator(
                Advised(),
                AtItsTurnsFirst(),
                new RunnerFacts(),
                new JumpingClock(),
                workflowFile: (_, named) => named == "prompts/recommend.md" ? prompt : "Do the work.",
                advisor: advisor);

            var end = await coordinator.EndsAsync(Token);
            var call = advisor.Asked.Single();

            Assert.Equal(FlowRunStatus.Paused, end.Status);
            Assert.Equal(prompt, call.Prompt.Text);

            return call;
        }
    }

    /// <summary>
    /// An advisor is handed the inputs where its prompt reads <c>input</c>, and none where it does not: the run's own input
    /// an <c>amend</c> block names is made of every amendment the run took, so a run whose questions are many and whose
    /// amendments are many would make it whole at each question, a prompt that never reads it among them. A prompt reads
    /// <c>input</c> on either side of a placeholder's operator, as its fill parses the placeholder. Red where the inputs are
    /// made for every advisor, whatever its prompt reads, or where a placeholder is read whole as one dotted name.
    /// </summary>
    [Fact]
    public async Task TheInputsAnAdvisorIsHanded_AreThoseOfARunWhosePromptReadsThem_AndNoneOtherwise()
    {
        Assert.Equal("build the tool", (await AskedWith("for {input.request}")).Inputs["request"]?.GetValue<string>());
        Assert.Equal("build the tool", (await AskedWith("for {question.problem ?? input.request}")).Inputs["request"]?.GetValue<string>());
        Assert.Empty((await AskedWith("recommend an answer to {question.problem}")).Inputs);

        // The asking of a run started with a request, whose advisor's prompt is the text given, as the advisor was handed it.
        async Task<FlowAdvisorCall> AskedWith(string prompt)
        {
            var advisor = new Advisor(_ => Task.FromResult(new FlowAdvice("more", "the step was nearly done", null, Model: "claude-opus-5-5", Directory: "steps/think/advice/1", Usd: 0.01, Tokens: 900)));
            var coordinator = TestAdvice.Coordinator(
                Advised(input: true),
                AtItsTurnsFirst(),
                new RunnerFacts(),
                new JumpingClock(),
                inputs: new Dictionary<string, string>(StringComparer.Ordinal) { ["request"] = "build the tool" },
                workflowFile: (_, named) => named == "prompts/recommend.md" ? prompt : "Do the work.",
                advisor: advisor);

            var end = await coordinator.EndsAsync(Token);

            Assert.Equal(FlowRunStatus.Paused, end.Status);
            return advisor.Asked.Single();
        }
    }

    /// <summary>
    /// An advisor's prompt and the run's values it reads are one value from one maker (<see cref="FlowRunValues.KeptFor"/>):
    /// the prompt as read, with each value it reads made once there, and a read of a value it does not read refused, never
    /// made after - so no prompt is handed with values made for another. Red where the kept values make one on a later read.
    /// </summary>
    [Fact]
    public void AnAdvisorsPrompt_IsKeptWithTheValuesItReads_AndNoOther()
    {
        var made = new List<string>();
        var prompt = new FlowRunValues(name =>
        {
            made.Add(name);
            return name;
        }).KeptFor("run {run.name}, again {run.name}");

        Assert.Equal("run {run.name}, again {run.name}", prompt.Text);
        Assert.Equal(["name"], prompt.Values.Made);
        Assert.Equal(["name"], made);
        Assert.Equal("name", prompt.Values.Of("name")!.GetValue<string>());
        Assert.Equal(
            "'{run.red}' was not made where the question was raised: the prompt read there does not read it",
            Assert.Throws<UnresolvedReadException>(() => prompt.Values.Of("red")).Message);
        Assert.Equal(["name"], made);
    }

    /// <summary>
    /// An advisor's prompt makes each value of the run's it reads on any side of a placeholder's operator, each placeholder read
    /// as its fill parses it (<see cref="WorkflowExpressions.FilledReads"/>): the fill reads whichever side the run takes, so a
    /// value on the right of a ?? is made where the question is raised too, never refused as unmade when the advisor fills
    /// it; and a placeholder the grammar refuses makes nothing, for its fill refuses it. Red where the prompt's placeholders
    /// are read whole as one dotted name each.
    /// </summary>
    [Fact]
    public void AnAdvisorsPrompt_MakesTheRunsValues_ItReadsOnEitherSideOfAPlaceholdersOperator()
    {
        var made = new List<string>();
        var prompt = new FlowRunValues(name =>
        {
            made.Add(name);
            return name;
        }).KeptFor("{question.problem ?? run.status}\n{run.name ?? run.failed}\n{run[x]}");

        Assert.Equal(["status", "name", "failed"], prompt.Values.Made);
        Assert.Equal(["status", "name", "failed"], made);
        Assert.Equal("status", prompt.Values.Of("status")!.GetValue<string>());
    }

    /// <summary>
    /// An answer given while the advisor still runs ends the asking: the advisor's token is ended, the question says the
    /// asking was ended, what the asking spent is counted against the run's budget all the same, the asking step's next
    /// attempt starts only once the advice's runner has ended - never beside it in the place the step works - and the
    /// run goes on with the answer.
    /// </summary>
    [Fact]
    public async Task AnAnswerWhileTheAdvisorRuns_EndsTheAsking_AndTheStepWaitsForItsRunner()
    {
        var held = new HeldAdvisor(_starts);
        var advisor = new Advisor((_, token) => held.AdviseAsync(token));
        var secondStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bool? secondBesideTheAdvice = null;
        var runner = new FakeRunner(_starts).On("think", run =>
        {
            if (run.Attempt == 1)
            {
                return FlowStepResult.AtLimit("turns", "12 turns") with { StoredConversation = true };
            }

            secondBesideTheAdvice = !held.RunnerEnded;
            secondStarted.TrySetResult();
            return FlowStepResult.Ended(passed: true, HarnessExit.Success);
        });
        var records = new Records();
        var heldBack = new TaskCompletionSource<IReadOnlyList<string>>(TaskCreationOptions.RunContinuationsAsynchronously);

        // A clock that never passes the bound on the advice's runner on its own: the runner is torn down within it. The
        // step is left waiting only once its question was answered: its first attempt started at once.
        var coordinator = TestAdvice.Coordinator(
            Advised(),
            runner,
            new RunnerFacts(),
            new TimerClock(),
            records: records,
            advisor: advisor,
            leftWaiting: (instance, waitsOn) =>
            {
                if (string.Equals(instance.Spelling, "think", StringComparison.Ordinal))
                {
                    _ = heldBack.TrySetResult(waitsOn);
                }
            });

        var session = coordinator.RunAsync(Token);
        await AskedAsync(advisor);
        var open = coordinator.OpenQuestions.Single();

        // The person answers retry through the session, as the inbox hands an answer over.
        _ = await coordinator.Weighed(coordinator.OfferAnswerAsync(open.Id, "retry"));
        await Comes(held.Ended);

        // The step does not start again while the advice's runner is still being torn down: the loop leaves it waiting on
        // the advice's end before the runner is let go.
        Assert.Equal([FlowWaits.Advice], await _starts.Until(heldBack.Task, "the step was never left waiting"));
        Assert.False(secondStarted.Task.IsCompleted);
        held.TornDown.SetResult();

        var end = await coordinator.Ends(session);
        var answered = coordinator.Questions.Single(question => question.Id == open.Id);

        Assert.True(advisor.Tokens.Single().IsCancellationRequested);
        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.False(secondBesideTheAdvice);
        Assert.Equal("retry", answered.Given.Single().Answer);
        Assert.Equal(
            new FlowRecommendation("cancelled", Why: "no recommendation: the question was answered by a person while the advisor ran, and its asking was ended"),
            answered.Recommendation);
        Assert.Equal((0.02, 1500L), (records.Last!.Spent.Usd, records.Last.Spent.Tokens));
    }

    /// <summary>
    /// An ended asking whose runner never ends is waited for no longer than a stopped step's runner is: once the drain's
    /// bound of its end passes it is let go of - the asking step's next attempt starts, and what the asking spent is not
    /// counted, for it never answered.
    /// </summary>
    [Fact]
    public async Task AnEndedAskingWhoseRunnerNeverEnds_IsLetGoOfAtTheDrainsBound()
    {
        var held = new HeldAdvisor(_starts);
        var advisor = new Advisor((_, token) => held.AdviseAsync(token));
        var secondStarted = false;
        var runner = new FakeRunner(_starts).On("think", run =>
        {
            if (run.Attempt == 1)
            {
                return FlowStepResult.AtLimit("turns", "12 turns") with { StoredConversation = true };
            }

            secondStarted = true;
            return FlowStepResult.Ended(passed: true, HarnessExit.Success);
        });
        var records = new Records();
        var clock = new TimerClock();
        var coordinator = TestAdvice.Coordinator(Advised(), runner, new RunnerFacts(), clock, records: records, advisor: advisor);

        var session = coordinator.RunAsync(Token);
        await AskedAsync(advisor);
        var open = coordinator.OpenQuestions.Single();

        _ = await coordinator.Weighed(coordinator.OfferAnswerAsync(open.Id, "retry"));
        await Comes(held.Ended);

        // The step waits for the advice's runner while the bound stands.
        await ArmedAsync(clock);
        Assert.False(session.IsCompleted);
        Assert.False(secondStarted);

        // The bound passes with the runner still going: the asking is let go of, and the step goes on.
        clock.Advance(TimeSpan.FromSeconds(90));
        var end = await coordinator.Ends(session);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal((2, FlowInstanceState.Done), (coordinator.Instances["think"].Attempt, coordinator.Instances["think"].State));
        Assert.False(held.RunnerEnded);
        Assert.Equal((0.0, 0L), (records.Last!.Spent.Usd, records.Last.Spent.Tokens));
        held.TornDown.SetResult();
    }

    /// <summary>
    /// An advice works in the tree of the agent the asking step works in, and holds it until the loop has read its end, though the
    /// asking step holds nothing while it waits: a step that works as the same agent - here one that goes on with the same
    /// reading step's work, whose start brings that tree to the main checkout's HEAD - waits on the claim while the advice
    /// runs, though the run's reasoning slots have room, and starts once the advice has ended, never under it.
    /// </summary>
    [Fact]
    public async Task AnAdvice_HoldsTheTreeItWorksIn_SoAStepWorkingAsTheSameAgentStartsOnceItHasEnded()
    {
        var definition = Parse("""
            name: flow
            maxReasoningAgents: 4
            advisor:
              agent: advisor
              prompt: prompts/recommend.md
              tier: best
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
              - name: again
                type: reason
                resume: think
                prompt: work.md
                outputs: work.json
                dependsOn: [think]
              - name: more
                type: reason
                resume: think
                prompt: work.md
                outputs: work.json
                dependsOn: [think]
            """);
        var gate = new StepStarts.Gate<FlowAdvice>(_starts);
        var advisor = new Advisor(_ => gate.Hand());
        var moreStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runner = new FakeRunner(_starts)
            .On("again", FlowStepResult.AtLimit("turns", "12 turns") with { StoredConversation = true })
            .On("more", _ =>
            {
                moreStarted.TrySetResult();
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });
        var heldBack = new TaskCompletionSource<IReadOnlyList<string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        FlowCoordinator coordinator = null!;
        coordinator = TestAdvice.Coordinator(
            definition,
            runner,
            new RunnerFacts(),
            new JumpingClock(),
            advisor: advisor,
            leftWaiting: (instance, waitsOn) =>
            {
                // Once again has paused on its question, nothing but its advice can hold the tree more works in.
                if (string.Equals(instance.Spelling, "more", StringComparison.Ordinal) && coordinator.Instances["again"].State is FlowInstanceState.Paused)
                {
                    _ = heldBack.TrySetResult(waitsOn);
                }
            });

        var session = coordinator.RunAsync(Token);
        await AskedAsync(advisor);

        // The advice works in the agent think made, which more works as too: the loop leaves more waiting on the claim,
        // never starting it beside the advice.
        Assert.Equal([FlowWaits.Claim], await _starts.Until(heldBack.Task, "the step was never left waiting"));
        Assert.False(moreStarted.Task.IsCompleted);
        Assert.Equal((coordinator.Instances["think"].Made, "again"), (advisor.Asked.Single().Agent, advisor.Asked.Single().Spelling));
        Assert.Equal((FlowInstanceState.Paused, FlowInstanceState.NotStarted), (coordinator.Instances["again"].State, coordinator.Instances["more"].State));

        gate.SetResult(new FlowAdvice("more", "the step was nearly done", null, Model: "claude-opus-5-5", Directory: "steps/again/advice/1"));
        await Comes(moreStarted);
        var end = await coordinator.Ends(session);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["more"].State);
        Assert.Equal(coordinator.Instances["think"].Made, coordinator.Instances["more"].WorksIn);
    }

    /// <summary>
    /// The advice of a commit step's question reads the live main checkout, and holds read on it until the loop has read its
    /// end: a step that writes the main tree waits on the claim meanwhile, and starts once the advice has ended. Red where the
    /// engine holds nothing for it.
    /// </summary>
    [Fact]
    public async Task ACommitStepsAdvice_HoldsTheMainTree_SoAStepThatWritesItStartsOnceItHasEnded()
    {
        var definition = Parse("""
            name: flow
            advisor:
              agent: advisor
              prompt: prompts/recommend.md
              tier: best
            steps:
              - name: save
                type: commit
              - name: also
                type: commit
            """);
        var gate = new StepStarts.Gate<FlowAdvice>(_starts);
        var advisor = new Advisor(_ => gate.Hand());
        var alsoStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runner = new FakeRunner(_starts)
            .On("save", FlowStepResult.AtLimit("turns", "12 turns") with { StoredConversation = true })
            .On("also", _ =>
            {
                alsoStarted.TrySetResult();
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });
        var heldBack = new TaskCompletionSource<IReadOnlyList<string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        FlowCoordinator coordinator = null!;
        coordinator = TestAdvice.Coordinator(
            definition,
            runner,
            new RunnerFacts(),
            new JumpingClock(),
            advisor: advisor,
            leftWaiting: (instance, waitsOn) =>
            {
                // Once save has asked, nothing but its advice can hold the main tree.
                if (string.Equals(instance.Spelling, "also", StringComparison.Ordinal) && coordinator.Instances["save"].State is FlowInstanceState.Paused)
                {
                    _ = heldBack.TrySetResult(waitsOn);
                }
            });

        var session = coordinator.RunAsync(Token);
        await AskedAsync(advisor);

        Assert.Equal([FlowWaits.Claim], await _starts.Until(heldBack.Task, "the step was never left waiting"));
        Assert.False(alsoStarted.Task.IsCompleted);

        gate.SetResult(new FlowAdvice("retry", "the hook was mended", null, Model: "claude-opus-5-5", Directory: "steps/save/advice/1"));
        await Comes(alsoStarted);
        _ = await coordinator.Ends(session);

        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["also"].State);
    }

    /// <summary>
    /// The advisor of a commit step that waits for room on the disk holds no fold back: one goes through and frees the room, and the advisor goes on and holds the main tree
    /// again. Red where it keeps its hold, and the two wait for each other.
    /// </summary>
    [Fact]
    public async Task ACommitStepsAdvisorThatWaitsForTheDisk_LetsAFoldThrough_WhichFreesIt()
    {
        var definition = Parse("""
            name: flow
            advisor:
              agent: advisor
              prompt: prompts/recommend.md
              tier: best
            steps:
              - name: save
                type: commit
              - name: also
                type: commit
              - name: then
                type: commit
                dependsOn: [also]
            """);
        var gate = new StepStarts.Gate<FlowAdvice>(_starts);
        var advisor = new Advisor(_ => gate.Hand());
        var heldBack = new TaskCompletionSource<IReadOnlyList<string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var folded = false;
        var runner = new FakeRunner(_starts)
            .On("save", FlowStepResult.AtLimit("turns", "12 turns") with { StoredConversation = true })
            .On("also", _ =>
            {
                // The fold frees the room, and the advisor goes on.
                Volatile.Write(ref folded, true);
                advisor.Asked.Single().Waits!(null);
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });
        var coordinator = TestAdvice.Coordinator(
            definition,
            runner,
            new RunnerFacts(),
            new JumpingClock(),
            advisor: advisor,
            leftWaiting: (instance, waitsOn) =>
            {
                if (string.Equals(instance.Spelling, "then", StringComparison.Ordinal) && Volatile.Read(ref folded))
                {
                    _ = heldBack.TrySetResult(waitsOn);
                }
            });

        var session = coordinator.RunAsync(Token);
        await AskedAsync(advisor);
        advisor.Asked.Single().Waits!("it waits for the disk");

        Assert.Equal([FlowWaits.Claim], await _starts.Until(heldBack.Task, "the step after the fold was never left waiting"));
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["also"].State);

        gate.SetResult(new FlowAdvice("retry", "the hook was mended", null, Model: "claude-opus-5-5", Directory: "steps/save/advice/1"));
        _ = await coordinator.Ends(session);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["then"].State);
    }

    /// <summary>
    /// An advisor that waits for room on the disk in an agent's tree keeps that tree alone, for it stands in it: the deletion of another agent, which frees the room, goes through
    /// meanwhile. Red where the wait holds up what ends it.
    /// </summary>
    [Fact]
    public async Task AnAdvisorThatWaitsInAnAgentsTree_LetsTheDeletionThatFreesRoomThrough()
    {
        var definition = Parse("""
            name: flow
            advisor:
              agent: advisor
              prompt: prompts/recommend.md
              tier: best
            steps:
              - name: make-x
                type: create-agent
                agent: worker.md
              - name: make-y
                type: create-agent
                agent: worker.md
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                in: make-x
              - name: work
                type: build
                in: make-y
              - name: delete-y
                type: delete-agent
                of: make-y
                dependsOn: [work]
            """);
        var gate = new StepStarts.Gate<FlowAdvice>(_starts);
        var advisor = new Advisor(_ => gate.Hand());
        var work = new StepStarts.Gate<FlowStepResult>(_starts);
        var records = new Records();
        var runner = new FakeRunner(_starts)
            .On("think", FlowStepResult.AtLimit("turns", "12 turns") with { StoredConversation = true })
            .OnAsync("work", _ => work.Hand())
            .On("delete-y", _ =>
            {
                advisor.Asked[0].Waits!(null);
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: records, advisor: advisor);

        // Its end is waited for, not its start: a stop between the two would leave it stopped.
        var deleted = OnceAsync(records, () => coordinator.Instances.TryGetValue("delete-y", out var gone) && gone.State == FlowInstanceState.Done);

        var session = coordinator.RunAsync(Token);
        await AskedAsync(advisor);
        advisor.Asked[0].Waits!("it waits for the disk");
        work.SetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
        await deleted;

        gate.SetResult(new FlowAdvice("more", "nearly done", null, Model: "claude-opus-5-5", Directory: "steps/think/advice/1"));
        coordinator.RequestStop();
        _ = await coordinator.Ends(session);
    }

    /// <summary>
    /// An advisor that itself waits for room on the disk frees none: a step that waits for some beside it is told so, and so are other runs of the machine; once it goes on, it may again.
    /// Red where it counts as at work: the two would wait for each other until a person answers.
    /// </summary>
    [Fact]
    public async Task AnAdvisorThatWaitsForTheDisk_IsNothingThatFreesSome()
    {
        const string Waits = "room on the disk: one more copy needs ~3 GiB; 1 GiB free on '/data'";
        var definition = Parse("""
            name: flow
            advisor:
              agent: advisor
              prompt: prompts/recommend.md
              tier: best
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
              - name: arms
                type: check-mutations
                base: HEAD
            """);
        var gate = new StepStarts.Gate<FlowAdvice>(_starts);
        var advisor = new Advisor(_ => gate.Hand());
        var arms = new StepStarts.Gate<FlowStepResult>(_starts);
        FlowStepRun? swept = null;
        var sweeping = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runner = new FakeRunner(_starts)
            .On("think", FlowStepResult.AtLimit("turns", "12 turns") with { StoredConversation = true })
            .OnAsync("arms", run =>
            {
                swept = run;
                sweeping.TrySetResult();
                return arms.Hand();
            });
        var trees = new FlowCoordinatorTests.Trees(1);
        var facts = Substitute.For<IFlowRunnerFacts>();
        _ = facts.TreeRoom.Returns(trees);
        var coordinator = TestAdvice.Coordinator(definition, runner, facts, new TimerClock(), advisor: advisor);

        var session = coordinator.RunAsync(Token);
        await AskedAsync(advisor);
        await Comes(sweeping);
        Assert.True(await trees.Told(_starts, "the run never said that it is at work"));

        swept!.Events.Held([Waits], []);
        advisor.Asked[0].Waits!("it waits for the disk");
        Assert.False(await trees.Told(_starts, "the run never said that nothing of it is at work"));
        Assert.False(swept.OthersFreeTheDisk!());

        advisor.Asked[0].Waits!(null);
        Assert.True(await trees.Told(_starts, "the run never said that it is at work again"));
        Assert.True(swept.OthersFreeTheDisk());

        gate.SetResult(new FlowAdvice("more", "nearly done", null, Model: "claude-opus-5-5", Directory: "steps/think/advice/1"));
        arms.SetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
        coordinator.RequestStop();
        _ = await coordinator.Ends(session);
    }

    /// <summary>
    /// A question says what its advisor waits for while it waits, and that a recommendation is sought once it goes on; one said late, its asking over, comes over nothing.
    /// </summary>
    [Fact]
    public async Task WhatAnAdvisorWaitsFor_IsSaidInItsQuestion_UntilItGoesOn_AndNeverOverItsRecommendation()
    {
        var gate = new StepStarts.Gate<FlowAdvice>(_starts);
        var advisor = new Advisor(_ => gate.Hand());
        var records = new Records();
        var coordinator = TestAdvice.Coordinator(Advised(), AtItsTurnsFirst(), new RunnerFacts(), new JumpingClock(), records: records, advisor: advisor);
        string? Why() => coordinator.OpenQuestions.Single().Recommendation.Why;

        var session = coordinator.RunAsync(Token);
        await AskedAsync(advisor);
        var waits = advisor.Asked.Single().Waits!;

        var told = OnceAsync(records, () => Why() == "it waits for the disk");
        waits("it waits for the disk");
        await told;
        Assert.Equal("sought", coordinator.OpenQuestions.Single().Recommendation.State);

        var on = OnceAsync(records, () => Why() == "a recommendation is being sought from the advisor");
        waits(null);
        await on;

        var given = OnceAsync(records, () => coordinator.OpenQuestions.Single().Recommendation.State == "given");
        gate.SetResult(new FlowAdvice("more", "nearly done", null, Model: "claude-opus-5-5", Directory: "steps/think/advice/1") { Tests = [], Reading = "no room" });
        await given;
        waits("said late");
        coordinator.RequestStop();
        _ = await coordinator.Ends(session);

        Assert.Equal(("given", "nearly done", "no room"), (coordinator.OpenQuestions.Single().Recommendation.State, Why(), coordinator.OpenQuestions.Single().Recommendation.Reading));
        Assert.Empty(coordinator.OpenQuestions.Single().Recommendation.Tests!);
    }

    /// <summary>
    /// A person answers a question recommended: between sessions no advisor runs, so an answer to a question still owing
    /// its recommendation - here one a stop deferred - is refused, nothing answered and the recommendation still owed, the
    /// refusal naming resume-orchestrator, which seeks it first; abort is taken all the same, and settles nothing of the
    /// question, which stays open owing its recommendation.
    /// </summary>
    [Fact]
    public async Task AnAnswerBetweenSessions_ToAQuestionOwingItsRecommendation_IsRefused_AndAbortIsTaken()
    {
        var held = new HeldAdvisor(_starts);
        held.TornDown.SetResult();
        var advisor = new Advisor((_, token) => held.AdviseAsync(token));
        var coordinator = TestAdvice.Coordinator(Advised(), AtItsTurnsFirst(), new RunnerFacts(), new JumpingClock(), runName: "r1", advisor: advisor);

        var session = coordinator.RunAsync(Token);
        await AskedAsync(advisor);
        coordinator.RequestStop();
        _ = await coordinator.Ends(session);

        var open = coordinator.OpenQuestions.Single();
        Assert.Equal("deferred", open.Recommendation.State);

        Assert.False(coordinator.TryAnswer(open.Id, "retry", null, out var problem));
        Assert.Equal(
            "question 'q1' of run 'r1' still owes the recommendation it is answered with, so nothing was answered - no advisor seeks one between sessions, and resume-orchestrator r1 seeks it first; "
                + "answer with answer-orchestrator r1 <answer> --question q1 then, and answer-orchestrator r1 abort --question q1 is taken now",
            problem);

        // Nothing was answered: the question is open as it was, its recommendation still owed.
        var refused = coordinator.OpenQuestions.Single();
        Assert.Equal((open.Id, 0, "deferred"), (refused.Id, refused.Given.Count, refused.Recommendation.State));

        Assert.True(coordinator.TryAnswer(open.Id, "abort", null, out var none));
        Assert.Null(none);

        var aborted = coordinator.Questions.Single();
        Assert.Equal(("open", "abort", "deferred"), (aborted.State, aborted.Given.Single().Answer, aborted.Recommendation.State));
        Assert.Single(advisor.Asked);
    }

    /// <summary>What an advice spent - in dollars, and every token of every kind - is counted against the run's budget.</summary>
    [Fact]
    public async Task WhatAnAdviceSpent_IsCountedAgainstTheRunsBudget()
    {
        var advisor = new Advisor(_ => Task.FromResult(new FlowAdvice("retry", "it went wrong", null, Usd: 0.25, Tokens: 4800)));
        var records = new Records();
        var coordinator = TestAdvice.Coordinator(Advised(), AtItsTurnsFirst(), new RunnerFacts(), new JumpingClock(), records: records, advisor: advisor);

        var end = await coordinator.EndsAsync(Token);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Equal((0.25, 4800L), (records.Last!.Spent.Usd, records.Last.Spent.Tokens));
    }

    /// <summary>
    /// An asking whose advisor raises a stop that left something of the asking's making leaves its question without a
    /// recommendation saying the asking was ended, then what the stop left - never dropped with the stop. Red where the
    /// engine reads a raised stop in its own words alone (FlowCoordinator.AdviceOfAsync, FlowAdvice.StoppedNotObtained).
    /// </summary>
    [Fact]
    public async Task AnAskingWhoseAdvisorRaisesAStopThatLeftSomething_LeavesItsQuestionSayingWhatTheStopLeft()
    {
        const string Left = "'1.part-1', the temporary copy made for '1', could not be removed: it is held";

        // A stop on its own token, cancelled (KnownCauses.Stop): one on a token never cancelled is none.
        var advisor = new Advisor(_ => Task.FromException<FlowAdvice>(new StoppedLeavingException(Left, new CancellationToken(canceled: true))));
        var coordinator = TestAdvice.Coordinator(Advised(), AtItsTurnsFirst(), new RunnerFacts(), new JumpingClock(), advisor: advisor);

        var end = await coordinator.EndsAsync(Token);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Equal(
            ("notObtained", $"no recommendation: one was sought and not obtained (the asking was ended before the advisor answered. Then, met beside it: {Left}.)"),
            (coordinator.Questions.Single().Recommendation.State, coordinator.Questions.Single().Recommendation.Why));
    }

    /// <summary>
    /// An asking whose advisor raises a stop together with a failure met on its way out - a record that could not be
    /// written - is read as the stop it began as: its question left without a recommendation saying the asking was ended,
    /// then the failure - never read as a failure of its own in the words the two were raised together in. Red where the
    /// engine reads an asking's stop by its type (FlowCoordinator.AdviceOfAsync).
    /// </summary>
    [Fact]
    public async Task AnAskingWhoseAdvisorRaisesAStopBesideAFailure_LeavesItsQuestionSayingTheStopThenTheFailure()
    {
        var stop = new OperationCanceledException(new CancellationToken(canceled: true));
        var full = new IOException("There is not enough space on the disk.");
        var advisor = new Advisor(_ => Task.FromException<FlowAdvice>(KnownCauses.BesideFailure(stop, full)));
        var coordinator = TestAdvice.Coordinator(Advised(), AtItsTurnsFirst(), new RunnerFacts(), new JumpingClock(), advisor: advisor);

        var end = await coordinator.EndsAsync(Token);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Equal(
            ("notObtained", $"no recommendation: one was sought and not obtained (the asking was ended before the advisor answered. Then, met beside it: {full.Message})"),
            (coordinator.Questions.Single().Recommendation.State, coordinator.Questions.Single().Recommendation.Why));
    }

    /// <summary>
    /// An asking whose advisor raises a refusal before it spent anything leaves its question saying what failed alone - never
    /// what the refusal says became of the command it would have ended - in the words the advisor says a failed asking of
    /// its own in, by the one reader of a failed asking (FlowAdvice.OfFailure). Red where a failed asking is said in the
    /// refusal's whole words.
    /// </summary>
    [Fact]
    public async Task AnAskingWhoseAdvisorRaisesARefusal_LeavesItsQuestionSayingWhatFailedAlone()
    {
        var refusal = new HarnessException(HarnessExit.FileFailed, "'run.json' could not be read. Nothing was changed.") { Cause = "'run.json' could not be read." };
        var advisor = new Advisor(_ => Task.FromException<FlowAdvice>(refusal));
        var coordinator = TestAdvice.Coordinator(Advised(), AtItsTurnsFirst(), new RunnerFacts(), new JumpingClock(), advisor: advisor);

        var end = await coordinator.EndsAsync(Token);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Equal(
            ("notObtained", "no recommendation: one was sought and not obtained ('run.json' could not be read.)"),
            (coordinator.Questions.Single().Recommendation.State, coordinator.Questions.Single().Recommendation.Why));
    }

    /// <summary>
    /// An asking whose advisor raises a defect of this tool's - alone, or beside a stop - ends the session in the defect, 70:
    /// never a question left without a recommendation saying the defect, the session going on past it. Red where the
    /// engine's stop catch reads a stop beside a defect as a stop (KnownCauses.StoppedWithoutDefect), or its last catch takes
    /// a defect for an advice not obtained (FlowCoordinator.AdviceOfAsync).
    /// </summary>
    /// <param name="raised">How the defect was raised: alone, or beside a stop.</param>
    [Theory]
    [InlineData("alone")]
    [InlineData("beside a stop")]
    public async Task AnAskingWhoseAdvisorRaisesADefect_EndsTheSessionInTheDefect(string raised)
    {
        var defect = new InvalidOperationException("the advisor's table is broken.");
        var thrown = raised == "alone" ? defect : KnownCauses.BesideFailure(new OperationCanceledException(new CancellationToken(canceled: true)), defect);
        var advisor = new Advisor(_ => Task.FromException<FlowAdvice>(thrown));
        var coordinator = TestAdvice.Coordinator(Advised(), AtItsTurnsFirst(), new RunnerFacts(), new JumpingClock(), advisor: advisor);

        var ended = await Assert.ThrowsAnyAsync<Exception>(async () => await coordinator.EndsAsync(Token));

        Assert.Equal((HarnessExit.InternalError, true), (KnownCauses.MeaningAmong(ended).ExitCode, KnownCauses.MeaningAmong(ended).Defect));
        Assert.NotEqual("notObtained", coordinator.Questions.Single().Recommendation.State);
    }

    /// <summary>
    /// An asking whose advisor raises memory that ran out ends the session in it, 16: never a question left without a
    /// recommendation, the run going on past it. Red where the one reader of a failed asking takes it for an advice not
    /// obtained (FlowAdvice.OfFailure).
    /// </summary>
    [Fact]
    public async Task AnAskingWhoseAdvisorRanOutOfMemory_EndsTheSessionInIt()
    {
        var ranOut = new OutOfMemoryException();
        var advisor = new Advisor(_ => Task.FromException<FlowAdvice>(ranOut));
        var coordinator = TestAdvice.Coordinator(Advised(), AtItsTurnsFirst(), new RunnerFacts(), new JumpingClock(), advisor: advisor);

        var ended = await Assert.ThrowsAnyAsync<Exception>(async () => await coordinator.EndsAsync(Token));

        Assert.Same(ranOut, ended);
        Assert.Equal(HarnessExit.FileFailed, KnownCauses.MeaningAmong(ended).ExitCode);
        Assert.NotEqual("notObtained", coordinator.Questions.Single().Recommendation.State);
        Assert.Null(FlowAdvice.OfFailure(KnownCauses.BesideFailure(new IOException("full"), ranOut), directory: null));
    }

    /// <summary>
    /// An asking whose advisor raises a stop together with a place it could not see past on its way out is read as the stop
    /// it began as, and carries the place as every asking carries one: its question left without a recommendation saying the
    /// asking was ended, then the place - and the place raised once the asking is recorded, ending the session 13 naming it,
    /// never lost with the stop. Red where the engine's stop catch carries no place (FlowCoordinator.AdviceOfAsync).
    /// </summary>
    [Fact]
    public async Task AnAskingWhoseAdvisorRaisesAStopBesideAPlace_IsRecorded_BeforeThePlaceIsRaised()
    {
        var untold = UntoldInTheAdvice();
        var stop = new OperationCanceledException(new CancellationToken(canceled: true));
        var advisor = new Advisor(_ => Task.FromException<FlowAdvice>(KnownCauses.BesideFailure(stop, untold)));
        var records = new Records();
        var coordinator = TestAdvice.Coordinator(Advised(), AtItsTurnsFirst(), new RunnerFacts(), new JumpingClock(), records: records, advisor: advisor);

        var raised = await Assert.ThrowsAsync<UntoldPathException>(async () => await coordinator.EndsAsync(Token));

        Assert.Same(untold, raised);
        Assert.Equal(FlowChangeKind.Advised, records.Writes[^2].Kind);
        Assert.Equal(
            ("notObtained", $"no recommendation: one was sought and not obtained (the asking was ended before the advisor answered. Then, met beside it: {KnownCauses.Refusal(untold).Message})"),
            (coordinator.Questions.Single().Recommendation.State, coordinator.Questions.Single().Recommendation.Why));
    }

    /// <summary>
    /// A place an asking met before it spent anything, carried by a refusal rather than raised as it came, is carried as
    /// the advisor carries one (KnownCauses.Meaning) - raised once the asking is recorded, ending the session 13 naming it -
    /// never lost with the refusal's words. Red where the engine takes a place only raised as it came
    /// (FlowCoordinator.AdviceOfAsync).
    /// </summary>
    [Fact]
    public async Task AnAskingWhoseAdvisorRaisesARefusalCarryingAPlace_IsRecorded_BeforeThePlaceIsRaised()
    {
        var untold = UntoldInTheAdvice();
        var refusal = KnownCauses.Refusal(untold);
        var advisor = new Advisor(_ => Task.FromException<FlowAdvice>(refusal));
        var records = new Records();
        var coordinator = TestAdvice.Coordinator(Advised(), AtItsTurnsFirst(), new RunnerFacts(), new JumpingClock(), records: records, advisor: advisor);

        var raised = await Assert.ThrowsAsync<UntoldPathException>(async () => await coordinator.EndsAsync(Token));

        Assert.Same(untold, raised);
        Assert.Equal(FlowChangeKind.Advised, records.Writes[^2].Kind);
        Assert.Equal(
            ("notObtained", $"no recommendation: one was sought and not obtained ({refusal.Message})"),
            (coordinator.Questions.Single().Recommendation.State, coordinator.Questions.Single().Recommendation.Why));
    }

    /// <summary>
    /// An asking stopped by a place it could not see past once it spent is still charged - what it spent counted, and the
    /// asking recorded with its question left without a recommendation naming the place - before the place is raised,
    /// ending the session 13 naming it.
    /// </summary>
    [Fact]
    public async Task AnAskingStoppedByAnUntoldPlace_IsChargedAndRecorded_BeforeThePlaceIsRaised()
    {
        var untold = UntoldInTheAdvice();
        var advisor = new Advisor(_ => Task.FromResult(new FlowAdvice(null, null, null, Directory: "steps/think/advice/1", NotObtained: untold.Message, Usd: 0.25, Tokens: 4800) { Untold = untold }));
        var records = new Records();
        var coordinator = TestAdvice.Coordinator(Advised(), AtItsTurnsFirst(), new RunnerFacts(), new JumpingClock(), records: records, advisor: advisor);

        var raised = await Assert.ThrowsAsync<UntoldPathException>(async () => await coordinator.EndsAsync(Token));

        Assert.Same(untold, raised);
        Assert.Equal((0.25, 4800L), (records.Last!.Spent.Usd, records.Last.Spent.Tokens));
        Assert.Equal(FlowChangeKind.Advised, records.Writes[^2].Kind);
        Assert.Equal(("notObtained", $"no recommendation: one was sought and not obtained ({untold.Message})"), (coordinator.Questions.Single().Recommendation.State, coordinator.Questions.Single().Recommendation.Why));
    }

    /// <summary>
    /// A place the session's loop could not see past - the advisor's, raised as its asking is taken - ends the session where
    /// it stands with its last record written, as its token's end writes one: the run as the session leaves it, paused on
    /// the question it leaves open, its end time and every spend among it, and the place named beside that question - and
    /// only then is the place raised, never lost with a session that left no record of its end.
    /// </summary>
    [Fact]
    public async Task AnUntoldPlaceTheSessionsLoopMeets_EndsTheSessionWithItsLastRecord_BeforeThePlaceIsRaised()
    {
        var untold = UntoldInTheAdvice();
        var advisor = new Advisor(_ => Task.FromResult(new FlowAdvice(null, null, null, Directory: "steps/think/advice/1", NotObtained: untold.Message, Usd: 0.25, Tokens: 4800) { Untold = untold }));
        var records = new Records();
        var coordinator = TestAdvice.Coordinator(Advised(), AtItsTurnsFirst(), new RunnerFacts(), new JumpingClock(), records: records, advisor: advisor);

        var raised = await Assert.ThrowsAsync<UntoldPathException>(async () => await coordinator.EndsAsync(Token));

        Assert.Same(untold, raised);
        Assert.Equal([FlowChangeKind.Advised, FlowChangeKind.SessionEnded], records.Writes.TakeLast(2).Select(write => write.Kind));
        Assert.Equal(
            "ended at a place it could not see past (where '/repo/.orchestrators/r1/steps/think/advice/1/x' leads cannot be told past "
                + "'/repo/.orchestrators/r1/steps/think/advice/1', which is a directory this process may not look in); waiting on q1",
            records.Writes[^1].Detail);
        Assert.Equal((FlowRunStatus.Paused, true, 0.25, 4800L), (records.Last!.Status, records.Last.EndedAt is not null, records.Last.Spent.Usd, records.Last.Spent.Tokens));
        Assert.Equal(1, records.Count(FlowChangeKind.SessionEnded));
    }

    /// <summary>
    /// A place the session's loop could not see past whose session's last record then cannot be written is raised with the
    /// write's failure after it - never lost to it - the two read together, the write's failure no defect: refused, naming
    /// the place, both said.
    /// </summary>
    [Fact]
    public async Task AnUntoldPlaceTheSessionsLoopMeets_WhoseLastRecordCannotBeWritten_IsRaisedBesideTheWritesFailure()
    {
        var untold = UntoldInTheAdvice();
        var advisor = new Advisor(_ => Task.FromResult(new FlowAdvice(null, null, null, Directory: "steps/think/advice/1", NotObtained: untold.Message, Usd: 0.25, Tokens: 4800) { Untold = untold }));
        var full = new IOException("There is not enough space on the disk.");
        var records = new Records { Fails = kind => kind == FlowChangeKind.SessionEnded ? full : null };
        var coordinator = TestAdvice.Coordinator(Advised(), AtItsTurnsFirst(), new RunnerFacts(), new JumpingClock(), records: records, advisor: advisor);

        var both = await Assert.ThrowsAsync<HarnessException>(async () => await coordinator.EndsAsync(Token));

        Assert.Equal<Exception>([untold, full], KnownCauses.EachKept(both));
        Assert.Equal(
            (HarnessExit.Refused, $"{KnownCauses.Refusal(untold).Message} Then, met beside it: {full.Message}", untold),
            (both.ExitCode, both.Message, both.Untold));
        Assert.Equal(0, records.Count(FlowChangeKind.SessionEnded));
    }

    /// <summary>
    /// The place one asking carried is raised beside a full disk its own taking met, both said and the session ended 13 by
    /// them together: the place is taken from the advice before anything of it is written. Red where it is read only once the
    /// advice is recorded, and lost to what that record met (FlowCoordinator.TakeAdviceAsync).
    /// </summary>
    [Fact]
    public async Task AnAskingsPlace_IsRaisedBesideTheFullDiskItsOwnTakingMet()
    {
        var untold = UntoldInTheAdvice();
        var defect = new InvalidOperationException("a record was written out of order");
        var full = new IOException("There is not enough space on the disk.");

        foreach (var met in new Exception[] { full, defect })
        {
            var advised = 0;
            var records = new Records { Fails = kind => kind == FlowChangeKind.Advised && Interlocked.Increment(ref advised) == 1 ? met : null };
            var advisor = new Advisor(_ => Task.FromResult(new FlowAdvice(null, null, null, Directory: "steps/think/advice/1", NotObtained: untold.Message, Usd: 0.25, Tokens: 4800) { Untold = untold }));
            var runner = new FakeRunner(_starts).On("think", FlowStepResult.AtLimit("turns", "12 turns") with { StoredConversation = true });
            var coordinator = TestAdvice.Coordinator(Advised(), runner, new RunnerFacts(), new ManualClock(), records: records, advisor: advisor);

            var both = await Assert.ThrowsAnyAsync<Exception>(async () => await coordinator.EndsAsync(Token));

            Assert.Equal<Exception>([met, untold], KnownCauses.EachKept(both));
            Assert.Equal(met == full ? HarnessExit.Refused : HarnessExit.InternalError, KnownCauses.MeaningAmong(both).ExitCode);
        }
    }

    /// <summary>
    /// A place an earlier asking carried is raised beside the failure of a later asking's taking, the two taken together -
    /// never lost to that failure. Each asking starts where the session asks it, and the first is answered as the second is
    /// asked: both have ended before the session's loop can take either, so they are taken in one pass every time.
    /// </summary>
    [Fact]
    public async Task AnAskingsPlace_IsRaisedBesideALaterAskingsTakingThatFails_NeitherHidden()
    {
        var untold = UntoldInTheAdvice();
        var full = new IOException("There is not enough space on the disk.");
        var thinkAsked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thinkAnswer = new StepStarts.Gate<FlowAdvice>(_starts, inline: true);
        var advisor = new Advisor(call =>
        {
            if (call.Spelling == "think")
            {
                thinkAsked.TrySetResult();
                return thinkAnswer.Hand();
            }

            thinkAnswer.TrySetResult(new FlowAdvice(null, null, null, Directory: "steps/think/advice/1", NotObtained: untold.Message, Usd: 0.25, Tokens: 4800) { Untold = untold });
            return Task.FromResult(new FlowAdvice("retry", "it went wrong", null, Directory: "steps/other/advice/1", Usd: 0.01, Tokens: 100));
        });
        var advised = 0;
        var records = new Records { Fails = kind => kind == FlowChangeKind.Advised && Interlocked.Increment(ref advised) == 2 ? full : null };
        var runner = new FakeRunner(_starts)
            .On("think", FlowStepResult.AtLimit("turns", "12 turns") with { StoredConversation = true })
            .OnAsync("other", async _ =>
            {
                await Comes(thinkAsked);
                return FlowStepResult.AtLimit("turns", "12 turns") with { StoredConversation = true };
            });
        var coordinator = TestAdvice.Coordinator(TwoThinking(), runner, new RunnerFacts(), new ManualClock(), records: records, advisor: advisor, startAsking: asking => asking());

        var both = await Assert.ThrowsAsync<HarnessException>(async () => await coordinator.EndsAsync(Token));

        Assert.Equal<Exception>([full, untold], KnownCauses.EachKept(both));
        Assert.Equal(
            (HarnessExit.Refused, $"{full.Message} Then, met beside it: {KnownCauses.Refusal(untold).Message}", untold),
            (both.ExitCode, both.Message, both.Untold));
        Assert.Equal<string>(["think", "other"], advisor.Asked.Select(call => call.Spelling));
    }

    /// <summary>
    /// A write of the session's end that fails - an advice its token ended, taken as the token's end takes one - never
    /// keeps the session from seeing to every read-only agent's deletion it began: the session waits for it all the same, and
    /// ends as the stop ended it, the failed write said beside the interruption (exit Cancelled), neither hiding the other.
    /// </summary>
    [Fact]
    public async Task AWriteOfTheSessionsEndThatFails_StillSeesToEveryDeletionItBegan()
    {
        var full = new IOException("There is not enough space on the disk.");
        var held = new HeldAdvisor(_starts);
        held.TornDown.SetResult();
        var advisor = new Advisor((_, token) => held.AdviseAsync(token));
        var deleting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new StepStarts.Gate(_starts);
        var deleted = false;
        var records = new Records { Fails = kind => kind == FlowChangeKind.Advised ? full : null };
        var definition = Parse("""
            name: flow
            maxReasoningAgents: 2
            advisor:
              agent: advisor
              prompt: prompts/recommend.md
              tier: best
            steps:
              - name: plan
                type: reason
                prompt: work.md
                outputs: work.json
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        var runner = new FakeRunner(_starts).On("think", FlowStepResult.AtLimit("turns", "12 turns") with { StoredConversation = true });
        var coordinator = TestAdvice.Coordinator(
            definition,
            runner,
            new RunnerFacts(),
            new ManualClock(),
            records: records,
            runName: "r1",
            deleteAgent: async (_, _, _) =>
            {
                deleting.TrySetResult();
                await gate.Hand();
                Volatile.Write(ref deleted, true);
                return CommandOutcome.Ok("deleted");
            },
            advisor: advisor,
            // The deletion is let end only once the session's end begins its wait for it: a session that never waits never
            // lets it end, so it is seen not to have ended, never by a race won.
            beforeTheDeletionsAreWaitedFor: () => gate.TrySetResult());
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);

        var session = coordinator.RunAsync(stop.Token);

        // Whether the deletion had ended, read as the session ends: never before the gate lets it end, where the session
        // waits for it.
        var deletedAsItEnded = session.ContinueWith(_ => Volatile.Read(ref deleted), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        await Comes(deleting);
        await AskedAsync(advisor);
        await stop.CancelAsync();

        var raised = await Assert.ThrowsAsync<HarnessException>(() => session.WaitAsync(Bound, Token));

        // The stop ended the session, and the write it failed is said beside it, neither hiding the other.
        Assert.Equal((HarnessExit.Cancelled, $"Interrupted before completion. Then, met beside it: {full.Message}"), (raised.ExitCode, raised.Message));
        Assert.Collection(KnownCauses.EachKept(raised), stopped => Assert.IsAssignableFrom<OperationCanceledException>(stopped), failed => Assert.Same(full, failed));
        Assert.True(await deletedAsItEnded.WaitAsync(Bound, Token));
    }

    /// <summary>
    /// Two askings taken in one pass, the first carrying a place the advisor could not see past and the second's taking
    /// cancelled, end the session where it stands with its last record naming the place - findable as the place beside
    /// the cancellation, never read as a defect that leaves no record of the session's end - and the end raised carries the
    /// place and keeps the cancellation's code and words, the place said after them. The first is answered as the second is
    /// asked, so both have ended before the session's loop can take either.
    /// </summary>
    [Fact]
    public async Task APlaceAnAskingCarried_BesideALaterAskingsCancelledTaking_EndsTheSessionWithItsLastRecord_ThePlaceFindable()
    {
        var untold = UntoldInTheAdvice();
        var cancelled = new OperationCanceledException("the record's writer was ended", new CancellationToken(canceled: true));
        var thinkAsked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thinkAnswer = new StepStarts.Gate<FlowAdvice>(_starts, inline: true);
        var advisor = new Advisor(call =>
        {
            if (call.Spelling == "think")
            {
                thinkAsked.TrySetResult();
                return thinkAnswer.Hand();
            }

            thinkAnswer.TrySetResult(new FlowAdvice(null, null, null, Directory: "steps/think/advice/1", NotObtained: untold.Message, Usd: 0.25, Tokens: 4800) { Untold = untold });
            return Task.FromResult(new FlowAdvice("retry", "it went wrong", null, Directory: "steps/other/advice/1", Usd: 0.01, Tokens: 100));
        });
        var advised = 0;
        var records = new Records { Fails = kind => kind == FlowChangeKind.Advised && Interlocked.Increment(ref advised) == 2 ? cancelled : null };
        var runner = new FakeRunner(_starts)
            .On("think", FlowStepResult.AtLimit("turns", "12 turns") with { StoredConversation = true })
            .OnAsync("other", async _ =>
            {
                await Comes(thinkAsked);
                return FlowStepResult.AtLimit("turns", "12 turns") with { StoredConversation = true };
            });
        var coordinator = TestAdvice.Coordinator(TwoThinking(), runner, new RunnerFacts(), new ManualClock(), records: records, advisor: advisor, startAsking: asking => asking());

        var raised = await Assert.ThrowsAsync<HarnessException>(async () => await coordinator.EndsAsync(Token));

        Assert.Same(untold, raised.Untold);
        Assert.Same(cancelled, KnownCauses.FirstEnd(raised));
        Assert.Same(cancelled, KnownCauses.EachKept(raised).First());
        Assert.Equal((HarnessExit.Cancelled, KnownCauses.Beside(cancelled, untold).Message), (raised.ExitCode, raised.Message));
        Assert.Equal(FlowChangeKind.SessionEnded, records.Writes[^1].Kind);
        Assert.Equal(
            "ended at a place it could not see past (where '/repo/.orchestrators/r1/steps/think/advice/1/x' leads cannot be told past "
                + "'/repo/.orchestrators/r1/steps/think/advice/1', which is a directory this process may not look in); waiting on q1, q2",
            records.Writes[^1].Detail);
        Assert.Equal(1, records.Count(FlowChangeKind.SessionEnded));
        Assert.Equal<string>(["think", "other"], advisor.Asked.Select(call => call.Spelling));
    }

    /// <summary>
    /// The end a place an asking carried made - beside a later asking's cancelled taking - whose session's last record
    /// then meets a second place is raised whole with the second after it: its code and words kept, the first place still
    /// the one it carries - never replaced by the write's failure, which would lose the first place and the end's code.
    /// </summary>
    [Fact]
    public async Task APlaceAnAskingCarried_WhoseSessionsLastRecordMeetsAnotherPlace_IsRaisedWhole_TheFirstPlaceKept()
    {
        var untold = UntoldInTheAdvice();
        var later = new UntoldPathException("/repo/.orchestrators/r1/events/x", "/repo/.orchestrators/r1/events", "is a directory this process may not look in");
        // A cancelled taking is a stop on its own token, cancelled (KnownCauses.Stop); one on a token never cancelled is none.
        var cancelled = new OperationCanceledException("the record's writer was ended", new CancellationToken(canceled: true));
        var thinkAsked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thinkAnswer = new StepStarts.Gate<FlowAdvice>(_starts, inline: true);
        var advisor = new Advisor(call =>
        {
            if (call.Spelling == "think")
            {
                thinkAsked.TrySetResult();
                return thinkAnswer.Hand();
            }

            thinkAnswer.TrySetResult(new FlowAdvice(null, null, null, Directory: "steps/think/advice/1", NotObtained: untold.Message, Usd: 0.25, Tokens: 4800) { Untold = untold });
            return Task.FromResult(new FlowAdvice("retry", "it went wrong", null, Directory: "steps/other/advice/1", Usd: 0.01, Tokens: 100));
        });
        var advised = 0;
        var records = new Records
        {
            Fails = kind => kind == FlowChangeKind.SessionEnded ? later : kind == FlowChangeKind.Advised && Interlocked.Increment(ref advised) == 2 ? cancelled : null,
        };
        var runner = new FakeRunner(_starts)
            .On("think", FlowStepResult.AtLimit("turns", "12 turns") with { StoredConversation = true })
            .OnAsync("other", async _ =>
            {
                await Comes(thinkAsked);
                return FlowStepResult.AtLimit("turns", "12 turns") with { StoredConversation = true };
            });
        var coordinator = TestAdvice.Coordinator(TwoThinking(), runner, new RunnerFacts(), new ManualClock(), records: records, advisor: advisor, startAsking: asking => asking());

        var raised = await Assert.ThrowsAsync<HarnessException>(async () => await coordinator.EndsAsync(Token));
        var kept = KnownCauses.EachKept(raised).ToList();

        Assert.Same(untold, raised.Untold);
        Assert.Same(cancelled, KnownCauses.FirstEnd(raised));
        Assert.Same(cancelled, kept[0]);
        Assert.Same(later, kept[^1]);
        Assert.Equal((HarnessExit.Cancelled, KnownCauses.Beside(KnownCauses.Beside(cancelled, untold), later).Message), (raised.ExitCode, raised.Message));
        Assert.Equal(0, records.Count(FlowChangeKind.SessionEnded));
    }

    /// <summary>
    /// An asking of the advisor is taken in the order its end reaches the loop among what else arrives, never as soon as its
    /// thread ends it: one that ends while a pass runs, after another step's end had arrived, is taken after that end - read
    /// behind it, the two in one pass - so the same order of arrivals costs the same work, whenever the asking's thread got
    /// there. The asking starts where the session asks it and ends at the session's next admission walk, on the loop's own
    /// thread, so no timing of the pool decides the order. Red where the loop takes an asking whose runner it finds ended
    /// mid-pass ahead of what arrived before it (<c>FlowCoordinator.TakeAdviceAsync</c> reading the asking's task rather than
    /// the end it read, <c>Advising.Ended</c>).
    /// </summary>
    [Fact]
    public async Task AnAskingThatEndsWhileAPassRuns_IsTakenInTheOrderItsEndArrived_AfterAStepsEndBeforeIt()
    {
        // Settled on the thread that settles it: the asking's end is sent as the walk that settles it runs.
        var answer = new StepStarts.Gate<FlowAdvice>(_starts, inline: true);
        var advisor = new Advisor(_ => answer.Hand());
        var records = new Records();
        var runner = new FakeRunner(_starts)
            .On("think", FlowStepResult.AtLimit("turns", "12 turns") with { StoredConversation = true })
            .On("other", FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var coordinator = TestAdvice.Coordinator(
            TwoThinking(),
            runner,
            new RunnerFacts(),
            new ManualClock(),
            records: records,
            advisor: advisor,
            startAsking: asking => asking(),
            walkCounted: work =>
            {
                // Both steps answered as the first walk started them, the think step's end read first: the asking its
                // question began ends at the walk of the pass that read it, the other step's end still waiting.
                if (advisor.Asked.Count == 1)
                {
                    _ = answer.TrySetResult(new FlowAdvice(null, null, null, Directory: "steps/think/advice/1", NotObtained: "nothing to recommend", Usd: 0.01, Tokens: 100));
                }
            });

        var end = await coordinator.EndsAsync(Token);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Equal<(FlowChangeKind, string?)>(
            [(FlowChangeKind.Step, nameof(FlowInstanceState.Done)), (FlowChangeKind.Advised, null)],
            records.States.Where(change => change.Kind == FlowChangeKind.Advised || change is { Kind: FlowChangeKind.Step, To: nameof(FlowInstanceState.Done) }));
    }

    /// <summary>
    /// The tree an advice works in is held until the loop has read the end its asking sent, never only until its runner
    /// ended: a step that works as the same agent, ready in the pass the advice's runner ends - after the loop read what
    /// arrived, before it walks - waits on the claim in that pass and starts in the pass after the end is read, so the same
    /// order of arrivals admits the same steps whenever the advisor's thread got there. The asking ends as the pass that
    /// frees the step begins, on the loop's own thread. Red where what the advice holds is given back by the runner's task
    /// (<c>FlowCoordinator.AdmissionWalk</c> giving back the hold of an advice whose runner it finds ended,
    /// <c>FlowCoordinator.GiveBackTheAdvice</c>, rather than the loop as it reads the end, <c>Advising.Ended</c>): the
    /// step starts in the pass the runner ended, never left waiting; and where the schedule's view reads the runner's task
    /// (<c>FlowCoordinator.ScheduleView.Advising</c>), for the rules then say the step starts where the engine holds it.
    /// </summary>
    [Fact]
    public async Task AWriterOfTheAdvisedTree_ReadyInThePassItsAskingEnds_StartsOnlyInThePassAfterTheLoopReadsTheEnd()
    {
        var definition = Parse("""
            name: flow
            maxReasoningAgents: 4
            advisor:
              agent: advisor
              prompt: prompts/recommend.md
              tier: best
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
              - name: again
                type: reason
                resume: think
                prompt: work.md
                outputs: work.json
                dependsOn: [think]
              - name: other
                type: reason
                prompt: work.md
                outputs: work.json
                dependsOn: [think]
              - name: more
                type: reason
                resume: think
                prompt: work.md
                outputs: work.json
                dependsOn: [other]
            """);

        // Settled on the thread that settles it: the asking's end is sent as the pass that settles it begins.
        var gate = new StepStarts.Gate<FlowAdvice>(_starts, inline: true);
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var advisor = new Advisor(_ =>
        {
            asked.TrySetResult();
            return gate.Hand();
        });
        var runner = new FakeRunner(_starts)
            .On("again", FlowStepResult.AtLimit("turns", "12 turns") with { StoredConversation = true })
            .OnAsync("other", async _ =>
            {
                // Other ends only once again's asking runs, so more is freed with the advice under way.
                await Comes(asked);
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });
        FlowCoordinator coordinator = null!;
        var otherDone = false;
        var waits = new List<string>();
        var records = new Records
        {
            Writing = (kind, instance, to) => otherDone |= kind == FlowChangeKind.Step
                && coordinator.Instances.TryGetValue("other", out var other)
                && string.Equals(instance, other.Spelling, StringComparison.Ordinal)
                && string.Equals(to, nameof(FlowInstanceState.Done), StringComparison.Ordinal),
        };
        coordinator = TestAdvice.Coordinator(
            definition,
            runner,
            new RunnerFacts(),
            new JumpingClock(),
            records: records,
            advisor: advisor,
            startAsking: asking => asking(),
            leftWaiting: (instance, waitsOn) =>
            {
                if (gate.IsOpen && string.Equals(instance.Spelling, "more", StringComparison.Ordinal))
                {
                    waits.Add(string.Join(", ", waitsOn));
                }
            },
            scheduled: (turn, run) =>
            {
                // The pass that read other's end begins: the advice's runner ends here, its end sent behind what was read.
                if (turn.Kind == FlowTurnKind.Pass && otherDone)
                {
                    _ = gate.TrySetResult(new FlowAdvice("more", "the step was nearly done", null, Model: "claude-opus-5-5", Directory: "steps/again/advice/1"));
                }
            });

        var end = await coordinator.EndsAsync(Token);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Equal([FlowWaits.Claim], waits);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["more"].State);
        Assert.Equal(coordinator.Instances["think"].Made, coordinator.Instances["more"].WorksIn);
    }

    /// <summary>
    /// The asking step is held back until the loop has read the end its asking sent, never only until the advice's runner
    /// ended: an answer given while the advisor runs, whose runner then ends as the pass the answer frees the step in begins,
    /// leaves the step waiting on the advice in that pass, and it starts in the pass after the end is read. Red where what
    /// a walk's steps share reads the runner's task (<c>FlowCoordinator.PassHolds.Advised</c> reading <c>Task.IsCompleted</c>
    /// rather than <c>Advising.Ended</c>): the step is then weighed in that pass, and starts or waits on the tree's claim.
    /// </summary>
    [Fact]
    public async Task AnAskingStep_WhoseAdvicesRunnerEndsInThePassItsAnswerFreesIt_StartsOnlyOnceTheLoopReadsTheEnd()
    {
        // Settled on the thread that settles it, whatever the asking's token says: the runner ends where the test ends it.
        var gate = new StepStarts.Gate<FlowAdvice>(_starts, inline: true);
        var advisor = new Advisor(_ => gate.Hand());
        var answered = false;
        var waits = new List<string>();
        FlowCoordinator coordinator = null!;

        // The answer is taken: the step's record it writes - an engine-raised question's answer writes no record of its own -
        // is the first once the question is no longer open, on the loop's own thread.
        var records = new Records { Writing = (kind, _, _) => answered |= kind == FlowChangeKind.Step && advisor.Asked.Count == 1 && coordinator.OpenQuestions.Count == 0 };
        coordinator = TestAdvice.Coordinator(
            Advised(),
            AtItsTurnsFirst(),
            new RunnerFacts(),
            new TimerClock(),
            records: records,
            advisor: advisor,
            // Waiting on the gate before the step's question is seen asked: the runner ends as the gate opens, and no later.
            startAsking: asking => asking(),
            leftWaiting: (instance, waitsOn) =>
            {
                if (gate.IsOpen && string.Equals(instance.Spelling, "think", StringComparison.Ordinal))
                {
                    waits.Add(string.Join(", ", waitsOn));
                }
            },
            scheduled: (turn, run) =>
            {
                // The pass that took the answer begins: the advice's runner ends here, its end sent behind what was read.
                if (turn.Kind == FlowTurnKind.Pass && answered)
                {
                    _ = gate.TrySetResult(new FlowAdvice(null, null, null, Directory: "steps/think/advice/1", NotObtained: "the asking was ended before the advisor answered", Usd: 0.02, Tokens: 1500));
                }
            });

        var session = coordinator.RunAsync(Token);
        await AskedAsync(advisor);
        _ = await coordinator.Weighed(coordinator.OfferAnswerAsync(coordinator.OpenQuestions.Single().Id, "retry"));
        var end = await coordinator.Ends(session);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal([FlowWaits.Advice], waits);
        Assert.Equal((2, FlowInstanceState.Done), (coordinator.Instances["think"].Attempt, coordinator.Instances["think"].State));
        Assert.Equal((0.02, 1500L), (records.Last!.Spent.Usd, records.Last.Spent.Tokens));
    }

    /// <summary>
    /// An asking an answer ended is let go of where the loop reads the passing of the drain's bound of that ending before
    /// it reads the asking's end, and taken where it reads the end first - the order the two reach the loop in, never when
    /// the advisor's thread ended the runner, nor whether the loop read the two in one wake or two: one order of reading,
    /// one outcome, the records and the spend alike. Either way what the asking spent is counted, for it was spent, and an
    /// asking let go of whose end the loop reads - in the same pass, or a later one - is taken by that pass, and said, before
    /// the step it no longer holds ends. The one-wake cases write both messages as the answer is taken, on the loop's own
    /// thread, so the loop reads them together. Red where the order is weighed after the read, from two marks
    /// (<c>FlowCoordinator.TakeAdviceAsync</c> letting go only of an asking whose end it has not read): read together, the
    /// bound first, the asking is taken as if its end had come first; and where an end read after a let-go is taken only at
    /// the session's end, not in the pass after its end is read (<c>TakeAdviceAsync</c> leaving the askings let go of
    /// untaken): its record then follows the step's end. An asking let go of whose late advice obtains a recommendation all
    /// the same leaves the answered question as the answer left it, its asking cancelled; red where a let-go asking's
    /// recommendation is written to a question no longer open (<c>FlowCoordinator.Took</c> weighing only what the question
    /// holds): the question is said advised.
    /// </summary>
    /// <param name="boundFirst">Whether the bound's passing reaches the loop before the asking's end.</param>
    /// <param name="oneWake">Whether the loop reads the two in one wake, rather than one after the pass the first leads to.</param>
    /// <param name="obtained">Whether the advice obtains a recommendation all the same.</param>
    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, true)]
    public async Task AnAskingEndedByAnAnswer_IsLetGoOfOrTakenByTheOrderItsBoundAndItsEndAreRead_ItsSpendCountedEitherWay(bool boundFirst, bool oneWake, bool obtained)
    {
        // Settled on the thread that settles it, so a one-wake case writes the asking's end where the answer is taken.
        var gate = new StepStarts.Gate<FlowAdvice>(_starts, inline: true);
        var advisor = new Advisor(_ => gate.Hand());
        var release = new StepStarts.Gate(_starts);
        var runner = new FakeRunner(_starts).OnAsync("think", async run =>
        {
            if (run.Attempt == 1)
            {
                return FlowStepResult.AtLimit("turns", "12 turns") with { StoredConversation = true };
            }

            // The step's next attempt runs until the test has seen what it waits for, so the session reads every end.
            await release.Hand();
            return FlowStepResult.Ended(passed: true, HarnessExit.Success);
        });
        var clock = new TimerClock();
        var spent = obtained
            ? new FlowAdvice("more", "the step was nearly done", null, Model: "claude-opus-5-5", Directory: "steps/think/advice/1", Usd: 0.02, Tokens: 1500)
            : new FlowAdvice(null, null, null, Directory: "steps/think/advice/1", NotObtained: "the asking was ended before the advisor answered", Usd: 0.02, Tokens: 1500);
        FlowCoordinator coordinator = null!;
        var moved = false;
        var records = new Records
        {
            Writing = (kind, _, _) =>
            {
                // The answer is taken: its asking is ended and the drain's bound of that ending armed. Both messages are
                // written here, on the loop's own thread, in the order the case says, so the loop reads them in one wake.
                if (oneWake && !moved && kind == FlowChangeKind.Step && advisor.Asked.Count == 1 && coordinator.OpenQuestions.Count == 0)
                {
                    moved = true;

                    if (boundFirst)
                    {
                        clock.AdvanceAsync(PointOfNoReturn.SafePauseDrain).GetAwaiter().GetResult();
                        _ = gate.TrySetResult(spent);
                    }
                    else
                    {
                        _ = gate.TrySetResult(spent);
                        clock.AdvanceAsync(PointOfNoReturn.SafePauseDrain).GetAwaiter().GetResult();
                    }
                }
            },
        };
        coordinator = TestAdvice.Coordinator(Advised(), runner, new RunnerFacts(), clock, records: records, advisor: advisor, startAsking: asking => asking());

        var session = coordinator.RunAsync(Token);
        await AskedAsync(advisor);
        var open = coordinator.OpenQuestions.Single();
        _ = await coordinator.Weighed(coordinator.OfferAnswerAsync(open.Id, "retry"));

        if (oneWake)
        {
            await OnceAsync(records, () => records.Count(FlowChangeKind.Advised) == (boundFirst ? 2 : 1));
        }
        else if (boundFirst)
        {
            await ArmedAsync(clock);
            clock.Advance(PointOfNoReturn.SafePauseDrain);
            await OnceAsync(records, () => records.Count(FlowChangeKind.Advised) == 1);
            gate.SetResult(spent);
            await OnceAsync(records, () => records.Count(FlowChangeKind.Advised) == 2);
        }
        else
        {
            await ArmedAsync(clock);
            gate.SetResult(spent);
            await OnceAsync(records, () => records.Count(FlowChangeKind.Advised) == 1);
            clock.Advance(PointOfNoReturn.SafePauseDrain);
        }

        release.SetResult();
        var end = await coordinator.Ends(session);
        var bound = PointOfNoReturn.SafePauseDrain.TotalSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);

        string?[] advised = boundFirst
                ? [$"{open.Id} let go: the advisor's runner did not end within {bound} s of its end, and what it spent is counted only where it ends", $"{open.Id} ended after it was let go, and what its advice spent is counted", "think done"]
                : [$"{open.Id} is no longer open, and what its advice spent is counted", "think done"];

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(
            advised,
            records.Writes.Zip(records.States)
                .Where(write => write.First.Kind == FlowChangeKind.Advised || write.Second is { Kind: FlowChangeKind.Step, To: nameof(FlowInstanceState.Done) })
                .Select(write => write.First.Kind == FlowChangeKind.Advised ? write.First.Detail : "think done"));
        Assert.Equal(
            new FlowRecommendation("cancelled", Why: "no recommendation: the question was answered by a person while the advisor ran, and its asking was ended"),
            coordinator.Questions.Single().Recommendation);
        Assert.Equal((0.02, 1500L), (records.Last!.Spent.Usd, records.Last.Spent.Tokens));
    }

    /// <summary>
    /// An asking a stop ended leaves its question the same whichever of its drain's bound and its end the loop reads first,
    /// and in one wake or two: the recommendation it obtained is the question's - written as it is taken, or, where the
    /// bound came first and the asking was let go of, as its end is read after all, the question still open and given
    /// nothing since - so the resume seeks none, and pays for that advice once. The messages are written where the stop is
    /// applied, or where the first one's taking is recorded, on the loop's own thread. Red where an asking let go of leaves
    /// its question as its ending said it whatever it obtained (<c>FlowCoordinator.Took</c>): the resume
    /// asks the advisor again; and where the order is weighed after the read, from two marks
    /// (<c>FlowCoordinator.TakeAdviceAsync</c>): read together, the bound first, the asking is taken as if its end had come
    /// first, and said so.
    /// </summary>
    /// <param name="boundFirst">Whether the bound's passing reaches the loop before the asking's end.</param>
    /// <param name="oneWake">Whether the loop reads the two in one wake, rather than one after the pass the first leads to.</param>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task AnAskingAStopEnded_GivesItsQuestionWhatItObtained_WhicheverOfItsBoundAndItsEndIsReadFirst_AndIsPaidForOnce(bool boundFirst, bool oneWake)
    {
        var gate = new StepStarts.Gate<FlowAdvice>(_starts, inline: true);
        var advisor = new Advisor(_ => gate.Hand());
        var clock = new TimerClock();
        var obtained = new FlowAdvice("more", "the step was nearly done", null, Model: "claude-opus-5-5", Directory: "steps/think/advice/1", Usd: 0.02, Tokens: 1500);
        var stopped = false;
        var second = false;

        void PassTheBound() => clock.AdvanceAsync(PointOfNoReturn.SafePauseDrain).GetAwaiter().GetResult();
        void EndTheAsking() => _ = gate.TrySetResult(obtained);

        var records = new Records
        {
            Writing = (kind, _, _) =>
            {
                if (kind == FlowChangeKind.StopApplied && !stopped)
                {
                    // The stop is applied: the asking is ended, the drain's bound of that ending armed.
                    stopped = true;
                    (boundFirst ? (Action)PassTheBound : EndTheAsking)();

                    if (oneWake)
                    {
                        (boundFirst ? (Action)EndTheAsking : PassTheBound)();
                    }
                }
                else if (kind == FlowChangeKind.Advised && !oneWake && !second)
                {
                    // What the first message led to is recorded: the second is written only now.
                    second = true;
                    (boundFirst ? (Action)EndTheAsking : PassTheBound)();
                }
            },
        };
        var coordinator = TestAdvice.Coordinator(Advised(), AtItsTurnsFirst(), new RunnerFacts(), clock, records: records, advisor: advisor, startAsking: asking => asking());

        var session = coordinator.RunAsync(Token);
        await AskedAsync(advisor);
        coordinator.RequestStop();
        var end = await coordinator.Ends(session);
        var open = coordinator.OpenQuestions.Single();
        var bound = PointOfNoReturn.SafePauseDrain.TotalSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);

        string?[] advised = boundFirst
                ? [$"{open.Id} let go: the advisor's runner did not end within {bound} s of its end, and what it spent is counted only where it ends", $"{open.Id} ended after it was let go and advised 'more', and what its advice spent is counted"]
                : [$"{open.Id} advised 'more'"];

        Assert.Equal(FlowRunStatus.Stopped, end.Status);
        Assert.Equal(advised, records.Writes.Where(write => write.Kind == FlowChangeKind.Advised).Select(write => write.Detail));
        Assert.Equal(
            new FlowRecommendation("given", "more", null, "the step was nearly done", "advisor", "advisor", "claude-opus-5-5", "steps/think/advice/1"),
            open.Recommendation);
        Assert.Equal((0.02, 1500L), (records.Last!.Spent.Usd, records.Last.Spent.Tokens));

        end = await coordinator.EndsAsync(Token);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Single(advisor.Asked);
    }

    /// <summary>
    /// An asking ended by an abort answered while the advisor runs gives its question what it obtained all the same, whichever
    /// of its drain's bound and its end the loop reads first: the abort leaves the question open, deferred to the resume, and
    /// the advice then returns its recommendation - taken as its end is read, or, the bound read first and the asking let go
    /// of, as the next session starts - so the question is given it and the resume asks the advisor no more. Red where the
    /// answer's ending leaves its question nothing (<c>FlowCoordinator.TakeAnswer</c> calling no <c>Advising.Leave</c>): the
    /// session whose bound passed first ends with the question still marked sought; and where it writes the question without
    /// the asking keeping what it left: the asking finds its question as no ending of its own left it, the recommendation is
    /// thrown away, and the resume asks again.
    /// </summary>
    /// <param name="boundFirst">Whether the asking's drain's bound passes before its end reaches the engine.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnAskingAnAbortEnded_GivesItsQuestionWhatItObtained_AndTheResumeAsksNoMore(bool boundFirst)
    {
        // Settled on the test's thread: the end is written where the test settles it.
        var gate = new StepStarts.Gate<FlowAdvice>(_starts, inline: true);
        var advisor = new Advisor(_ => gate.Hand());
        var clock = new TimerClock();
        var obtained = new FlowAdvice("more", "the step was nearly done", null, Model: "claude-opus-5-5", Directory: "steps/think/advice/1", Usd: 0.02, Tokens: 1500);
        var coordinator = TestAdvice.Coordinator(Advised(), AtItsTurnsFirst(), new RunnerFacts(), clock, advisor: advisor, startAsking: asking => asking());

        var session = coordinator.RunAsync(Token);
        await AskedAsync(advisor);
        var id = coordinator.OpenQuestions.Single().Id;
        _ = await coordinator.Weighed(coordinator.OfferAnswerAsync(id, "abort"));
        Assert.Single(coordinator.Questions.Single().Given);

        if (boundFirst)
        {
            // The asking's drain's bound passes first: it is let go of, and the session ends without it.
            await ArmedAsync(clock);
            clock.Advance(PointOfNoReturn.SafePauseDrain);
            _ = await coordinator.Ends(session);
            Assert.Equal(
                new FlowRecommendation("deferred", Why: "the run was stopped while the advisor ran: the recommendation is sought when the run is resumed with this question still open"),
                coordinator.Questions.Single().Recommendation);
            _ = gate.TrySetResult(obtained);
        }
        else
        {
            _ = gate.TrySetResult(obtained);
            _ = await coordinator.Ends(session);
        }

        _ = await coordinator.EndsAsync(Token);
        var question = coordinator.Questions.Single();

        Assert.Equal(("abort", "given", "more"), (question.Given.Single().Answer, question.Recommendation.State, question.Recommendation.Answer));
        Assert.Single(advisor.Asked);
    }

    /// <summary>
    /// A session ended by its token while the advisor's runner outlives the drain's bound lets that asking go, and gives
    /// back the tree it held: the next session seeks its question's advice again and pauses on it, and once that is answered
    /// retry, the first runner still running, the session after starts the step again in that tree, and the step ends. Red where an asking leaving its list keeps what it held
    /// (<c>FlowCoordinator.Unlist</c> giving nothing back): the step waits on the tree the let-go asking still holds, and
    /// never starts.
    /// </summary>
    [Fact]
    public async Task AnAskingASessionsEndLetGoOf_GivesBackItsTree_SoTheNextSessionsRetryStartsTheStep()
    {
        var held = new HeldAdvisor(_starts);
        var advisor = new Advisor((_, at, token) => at == 1
            ? held.AdviseAsync(token)
            : Task.FromResult(new FlowAdvice("retry", "it went wrong", null, Directory: "steps/think/advice/2", Usd: 0.01, Tokens: 100)));
        var coordinator = TestAdvice.Coordinator(Advised(), AtItsTurnsFirst(), new RunnerFacts(), new JumpingClock(), advisor: advisor);

        try
        {
            using var ending = CancellationTokenSource.CreateLinkedTokenSource(Token);
            var first = coordinator.RunAsync(ending.Token);
            await AskedAsync(advisor);
            await ending.CancelAsync();
            _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first.WaitAsync(Bound, Token));

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
            var open = coordinator.OpenQuestions.Single();
            Assert.Equal((2, "given", "retry"), (advisor.Asked.Count, open.Recommendation.State, open.Recommendation.Answer));
            Assert.True(coordinator.TryAnswer(open.Id, "retry", null, out _));
            var end = await coordinator.EndsAsync(Token);

            Assert.False(held.RunnerEnded);
            Assert.Equal((FlowRunStatus.Done, FlowInstanceState.Done), (end.Status, coordinator.Instances["think"].State));
        }
        finally
        {
            held.TornDown.TrySetResult();
        }
    }

    /// <summary>
    /// A pass costs what the loop read of its askings, never a look at every asking it let go of: an asking whose runner
    /// never ends, let go of at its drain's bound, costs the pass that read that bound two steps - its read, and the asking's
    /// leaving the askings under way - and every later pass none, however many passes the run then makes - here a chain of
    /// steps after the asking step, at two lengths - and the session's end, which looks at what is left to take, one step
    /// for it. Red where a pass goes through the askings let go of (<c>FlowCoordinator.TakeAdviceAsync</c> looking at each
    /// to find those whose end was read): every pass after the let-go costs a step more.
    /// </summary>
    /// <param name="length">How many steps follow the asking step, one after another.</param>
    [Theory]
    [InlineData(20)]
    [InlineData(200)]
    public async Task APass_CostsWhatTheLoopReadOfItsAskings_NeverALookAtEachAskingLetGoOf(int length)
    {
        var held = new HeldAdvisor(_starts);
        var advisor = new Advisor((_, token) => held.AdviseAsync(token));
        var chain = string.Concat(Enumerable.Range(1, length).Select(at => $"""

              - name: after{at}
                type: reason
                prompt: work.md
                outputs: work.json
                dependsOn: [{(at == 1 ? "think" : $"after{at - 1}")}]
            """));
        var definition = Parse($"""
            name: flow
            advisor:
              agent: advisor
              prompt: prompts/recommend.md
              tier: best
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json{chain}
            """);
        var costs = new List<long>();
        var clock = new TimerClock();
        var coordinator = TestAdvice.Coordinator(definition, AtItsTurnsFirst(), new RunnerFacts(), clock, advisor: advisor, adviceCounted: costs.Add);

        try
        {
            var session = coordinator.RunAsync(Token);
            await AskedAsync(advisor);
            _ = await coordinator.Weighed(coordinator.OfferAnswerAsync(coordinator.OpenQuestions.Single().Id, "retry"));
            await Comes(held.Ended);
            await ArmedAsync(clock);
            clock.Advance(PointOfNoReturn.SafePauseDrain);
            var end = await coordinator.Ends(session);

            // Every step of the chain ended after the let-go, each in a pass of its own at least; and of all those passes
            // only the one that read the bound's passing cost anything, beside the session's end's look at the asking left.
            Assert.Equal(FlowRunStatus.Done, end.Status);
            Assert.Equal(length, coordinator.Instances.Values.Count(instance => instance.Step.Name.StartsWith("after", StringComparison.Ordinal) && instance.State == FlowInstanceState.Done));
            Assert.True(costs.Count > length, $"{costs.Count} passes for {length} steps");
            Assert.Equal([2L, 1L], costs.Where(cost => cost != 0));
            Assert.False(held.RunnerEnded);
        }
        finally
        {
            held.TornDown.TrySetResult();
        }
    }

    /// <summary>
    /// What the loop reads of two askings is taken in the order read, each read in its turn: one asking's end and the other's
    /// drain's bound passing leave their records in the order the two were read, whether the loop read them in one wake or
    /// two - the asking whose end came is taken, the other let go of. The one-wake cases write both messages where the
    /// answer to the first question is taken, on the loop's own thread. Red where every let-go of a pass is recorded before
    /// any of its takings (<c>FlowCoordinator.TakeAdviceAsync</c> walking what it read twice): read together, the end first,
    /// the let-go is said first.
    /// </summary>
    /// <param name="endFirst">Whether the second asking's end reaches the loop before the first asking's bound passing.</param>
    /// <param name="oneWake">Whether the loop reads the two in one wake, rather than one after the pass the first leads to.</param>
    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public async Task TwoAskingsRead_AreLetGoOfAndTakenInTheOrderRead_InOneWakeOrTwo(bool endFirst, bool oneWake)
    {
        // Settled on the thread that settles them: each end is written where the test settles it.
        var thinkGate = new StepStarts.Gate<FlowAdvice>(_starts, inline: true);
        var otherGate = new StepStarts.Gate<FlowAdvice>(_starts, inline: true);
        var advisor = new Advisor(call => call.Spelling == "think" ? thinkGate.Hand() : otherGate.Hand());
        var clock = new TimerClock();
        var obtained = new FlowAdvice(null, null, null, Directory: "steps/other/advice/1", NotObtained: "the advisor had no recommendation");
        FlowCoordinator coordinator = null!;
        var moved = false;

        void PassTheBound() => clock.AdvanceAsync(PointOfNoReturn.SafePauseDrain).GetAwaiter().GetResult();
        void EndTheOther() => _ = otherGate.TrySetResult(obtained);

        var records = new Records
        {
            Writing = (kind, instance, _) =>
            {
                // The answer to the first question is taken: its asking is ended and the drain's bound of that ending armed.
                // Both messages are written here, on the loop's own thread, in the order the case says.
                if (oneWake && !moved && kind == FlowChangeKind.Step && instance == "think" && advisor.Asked.Count == 2 && coordinator.OpenQuestions.Count == 1)
                {
                    moved = true;
                    (endFirst ? (Action)EndTheOther : PassTheBound)();
                    (endFirst ? (Action)PassTheBound : EndTheOther)();
                }
            },
        };
        var runner = new FakeRunner(_starts)
            .On("think", run => run.Attempt == 1
                ? FlowStepResult.AtLimit("turns", "12 turns") with { StoredConversation = true }
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("other", FlowStepResult.AtLimit("turns", "12 turns") with { StoredConversation = true });
        coordinator = TestAdvice.Coordinator(TwoThinking(), runner, new RunnerFacts(), clock, records: records, advisor: advisor, startAsking: asking => asking());

        try
        {
            var session = coordinator.RunAsync(Token);
            await AskedAsync(advisor, 2);
            var think = coordinator.OpenQuestions.Single(question => question.AskedBy(coordinator) == "think");
            var other = coordinator.OpenQuestions.Single(question => question.AskedBy(coordinator) == "other");
            _ = await coordinator.Weighed(coordinator.OfferAnswerAsync(think.Id, "retry"));

            if (!oneWake)
            {
                await ArmedAsync(clock);
                (endFirst ? (Action)EndTheOther : PassTheBound)();
                await OnceAsync(records, () => records.Count(FlowChangeKind.Advised) == 1);
                (endFirst ? (Action)PassTheBound : EndTheOther)();
            }

            var end = await coordinator.Ends(session);
            var bound = PointOfNoReturn.SafePauseDrain.TotalSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var letGo = $"{think.Id} let go: the advisor's runner did not end within {bound} s of its end, and what it spent is counted only where it ends";
            var taken = $"{other.Id} left without a recommendation";

            Assert.Equal(FlowRunStatus.Paused, end.Status);
            Assert.Equal(endFirst ? [taken, letGo] : [letGo, taken], records.Writes.Where(write => write.Kind == FlowChangeKind.Advised).Select(write => write.Detail));
        }
        finally
        {
            thinkGate.TrySetResult(obtained);
        }
    }

    /// <summary>
    /// Askings that end together cost what was read of them and their leaving the lists that keep them, one step each, and a
    /// session's end looks only at what is left to take: a stop ends every asking of as many reason steps at once - its
    /// deferral looking at each asking it ends, a step each - and the passing of each one's drain's bound is read before its
    /// end - a step each read - and lets the asking go, leaving the
    /// askings under way - a step each; their ends then come together as the session's end begins to wait, after the loop
    /// has gone, so the end looks at each asking left to take - a step each - and takes each, leaving the askings let go of
    /// - a step each: five steps for each asking in all, at two sizes. Red where an asking leaves the list that keeps it by a
    /// search of it (<c>FlowCoordinator.AdviceAskings.Leave</c>): each leaving costs what the list holds; and where an asking
    /// taken stays among those let go of (<c>FlowCoordinator.Unlist</c> leaving it there): it never leaves the list, and the
    /// end's leavings cost nothing.
    /// </summary>
    /// <param name="count">How many reason steps ask at once.</param>
    [Theory]
    [InlineData(8)]
    [InlineData(32)]
    public async Task AskingsEndingTogether_CostWhatWasReadOfThem_AndTheSessionsEndLooksOnlyAtWhatIsLeftToTake(int count)
    {
        // One answer for every asking, settled on the session end's own thread as it begins to wait, the loop gone: every end
        // is read there.
        var gate = new StepStarts.Gate<FlowAdvice>(_starts, inline: true);
        var advisor = new Advisor(_ => gate.Hand());
        var steps = string.Concat(Enumerable.Range(1, count).Select(at => $"""

              - name: think{at}
                type: reason
                prompt: work.md
                outputs: work.json
            """));
        var definition = Parse($"""
            name: flow
            maxReasoningAgents: {count}
            advisor:
              agent: advisor
              prompt: prompts/recommend.md
              tier: best
            steps:{steps}
            """);
        var runner = new FakeRunner(_starts);

        foreach (var at in Enumerable.Range(1, count))
        {
            _ = runner.On($"think{at}", FlowStepResult.AtLimit("turns", "12 turns") with { StoredConversation = true });
        }

        var costs = new List<long>();
        var clock = new TimerClock();
        var records = new Records();
        var coordinator = TestAdvice.Coordinator(
            definition,
            runner,
            new RunnerFacts(),
            clock,
            records: records,
            advisor: advisor,
            startAsking: asking => asking(),
            beforeTheAdviceIsWaitedFor: () => _ = gate.TrySetResult(new FlowAdvice(null, null, null, Directory: "advice", NotObtained: "the asking was ended before the advisor answered", Usd: 0.25, Tokens: 100)),
            adviceCounted: costs.Add);

        var session = coordinator.RunAsync(Token);
        await AskedAsync(advisor, count);
        coordinator.RequestStop();

        // Each asking's drain's bound and the wait of nothing else armed: every bound passes at once.
        await ArmedAsync(clock, count);
        clock.Advance(PointOfNoReturn.SafePauseDrain);
        var end = await coordinator.Ends(session);

        Assert.Equal(FlowRunStatus.Stopped, end.Status);
        Assert.Equal(2 * count, records.Count(FlowChangeKind.Advised));
        Assert.Equal(count, records.Writes.Count(write => write.Kind == FlowChangeKind.Advised && write.Detail!.EndsWith(" ended after it was let go, and what its advice spent is counted", StringComparison.Ordinal)));
        Assert.Equal(5L * count, costs.Sum());
        Assert.Equal((0.25 * count, 100L * count), (records.Last!.Spent.Usd, records.Last.Spent.Tokens));
    }

    /// <summary>
    /// A stop once a pause is complete, which the loop applies again at every pass while it stands, costs each pass only the
    /// askings it ends, never those it ended before: as many askings as reason steps run while the pause completes, the stop
    /// ends them all in its first pass - its look a step for each - and they then end one at a time, each taken by a pass of
    /// its own - its read and its leaving the askings under way a step each - so the session costs three steps for each
    /// asking, at two sizes. Red where the stop's deferral goes through the askings under way
    /// (<c>FlowCoordinator.DeferAdvice</c> looking at those it ended before too): every pass costs what is still under way.
    /// </summary>
    /// <param name="count">How many reason steps ask.</param>
    [Theory]
    [InlineData(4)]
    [InlineData(16)]
    public async Task AStopOnceAPauseIsComplete_CostsEachPassOnlyTheAskingsItEnds(int count)
    {
        // Each asking ends where the test ends it, on the thread that ends it.
        var gates = Enumerable.Range(1, count).ToDictionary(at => $"think{at}", _ => new StepStarts.Gate<FlowAdvice>(_starts, inline: true), StringComparer.Ordinal);
        var advisor = new Advisor(call => gates[call.Spelling].Hand());
        var steps = string.Concat(Enumerable.Range(1, count).Select(at => $"""

              - name: think{at}
                type: reason
                prompt: work.md
                outputs: work.json
            """));
        var definition = Parse($"""
            name: flow
            maxReasoningAgents: {count}
            advisor:
              agent: advisor
              prompt: prompts/recommend.md
              tier: best
            steps:{steps}
            """);
        var runner = new FakeRunner(_starts);

        foreach (var at in Enumerable.Range(1, count))
        {
            _ = runner.On($"think{at}", FlowStepResult.AtLimit("turns", "12 turns") with { StoredConversation = true });
        }

        var costs = new List<long>();
        var records = new Records();

        // A clock that never passes the drain's bound on its own: no asking is let go of.
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new TimerClock(), records: records, advisor: advisor, startAsking: asking => asking(), adviceCounted: costs.Add);

        var session = coordinator.RunAsync(Token);
        await AskedAsync(advisor, count);
        coordinator.RequestPause("command");
        await OnceAsync(records, () => records.Saw(FlowChangeKind.PauseCompleted));
        var deferred = OnceAsync(records, () => coordinator.OpenQuestions.All(question => question.Recommendation.State == "deferred"));
        coordinator.RequestStop();
        await deferred;
        var advised = records.Count(FlowChangeKind.Advised);

        foreach (var gate in gates.Values)
        {
            gate.SetResult(new FlowAdvice(null, null, null, Directory: "advice", NotObtained: "the asking was ended before the advisor answered", Usd: 0.25, Tokens: 100));
            advised++;
            await OnceAsync(records, () => records.Count(FlowChangeKind.Advised) == advised);
        }

        var end = await coordinator.Ends(session);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Equal(3L * count, costs.Sum());
        Assert.Equal((0.25 * count, 100L * count), (records.Last!.Spent.Usd, records.Last.Spent.Tokens));
    }

    /// <summary>
    /// An admission walk looks at no asking of the advisor under way: the trees each holds are in the run's kept room from the
    /// asking's start (<c>FlowCoordinator.HoldTheAdvice</c>), and whether one holds a step not started is one look
    /// (<c>FlowCoordinator.PassHolds.Advised</c>) - so the most one walk costs while a chain of other steps passes, one step
    /// at a time, is the same with 8 askings held as with 32. Red where a walk goes through the askings under way
    /// (<c>FlowCoordinator.AdmissionWalk</c> looking at each inside its counted work): each walk costs a step more for each.
    /// </summary>
    [Fact]
    public async Task AnAdmissionWalk_CostsTheSameHoweverManyAskingsOfTheAdvisorAreUnderWay()
    {
        var few = await MostAWalkCostsWhileAskingsAreHeldAsync(8);
        var many = await MostAWalkCostsWhileAskingsAreHeldAsync(32);

        Assert.NotEqual(0L, few);
        Assert.Equal(few, many);
    }

    /// <summary>
    /// The most one admission walk costs, in operations, while a chain of steps passes one at a time with
    /// <paramref name="count"/> askings of the advisor held under way all along.
    /// </summary>
    /// <param name="count">How many reason steps ask, each asking held until the session ends.</param>
    private async Task<long> MostAWalkCostsWhileAskingsAreHeldAsync(int count)
    {
        var held = new HeldAdvisor(_starts);
        var allAsked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var measuring = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var last = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var asked = 0;
        var advisor = new Advisor((_, token) =>
        {
            if (Interlocked.Increment(ref asked) == count)
            {
                allAsked.TrySetResult();
            }

            return held.AdviseAsync(token);
        });
        var thinking = string.Concat(Enumerable.Range(1, count).Select(at => $"""

              - name: think{at}
                type: reason
                prompt: work.md
                outputs: work.json
            """));
        var definition = Parse($"""
            name: flow
            maxReasoningAgents: {count + 1}
            advisor:
              agent: advisor
              prompt: prompts/recommend.md
              tier: best
            steps:{thinking}
              - name: after1
                type: reason
                prompt: work.md
                outputs: work.json
              - name: after2
                type: reason
                prompt: work.md
                outputs: work.json
                dependsOn: [after1]
              - name: after3
                type: reason
                prompt: work.md
                outputs: work.json
                dependsOn: [after2]
              - name: after4
                type: reason
                prompt: work.md
                outputs: work.json
                dependsOn: [after3]
            """);
        // The chain goes on only once every asking is under way, and the walks are measured from the one after the passes that
        // began the askings - each of those walks has the trees the askings hold turned - to the one that starts the chain's
        // last step.
        var runner = new FakeRunner(_starts)
            .OnAsync("after1", async _ =>
            {
                await Comes(allAsked);
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            })
            .On("after2", _ =>
            {
                measuring.TrySetResult();
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            })
            .On("after4", _ =>
            {
                last.TrySetResult();
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });

        foreach (var at in Enumerable.Range(1, count))
        {
            _ = runner.On($"think{at}", FlowStepResult.AtLimit("turns", "12 turns") with { StoredConversation = true });
        }

        var most = 0L;
        var measured = false;
        var coordinator = TestAdvice.Coordinator(
            definition,
            runner,
            new RunnerFacts(),
            new JumpingClock(),
            advisor: advisor,
            walkCounted: work =>
            {
                // Only the walks the chain makes with every asking under way: none the session's end makes.
                if (measuring.Task.IsCompleted && !Volatile.Read(ref measured))
                {
                    most = Math.Max(most, work);
                }
            });
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var session = coordinator.RunAsync(ending.Token);

        try
        {
            await Comes(last);
            Assert.Equal(count, advisor.Asked.Count);
        }
        finally
        {
            Volatile.Write(ref measured, true);

            // The askings are held until the session's end lets them go; their runners end once it has.
            await ending.CancelAsync();
            _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.WaitAsync(Bound, Token));
            held.TornDown.TrySetResult();
        }

        return most;
    }

    /// <summary>
    /// An asking a session's end let go of - its runner outlived the end's wait - whose end comes only after that end took
    /// what had ended is taken where its end reaches the engine: as the first session, its token having ended it, makes its
    /// way out, before that session's last record, which then holds what it spent; or, where it comes between the two
    /// sessions, by the next session of this engine as it starts, before it seeks any advice. Either way what it obtained is
    /// its question's, for the question was given nothing since, so the advisor is asked once and what it spent is counted
    /// once. Red where the way out drops what it reads of an asking (<c>FlowCoordinator.HandBackWhatIsLeft</c> saying nothing
    /// of it) and where the start seeks the advice each question owes before it takes what it read
    /// (<c>FlowCoordinator.RunAsync</c>): the advisor is asked again, paid for twice, and what the first asking obtained is
    /// thrown away; and where the way out of a session its token ended leaves what it read to the next session's start
    /// (<c>FlowCoordinator.RunAsync</c> taking it only where a place or a failure ended the session): the first session's
    /// last record misses what the asking spent.
    /// </summary>
    /// <param name="onTheWayOut">Whether the end comes as the first session makes its way out, rather than between the sessions.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnAskingASessionsEndLetGoOf_IsTakenByItsWayOutOrTheNextSessionsStart_BeforeItSeeksAnyAdvice(bool onTheWayOut)
    {
        // Settled on the thread that settles it: the end is written where the test settles it.
        var gate = new StepStarts.Gate<FlowAdvice>(_starts, inline: true);
        var spent = new FlowAdvice("fail", "the step will not pass", null, Model: "claude-opus-5-5", Directory: "steps/think/advice/1", Usd: 0.02, Tokens: 1500);
        var advisor = new Advisor(_ => gate.Hand());
        var records = new Records
        {
            Writing = (kind, _, _) =>
            {
                // The session's end lets the asking go: its end comes now, after the end took what had ended.
                if (onTheWayOut && kind == FlowChangeKind.Advised && !gate.IsOpen)
                {
                    _ = gate.TrySetResult(spent);
                }
            },
        };

        // A clock whose waits pass at once: the session's end waits for the advisor's runner no longer than its bound.
        var coordinator = TestAdvice.Coordinator(Advised(), AtItsTurnsFirst(), new RunnerFacts(), new JumpingClock(), records: records, advisor: advisor, startAsking: asking => asking());
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(Token);

        var first = coordinator.RunAsync(ending.Token);
        await AskedAsync(advisor);
        await ending.CancelAsync();
        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first.WaitAsync(Bound, Token));

        // The first session's last record holds what the asking spent where its way out took it, and nothing where the end
        // came after it.
        Assert.Equal(
            (FlowChangeKind.SessionEnded, onTheWayOut ? 2 : 1, onTheWayOut ? 0.02 : 0.0, onTheWayOut ? 1500L : 0L),
            (records.Writes[^1].Kind, records.Count(FlowChangeKind.Advised), records.Last!.Spent.Usd, records.Last.Spent.Tokens));

        if (!onTheWayOut)
        {
            gate.SetResult(spent);
        }

        var end = await coordinator.EndsAsync(Token);
        var open = coordinator.OpenQuestions.Single();
        var bound = PointOfNoReturn.SafePauseDrain.TotalSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Single(advisor.Asked);
        Assert.Equal(
            new FlowRecommendation("given", "fail", null, "the step will not pass", "advisor", "advisor", "claude-opus-5-5", "steps/think/advice/1"),
            open.Recommendation);
        Assert.Equal(
            [
                $"{open.Id} let go: the advisor's runner did not end within {bound} s of its end, and what it spent is counted only where it ends",
                $"{open.Id} ended after it was let go and advised 'fail', and what its advice spent is counted",
            ],
            records.Writes.Where(write => write.Kind == FlowChangeKind.Advised).Select(write => write.Detail));
        Assert.Equal((0.02, 1500L), (records.Last!.Spent.Usd, records.Last.Spent.Tokens));
    }

    /// <summary>
    /// An asking one session's end let go of, whose runner ends only as a later session's end waits for that session's own
    /// askings - the later session ended by its token, its loop never reading that end - is taken by the later session's
    /// end: said, and what it spent counted in that session's last record. What it obtained is not its question's, for the
    /// later session sought the question's advice anew since, and its end deferred that. Red where the session's end does
    /// not keep the askings it leaves running (<c>FlowCoordinator.EndAdviceAsync</c>): no later session takes it, and what
    /// it spent is lost; and where an asking let go of gives its question what it obtained though the question was given
    /// something since (<c>FlowCoordinator.Took</c> weighing only that the question is open): the question is said advised.
    /// </summary>
    [Fact]
    public async Task AnAskingASessionsEndLetGoOf_WhoseRunnerEndsAsALaterSessionsEndWaits_IsTakenByThatEnd_ItsSpendCounted()
    {
        // Settled on the thread that settles it: the first asking's runner ends where the test ends it.
        var gate = new StepStarts.Gate<FlowAdvice>(_starts, inline: true);
        var spent = new FlowAdvice("fail", "the step will not pass", null, Model: "claude-opus-5-5", Directory: "steps/think/advice/1", Usd: 0.02, Tokens: 1500);

        // The second asking - the second session's own - runs until its token ends it, and its runner ends then.
        var advisor = new Advisor(async (_, at, token) =>
        {
            if (at == 1)
            {
                return await gate.Hand();
            }

            try
            {
                await new StepStarts.Gate(_starts).Hand(token);
            }
            catch (OperationCanceledException)
            {
            }

            return new FlowAdvice(null, null, null, Directory: "steps/think/advice/2", NotObtained: "the asking was ended before the advisor answered");
        });
        var waits = 0;
        var clock = new TimerClock();
        var records = new Records();
        var coordinator = TestAdvice.Coordinator(
            Advised(),
            AtItsTurnsFirst(),
            new RunnerFacts(),
            clock,
            records: records,
            advisor: advisor,
            startAsking: asking => asking(),
            beforeTheAdviceIsWaitedFor: () =>
            {
                // The second session's end begins its wait: the first asking's runner ends now, its end unread by any loop.
                if (++waits == 2)
                {
                    _ = gate.TrySetResult(spent);
                }
            });
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(Token);

        var first = coordinator.RunAsync(ending.Token);
        await AskedAsync(advisor);
        await ending.CancelAsync();

        // The first session's end waits for the asking's runner no longer than its bound - the drain's bound of the asking's
        // ending and the end's own wait both armed: it lets the asking go.
        await ArmedAsync(clock, 2);
        clock.Advance(PointOfNoReturn.SafePauseDrain);
        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first.WaitAsync(Bound, Token));

        using var endingAgain = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var second = coordinator.RunAsync(endingAgain.Token);
        await AskedAsync(advisor, 2);
        await endingAgain.CancelAsync();
        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second.WaitAsync(Bound, Token));
        var open = coordinator.OpenQuestions.Single();
        var bound = PointOfNoReturn.SafePauseDrain.TotalSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);

        Assert.Equal(
            [
                $"{open.Id} let go: the advisor's runner did not end within {bound} s of its end, and what it spent is counted only where it ends",
                $"{open.Id} left as its ending said it, and what its advice spent is counted",
                $"{open.Id} ended after it was let go, and what its advice spent is counted",
            ],
            records.Writes.Where(write => write.Kind == FlowChangeKind.Advised).Select(write => write.Detail));
        Assert.Equal(
            new FlowRecommendation("deferred", Why: "the session was ended while the advisor ran: the recommendation is sought when the run is resumed with this question still open"),
            open.Recommendation);
        Assert.Equal(FlowChangeKind.SessionEnded, records.Writes[^1].Kind);
        Assert.Equal((0.02, 1500L), (records.Last!.Spent.Usd, records.Last.Spent.Tokens));
    }

    /// <summary>
    /// An asking a session's end let go of, whose runner ends while that session - ended by a place it could not see past,
    /// which no session of this engine follows - waits for its deletions on its way out, is taken on that way out before
    /// the session's last record: said, and what it spent counted in that record. Red where the way out of such a session
    /// leaves what it read of an asking for a next session (<c>FlowCoordinator.RunAsync</c> taking nothing there): the last
    /// record misses what the asking spent, and no record says it ended.
    /// </summary>
    [Fact]
    public async Task AnAskingLetGoOfAsAPlaceEndsTheSession_WhoseRunnerEndsOnTheWayOut_IsTakenBeforeTheLastRecord()
    {
        var untold = UntoldInTheAdvice();

        // Settled on the thread that settles it: the first step's asking ends where the test ends it.
        var gate = new StepStarts.Gate<FlowAdvice>(_starts, inline: true);
        var spent = new FlowAdvice(null, null, null, Directory: "steps/think/advice/1", NotObtained: "the asking was ended before the advisor answered", Usd: 0.25, Tokens: 1500);
        var thinkAsked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var advisor = new Advisor(call =>
        {
            if (call.Spelling == "think")
            {
                thinkAsked.TrySetResult();
                return gate.Hand();
            }

            return Task.FromResult(new FlowAdvice(null, null, null, Directory: "steps/other/advice/1", NotObtained: untold.Message, Usd: 0.25, Tokens: 4800) { Untold = untold });
        });
        var runner = new FakeRunner(_starts)
            .On("think", FlowStepResult.AtLimit("turns", "12 turns") with { StoredConversation = true })
            .OnAsync("other", async _ =>
            {
                // The other step reaches its turns only once the first step's asking runs, so that asking is under way
                // when the place is raised.
                await Comes(thinkAsked);
                return FlowStepResult.AtLimit("turns", "12 turns") with { StoredConversation = true };
            });
        var records = new Records();

        // A clock whose waits pass at once: the session's end waits for the advisor's runner no longer than its bound. Each asking
        // starts where it is asked, so the first waits on the gate before the other step goes on: started on the pool, its thread
        // could still be on its way there as the test opens the gate, and end after the last record.
        var coordinator = TestAdvice.Coordinator(
            TwoThinking(),
            runner,
            new RunnerFacts(),
            new JumpingClock(),
            records: records,
            advisor: advisor,
            startAsking: asking => asking(),
            beforeTheDeletionsAreWaitedFor: () => _ = gate.TrySetResult(spent));

        var raised = await Assert.ThrowsAsync<UntoldPathException>(async () => await coordinator.EndsAsync(Token));
        var bound = PointOfNoReturn.SafePauseDrain.TotalSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);

        Assert.Same(untold, raised);
        Assert.Equal(
            [
                "q2 left without a recommendation",
                $"q1 let go: the advisor's runner did not end within {bound} s of its end, and what it spent is counted only where it ends",
                "q1 ended after it was let go, and what its advice spent is counted",
            ],
            records.Writes.Where(write => write.Kind == FlowChangeKind.Advised).Select(write => write.Detail));
        Assert.Equal(FlowChangeKind.SessionEnded, records.Writes[^1].Kind);
        Assert.Equal((0.5, 6300L), (records.Last!.Spent.Usd, records.Last.Spent.Tokens));
    }

    /// <summary>
    /// An asking let go of whose runner ends as a session that ended in order - stopped - makes its way out, after that
    /// session's end looked at the askings' runners, is taken on that way out before the session's last record: said, and
    /// what it spent counted in that record and in its step's measure, for no session of the engine need follow. A stop ends
    /// both steps' askings, each let go of at its drain's bound; the other step's runner ends as the session's end begins
    /// its wait, so that end takes it, and the first step's runner ends as that taking is recorded, its end read only as the
    /// way out hands back what was left. Red where the way out takes what it read only where a place or a failure ended the
    /// session (<c>FlowCoordinator.RunAsync</c>): the last record and the step's measure miss what the asking spent, and no
    /// record says it ended.
    /// </summary>
    [Fact]
    public async Task AnAskingLetGoOf_WhoseRunnerEndsOnTheWayOutOfASessionEndedInOrder_IsTakenBeforeTheLastRecord()
    {
        // Settled on the thread that settles them: each runner ends where the test ends it.
        var thinkGate = new StepStarts.Gate<FlowAdvice>(_starts, inline: true);
        var otherGate = new StepStarts.Gate<FlowAdvice>(_starts, inline: true);
        var thinkAsked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var advisor = new Advisor(call =>
        {
            if (call.Spelling == "think")
            {
                thinkAsked.TrySetResult();
                return thinkGate.Hand();
            }

            return otherGate.Hand();
        });
        var runner = new FakeRunner(_starts)
            .On("think", FlowStepResult.AtLimit("turns", "12 turns") with { StoredConversation = true })
            .OnAsync("other", async _ =>
            {
                // The other step reaches its turns only once the first step's asking runs, so the first step's question is q1.
                await Comes(thinkAsked);
                return FlowStepResult.AtLimit("turns", "12 turns") with { StoredConversation = true };
            });
        var records = new Records
        {
            Writing = (kind, instance, to) =>
            {
                // The session's end takes the other step's asking: the first step's runner ends now, after that end's look.
                if (kind == FlowChangeKind.Advised && instance == "other" && otherGate.IsOpen)
                {
                    _ = thinkGate.TrySetResult(new FlowAdvice(null, null, null, Directory: "steps/think/advice/1", NotObtained: "the asking was ended before the advisor answered", Usd: 0.25, Tokens: 1500));
                }
            },
        };
        var clock = new TimerClock();
        var coordinator = TestAdvice.Coordinator(
            TwoThinking(),
            runner,
            new RunnerFacts(),
            clock,
            records: records,
            advisor: advisor,
            startAsking: asking => asking(),
            beforeTheAdviceIsWaitedFor: () => _ = otherGate.TrySetResult(new FlowAdvice(null, null, null, Directory: "steps/other/advice/1", NotObtained: "the asking was ended before the advisor answered", Usd: 0.25, Tokens: 4800)));

        var session = coordinator.RunAsync(Token);
        await AskedAsync(advisor, 2);
        coordinator.RequestStop();

        // Each asking's drain's bound and the wait of nothing else armed: both pass at once, and both askings are let go of.
        await ArmedAsync(clock, 2);
        clock.Advance(PointOfNoReturn.SafePauseDrain);
        var end = await coordinator.Ends(session);
        var bound = PointOfNoReturn.SafePauseDrain.TotalSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var advised = records.Writes.Where(write => write.Kind == FlowChangeKind.Advised).Select(write => write.Detail!).ToList();
        var think = coordinator.Instances["think"].Measure?.Advice;

        // The two bounds pass on the pool together, so the order the two let-go records come in is the pool's.
        Assert.Equal(FlowRunStatus.Stopped, end.Status);
        Assert.Equal(
            [
                $"q1 let go: the advisor's runner did not end within {bound} s of its end, and what it spent is counted only where it ends",
                $"q2 let go: the advisor's runner did not end within {bound} s of its end, and what it spent is counted only where it ends",
            ],
            advised.Take(2).Order(StringComparer.Ordinal));
        Assert.Equal(
            [
                "q2 ended after it was let go, and what its advice spent is counted",
                "q1 ended after it was let go, and what its advice spent is counted",
            ],
            advised.Skip(2));
        Assert.Equal(FlowChangeKind.SessionEnded, records.Writes[^1].Kind);
        Assert.Equal((0.5, 6300L), (records.Last!.Spent.Usd, records.Last.Spent.Tokens));
        Assert.Equal(((double?)0.25, (long?)1500L), (think?.Usd, think?.Tokens));
    }

    /// <summary>
    /// An asking let go of whose runner ends while a session - stopped, or ended by its token - waits for its deletions on its
    /// way out, after that session's end handed back what was left, is taken on that way out before the session's last
    /// record: said, what it spent counted in that record and in its step's measure, and what it obtained its question's.
    /// Red where what is left is handed back after the deletions only where a place or a failure ended the session
    /// (<c>FlowCoordinator.RunAsync</c>): the last record misses what the asking spent, and what it obtained is lost.
    /// </summary>
    /// <param name="token">Whether the session's token ends it, rather than a stop.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnAskingLetGoOf_WhoseRunnerEndsWhileTheSessionWaitsForItsDeletions_IsTakenBeforeTheLastRecord(bool token)
    {
        // Settled on the thread that settles it: the runner ends where the test ends it.
        var gate = new StepStarts.Gate<FlowAdvice>(_starts, inline: true);
        var spent = new FlowAdvice("fail", "the step will not pass", null, Model: "claude-opus-5-5", Directory: "steps/think/advice/1", Usd: 0.02, Tokens: 1500);
        var advisor = new Advisor(_ => gate.Hand());
        var records = new Records();

        // A clock whose waits pass at once: the asking is let go of without its runner's end.
        var coordinator = TestAdvice.Coordinator(
            Advised(),
            AtItsTurnsFirst(),
            new RunnerFacts(),
            new JumpingClock(),
            records: records,
            advisor: advisor,
            startAsking: asking => asking(),
            beforeTheDeletionsAreWaitedFor: () => _ = gate.TrySetResult(spent));
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(Token);

        var session = coordinator.RunAsync(ending.Token);
        await AskedAsync(advisor);

        if (token)
        {
            await ending.CancelAsync();
            _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.WaitAsync(Bound, Token));
        }
        else
        {
            coordinator.RequestStop();
            Assert.Equal(FlowRunStatus.Stopped, (await session.WaitAsync(Bound, Token)).Status);
        }

        var open = coordinator.OpenQuestions.Single();
        var bound = PointOfNoReturn.SafePauseDrain.TotalSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var advice = coordinator.Instances["think"].Measure?.Advice;

        Assert.Equal(
            [
                $"{open.Id} let go: the advisor's runner did not end within {bound} s of its end, and what it spent is counted only where it ends",
                $"{open.Id} ended after it was let go and advised 'fail', and what its advice spent is counted",
            ],
            records.Writes.Where(write => write.Kind == FlowChangeKind.Advised).Select(write => write.Detail));
        Assert.Equal(
            new FlowRecommendation("given", "fail", null, "the step will not pass", "advisor", "advisor", "claude-opus-5-5", "steps/think/advice/1"),
            open.Recommendation);
        Assert.Equal(FlowChangeKind.SessionEnded, records.Writes[^1].Kind);
        Assert.Equal((0.02, 1500L), (records.Last!.Spent.Usd, records.Last.Spent.Tokens));
        Assert.Equal(((double?)0.02, (long?)1500L), (advice?.Usd, advice?.Tokens));
    }

    /// <summary>
    /// What a reason step's turn spent, reported while a session that ended done waits for its deletions, is in that
    /// session's last record, for no session need follow it. Red where what is left is handed back after the deletions only
    /// where a place or a failure ended the session (<c>FlowCoordinator.RunAsync</c>): no record holds it.
    /// </summary>
    [Fact]
    public async Task ATurnReportedWhileASessionThatEndedDoneWaitsForItsDeletions_IsInItsLastRecord()
    {
        IFlowRunEvents? events = null;
        var runner = new FakeRunner(_starts).On("think", run =>
        {
            events = run.Events;
            return FlowStepResult.Ended(passed: true, HarnessExit.Success);
        });
        var records = new Records();
        var coordinator = TestAdvice.Coordinator(
            Advised(),
            runner,
            new RunnerFacts(),
            new ManualClock(),
            records: records,
            advisor: TestAdvice.None,
            beforeTheDeletionsAreWaitedFor: () => events!.Used(new FlowTurnSpend(new DssHarness.Core.Agents.AgentUsage(100, 0, 0, 0, 0, 0), 0.125)));

        Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        Assert.Equal(FlowChangeKind.SessionEnded, records.Writes[^1].Kind);
        Assert.Equal((0.125, 100L), (records.Last!.Spent.Usd, records.Last.Spent.Tokens));
        Assert.Equal(0.125, coordinator.Instances["think"].Measure?.Totals?.Usd);
    }

    /// <summary>
    /// The pass that reads the passing of the drain's bound of an asking's ending lets the asking go though its runner ends in
    /// that same pass, before the pass weighs it: the end it sent then is unread, and only what the loop has read decides -
    /// the asking is let go of, and taken as one let go of once its end is read, what it spent counted. The bound passes as
    /// the pass after the answer leaves the step waiting on the advice, and the runner ends as the pass that read the bound
    /// begins. Red where letting go weighs the runner's task (<c>FlowCoordinator.TakeAdviceAsync</c> letting go only of an
    /// asking whose runner has not ended): the asking is taken as one never let go of, and said no longer open.
    /// </summary>
    [Fact]
    public async Task AnAskingWhoseBoundIsRead_IsLetGoOfByThatPass_ThoughItsRunnerEndsAsThePassBegins()
    {
        // Settled on the thread that settles it: the runner ends where the test ends it.
        var gate = new StepStarts.Gate<FlowAdvice>(_starts, inline: true);
        var advisor = new Advisor(_ => gate.Hand());
        var clock = new TimerClock();
        var spent = new FlowAdvice(null, null, null, Directory: "steps/think/advice/1", NotObtained: "the asking was ended before the advisor answered", Usd: 0.02, Tokens: 1500);
        var passed = false;
        var records = new Records();
        var coordinator = TestAdvice.Coordinator(
            Advised(),
            AtItsTurnsFirst(),
            new RunnerFacts(),
            clock,
            records: records,
            advisor: advisor,
            startAsking: asking => asking(),
            leftWaiting: (_, waitsOn) =>
            {
                // The pass after the answer leaves the step waiting on the advice: the bound passes here, its message read
                // by the loop's next wake.
                if (!passed && waitsOn.Contains(FlowWaits.Advice, StringComparer.Ordinal))
                {
                    clock.AdvanceAsync(PointOfNoReturn.SafePauseDrain).GetAwaiter().GetResult();
                    passed = true;
                }
            },
            scheduled: (turn, run) =>
            {
                // The pass that read the bound's passing begins: the runner ends here, its end sent behind what was read.
                if (turn.Kind == FlowTurnKind.Pass && passed)
                {
                    _ = gate.TrySetResult(spent);
                }
            });

        var session = coordinator.RunAsync(Token);
        await AskedAsync(advisor);
        var open = coordinator.OpenQuestions.Single();
        _ = await coordinator.Weighed(coordinator.OfferAnswerAsync(open.Id, "retry"));
        var end = await coordinator.Ends(session);
        var bound = PointOfNoReturn.SafePauseDrain.TotalSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(
            [
                $"{open.Id} let go: the advisor's runner did not end within {bound} s of its end, and what it spent is counted only where it ends",
                $"{open.Id} ended after it was let go, and what its advice spent is counted",
            ],
            records.Writes.Where(write => write.Kind == FlowChangeKind.Advised).Select(write => write.Detail));
        Assert.Equal((0.02, 1500L), (records.Last!.Spent.Usd, records.Last.Spent.Tokens));
    }

    /// <summary>
    /// The session's end takes an asking the loop let go of whose runner has ended by the time the end looks - its end never
    /// read by the loop - what it spent counted and said, as the loop would have taken it. Red where the session's end takes
    /// only the askings under way (<c>FlowCoordinator.EndAdviceAsync</c>): the asking is left for a later session, and this
    /// one neither says it nor counts what it spent.
    /// </summary>
    [Fact]
    public async Task AnAskingLetGoOf_WhoseRunnerEndsAsTheSessionEnds_IsTakenByThatEnd_ItsSpendCounted()
    {
        // Settled on the thread that settles it: the runner has ended once the session's end begins its wait.
        var gate = new StepStarts.Gate<FlowAdvice>(_starts, inline: true);
        var advisor = new Advisor(_ => gate.Hand());
        var clock = new TimerClock();
        var spent = new FlowAdvice(null, null, null, Directory: "steps/think/advice/1", NotObtained: "the asking was ended before the advisor answered", Usd: 0.02, Tokens: 1500);
        var records = new Records();
        var coordinator = TestAdvice.Coordinator(
            Advised(),
            AtItsTurnsFirst(),
            new RunnerFacts(),
            clock,
            records: records,
            advisor: advisor,
            startAsking: asking => asking(),
            beforeTheAdviceIsWaitedFor: () => _ = gate.TrySetResult(spent));

        var session = coordinator.RunAsync(Token);
        await AskedAsync(advisor);
        var open = coordinator.OpenQuestions.Single();
        _ = await coordinator.Weighed(coordinator.OfferAnswerAsync(open.Id, "retry"));
        await ArmedAsync(clock);
        clock.Advance(PointOfNoReturn.SafePauseDrain);
        var end = await coordinator.Ends(session);
        var bound = PointOfNoReturn.SafePauseDrain.TotalSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(
            [
                $"{open.Id} let go: the advisor's runner did not end within {bound} s of its end, and what it spent is counted only where it ends",
                $"{open.Id} ended after it was let go, and what its advice spent is counted",
            ],
            records.Writes.Where(write => write.Kind == FlowChangeKind.Advised).Select(write => write.Detail));
        Assert.Equal((0.02, 1500L), (records.Last!.Spent.Usd, records.Last.Spent.Tokens));
    }

    /// <summary>Two reason steps under the run's advisor, both reasoning at once.</summary>
    private static WorkflowDefinition TwoThinking()
        => Parse("""
            name: flow
            maxReasoningAgents: 2
            advisor:
              agent: advisor
              prompt: prompts/recommend.md
              tier: best
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
              - name: other
                type: reason
                prompt: work.md
                outputs: work.json
            """);

    /// <summary>
    /// An advice still running as a place the session's loop could not see past ends the session is ended and taken as the
    /// token's end takes one - its question deferred to the resume, what it returned written - never left marked sought as a
    /// crash leaves it; and the session's last record names the place beside both questions it leaves open.
    /// </summary>
    [Fact]
    public async Task AnAdviceUnderWayAsAnUntoldPlaceEndsTheSession_IsEndedAndTaken_AsTheTokensEndTakesOne()
    {
        var untold = UntoldInTheAdvice();
        var held = new HeldAdvisor(_starts);
        held.TornDown.SetResult();
        var thinkAsked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var advisor = new Advisor((call, token) =>
        {
            if (call.Spelling == "think")
            {
                thinkAsked.TrySetResult();
                return held.AdviseAsync(token);
            }

            return Task.FromResult(new FlowAdvice(null, null, null, Directory: "steps/other/advice/1", NotObtained: untold.Message, Usd: 0.25, Tokens: 4800) { Untold = untold });
        });
        var runner = new FakeRunner(_starts)
            .On("think", FlowStepResult.AtLimit("turns", "12 turns") with { StoredConversation = true })
            .OnAsync("other", async _ =>
            {
                // The other step reaches its turns only once the first step's asking runs, so that asking is under way
                // when the place is raised.
                await Comes(thinkAsked);
                return FlowStepResult.AtLimit("turns", "12 turns") with { StoredConversation = true };
            });
        var definition = Parse("""
            name: flow
            maxReasoningAgents: 2
            advisor:
              agent: advisor
              prompt: prompts/recommend.md
              tier: best
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
              - name: other
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        var records = new Records();

        // A clock whose waits pass in real time: the session's wait for the advisor's runner is bounded, not skipped.
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), records: records, advisor: advisor);

        var raised = await Assert.ThrowsAsync<UntoldPathException>(async () => await coordinator.EndsAsync(Token));

        Assert.Same(untold, raised);
        Assert.True(held.RunnerEnded);
        Assert.Equal(
            new FlowRecommendation("deferred", Why: "the session was ended while the advisor ran: the recommendation is sought when the run is resumed with this question still open"),
            coordinator.Questions.Single(question => question.Id == "q1").Recommendation);
        Assert.Equal(
            (FlowChangeKind.SessionEnded, "ended at a place it could not see past (where '/repo/.orchestrators/r1/steps/think/advice/1/x' leads cannot be told past "
                + "'/repo/.orchestrators/r1/steps/think/advice/1', which is a directory this process may not look in); waiting on q1, q2"),
            (records.Writes[^1].Kind, records.Writes[^1].Detail));
    }

    /// <summary>
    /// An advisor that raises a place it could not see past before it spent anything still leaves its asking recorded,
    /// the question saying no recommendation was obtained and why, before the place is raised.
    /// </summary>
    [Fact]
    public async Task AnAdvisorThatRaisesAnUntoldPlace_LeavesItsAskingRecorded_BeforeThePlaceIsRaised()
    {
        var untold = UntoldInTheAdvice();
        var advisor = new Advisor(_ => Task.FromException<FlowAdvice>(untold));
        var records = new Records();
        var coordinator = TestAdvice.Coordinator(Advised(), AtItsTurnsFirst(), new RunnerFacts(), new JumpingClock(), records: records, advisor: advisor);

        var raised = await Assert.ThrowsAsync<UntoldPathException>(async () => await coordinator.EndsAsync(Token));

        Assert.Same(untold, raised);
        Assert.Equal(FlowChangeKind.Advised, records.Writes[^2].Kind);
        Assert.Equal("notObtained", coordinator.Questions.Single().Recommendation.State);
    }

    /// <summary>
    /// An advice the session's end took - its token ended the session while the advisor ran - that carries a place it
    /// could not see past is charged and recorded as the session ends, and the place is said beside the interruption,
    /// which keeps its code: never lost with the session, nor raised over it.
    /// </summary>
    [Fact]
    public async Task AnAdviceTheSessionsEndTook_CarryingAnUntoldPlace_IsSaidBesideTheInterruption()
    {
        var untold = UntoldInTheAdvice();
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var advisor = new Advisor(async (_, token) =>
        {
            asked.TrySetResult();
            await HeldUntilEndedAsync(token);

            return new FlowAdvice(null, null, null, Directory: "steps/think/advice/1", NotObtained: untold.Message, Usd: 0.25, Tokens: 4800) { Untold = untold };
        });
        var records = new Records();

        // A clock whose waits pass in real time: the session's wait for the advisor's runner is bounded, not skipped.
        var coordinator = TestAdvice.Coordinator(Advised(), AtItsTurnsFirst(), new RunnerFacts(), new ManualClock(), records: records, advisor: advisor);
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(Token);

        var session = coordinator.RunAsync(ending.Token);
        await Comes(asked);
        await ending.CancelAsync();
        var said = await Assert.ThrowsAsync<HarnessException>(() => session.WaitAsync(Bound, Token));

        // The session's stop is one on its own token, cancelled (KnownCauses.Stop): said as every stop is.
        Assert.Equal((HarnessExit.Cancelled, KnownCauses.Beside(new OperationCanceledException(ending.Token), untold).Message), (said.ExitCode, said.Message));
        Assert.Equal((0.25, 4800L), (records.Last!.Spent.Usd, records.Last.Spent.Tokens));
    }

    /// <summary>
    /// An advice the session's end took - its token ended the session while the advisor ran - whose advisor then raises a
    /// defect of this tool's is raised beside the interruption, never in its place: the session's last record still says it
    /// was cancelled, and the defect and the stop are raised together once it is written, 70. Red where the defect escapes
    /// the session's way out over the stop, its last record unwritten (FlowCoordinator.EndAdviceAsync).
    /// </summary>
    [Fact]
    public async Task AnAdviceTheSessionsEndTook_RaisingADefect_IsRaisedBesideTheInterruption_ItsLastRecordWritten()
    {
        var defect = new InvalidOperationException("the advisor's table is broken.");
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        async Task<FlowAdvice> Raises(CancellationToken token)
        {
            asked.TrySetResult();
            await HeldUntilEndedAsync(token);

            throw defect;
        }

        var advisor = new Advisor((_, token) => Raises(token));
        var records = new Records();

        // A clock whose waits pass in real time: the session's wait for the advisor's runner is bounded, not skipped.
        var coordinator = TestAdvice.Coordinator(Advised(), AtItsTurnsFirst(), new RunnerFacts(), new ManualClock(), records: records, advisor: advisor);
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(Token);

        var session = coordinator.RunAsync(ending.Token);
        await Comes(asked);
        await ending.CancelAsync();
        var raised = await Assert.ThrowsAnyAsync<Exception>(() => session.WaitAsync(Bound, Token));
        var each = KnownCauses.EachKept(raised).ToList();
        var meaning = KnownCauses.MeaningAmong(raised);

        Assert.Equal(2, each.Count);
        Assert.IsAssignableFrom<OperationCanceledException>(each[0]);
        Assert.Same(defect, each[1]);
        Assert.Equal((HarnessExit.InternalError, true), (meaning.ExitCode, meaning.Defect));
        Assert.Equal((FlowChangeKind.SessionEnded, "cancelled; waiting on q1"), (records.Writes[^1].Kind, records.Writes[^1].Detail));
    }

    /// <summary>
    /// An advice the session's end took - its token ended the session while the advisor ran - whose record's write fails as
    /// it is taken never escapes the session's way out: the failure is kept and raised beside the interruption once the
    /// session's last record is written, which still says it was cancelled, 70. Red where the write's failure escapes the
    /// taking past the rest of the way out, the session's last record unwritten (FlowCoordinator.EndAdviceAsync).
    /// </summary>
    [Fact]
    public async Task AnAdviceTheSessionsEndTook_WhoseRecordsWriteFails_IsRaisedBesideTheInterruption_ItsLastRecordWritten()
    {
        var broke = new InvalidOperationException("the records broke");
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var advisor = new Advisor(async (_, token) =>
        {
            asked.TrySetResult();
            await HeldUntilEndedAsync(token);

            return new FlowAdvice(null, null, null, Directory: "steps/think/advice/1", NotObtained: "the asking was ended before the advisor answered", Usd: 0.25, Tokens: 4800);
        });
        var records = new Records { Fails = kind => kind == FlowChangeKind.Advised ? broke : null };

        // A clock whose waits pass in real time: the session's wait for the advisor's runner is bounded, not skipped.
        var coordinator = TestAdvice.Coordinator(Advised(), AtItsTurnsFirst(), new RunnerFacts(), new ManualClock(), records: records, advisor: advisor);
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(Token);

        var session = coordinator.RunAsync(ending.Token);
        await Comes(asked);
        await ending.CancelAsync();
        var raised = await Assert.ThrowsAnyAsync<Exception>(() => session.WaitAsync(Bound, Token));
        var each = KnownCauses.EachKept(raised).ToList();
        var meaning = KnownCauses.MeaningAmong(raised);

        Assert.Equal(2, each.Count);
        Assert.IsAssignableFrom<OperationCanceledException>(each[0]);
        Assert.Same(broke, each[1]);
        Assert.Equal((HarnessExit.InternalError, true), (meaning.ExitCode, meaning.Defect));
        Assert.Equal((FlowChangeKind.SessionEnded, "cancelled; waiting on q1"), (records.Writes[^1].Kind, records.Writes[^1].Detail));
    }

    /// <summary>
    /// A session its token ended whose last record then cannot be written - a full disk - keeps the stop as what ended it:
    /// the write's failure is raised beside the interruption, never in its place, 130 with both said. Red where the write's
    /// failure escapes the session's way out alone, the stop lost (FlowCoordinator.SessionAsync's token catch).
    /// </summary>
    [Fact]
    public async Task ASessionItsTokenEnded_WhoseLastRecordCannotBeWritten_KeepsTheStop_TheFailureBesideIt_130()
    {
        var full = new IOException("There is not enough space on the disk.");
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var advisor = new Advisor(async (_, token) =>
        {
            asked.TrySetResult();
            await HeldUntilEndedAsync(token);

            return new FlowAdvice(null, null, null, Directory: "steps/think/advice/1", NotObtained: "the asking was ended before the advisor answered", Usd: 0.25, Tokens: 4800);
        });
        var records = new Records { Fails = kind => kind == FlowChangeKind.SessionEnded ? full : null };

        // A clock whose waits pass in real time: the session's wait for the advisor's runner is bounded, not skipped.
        var coordinator = TestAdvice.Coordinator(Advised(), AtItsTurnsFirst(), new RunnerFacts(), new ManualClock(), records: records, advisor: advisor);
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(Token);

        var session = coordinator.RunAsync(ending.Token);
        await Comes(asked);
        await ending.CancelAsync();
        var raised = await Assert.ThrowsAnyAsync<Exception>(() => session.WaitAsync(Bound, Token));
        var each = KnownCauses.EachKept(raised).ToList();
        var meaning = KnownCauses.MeaningAmong(raised);

        Assert.Equal(2, each.Count);
        Assert.IsAssignableFrom<OperationCanceledException>(each[0]);
        Assert.Same(full, each[1]);
        Assert.Equal((HarnessExit.Cancelled, false), (meaning.ExitCode, meaning.Defect));
        Assert.Contains(full.Message, meaning.Message, StringComparison.Ordinal);
        Assert.Equal(0, records.Count(FlowChangeKind.SessionEnded));
    }

    /// <summary>
    /// What the session hands back as it ends - here a turn a reason step's runner reported once the loop's last read was
    /// over, charged on its step's record - whose write fails never keeps the session's last record from being written: the
    /// failure is kept as every failure of the way out is and raised once that record is written, beside the interruption.
    /// Red where the hand-back's failure escapes the session's way out, its last record unwritten
    /// (FlowCoordinator.HandBackWhatIsLeft through FlowCoordinator.KeepOnTheWayOut).
    /// </summary>
    [Fact]
    public async Task WhatTheSessionHandsBack_WhoseWriteFails_KeepsItsLastRecordWritten_TheFailureRaisedBesideTheStop()
    {
        var broke = new IOException("There is not enough space on the disk.");
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var advisor = new Advisor(async (_, token) =>
        {
            asked.TrySetResult();
            await HeldUntilEndedAsync(token);

            return new FlowAdvice(null, null, null, Directory: "steps/think/advice/1", NotObtained: "the asking was ended before the advisor answered", Usd: 0.25, Tokens: 4800);
        });
        IFlowRunEvents? events = null;
        var runner = new FakeRunner(_starts).On("think", run =>
        {
            events = run.Events;
            return run.Attempt == 1 ? FlowStepResult.AtLimit("turns", "12 turns") with { StoredConversation = true } : FlowStepResult.Ended(passed: true, HarnessExit.Success);
        });
        var handingBack = false;
        var records = new Records { Fails = kind => Volatile.Read(ref handingBack) && kind == FlowChangeKind.Step ? broke : null };

        // The turn reaches the session as its end begins its wait for the advice: after the loop's last read, so only what
        // the session hands back takes it.
        var coordinator = TestAdvice.Coordinator(
            Advised(),
            runner,
            new RunnerFacts(),
            new ManualClock(),
            records: records,
            advisor: advisor,
            beforeTheAdviceIsWaitedFor: () =>
            {
                Volatile.Write(ref handingBack, true);
                events!.Used(new FlowTurnSpend(new DssHarness.Core.Agents.AgentUsage(100, 0, 0, 0, 0, 0), 0.125));
            });
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(Token);

        var session = coordinator.RunAsync(ending.Token);
        await Comes(asked);
        await ending.CancelAsync();
        var raised = await Assert.ThrowsAnyAsync<Exception>(() => session.WaitAsync(Bound, Token));
        var each = KnownCauses.EachKept(raised).ToList();

        Assert.IsAssignableFrom<OperationCanceledException>(each[0]);
        Assert.Contains(broke, each);
        Assert.Equal((HarnessExit.Cancelled, false), (KnownCauses.MeaningAmong(raised).ExitCode, KnownCauses.MeaningAmong(raised).Defect));
        Assert.Equal((FlowChangeKind.SessionEnded, "cancelled; waiting on q1"), (records.Writes[^1].Kind, records.Writes[^1].Detail));
    }

    /// <summary>
    /// An advice the session's end took whose recommendation met a full disk as its question was written is paid for once:
    /// what it spent is on the asking step's own record all the same, and the question is written again, with room, before
    /// the session's last record - so the run taken up counts the spend and asks no advisor again. Red where the question
    /// that could not be written leaves the spend unrecorded (FlowCoordinator.Took), and where it is not written again, so
    /// the run taken up seeks, and pays for, the recommendation a second time (FlowRunRecords.Keep).
    /// </summary>
    [Fact]
    public async Task AnAdviceTheSessionsEndTook_WhoseQuestionMetAFullDisk_IsCountedAndNeverPaidForAgainByTheRunTakenUp()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new DssHarness.Core.Repository.HarnessLayout(temp.Path, temp.Path), "r1");
        var definition = Advised();
        var full = new IOException("There is not enough space on the disk.");
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var advisor = new Advisor(async (_, token) =>
        {
            asked.TrySetResult();
            await HeldUntilEndedAsync(token);

            return new FlowAdvice("more", "the step was nearly done", null, Model: "claude-opus-5-5", Directory: "steps/think/advice/1", Usd: 0.25, Tokens: 4800);
        });

        using (var records = WriteFailsOnce.Records(harness, layout, definition, OrchestratorLayout.QuestionsFileName, "the step was nearly done", full))
        {
            // A clock whose waits pass in real time: the session's wait for the advisor's runner is bounded, not skipped.
            var coordinator = TestAdvice.Coordinator(definition, AtItsTurnsFirst(), new RunnerFacts(), new ManualClock(), records: records, advisor: advisor);
            using var ending = CancellationTokenSource.CreateLinkedTokenSource(Token);
            var session = coordinator.RunAsync(ending.Token);
            await Comes(asked);
            await ending.CancelAsync();
            var each = KnownCauses.EachKept(await Assert.ThrowsAnyAsync<Exception>(() => session.WaitAsync(Bound, Token))).ToList();

            Assert.Equal(2, each.Count);
            Assert.IsAssignableFrom<OperationCanceledException>(each[0]);
            Assert.Same(full, each[1]);
        }

        await TakenUpAsync(harness, layout, definition, new Dictionary<string, string>(StringComparer.Ordinal) { ["think"] = "the step was nearly done" }, (4800L, 0.25));
    }

    /// <summary>
    /// Memory that runs out as a session its token ended writes what an advice came to is raised beside the stop, neither
    /// hiding the other, and nothing is written after it, the session's last record among it: the run stands as a crash
    /// there leaves it. Red where the way out goes on to its last record past it (FlowCoordinator.Write's cut-off).
    /// </summary>
    [Fact]
    public async Task AnAdviceTheSessionsEndTook_WhoseQuestionMetMemoryThatRanOut_IsTheLastThingWritten()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new DssHarness.Core.Repository.HarnessLayout(temp.Path, temp.Path), "r1");
        var definition = Advised();
        var ranOut = new OutOfMemoryException();
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var advisor = new Advisor(async (_, token) =>
        {
            asked.TrySetResult();
            await HeldUntilEndedAsync(token);

            return new FlowAdvice("more", "the step was nearly done", null, Model: "claude-opus-5-5", Directory: "steps/think/advice/1", Usd: 0.25, Tokens: 4800);
        });

        using (var records = WriteFailsOnce.Records(harness, layout, definition, OrchestratorLayout.QuestionsFileName, "the step was nearly done", ranOut))
        {
            var coordinator = TestAdvice.Coordinator(definition, AtItsTurnsFirst(), new RunnerFacts(), new ManualClock(), records: records, advisor: advisor);
            using var ending = CancellationTokenSource.CreateLinkedTokenSource(Token);
            var session = coordinator.RunAsync(ending.Token);
            await Comes(asked);
            await ending.CancelAsync();
            var each = KnownCauses.EachKept(await Assert.ThrowsAnyAsync<Exception>(() => session.WaitAsync(Bound, Token))).ToList();

            Assert.Equal(2, each.Count);
            Assert.IsAssignableFrom<OperationCanceledException>(each[0]);
            Assert.Same(ranOut, each[1]);
        }

        Assert.DoesNotContain(SpeltRun.ReadEvents(layout).Events, said => said.Kind == FlowEvent.KindOf(FlowChangeKind.SessionEnded));
    }

    /// <summary>
    /// An advice the session's loop took - the path of every real run, whose session no token ends - whose recommendation met
    /// a full disk as its question was written is paid for once: the session ends on the disk's failure alone, in its own
    /// code (16), its last record saying it, and before that record the question is written again, with room - so the run
    /// taken up counts the spend and asks no advisor again. Red where a file's failure the loop meets leaves what a crash
    /// leaves, the question still marked sought (FlowCoordinator.SessionAsync).
    /// </summary>
    [Fact]
    public async Task AnAdviceTheLoopTook_WhoseQuestionMetAFullDisk_IsCountedAndNeverPaidForAgainByTheRunTakenUp()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new DssHarness.Core.Repository.HarnessLayout(temp.Path, temp.Path), "r1");
        var definition = Advised();
        var full = new IOException("There is not enough space on the disk.");
        var advisor = new Advisor(_ => Task.FromResult(new FlowAdvice("more", "the step was nearly done", null, Model: "claude-opus-5-5", Directory: "steps/think/advice/1", Usd: 0.25, Tokens: 4800)));

        using (var records = WriteFailsOnce.Records(harness, layout, definition, OrchestratorLayout.QuestionsFileName, "the step was nearly done", full))
        {
            var coordinator = TestAdvice.Coordinator(definition, AtItsTurnsFirst(), new RunnerFacts(), new ManualClock(), records: records, advisor: advisor);
            var raised = await Assert.ThrowsAsync<IOException>(async () => await coordinator.EndsAsync(Token));

            Assert.Same(full, raised);
            Assert.Equal((HarnessExit.FileFailed, full.Message), (KnownCauses.MeaningAmong(raised).ExitCode, KnownCauses.MeaningAmong(raised).Message));
        }

        var last = SpeltRun.ReadEvents(layout).Events[^1];
        Assert.Equal((FlowEvent.KindOf(FlowChangeKind.SessionEnded), "ended by a failure (There is not enough space on the disk); waiting on q1"), (last.Kind, last.Detail));
        await TakenUpAsync(harness, layout, definition, new Dictionary<string, string>(StringComparer.Ordinal) { ["think"] = "the step was nearly done" }, (4800L, 0.25));
    }

    /// <summary>
    /// A question whose write saying its recommendation is sought meets a full disk has no advisor asked by the session the
    /// disk ends: no recommendation is paid for that the records do not say is sought. It is left deferred to the resume,
    /// and the run taken up asks its advisor once, its spend counted. Red where an advisor is
    /// started past a write that failed earlier in the change (FlowCoordinator.SeekAdvice's EndsHere after the sought write).
    /// </summary>
    [Fact]
    public async Task AQuestionWhoseSoughtWriteMetAFullDisk_AsksNoAdvisorInTheSessionItEnds_AndOnceInTheRunTakenUp()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new DssHarness.Core.Repository.HarnessLayout(temp.Path, temp.Path), "r1");
        var definition = Advised();
        var full = new IOException("There is not enough space on the disk.");
        var advisor = new Advisor(_ => Task.FromResult(new FlowAdvice("more", "asked in the session the disk ended", null, Usd: 0.25, Tokens: 4800)));

        using (var records = WriteFailsOnce.Records(harness, layout, definition, OrchestratorLayout.QuestionsFileName, "a recommendation is being sought from the advisor", full))
        {
            var coordinator = TestAdvice.Coordinator(definition, AtItsTurnsFirst(), new RunnerFacts(), new ManualClock(), records: records, advisor: advisor);
            var raised = await Assert.ThrowsAnyAsync<Exception>(async () => await coordinator.EndsAsync(Token));

            Assert.Contains(full, KnownCauses.EachKept(raised));
            Assert.Equal(HarnessExit.FileFailed, KnownCauses.MeaningAmong(raised).ExitCode);
        }

        Assert.Empty(advisor.Asked);
        Assert.Equal("deferred", harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Of("q1")!.Recommendation!.State);

        var again = new Advisor(_ => Task.FromResult(new FlowAdvice("more", "asked once, at the resume", null, Usd: 0.25, Tokens: 4800)));
        var taken = new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!);

        using (var records = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition)))
        {
            var resumed = TestAdvice.Coordinator(definition, AtItsTurnsFirst(), new RunnerFacts(), new JumpingClock(), records: records, resume: taken, advisor: again);

            Assert.Equal(FlowRunStatus.Paused, (await resumed.EndsAsync(Token)).Status);
        }

        _ = Assert.Single(again.Asked);
        var q1 = harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Of("q1")!;
        Assert.Equal(("open", "given", "asked once, at the resume"), (q1.State, q1.Recommendation!.State, q1.Recommendation.Why));
        var counted = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Spent;
        Assert.Equal((4800L, 0.25), (counted.Tokens, counted.Usd));
    }

    /// <summary>
    /// What else a session holds as a full disk its loop met ends it is written all the same, as a place met there has it
    /// written: an advice still under way is ended, what it answered given to its question and what it spent counted, and the
    /// turn another step spent after its attempt, which the loop had not read, is charged on that step's record - beside the
    /// advice whose question met the disk, written again. The run taken up counts all three and asks no advisor again. Red
    /// where a file's failure the loop meets leaves what a crash leaves (FlowCoordinator.SessionAsync).
    /// </summary>
    [Fact]
    public async Task WhatASessionHoldsAsAFullDiskItsLoopMetEndsIt_IsCountedByTheRunTakenUp()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new DssHarness.Core.Repository.HarnessLayout(temp.Path, temp.Path), "r1");
        var definition = TwoThinking();
        var full = new IOException("There is not enough space on the disk.");
        var otherAsked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        FlowStepRun? other = null;
        var advisor = new Advisor(async (call, token) =>
        {
            if (call.Spelling == "think")
            {
                await Comes(otherAsked);
                return new FlowAdvice("more", "the step was nearly done", null, Directory: "steps/think/advice/1", Usd: 0.25, Tokens: 4800);
            }

            otherAsked.TrySetResult();
            await HeldUntilEndedAsync(token);

            return new FlowAdvice("retry", "it went wrong", null, Directory: "steps/other/advice/1", Usd: 0.5, Tokens: 100);
        });
        var runner = new FakeRunner(_starts)
            .On("think", FlowStepResult.AtLimit("turns", "12 turns") with { StoredConversation = true })
            .On("other", run =>
            {
                other = run;
                return FlowStepResult.AtLimit("turns", "12 turns") with { StoredConversation = true };
            });

        using (var kept = WriteFailsOnce.Records(harness, layout, definition, OrchestratorLayout.QuestionsFileName, "the step was nearly done", full))
        {
            // The other step's late turn is said as the write that fails is made: past the loop's last read of its messages.
            var records = new BeforeTheQuestion(kept, "the step was nearly done", () => other!.Events.Used(new FlowTurnSpend(new DssHarness.Core.Agents.AgentUsage(100, 0, 0, 0, 0, 0), 0.125)));
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), records: records, advisor: advisor);

            Assert.Same(full, await Assert.ThrowsAsync<IOException>(async () => await coordinator.EndsAsync(Token)));
        }

        await TakenUpAsync(harness, layout, definition, new Dictionary<string, string>(StringComparer.Ordinal) { ["think"] = "the step was nearly done", ["other"] = "it went wrong" }, (5000L, 0.875));
    }

    /// <summary>
    /// What a step answers while a session a full disk ends waits for the advice it ended, or then for its deletions, is
    /// recorded as one that came before it is: the step done in the records, the session's last record naming no step still
    /// running. Red where the messages left are read only as the session begins to end, or not again once its deletions have
    /// ended (FlowCoordinator.SessionAsync).
    /// </summary>
    /// <param name="amongTheDeletions">Whether the step answers as the session waits for its deletions, rather than for the advice.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnAnswerThatComesAsAnEndingSessionEndsItsAdvice_IsRecorded(bool amongTheDeletions)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new DssHarness.Core.Repository.HarnessLayout(temp.Path, temp.Path), "r1");
        var definition = Parse("""
            name: flow
            maxReasoningAgents: 3
            advisor:
              agent: advisor
              prompt: prompts/recommend.md
              tier: best
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
              - name: other
                type: reason
                prompt: work.md
                outputs: work.json
              - name: late
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        var full = new IOException("There is not enough space on the disk.");
        var otherAsked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var late = new StepStarts.Gate<FlowStepResult>(_starts);
        FlowCoordinator? coordinator = null;
        var advisor = new Advisor(async (call, token) =>
        {
            if (call.Spelling == "think")
            {
                await Comes(otherAsked);
                return new FlowAdvice("more", "the step was nearly done", null, Directory: "steps/think/advice/1", Usd: 0.25, Tokens: 4800);
            }

            otherAsked.TrySetResult();
            await HeldUntilEndedAsync(token);

            if (!amongTheDeletions)
            {
                // The session waits for this advice, which it ended: the third step answers now, past what was left as it began to end.
                var answering = coordinator!.Instances["late"].Runner!;
                late.SetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
                await answering;
            }

            return new FlowAdvice("retry", "it went wrong", null, Directory: "steps/other/advice/1", Usd: 0.5, Tokens: 100);
        });
        var runner = new FakeRunner(_starts)
            .On("think", FlowStepResult.AtLimit("turns", "12 turns") with { StoredConversation = true })
            .On("other", FlowStepResult.AtLimit("turns", "12 turns") with { StoredConversation = true })
            .OnAsync("late", _ => late.Hand());

        using (var records = WriteFailsOnce.Records(harness, layout, definition, OrchestratorLayout.QuestionsFileName, "the step was nearly done", full))
        {
            coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), records: records, advisor: advisor, beforeTheDeletionsAreWaitedFor: () =>
            {
                if (amongTheDeletions)
                {
                    // What the session's end reads before its deletions it has read: the answer is posted here, and nowhere else.
                    var answering = coordinator!.Instances["late"].Runner!;
                    late.SetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
                    TestWaits.Until(() => answering.IsCompleted, () => "the step never answered");
                }
            });

            Assert.Same(full, await Assert.ThrowsAsync<IOException>(async () => await coordinator.EndsAsync(Token)));
        }

        var last = SpeltRun.ReadEvents(layout).Events[^1];
        Assert.Equal((FlowEvent.KindOf(FlowChangeKind.SessionEnded), "ended by a failure (There is not enough space on the disk); waiting on q1, q2"), (last.Kind, last.Detail));
        Assert.Equal(nameof(FlowInstanceState.Done), harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "late").State);
    }

    /// <summary>
    /// Takes run <c>r1</c> up, its open questions answered: each, by the step that asked, holds the recommendation given for
    /// the reason <paramref name="given"/> names, no advisor is asked again, and the run has spent <paramref name="spent"/> once done.
    /// </summary>
    private async Task TakenUpAsync(HarnessFactory harness, OrchestratorLayout layout, WorkflowDefinition definition, Dictionary<string, string> given, (long Tokens, double Usd) spent)
    {
        var again = new Advisor(_ => Task.FromResult(new FlowAdvice("more", "asked again", null, Usd: 0.25, Tokens: 4800)));
        var taken = new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!);

        using (var records = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition)))
        {
            // Answered more, each step goes on in the attempt that met its limit, and passes.
            var resumed = TestAdvice.Coordinator(definition, new FakeRunner(_starts), new RunnerFacts(), new JumpingClock(), records: records, resume: taken, advisor: again);
            var open = resumed.OpenQuestions.ToList();
            Assert.Equal(
                given.OrderBy(each => each.Key, StringComparer.Ordinal).Select(each => (each.Key, "given", (string?)each.Value)),
                harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Questions
                    .Select(question => (question.RaisedBy!.Step!, question.Recommendation!.State, question.Recommendation.Why))
                    .OrderBy(each => each.Item1, StringComparer.Ordinal));
            Assert.Equal(given.Count, open.Count);
            Assert.All(open, question => Assert.True(resumed.TryAnswer(question.Id, "more", null, out var problem), problem));
            Assert.Equal(FlowRunStatus.Done, (await resumed.EndsAsync(Token)).Status);
        }

        Assert.Empty(again.Asked);
        var counted = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Spent;
        Assert.Equal(spent, (counted.Tokens, counted.Usd));
    }

    /// <summary>The run's records, and what is done as its questions are written with <paramref name="words"/> as why one's recommendation is given, before they are, once.</summary>
    /// <param name="inner">The run's records.</param>
    /// <param name="words">Why it is given.</param>
    /// <param name="before">What is done.</param>
    private sealed class BeforeTheQuestion(IFlowRecords inner, string words, Action before) : RecordsOver(inner)
    {
        private bool _done;

        public override void Question(IReadOnlyList<FlowQuestionEntry> questions, IReadOnlyList<FlowRefusedAnswer>? refused)
        {
            if (!_done && questions.Any(question => question.Recommendation?.Why == words))
            {
                _done = true;
                before();
            }

            base.Question(questions, refused);
        }
    }

    /// <summary>
    /// The deferral of an advice its session's token ended - its question's recommendation deferred to the resume - whose
    /// write of the questions fails never escapes the session's way out: the failure is kept and raised beside the
    /// interruption once the session's last record is written, which still says it was cancelled. Red where the deferral's
    /// failure escapes past the rest of the way out, the session's last record unwritten (FlowCoordinator.EndAdviceAsync's
    /// keeping of DeferAdvice).
    /// </summary>
    [Fact]
    public async Task AnAdviceTheSessionsEndDeferred_WhoseQuestionsWriteFails_IsRaisedBesideTheInterruption_ItsLastRecordWritten()
    {
        var full = new IOException("There is not enough space on the disk.");
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var advisor = new Advisor(async (_, token) =>
        {
            asked.TrySetResult();
            await HeldUntilEndedAsync(token);

            return new FlowAdvice(null, null, null, Directory: "steps/think/advice/1", NotObtained: "the asking was ended before the advisor answered", Usd: 0.25, Tokens: 4800);
        });
        Exception? failing = null;
        var records = new Records { QuestionFails = () => Interlocked.Exchange(ref failing, null) };

        // A clock whose waits pass in real time: the session's wait for the advisor's runner is bounded, not skipped.
        var coordinator = TestAdvice.Coordinator(Advised(), AtItsTurnsFirst(), new RunnerFacts(), new ManualClock(), records: records, advisor: advisor);
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(Token);

        var session = coordinator.RunAsync(ending.Token);
        await Comes(asked);

        // The next write of the questions - the deferral's, as the session's end takes the advice - fails, once.
        Volatile.Write(ref failing, full);
        await ending.CancelAsync();
        var raised = await Assert.ThrowsAnyAsync<Exception>(() => session.WaitAsync(Bound, Token));
        var each = KnownCauses.EachKept(raised).ToList();

        Assert.Equal(2, each.Count);
        Assert.IsAssignableFrom<OperationCanceledException>(each[0]);
        Assert.Same(full, each[1]);
        Assert.Equal((HarnessExit.Cancelled, false), (KnownCauses.MeaningAmong(raised).ExitCode, KnownCauses.MeaningAmong(raised).Defect));
        Assert.Equal((FlowChangeKind.SessionEnded, "cancelled; waiting on q1"), (records.Writes[^1].Kind, records.Writes[^1].Detail));
    }

    /// <summary>
    /// An advice the session's end let go of - its token ended the session, and the advisor's runner outlived the drain's
    /// bound of its end - whose record of the letting go fails never escapes the session's way out: the failure is kept and
    /// raised beside the interruption once the session's last record is written, which still says it was cancelled. Red
    /// where the letting go's failure escapes past the rest of the way out, the session's last record unwritten
    /// (FlowCoordinator.EndAdviceAsync's keeping of LetGo).
    /// </summary>
    [Fact]
    public async Task AnAdviceTheSessionsEndLetGoOf_WhoseRecordFails_IsRaisedBesideTheInterruption_ItsLastRecordWritten()
    {
        var full = new IOException("There is not enough space on the disk.");
        var held = new HeldAdvisor(_starts);
        var advisor = new Advisor((_, token) => held.AdviseAsync(token));
        var ended = false;
        var records = new Records { Fails = kind => Volatile.Read(ref ended) && kind == FlowChangeKind.Advised ? full : null };

        // A clock whose waits pass at once: the drain's bound of the advice's end passes with its runner still going.
        var coordinator = TestAdvice.Coordinator(Advised(), AtItsTurnsFirst(), new RunnerFacts(), new JumpingClock(), records: records, advisor: advisor);
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(Token);

        try
        {
            var session = coordinator.RunAsync(ending.Token);
            await AskedAsync(advisor);

            Volatile.Write(ref ended, true);
            await ending.CancelAsync();
            var raised = await Assert.ThrowsAnyAsync<Exception>(() => session.WaitAsync(Bound, Token));
            var each = KnownCauses.EachKept(raised).ToList();

            Assert.False(held.RunnerEnded);
            Assert.Equal(2, each.Count);
            Assert.IsAssignableFrom<OperationCanceledException>(each[0]);
            Assert.Same(full, each[1]);
            Assert.Equal((FlowChangeKind.SessionEnded, "cancelled; waiting on q1"), (records.Writes[^1].Kind, records.Writes[^1].Detail));
        }
        finally
        {
            held.TornDown.TrySetResult();
        }
    }

    /// <summary>
    /// Two advices the session's end took - its token ended the session while both advisors ran - each of whose advisors then
    /// raises a defect of its own are both raised, beside the interruption, none dropped for another: every asking the end
    /// takes is read, and what each raised kept and raised together once the session's last record is written, 70. Red
    /// where the first raised ends the taking, or only the first failure of the way out is kept
    /// (FlowCoordinator.EndAdviceAsync, FlowCoordinator.KeepOnTheWayOut).
    /// </summary>
    [Fact]
    public async Task TwoAdvicesTheSessionsEndTook_EachRaisingADefect_AreRaisedTogether_NoneDropped()
    {
        var thinking = new InvalidOperationException("the advisor's table is broken.");
        var othering = new InvalidOperationException("the advisor's other table is broken.");
        var thinkAsked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var otherAsked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        async Task<FlowAdvice> Raises(Exception defect, TaskCompletionSource asked, CancellationToken token)
        {
            asked.TrySetResult();
            await HeldUntilEndedAsync(token);

            throw defect;
        }

        var advisor = new Advisor((call, token) => call.Spelling == "think" ? Raises(thinking, thinkAsked, token) : Raises(othering, otherAsked, token));
        var runner = new FakeRunner(_starts)
            .On("think", FlowStepResult.AtLimit("turns", "12 turns") with { StoredConversation = true })
            .On("other", FlowStepResult.AtLimit("turns", "12 turns") with { StoredConversation = true });
        var definition = Parse("""
            name: flow
            maxReasoningAgents: 2
            advisor:
              agent: advisor
              prompt: prompts/recommend.md
              tier: best
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
              - name: other
                type: reason
                prompt: work.md
                outputs: work.json
            """);

        // A clock whose waits pass in real time: the session's wait for the advisors' runners is bounded, not skipped.
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), advisor: advisor);
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(Token);

        var session = coordinator.RunAsync(ending.Token);
        await Comes(thinkAsked);
        await Comes(otherAsked);
        await ending.CancelAsync();
        var raised = await Assert.ThrowsAnyAsync<Exception>(() => session.WaitAsync(Bound, Token));
        var each = KnownCauses.EachKept(raised).ToList();

        Assert.Equal(3, each.Count);
        Assert.IsAssignableFrom<OperationCanceledException>(each[0]);
        Assert.Equal([othering, thinking], each.Skip(1).OrderBy(one => one.Message, StringComparer.Ordinal));
        Assert.Equal((HarnessExit.InternalError, true), (KnownCauses.MeaningAmong(raised).ExitCode, KnownCauses.MeaningAmong(raised).Defect));
    }

    /// <summary>
    /// Where a defect is already ending the session - a write of its records broke - as an advice its end takes raises a
    /// defect of its own, neither hides the other: both are raised together, the session's first, 70, and the session writes
    /// no last record and defers no question, for a defect leaves what a crash leaves. Red where the
    /// advice's defect escapes the session's way out in place of what was ending it (FlowCoordinator.EndAdviceAsync), and
    /// where a defect the loop meets ends the session as a failure does (FlowCoordinator.SessionAsync).
    /// </summary>
    [Fact]
    public async Task AnAdviceTheSessionsEndTook_RaisingADefect_AsADefectEndsTheSession_IsRaisedBesideIt_NeitherHidden()
    {
        var broke = new InvalidOperationException("the records broke");
        var defect = new InvalidOperationException("the advisor's table is broken.");
        var thinkAsked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var armed = 0;

        async Task<FlowAdvice> Raises(CancellationToken token)
        {
            thinkAsked.TrySetResult();
            await HeldUntilEndedAsync(token);

            throw defect;
        }

        var advisor = new Advisor((_, token) => Raises(token));
        var runner = new FakeRunner(_starts)
            .On("think", FlowStepResult.AtLimit("turns", "12 turns") with { StoredConversation = true })
            .OnAsync("other", async _ =>
            {
                // The other step ends only once the first step's asking runs, and the write of its end breaks: so the
                // session ends by that defect while the asking is under way.
                await Comes(thinkAsked);
                Interlocked.Exchange(ref armed, 1);
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });
        var definition = Parse("""
            name: flow
            maxReasoningAgents: 2
            advisor:
              agent: advisor
              prompt: prompts/recommend.md
              tier: best
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
              - name: other
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        var records = new Records { Fails = _ => Interlocked.Exchange(ref armed, 0) == 1 ? broke : null };

        // A clock whose waits pass in real time: the session's wait for the advisor's runner is bounded, not skipped.
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), records: records, advisor: advisor);

        var raised = await Assert.ThrowsAnyAsync<Exception>(async () => await coordinator.EndsAsync(Token));
        var meaning = KnownCauses.MeaningAmong(raised);

        Assert.Equal([broke, defect], KnownCauses.EachKept(raised));
        Assert.Equal((HarnessExit.InternalError, true), (meaning.ExitCode, meaning.Defect));

        // A defect leaves what a crash leaves: no last record, and the question its advisor was asked of still marked sought.
        Assert.Equal(0, records.Count(FlowChangeKind.SessionEnded));
        Assert.Equal("sought", Assert.Single(coordinator.OpenQuestions).Recommendation!.State);
    }

    /// <summary>A place under the advice's own directory that the walk could not see past.</summary>
    private static UntoldPathException UntoldInTheAdvice()
        => new("/repo/.orchestrators/r1/steps/think/advice/1/x", "/repo/.orchestrators/r1/steps/think/advice/1", "is a directory this process may not look in");

    /// <summary>
    /// An advice that spends the run to its budget's reserve pauses the run as it is taken, while a machine step still
    /// runs - never only once that step ends and wakes the loop: what it spent is weighed against the budget before the
    /// loop waits again.
    /// </summary>
    [Fact]
    public async Task AnAdviceThatSpendsTheRunToItsReserve_PausesItAtOnce_WhileAMachineStepStillRuns()
    {
        var (coordinator, records, _, fold, _) = DrainingBudgetPause(holding: false);

        var session = coordinator.RunAsync(Token);
        await OnceAsync(records, () => records.Saw(FlowChangeKind.PauseBegan));

        Assert.Equal(FlowInstanceState.Running, coordinator.Instances["folding"].State);
        Assert.Equal(45.10, records.Last!.Spent.Usd);

        fold.SetResult();
        var end = await coordinator.Ends(session);

        Assert.Equal((FlowRunStatus.Paused, "budget"), (end.Status, end.Pause!.Cause));
    }

    /// <summary>
    /// An advice a turn of which could not be counted charges the run's budget with what was counted and why the rest is
    /// not known, never a cost of nothing: the run's dollars are not known past it, through the same fold a reason step's
    /// turns go through.
    /// </summary>
    [Fact]
    public async Task AnAdviceATurnOfWhichWasNotCounted_LeavesTheRunsDollarsNotKnown()
    {
        const string Why = "no price for 'glm-5.3' (providers 'z', model 'glm-5.3': priceOutput)";
        var advisor = new Advisor(_ => Task.FromResult(new FlowAdvice("retry", "it went wrong", null, Usd: 0.25, Tokens: 4800, Uncounted: Why)));
        var records = new Records();
        var coordinator = TestAdvice.Coordinator(Advised(), AtItsTurnsFirst(), new RunnerFacts(), new JumpingClock(), records: records, advisor: advisor);

        var end = await coordinator.EndsAsync(Token);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Equal((new FlowDollars(0.25, Why), 4800L), (records.Last!.Spent.Dollars, records.Last.Spent.Tokens));
    }

    /// <summary>
    /// An advice is held to its own definition's bounds and never to what is left of the run's dollars: a run whose
    /// share before its reserve is less than the advisor's own bound launches the advisor on its own bound all the same,
    /// as a run that budgets no dollars does.
    /// </summary>
    [Fact]
    public async Task AnAdvice_IsHeldToItsOwnBounds_NeverToWhatIsLeftOfTheRunsDollars()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAdvisorAsync(temp);
        var spends = new FakeRunner(_starts).On("think", run =>
        {
            if (run.Attempt > 1)
            {
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            }

            // A dollar is left of the run's share before its reserve of 9.00 USD: less than the advisor's own two, and
            // more than the advice spends, so the advice pauses nothing.
            run.Events.Used(new FlowTurnSpend(new DssHarness.Core.Agents.AgentUsage(1_000, 0, 0, 0, 0, 0), 8.0));
            return FlowStepResult.AtLimit("turns", "12 turns") with { StoredConversation = true };
        });

        var budgeted = await AdvisedByTheRunner(kit, agents, Advised(budget: "usd: 10", input: true), spends, readsItsFiles: true).EndsAsync(Token);
        var unbudgeted = await AdvisedByTheRunner(kit, agents, Advised(input: true), AtItsTurnsFirst(), readsItsFiles: true).EndsAsync(Token);

        // Neither run pauses for its budget: each waits on its step's question alone, recommended.
        Assert.Equal((FlowRunStatus.Paused, (FlowPauseState?)null, FlowRunStatus.Paused), (budgeted.Status, budgeted.Pause, unbudgeted.Status));
        Assert.Equal(["given", "given"], new[] { budgeted, unbudgeted }.Select(end => end.OpenQuestions.Single().Recommendation.State));
        Assert.Equal<(int?, decimal?, TimeSpan?)>(
            [AdvisorRunnerTests.BoundedAdvisorLimits, AdvisorRunnerTests.BoundedAdvisorLimits],
            agents.Asked.Select(asked => (asked.Limits.MaxTurns, asked.Limits.MaxBudgetUsd, asked.Limits.MaxDuration)));
    }

    /// <summary>
    /// A budget's pause, past its reserve, spends nothing on a question it leaves - one a machine step the pause left running
    /// raised as it drained - until a person allows more: it is advised then, once, on the advisor's own bounds, and what it
    /// spent is counted on its own measure and in the run's total. The advice that spent the run to its reserve, a question's
    /// before it, was held to its own bounds too, though less was left of the run's share. Red where the pause advises it.
    /// </summary>
    [Fact]
    public async Task AQuestionABudgetsPauseLeaves_IsAdvisedOnceMoreIsAllowed_OnTheAdvisorsOwnBounds_ItsSpendCounted()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAdvisorAsync(temp);
        var definition = Parse("""
            name: flow
            advisor:
              agent: advisor
              prompt: prompts/recommend.md
              tier: best
            budget:
              usd: 50
            inputs:
              - name: request
            steps:
              - name: work
                type: create-agent
                agent: worker.md
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                dependsOn: [work]
              - name: folding
                type: fold
                of: work
                dependsOn: [think]
              - name: approval
                type: pause
                question: 'Go on?'
                options: [go, stay]
                dependsOn: [think]
            """);
        var fold = new StepStarts.Gate(_starts);
        var runner = new FakeRunner(_starts)
            .On("think", run =>
            {
                // Twenty cents are left of the run's share before its reserve of 45.00 USD: the approval's advice, asked
                // while the fold runs, spends the run past it, so the budget's pause leaves the fold running.
                run.Events.Used(new FlowTurnSpend(new DssHarness.Core.Agents.AgentUsage(1_000, 0, 0, 0, 0, 0), 44.80));
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            })
            .OnAsync("folding", async _ =>
            {
                await fold.Hand();
                return FlowStepResult.Standing(new FlowDryRun(RequestStanding.Refused, [], [], [RefusalKind.Conflict], "1 path conflicts") { Conflicting = ["src/a.cs"] });
            });
        var records = new Records();
        var coordinator = AdvisedByTheRunner(kit, agents, definition, runner, records, readsItsFiles: true);

        var session = coordinator.RunAsync(Token);
        await OnceAsync(records, () => records.Saw(FlowChangeKind.PauseCompleted));
        fold.SetResult();
        var end = await coordinator.Ends(session);
        var open = coordinator.OpenQuestions;

        Assert.Equal((FlowRunStatus.Paused, "budget", 1), (end.Status, end.Pause!.Cause, records.Count(FlowChangeKind.PauseBegan)));
        Assert.Equal([("q1", "pause"), ("q2", "foldConflicts"), ("q3", "runBudget")], open.Select(question => (question.Id, question.Kind)));

        // The approval's advice alone was paid for; the fold's waits for the person's word.
        Assert.Equal([SpeltRun.KeyOf("approval")], agents.Asked.Select(request => request.StepInstance.Split('/')[0]));
        Assert.Equal([FlowRecommendation.OverBudget, FlowRecommendation.SpendsNone], open.Skip(1).Select(question => question.Recommendation));
        Assert.Equal(Math.Round(44.80 + AdviceUsd, 6), Math.Round(records.Last!.Spent.Usd, 6));

        Assert.True(coordinator.TryAnswer("q3", "yes", out var problem), problem);
        Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
        var asked = agents.Asked;

        Assert.Equal([SpeltRun.KeyOf("approval"), SpeltRun.KeyOf("folding")], asked.Select(request => request.StepInstance.Split('/')[0]));
        Assert.All(asked, request => Assert.Equal(AdvisorRunnerTests.BoundedAdvisorLimits, (request.Limits.MaxTurns, request.Limits.MaxBudgetUsd, request.Limits.MaxDuration)));
        Assert.Equal(
            [
                Recommended("go", asked[0]),
                Recommended("retry", asked[1]),
            ],
            coordinator.OpenQuestions.Select(question => question.Recommendation));

        // Each advice is charged where it was asked, on its step, and both in the run's total beside the step's own spend;
        // none on the run's own measure.
        var folds = asked[1].Agent;
        Assert.Equal([AdviceSpent, AdviceSpent with { Charged = [new FlowAdvicesCharged(1, 1, folds)] }], new[] { "approval", "folding" }.Select(step => coordinator.Instances[step].Measure!.Advice));
        Assert.Equal(((FlowStepAdvice?)null, Math.Round(44.80 + (2 * AdviceUsd), 6), 1_000L + (2 * AdviceTurn.AllTokens)), (records.Last!.Spent.Advice, Math.Round(records.Last.Spent.Usd, 6), records.Last.Spent.Tokens));
    }

    /// <summary>
    /// A resume of a run past its budget's reserve - its question still open, a build's failure owed to the resume by the
    /// pause that drained it - raises the failure and spends nothing on it, the run paused on its budget again; once a person
    /// allows more it is advised once, on the advisor's own bounds, what it spent counted on the step and in the run's total.
    /// </summary>
    [Fact]
    public async Task AResumeOfARunPastItsReserve_AdvisesTheOwedFailureOnce_OnceMoreIsAllowed_OnTheAdvisorsOwnBounds()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await ReadyAdvisorAsync(temp);
        var definition = Parse("""
            name: flow
            advisor:
              agent: advisor
              prompt: prompts/recommend.md
              tier: best
            budget:
              usd: 50
            inputs:
              - name: request
            steps:
              - name: gate
                type: build
                onFailure: pause
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        // The step answers once the pause its spend brings waits for it, on a clock that holds the handoff's bound: one that passed that
        // wait at once, and the drain's after it, would end the step unanswered wherever its answer came a moment later, and the resume would pay for it again.
        var turn = TimeSpan.FromSeconds(180);
        var clock = new TimerClock([turn]);
        var gateStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gateFails = new StepStarts.Gate(_starts);
        var runner = new FakeRunner(_starts)
            .OnAsync("gate", async _ =>
            {
                gateStarted.TrySetResult();
                await gateFails.Hand();
                return FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "a leg failed");
            })
            .OnAsync("think", async run =>
            {
                await Comes(gateStarted);
                run.Events.Used(new FlowTurnSpend(new DssHarness.Core.Agents.AgentUsage(1_000, 0, 0, 0, 0, 0), 45.10));
                await clock.WaitingAsync(turn);
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });
        var records = new Records();
        var coordinator = AdvisedByTheRunner(kit, agents, definition, runner, records, readsItsFiles: true, clock: clock);

        // The budget's pause drains the build, which fails while it does: its failure is owed to the resume.
        var session = coordinator.RunAsync(Token);
        await OnceAsync(records, () => records.Saw(FlowChangeKind.PauseCompleted));
        gateFails.SetResult();
        var first = await coordinator.Ends(session);

        Assert.Equal((FlowRunStatus.Paused, "budget"), (first.Status, first.Pause!.Cause));
        Assert.Equal(["runBudget"], coordinator.OpenQuestions.Select(question => question.Kind));

        // Each resume leaves the failure unadvised, the budget's open question pausing the run again.
        var second = await coordinator.EndsAsync(Token);
        var third = await coordinator.EndsAsync(Token);
        var failure = coordinator.OpenQuestions.Single(question => question.Kind == "failure");

        Assert.Empty(agents.Asked);
        Assert.Equal(FlowRecommendation.OverBudget, failure.Recommendation);

        // More allowed, it is advised, once.
        Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single(question => question.Kind == "runBudget").Id, "yes", out var problem), problem);
        Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
        Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
        var asked = agents.Asked;

        Assert.Equal((FlowRunStatus.Paused, "budget", FlowRunStatus.Paused, "budget"), (second.Status, second.Pause!.Cause, third.Status, third.Pause!.Cause));
        Assert.Equal([SpeltRun.KeyOf("gate")], asked.Select(request => request.StepInstance.Split('/')[0]));
        Assert.All(asked, request => Assert.Equal(AdvisorRunnerTests.BoundedAdvisorLimits, (request.Limits.MaxTurns, request.Limits.MaxBudgetUsd, request.Limits.MaxDuration)));
        Assert.Equal(Recommended("retry", asked[0]), failure.Recommendation);
        Assert.Equal(AdviceSpent, coordinator.Instances["gate"].Measure!.Advice);
        Assert.Equal(((FlowStepAdvice?)null, Math.Round(45.10 + AdviceUsd, 6), 1_000L + AdviceTurn.AllTokens), (records.Last!.Spent.Advice, Math.Round(records.Last.Spent.Usd, 6), records.Last.Spent.Tokens));
    }

    /// <summary>
    /// A stop while the advisor runs ends it at once - the session does not wait out the advisor's minutes - and its
    /// question says the recommendation is sought at the resume, which seeks it again. The stop is in the run's state as
    /// it is applied, so a reader names the resume once the engine has gone, and the resume's records say none.
    /// </summary>
    [Fact]
    public async Task AStopWhileTheAdvisorRuns_EndsIt_AndTheResumeSeeksItAgain()
    {
        var held = new HeldAdvisor(_starts);
        held.TornDown.SetResult();
        var advisor = new Advisor((_, at, token) => at == 1 ? held.AdviseAsync(token) : Task.FromResult(new FlowAdvice("more", "now", null)));
        var records = new Records();
        var coordinator = TestAdvice.Coordinator(Advised(), AtItsTurnsFirst(), new RunnerFacts(), new JumpingClock(), records: records, advisor: advisor);

        var session = coordinator.RunAsync(Token);
        await AskedAsync(advisor);
        Assert.Null(records.Last!.StoppingSince);
        coordinator.RequestStop();

        var end = await coordinator.Ends(session);
        var open = coordinator.OpenQuestions.Single();

        Assert.Equal(FlowRunStatus.Stopped, end.Status);
        Assert.NotNull(records.Last!.StoppingSince);
        Assert.True(advisor.Tokens.Single().IsCancellationRequested);
        Assert.Equal(
            new FlowRecommendation("deferred", Why: "the run was stopped while the advisor ran: the recommendation is sought when the run is resumed with this question still open"),
            open.Recommendation);

        end = await coordinator.EndsAsync(Token);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Null(records.Last!.StoppingSince);
        Assert.Equal(2, advisor.Asked.Count);
        Assert.Equal("given", coordinator.OpenQuestions.Single().Recommendation.State);
    }

    /// <summary>
    /// An advice a stop ends that returns its recommendation all the same - its run had the answer as its token was ended -
    /// gives it to its question, what it spent counted: a recommendation obtained is never paid for again, so the resume
    /// seeks none and the session it begins ends paused on the question, recommended.
    /// </summary>
    [Fact]
    public async Task AnAdviceAStopEnds_ThatReturnsItsRecommendation_GivesIt_AndTheResumeSeeksNoneAgain()
    {
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var advisor = new Advisor(async (_, token) =>
        {
            asked.TrySetResult();

            try
            {
                await new StepStarts.Gate(_starts).Hand(token);
            }
            catch (OperationCanceledException)
            {
                // Ended: it answers with what it holds.
            }

            return new FlowAdvice("more", "the step was nearly done", null, Model: "claude-opus-5-5", Directory: "steps/think/advice/1", Usd: 0.02, Tokens: 1500);
        });
        var records = new Records();

        // A clock that never passes the bound on the advice's runner on its own: the runner, its token ended, answers
        // within it, so the session takes what it answered and never lets it go.
        var coordinator = TestAdvice.Coordinator(Advised(), AtItsTurnsFirst(), new RunnerFacts(), new TimerClock(), records: records, advisor: advisor);

        var session = coordinator.RunAsync(Token);
        await Comes(asked);
        coordinator.RequestStop();

        var end = await coordinator.Ends(session);

        Assert.Equal(FlowRunStatus.Stopped, end.Status);
        Assert.Equal(
            new FlowRecommendation("given", "more", null, "the step was nearly done", "advisor", "advisor", "claude-opus-5-5", "steps/think/advice/1"),
            coordinator.OpenQuestions.Single().Recommendation);
        Assert.Equal((0.02, 1500L), (records.Last!.Spent.Usd, records.Last.Spent.Tokens));

        end = await coordinator.EndsAsync(Token);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Single(advisor.Asked);
    }

    /// <summary>
    /// A safe pause while the advisor runs never ends it: the advice finishes as a machine step the pause leaves running
    /// does - its token never ended, the session waiting for it past the pause's completion - and its recommendation is
    /// kept, so the question the pause leaves to a person is recommended before the session ends, and the person's
    /// answer between sessions is taken.
    /// </summary>
    [Fact]
    public async Task APauseWhileTheAdvisorRuns_LetsItFinish_AndTheQuestionIsRecommendedBeforeTheSessionEnds()
    {
        var gate = new StepStarts.Gate<FlowAdvice>(_starts);
        var advisor = new Advisor((_, token) => gate.Hand(token));
        var records = new Records();
        var coordinator = TestAdvice.Coordinator(Advised(), AtItsTurnsFirst(), new RunnerFacts(), new JumpingClock(), records: records, advisor: advisor);

        var session = coordinator.RunAsync(Token);
        await AskedAsync(advisor);
        coordinator.RequestPause("command");
        await OnceAsync(records, () => records.Saw(FlowChangeKind.PauseCompleted));

        // The pause is complete and the advice still runs: its token is not ended, and the session waits for it.
        Assert.False(advisor.Tokens.Single().IsCancellationRequested);
        Assert.False(session.IsCompleted);
        Assert.Equal("sought", coordinator.OpenQuestions.Single().Recommendation.State);

        gate.SetResult(new FlowAdvice("more", "the step was nearly done", null, Model: "claude-opus-5-5", Directory: "steps/think/advice/1"));
        var end = await coordinator.Ends(session);
        var question = coordinator.OpenQuestions.Single();

        Assert.Equal((FlowRunStatus.Paused, "command"), (end.Status, end.Pause!.Cause));
        Assert.Single(advisor.Asked);
        Assert.Equal(
            new FlowRecommendation("given", "more", null, "the step was nearly done", "advisor", "advisor", "claude-opus-5-5", "steps/think/advice/1"),
            question.Recommendation);

        Assert.True(coordinator.TryAnswer(question.Id, "fail", null, out _));
        Assert.Equal("fail", coordinator.Questions.Single().Given.Single().Answer);
    }

    /// <summary>
    /// A stop once a pause is complete ends the advice still under way, as every stop does - its token ended, the session
    /// never waiting it out - what it spent is counted, its question says the recommendation is sought at the resume, the
    /// run stays paused, and the resume seeks it again.
    /// </summary>
    [Fact]
    public async Task AStopOnceAPauseIsComplete_EndsTheAdviceUnderWay_AndTheResumeSeeksItAgain()
    {
        var held = new HeldAdvisor(_starts);
        held.TornDown.SetResult();
        var advisor = new Advisor((_, at, token) => at == 1 ? held.AdviseAsync(token) : Task.FromResult(new FlowAdvice("more", "now", null)));
        var records = new Records();

        // A clock that never passes the bound on the advice's runner on its own: the runner, its token ended, answers at
        // once, within it - so the session takes what it spent, and never lets it go as a runner that outlived the bound.
        var coordinator = TestAdvice.Coordinator(Advised(), AtItsTurnsFirst(), new RunnerFacts(), new TimerClock(), records: records, advisor: advisor);

        var session = coordinator.RunAsync(Token);
        await AskedAsync(advisor);
        coordinator.RequestPause("command");
        await OnceAsync(records, () => records.Saw(FlowChangeKind.PauseCompleted));
        coordinator.RequestStop();

        var end = await coordinator.Ends(session);

        Assert.Equal((FlowRunStatus.Paused, "command"), (end.Status, end.Pause!.Cause));
        Assert.True(advisor.Tokens.Single().IsCancellationRequested);
        Assert.Equal(
            new FlowRecommendation("deferred", Why: "the run was stopped while the advisor ran: the recommendation is sought when the run is resumed with this question still open"),
            coordinator.OpenQuestions.Single().Recommendation);
        Assert.Equal((0.02, 1500L), (records.Last!.Spent.Usd, records.Last.Spent.Tokens));

        end = await coordinator.EndsAsync(Token);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Equal(2, advisor.Asked.Count);
        Assert.Equal("given", coordinator.OpenQuestions.Single().Recommendation.State);
    }

    /// <summary>
    /// A stop once a pause that said all is complete - every machine step stopped already, an advice still under way - is
    /// recorded on its own as the loop takes it, before the advice it ends is touched: one stop-applied record naming the
    /// pause's cause past the pause, and its own write is the first that says the engine is stopping, so a reader names the
    /// resume once the engine has gone from that write on - never the pause's advice, which the stop starts none of.
    /// </summary>
    [Fact]
    public async Task AStopOnceAPauseThatSaidAllIsComplete_IsRecordedOnItsOwn_ItsRecordTheFirstToSayStopping()
    {
        var held = new HeldAdvisor(_starts);
        held.TornDown.SetResult();
        var asking = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var advisor = new Advisor((_, token) =>
        {
            asking.TrySetResult();
            return held.AdviseAsync(token);
        });
        var records = new Records();

        // A clock that never passes the bound on the advice's runner on its own: the runner, its token ended, answers
        // within it, so the session takes what it spent.
        var coordinator = TestAdvice.Coordinator(Advised(), AtItsTurnsFirst(), new RunnerFacts(), new TimerClock(), records: records, advisor: advisor);

        var session = coordinator.RunAsync(Token);
        await Comes(asking);
        coordinator.RequestPause("command", all: true);
        await OnceAsync(records, () => records.Saw(FlowChangeKind.PauseCompleted));
        coordinator.RequestStop();

        var end = await coordinator.Ends(session);
        var writes = records.Writes.ToList();
        var stop = writes.FindIndex(write => write.Kind == FlowChangeKind.StopApplied);

        Assert.Equal((FlowRunStatus.Paused, "command", true), (end.Status, end.Pause!.Cause, end.Pause.All));
        Assert.Equal(["command, past the pause"], writes.Where(write => write.Kind == FlowChangeKind.StopApplied).Select(write => write.Detail));
        Assert.NotNull(writes[stop].StoppingSince);

        // No write before it says a stop: the stop enters the run's state with its own record.
        Assert.All(writes.Take(stop), write => Assert.Null(write.StoppingSince));
        Assert.True(advisor.Tokens.Single().IsCancellationRequested);
    }

    /// <summary>
    /// A stop once the budget's pause is complete, while a machine step the pause left running still runs, raises the
    /// budget's question all the same once nothing runs - the pause owes it - but starts no advice for it: its
    /// recommendation says the stop left it to the resume, which seeks it.
    /// </summary>
    [Fact]
    public async Task AStopOnceABudgetsPauseIsComplete_RaisesItsQuestion_AndLeavesItsRecommendationToTheResume()
    {
        var definition = Parse("""
            name: flow
            advisor:
              agent: advisor
              prompt: prompts/recommend.md
              tier: best
            budget:
              usd: 50
            steps:
              - name: other
                type: create-agent
                agent: worker.md
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
              - name: slow
                type: build
                in: other
                dependsOn: [other]
            """);
        var slowStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var slow = new StepStarts.Gate(_starts);
        var runner = new FakeRunner(_starts)
            .OnAsync("think", async run =>
            {
                // The run is spent past its reserve of 45.00 USD while the build runs, so the budget's pause leaves it running.
                await Comes(slowStarted);
                run.Events.Used(new FlowTurnSpend(new DssHarness.Core.Agents.AgentUsage(1_000, 0, 0, 0, 0, 0), 45.10));
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            })
            .OnAsync("slow", async _ =>
            {
                slowStarted.TrySetResult();
                await slow.Hand();
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });
        var advisor = new Advisor(call => Task.FromResult(new FlowAdvice(call.Answers[0].Answer, $"advised for {call.Kind}", null)));
        var records = new Records();

        // A clock that never passes the drain's bound on its own: the stopped build's runner ends when the test lets it.
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), records: records, advisor: advisor);

        var session = coordinator.RunAsync(Token);
        await OnceAsync(records, () => records.Saw(FlowChangeKind.PauseCompleted));
        coordinator.RequestStop();
        await OnceAsync(records, () => records.Saw(FlowChangeKind.StopApplied));
        slow.SetResult();
        var end = await coordinator.Ends(session);

        Assert.Equal((FlowRunStatus.Paused, "budget", true), (end.Status, end.Pause!.Cause, end.Pause.All));
        Assert.Empty(advisor.Asked);
        Assert.Equal(
            ("runBudget", FlowRecommendation.SpendsNone),
            (coordinator.OpenQuestions.Single().Kind, coordinator.OpenQuestions.Single().Recommendation));

        end = await coordinator.EndsAsync(Token);

        Assert.Equal((FlowRunStatus.Paused, "budget"), (end.Status, end.Pause!.Cause));
        Assert.Empty(advisor.Asked);
        Assert.Equal(FlowRecommendation.SpendsNone, coordinator.OpenQuestions.Single().Recommendation);
    }

    /// <summary>
    /// A stop once a pause is complete starts no advice: a question a machine step the pause left running raised as it
    /// drained, its recommendation deferred, is still deferred when the stop has stopped what ran and nothing runs - the
    /// session ends paused without an advisor started - and the resume seeks it. The stop is in the run's state from the
    /// moment it is taken - so a reader names the resume once the engine has gone, as the engine's own refusal of an answer
    /// meanwhile does, never the pause's advice - and it stays there past the session's end, which leaves the run.
    /// </summary>
    [Fact]
    public async Task AStopOnceAPauseIsComplete_StartsNoAdvice_ForAQuestionThePauseDeferred()
    {
        var definition = Parse("""
            name: flow
            advisor:
              agent: advisor
              prompt: prompts/recommend.md
              tier: best
            steps:
              - name: work
                type: create-agent
                agent: worker.md
              - name: other
                type: create-agent
                agent: worker.md
              - name: folding
                type: fold
                of: work
                dependsOn: [work]
              - name: slow
                type: build
                in: other
                dependsOn: [other]
            """);
        var folding = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var fold = new StepStarts.Gate(_starts);
        var slowStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var slow = new StepStarts.Gate(_starts);
        var runner = new FakeRunner(_starts)
            .OnAsync("folding", async _ =>
            {
                folding.TrySetResult();
                await fold.Hand();
                return FlowStepResult.Standing(new FlowDryRun(RequestStanding.Refused, [], [], [RefusalKind.Conflict], "1 path conflicts") { Conflicting = ["src/a.cs"] });
            })
            .OnAsync("slow", async _ =>
            {
                slowStarted.TrySetResult();
                await slow.Hand();
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });
        var advisor = new Advisor(call => Task.FromResult(new FlowAdvice(call.Answers[0].Answer, $"advised for {call.Kind}", null)));
        var records = new Records();

        // A clock that never passes the drain's bound on its own: the stopped build's runner ends when the test lets it,
        // so the session is still there to weigh an answer meanwhile.
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), records: records, advisor: advisor);

        // The pause leaves both machine steps running; the fold's refusal, raised as it drains, is deferred, and nothing
        // is advised while the build still runs.
        var session = coordinator.RunAsync(Token);
        await Comes(folding);
        await Comes(slowStarted);
        coordinator.RequestPause("command");
        await OnceAsync(records, () => records.Saw(FlowChangeKind.PauseCompleted));
        var raised = OnceAsync(records, () => coordinator.OpenQuestions.Any(question => question.Kind == "foldConflicts"));
        fold.SetResult();
        await raised;

        // The stop stops the build, as --all does. While its runner still ends, an answer to the deferred question is
        // refused naming the resume once the engine has gone, which seeks the recommendation: the pause no longer will.
        Assert.Null(records.Last!.StoppingSince);
        coordinator.RequestStop();
        await OnceAsync(records, () => records.Saw(FlowChangeKind.StopApplied));
        var deferred = coordinator.OpenQuestions.Single();

        Assert.NotNull(records.Last!.StoppingSince);
        Assert.Equal(FlowHandedOver.Refused, (await coordinator.Weighed(coordinator.OfferAnswerAsync(deferred.Id, "fail", inbox: "e1"))).How);
        Assert.Equal(
            ("e1", "question 'q1' still owes the recommendation it is answered with, so nothing was answered - the stop under way seeks none, and resume-orchestrator <run> seeks it first once the engine has gone; "
                + "answer with answer-orchestrator <run> <answer> --question q1 then, and answer-orchestrator <run> abort --question q1 is taken now"),
            (records.Refused.Single().Inbox, records.Refused.Single().Why));

        // Once the build's runner has ended, nothing runs.
        slow.SetResult();
        var end = await coordinator.Ends(session);

        Assert.Equal((FlowRunStatus.Paused, "command", true), (end.Status, end.Pause!.Cause, end.Pause.All));
        Assert.Equal((1, true), (records.Count(FlowChangeKind.SessionEnded), records.Last!.StoppingSince is not null));
        Assert.Empty(advisor.Asked);
        Assert.Equal(
            new FlowRecommendation("deferred", Why: "the run is pausing, and no reason step is started before its pause is complete: the recommendation is sought then, or when the run is resumed where a stop came first"),
            coordinator.OpenQuestions.Single().Recommendation);

        end = await coordinator.EndsAsync(Token);

        // The resume is no stop: its records say none.
        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Null(records.Last!.StoppingSince);
        Assert.Equal(["foldConflicts"], advisor.Asked.Select(call => call.Kind));
        Assert.Equal(new FlowRecommendation("given", "retry", null, "advised for foldConflicts", "advisor", "advisor"), coordinator.OpenQuestions.Single().Recommendation);
    }

    /// <summary>
    /// An answer a person gives within a live session while the advisor still works is taken, a pause under way or not:
    /// it ends the asking, the question saying it was answered while the advisor ran - the decision that a person who is
    /// there never waits for the recommendation stands beside the refusal of an answer nothing recommends.
    /// </summary>
    [Fact]
    public async Task AnAnswerWhileAPausedRunsAdvisorWorks_IsTaken_AndEndsTheAsking()
    {
        var held = new HeldAdvisor(_starts);
        held.TornDown.SetResult();
        var advisor = new Advisor((_, token) => held.AdviseAsync(token));
        var records = new Records();
        var coordinator = TestAdvice.Coordinator(Advised(), AtItsTurnsFirst(), new RunnerFacts(), new JumpingClock(), records: records, advisor: advisor);

        var session = coordinator.RunAsync(Token);
        await AskedAsync(advisor);
        coordinator.RequestPause("command");
        await OnceAsync(records, () => records.Saw(FlowChangeKind.PauseCompleted));
        var open = coordinator.OpenQuestions.Single();

        Assert.Equal(FlowHandedOver.Taken, (await coordinator.Weighed(coordinator.OfferAnswerAsync(open.Id, "fail", inbox: "e1"))).How);
        var end = await coordinator.Ends(session);
        var answered = coordinator.Questions.Single();

        // The step ends failed by the answer, and the run stays paused, its failure owed to the resume.
        Assert.Equal((FlowRunStatus.Paused, FlowInstanceState.Failed), (end.Status, coordinator.Instances["think"].State));
        Assert.True(advisor.Tokens.Single().IsCancellationRequested);
        Assert.Equal(("answered", "fail"), (answered.State, answered.Given.Single().Answer));
        Assert.Equal(
            new FlowRecommendation("cancelled", Why: "no recommendation: the question was answered by a person while the advisor ran, and its asking was ended"),
            answered.Recommendation);
        Assert.Empty(records.Refused);
    }

    /// <summary>
    /// A budget whose pause drains: a question a machine step the pause left running raises meanwhile is not advised, and says
    /// that the budget is reached. Nothing is paid for until a person allows more; then it is advised. Meanwhile the person may
    /// answer it as it is, for no one has to allow more money to answer, and it is then never advised. Red where the complete
    /// pause advises it, and where the answer is refused for the recommendation it owes.
    /// </summary>
    /// <param name="answered">Whether the person answers it before allowing more.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AQuestionABudgetsPauseLeaves_IsNotAdvised_UntilMoreIsAllowed_AndMayBeAnsweredMeanwhile(bool answered)
    {
        var (coordinator, records, advisor, fold, _) = DrainingBudgetPause(holding: false);

        var session = coordinator.RunAsync(Token);
        await OnceAsync(records, () => records.Saw(FlowChangeKind.PauseCompleted));
        fold.SetResult();
        var end = await coordinator.Ends(session);
        var open = coordinator.OpenQuestions;
        var advised = new FlowRecommendation("given", "go", null, "advised for pause", "advisor", "advisor");

        Assert.Equal((FlowRunStatus.Paused, "budget"), (end.Status, end.Pause!.Cause));
        Assert.Equal([("q1", "pause"), ("q2", "foldConflicts"), ("q3", "runBudget")], open.Select(question => (question.Id, question.Kind)));
        Assert.Equal([advised, FlowRecommendation.OverBudget, FlowRecommendation.SpendsNone], open.Select(question => question.Recommendation));
        Assert.Equal("no advice: the run's budget is reached; the advisor is asked once more is allowed", FlowRecommendation.OverBudget.Said());
        Assert.Equal(["pause"], advisor.Asked.Select(call => call.Kind));

        if (answered)
        {
            Assert.True(coordinator.TryAnswer("q2", "retry", out var kept), kept);
        }

        Assert.True(coordinator.TryAnswer("q3", "yes", out var problem), problem);
        _ = await coordinator.EndsAsync(Token);

        Assert.Equal(answered ? ["pause"] : ["pause", "foldConflicts"], advisor.Asked.Select(call => call.Kind).Take(answered ? 1 : 2));

        if (!answered)
        {
            Assert.Equal([advised, new FlowRecommendation("given", "retry", null, "advised for foldConflicts", "advisor", "advisor")], coordinator.OpenQuestions.Select(question => question.Recommendation));
        }
    }

    /// <summary>
    /// An idea a person types while the budget is reached is their own act: it is weighed, its record saying first that it costs
    /// beyond the budget, and nothing else is. More allowed while it is weighed, the budget is not asked of again and the
    /// question it withheld is advised in the same session. Red where the idea waits for the budget, where the complete pause
    /// asks of the budget a second time (FlowCoordinator.AdviseThePause), and where what was withheld waits for a resume.
    /// </summary>
    [Fact]
    public async Task AnIdeaTypedPastTheReserve_IsWeighed_SayingItsCost_AndMoreAllowedMeanwhile_AdvisesWhatWasWithheld()
    {
        var weighing = new StepStarts.Gate(_starts);
        var (coordinator, records, advisor, fold, _) = DrainingBudgetPause(holding: false, weighing);

        var session = coordinator.RunAsync(Token);
        await OnceAsync(records, () => records.Saw(FlowChangeKind.PauseCompleted));
        fold.SetResult();
        _ = await coordinator.Ends(session);

        Assert.True(coordinator.TryAnswer("q1", FlowQuestions.Idea, "go, by the small door", out var problem), problem);
        Assert.Contains(records.Writes, change => change.Detail == "'q1' was answered in a person's own words, which the run's advisor weighs, at a cost beyond the run's budget");

        session = coordinator.RunAsync(Token);
        await AskedAsync(advisor, 2);
        Assert.Equal(["pause", "pause"], advisor.Asked.Select(call => call.Kind));
        _ = await coordinator.Weighed(coordinator.OfferAnswerAsync("q3", "yes"));
        weighing.SetResult();
        _ = await coordinator.Ends(session);

        Assert.Single(coordinator.Questions, question => question.Kind == "runBudget");
        Assert.Equal(["pause", "pause", "foldConflicts"], advisor.Asked.Select(call => call.Kind));
    }

    /// <summary>
    /// A pause a person asked for, complete with the run past its budget's reserve, asks of the budget as the budget's own pause
    /// does: a question whose advice waits for more to be allowed is never left with nowhere to allow it. Red where only a
    /// pause of the budget's raises its question (FlowCoordinator.AdviseThePause).
    /// </summary>
    [Fact]
    public async Task APersonsPause_CompletedPastTheReserve_AsksOfTheBudgetToo()
    {
        var advisor = new Advisor(call => Task.FromResult(new FlowAdvice(call.Answers[0].Answer, $"advised for {call.Kind}", null)));
        var definition = Parse("""
            name: flow
            advisor:
              agent: advisor
              prompt: prompts/recommend.md
              tier: best
            budget:
              usd: 50
            steps:
              - name: gate
                type: build
                onFailure: pause
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        var spends = new StepStarts.Gate(_starts);
        var gate = new StepStarts.Gate(_starts);
        var thinking = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runner = new FakeRunner(_starts)
            .OnAsync("gate", async _ =>
            {
                await gate.Hand();
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            })
            .OnAsync("think", async run =>
            {
                thinking.TrySetResult();
                await spends.Hand();
                run.Events.Used(new FlowTurnSpend(new DssHarness.Core.Agents.AgentUsage(1_000, 0, 0, 0, 0, 0), 45.10));
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });
        var records = new Records();

        // The turn's bound and its drain's stand until the agent has spent, for the row never moves the clock past either.
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new TimerClock(), records: records, advisor: advisor);

        // The person's pause first, then what reaches the reserve.
        var session = coordinator.RunAsync(Token);
        await Comes(thinking);
        coordinator.RequestPause("command");
        await OnceAsync(records, () => records.Saw(FlowChangeKind.PauseBegan));
        spends.SetResult();
        gate.SetResult();
        var end = await coordinator.Ends(session);

        Assert.Equal((FlowRunStatus.Paused, "command", 45.10), (end.Status, end.Pause!.Cause, records.Last!.Spent.Usd));
        Assert.Equal([("runBudget", FlowRecommendation.SpendsNone)], coordinator.OpenQuestions.Select(question => (question.Kind, question.Recommendation)));
        Assert.Empty(advisor.Asked);
    }

    /// <summary>
    /// A <c>pause</c> step's question still standing its moment as the run reaches its budget's reserve is not advised: the
    /// budget's pause has none asked, and the question says why. Red where that pause has it asked at once, as any other does
    /// (FlowCoordinator.PauseInOrderAsync).
    /// </summary>
    [Fact]
    public async Task APauseStepsAdvisor_IsNotAsked_WhereTheReserveIsReachedWithinItsMoment()
    {
        var advisor = new Advisor(_ => Task.FromResult(new FlowAdvice("approve", "never read", null, Usd: 0.07, Tokens: 900)));
        var definition = Parse("""
            name: flow
            advisor:
              agent: advisor
              prompt: prompts/recommend.md
              tier: best
            budget:
              usd: 50
            steps:
              - name: approval
                type: pause
                question: 'Approve the plan?'
                options: [approve, revise]
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        var clock = new TimerClock();
        var spends = new StepStarts.Gate(_starts);
        var runner = new FakeRunner(_starts).OnAsync("think", async run =>
        {
            await spends.Hand();
            run.Events.Used(new FlowTurnSpend(new DssHarness.Core.Agents.AgentUsage(1_000, 0, 0, 0, 0, 0), 45.10));
            return FlowStepResult.Ended(passed: true, HarnessExit.Success);
        });
        var records = new Records();
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: records, advisor: advisor, adviceMoment: FlowCoordinator.AdviceMoment);

        var session = coordinator.RunAsync(Token);
        await ArmedAsync(clock);
        Assert.Equal("sought", coordinator.OpenQuestions.Single().Recommendation.State);
        spends.SetResult();
        var end = await coordinator.Ends(session);

        Assert.Equal((FlowRunStatus.Paused, "budget"), (end.Status, end.Pause!.Cause));
        Assert.Empty(advisor.Asked);
        Assert.Equal([FlowRecommendation.OverBudget, FlowRecommendation.SpendsNone], coordinator.OpenQuestions.Select(question => question.Recommendation));
        Assert.Equal(45.10, records.Last!.Spent.Usd);
    }

    /// <summary>
    /// Within a live session that is pausing, an answer to a question whose recommendation the pause defers - no advisor
    /// seeks it until the pause is complete - is refused, nothing answered, the refusal kept under its inbox entry and
    /// saying the run seeks the recommendation once its pause is complete; once the advice the pause left running has
    /// ended, the deferred question is advised, and the session ends with it recommended.
    /// </summary>
    [Fact]
    public async Task AnAnswerWhileAPauseDefersItsRecommendation_IsRefused_UntilThePauseRecommendsIt()
    {
        var (coordinator, records, advisor, fold, held) = DrainingBudgetPause(holding: true, budget: 500);

        var session = coordinator.RunAsync(Token);
        await OnceAsync(records, () => records.Saw(FlowChangeKind.Advised));
        coordinator.RequestPause("command");
        await OnceAsync(records, () => records.Saw(FlowChangeKind.PauseCompleted));

        // Waited for once its recommendation is settled: the loop opens the question, then says what becomes of its
        // recommendation, and a look between the two would see it not sought yet.
        var settled = OnceAsync(records, () => coordinator.OpenQuestions.Any(question => question.Kind == "foldConflicts" && question.Recommendation.State != "notSought"));
        fold.SetResult();
        await settled;
        var deferred = coordinator.OpenQuestions.Single(question => question.Kind == "foldConflicts");

        Assert.Equal(
            new FlowRecommendation("deferred", Why: "the run is pausing, and no reason step is started before its pause is complete: the recommendation is sought then, or when the run is resumed where a stop came first"),
            deferred.Recommendation);
        Assert.Equal(FlowHandedOver.Refused, (await coordinator.Weighed(coordinator.OfferAnswerAsync(deferred.Id, "fail", inbox: "e1"))).How);
        Assert.Equal(
            ("e1", "q3", "fail", "question 'q3' of run 'r1' still owes the recommendation it is answered with, so nothing was answered - the run seeks it once its pause is complete; "
                + "answer with answer-orchestrator r1 <answer> --question q3 then, and answer-orchestrator r1 abort --question q3 is taken now"),
            (records.Refused.Single().Inbox, records.Refused.Single().Question, records.Refused.Single().Answer, records.Refused.Single().Why));
        Assert.DoesNotContain(advisor.Asked, call => call.Kind == "foldConflicts");

        held!.SetResult();
        var end = await coordinator.Ends(session);
        var advised = coordinator.Questions.Single(question => question.Id == deferred.Id);

        Assert.Equal((FlowRunStatus.Paused, "command"), (end.Status, end.Pause!.Cause));
        Assert.Equal(("open", "given", 0), (advised.State, advised.Recommendation.State, advised.Given.Count));
    }

    /// <summary>
    /// A resume that comes back to the budget's pause - its question still open - pays for no advice: a failure the pause left
    /// owed is raised at the resume, saying that the budget is reached. Once more is allowed its advice is paid for once, and
    /// kept, so the next resume seeks nothing.
    /// </summary>
    [Fact]
    public async Task AResumeThatComesBackToTheBudgetsPause_PaysForNoAdvice_AndOnceMoreIsAllowedForEachOnce()
    {
        var definition = Parse("""
            name: flow
            advisor:
              agent: advisor
              prompt: prompts/recommend.md
              tier: best
            budget:
              usd: 50
            steps:
              - name: gate
                type: build
                onFailure: pause
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        // The step answers once the pause its spend brings waits for it, on a clock that holds the handoff's bound: one that passed that
        // wait at once, and the drain's after it, would end the step unanswered wherever its answer came a moment later, and the resume would pay for it again.
        var turn = TimeSpan.FromSeconds(180);
        var clock = new TimerClock([turn]);
        var gateStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gateFails = new StepStarts.Gate(_starts);
        var runner = new FakeRunner(_starts)
            .OnAsync("gate", async _ =>
            {
                gateStarted.TrySetResult();
                await gateFails.Hand();
                return FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "a leg failed");
            })
            .OnAsync("think", async run =>
            {
                await Comes(gateStarted);
                run.Events.Used(new FlowTurnSpend(new DssHarness.Core.Agents.AgentUsage(1_000, 0, 0, 0, 0, 0), 45.10));
                await clock.WaitingAsync(turn);
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });
        var advisor = new Advisor(call => Task.FromResult(new FlowAdvice(call.Answers[0].Answer, $"advised for {call.Kind}", null)));
        var records = new Records();
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: records, advisor: advisor);

        // The budget's pause drains the build, which fails while it does: its failure is owed to the resume.
        var session = coordinator.RunAsync(Token);
        await OnceAsync(records, () => records.Saw(FlowChangeKind.PauseCompleted));
        gateFails.SetResult();
        var first = await coordinator.Ends(session);

        Assert.Equal((FlowRunStatus.Paused, "budget"), (first.Status, first.Pause!.Cause));
        Assert.Equal(["runBudget"], coordinator.OpenQuestions.Select(question => question.Kind));

        // Each resume leaves the failure unadvised, the budget's open question pausing the run again.
        var second = await coordinator.EndsAsync(Token);
        var third = await coordinator.EndsAsync(Token);
        var failure = coordinator.OpenQuestions.Single(question => question.Kind == "failure");

        Assert.Empty(advisor.Asked);
        Assert.Equal(FlowRecommendation.OverBudget, failure.Recommendation);

        // More allowed, it is advised, once.
        Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single(question => question.Kind == "runBudget").Id, "yes", out var problem), problem);
        Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
        Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);

        Assert.Equal((FlowRunStatus.Paused, "budget", FlowRunStatus.Paused, "budget"), (second.Status, second.Pause!.Cause, third.Status, third.Pause!.Cause));
        Assert.Equal(["failure"], advisor.Asked.Select(call => call.Kind));
        Assert.Equal(new FlowRecommendation("given", "retry", null, "advised for failure", "advisor", "advisor"), failure.Recommendation);
    }

    /// <summary>
    /// A session that ends while the advisor runs - its token cancelled - ends the advice and waits for its runner before
    /// it ends: no advisor outlives the session that started it.
    /// </summary>
    [Fact]
    public async Task ASessionEndedWhileTheAdvisorRuns_EndsItAndWaitsForItsRunner()
    {
        var held = new HeldAdvisor(_starts);
        var advisor = new Advisor((_, token) => held.AdviseAsync(token));

        // A clock whose waits pass in real time: the session's wait for the advisor's runner is bounded, not skipped. The
        // runner is let end only once the session's end begins its wait for it: a session that never waits never lets it
        // end, so it is seen not to have ended, never by a race won.
        var coordinator = TestAdvice.Coordinator(Advised(), AtItsTurnsFirst(), new RunnerFacts(), new ManualClock(), advisor: advisor, beforeTheAdviceIsWaitedFor: () => held.TornDown.TrySetResult());
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(Token);

        var session = coordinator.RunAsync(ending.Token);

        // Whether the runner had ended, read as the session ends: it is still being torn down until it is let end, and the
        // session waits for it.
        var runnerEndedAsItEnded = session.ContinueWith(_ => held.RunnerEnded, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        await AskedAsync(advisor);
        await ending.CancelAsync();
        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.WaitAsync(Bound, Token));

        Assert.True(await runnerEndedAsItEnded.WaitAsync(Bound, Token));
    }

    /// <summary>
    /// Where the advisor obtains nothing - it failed past its retries, reached a bound, was declined by every model -
    /// the question says so, and the person is asked with the plain statement.
    /// </summary>
    [Fact]
    public async Task WhereTheAdvisorObtainsNothing_TheQuestionSaysSo()
    {
        var advisor = new Advisor(_ => Task.FromResult(new FlowAdvice(null, null, null, NotObtained: "agent 'advisor' reached its 10 minutes")));
        var coordinator = TestAdvice.Coordinator(Advised(), AtItsTurnsFirst(), new RunnerFacts(), new JumpingClock(), advisor: advisor);

        var end = await coordinator.EndsAsync(Token);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Equal(
            new FlowRecommendation("notObtained", Why: "no recommendation: one was sought and not obtained (agent 'advisor' reached its 10 minutes)"),
            coordinator.OpenQuestions.Single().Recommendation);
    }

    /// <summary>
    /// A bar that cannot be read - the file the orchestrator names is gone - leaves the question saying why, and no
    /// advisor is started without it; the session goes on, paused on the question.
    /// </summary>
    [Fact]
    public async Task ABarThatCannotBeRead_LeavesTheQuestionSayingWhy()
    {
        var advisor = new Advisor(_ => Task.FromResult(new FlowAdvice("more", "never read", null)));
        var definition = Parse("""
            name: flow
            recommendations: bar.md
            advisor:
              agent: advisor
              prompt: prompts/recommend.md
              tier: best
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        var coordinator = TestAdvice.Coordinator(
            definition,
            AtItsTurnsFirst(),
            new RunnerFacts(),
            new JumpingClock(),
            workflowFile: (owner, named) => named == "bar.md"
                ? throw new HarnessException(HarnessExit.ConfigInvalid, $"'{named}', a workflow file, is not at '.harness-config/workflows/flow/{named}'; write it there, beside the definition that names it")
                : "Do the work.",
            advisor: advisor);

        var end = await coordinator.EndsAsync(Token);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Empty(advisor.Asked);
        Assert.Equal(
            new FlowRecommendation("notObtained", Why: "no recommendation: the bar for one could not be read ('bar.md', a workflow file, is not at '.harness-config/workflows/flow/bar.md'; write it there, beside the definition that names it)"),
            coordinator.OpenQuestions.Single().Recommendation);
    }

    /// <summary>
    /// The advisor's prompt is read where the question is raised, as the bar is, for the run's values it reads are made
    /// there: one that cannot be read leaves the question saying why, and no advisor is started without it; the session
    /// goes on, paused on the question.
    /// </summary>
    [Fact]
    public async Task AnAdvisorsPromptThatCannotBeRead_LeavesTheQuestionSayingWhy()
    {
        var advisor = new Advisor(_ => Task.FromResult(new FlowAdvice("more", "never read", null)));
        var coordinator = TestAdvice.Coordinator(
            Advised(),
            AtItsTurnsFirst(),
            new RunnerFacts(),
            new JumpingClock(),
            workflowFile: (owner, named) => named == "prompts/recommend.md"
                ? throw new HarnessException(HarnessExit.ConfigInvalid, $"'{named}', a workflow file, is not at '.harness-config/workflows/flow/{named}'; write it there, beside the definition that names it")
                : "Do the work.",
            advisor: advisor);

        var end = await coordinator.EndsAsync(Token);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Empty(advisor.Asked);
        Assert.Equal(
            new FlowRecommendation("notObtained", Why: "no recommendation: the advisor's prompt could not be read ('prompts/recommend.md', a workflow file, is not at '.harness-config/workflows/flow/prompts/recommend.md'; write it there, beside the definition that names it)"),
            coordinator.OpenQuestions.Single().Recommendation);
    }

    /// <summary>
    /// A question is never put to a person unrecommended: a run whose workflow names no advisor, or that was started with no
    /// runner for it, fails at its first question as the defect it is - a run's workflow is refused without an advisor, and
    /// every session is given its runner - rather than asking it with no recommendation.
    /// </summary>
    [Fact]
    public async Task AQuestionWithNoAdvisorToRecommendIt_IsNeverAskedUnrecommended()
    {
        var runner = new FakeRunner(_starts).On("think", FlowStepResult.AtLimit("turns", "12 turns") with { StoredConversation = true });
        var bare = Parse("""
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        var advisor = new Advisor(_ => Task.FromResult(new FlowAdvice("more", "never read", null)));

        var unnamed = await Assert.ThrowsAsync<InvalidOperationException>(() => new FlowCoordinator(bare, runner, new RunnerFacts(), new JumpingClock(), advisor: advisor).RunAsync(Token).WaitAsync(Bound, Token));
        var unstarted = await Assert.ThrowsAsync<InvalidOperationException>(() => new FlowCoordinator(Advised(), runner, new RunnerFacts(), new JumpingClock()).RunAsync(Token).WaitAsync(Bound, Token));

        Assert.Equal(
            "question q1 (turnLimit) is to be recommended before a person is asked it, and this run is of workflow 'flow', which names no advisor: a run's workflow is refused without one, and every session is given its runner",
            unnamed.Message);
        Assert.Equal(
            "question q1 (turnLimit) is to be recommended before a person is asked it, and this run was started with no advisor to run: a run's workflow is refused without one, and every session is given its runner",
            unstarted.Message);
        Assert.Empty(advisor.Asked);
    }

    /// <summary>
    /// The budget's own question asks for more money, so it spends none: it is put to the person with no advisor asked, saying
    /// so, the session ending paused on it with nothing spent past what reached the reserve - and so at each resume with it
    /// open, whatever an engine before this one left of a recommendation for it. Red where an advisor is asked about it.
    /// </summary>
    /// <param name="left">Where an earlier engine left its recommendation; null where the question is as this one raised it.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("sought")]
    [InlineData("deferred")]
    public async Task TheBudgetsOwnQuestion_IsPutToThePerson_WithNoAdvisorAsked(string? left)
    {
        var advisor = new Advisor(_ => Task.FromResult(new FlowAdvice("yes", "never read", null, Usd: 0.5, Tokens: 700)));
        var runner = new FakeRunner(_starts).On("think", run =>
        {
            run.Events.Used(new FlowTurnSpend(new DssHarness.Core.Agents.AgentUsage(1_000, 0, 0, 0, 0, 0), 45.10));
            return FlowStepResult.Ended(passed: true, HarnessExit.Success);
        });
        var records = new Records();
        var coordinator = TestAdvice.Held(runner, (held, looks) => new FlowCoordinator(Advised(budget: "usd: 50"), held, new RunnerFacts(), new JumpingClock(), records: records, runName: "r7", advisor: advisor)
        {
            Looks = looks,
        });

        var end = await coordinator.EndsAsync(Token);
        var question = coordinator.OpenQuestions.Single();

        Assert.Equal((FlowRunStatus.Paused, "budget"), (end.Status, end.Pause!.Cause));
        Assert.Equal(("runBudget", "run 'r7' has spent 45.10 of 50.00 USD (its reserve of 10% was reached)"), (question.Kind, question.Problem));
        Assert.Equal(("notSought", "no recommendation: the question is whether to spend more, and asking an advisor would"), (question.Recommendation.State, question.Recommendation.Why));

        if (left is not null)
        {
            question.Recommendation = new FlowRecommendation(left, Why: "a recommendation is being sought from the advisor");
        }

        Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(Token)).Status);
        Assert.Empty(advisor.Asked);
        Assert.Equal((45.10, 1_000L, (FlowStepAdvice?)null), (Math.Round(records.Last!.Spent.Usd, 6), records.Last.Spent.Tokens, records.Last.Spent.Advice));

        // It is answered with no recommendation owed, so nothing sends the person to a resume first.
        Assert.True(coordinator.TryAnswer(question.Id, "yes", out var problem), problem);
        Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        Assert.Empty(advisor.Asked);
    }

    /// <summary>An agent's own questions are never advised: the agent recommends within each of them.</summary>
    [Fact]
    public async Task AnAgentsOwnQuestions_AreNeverAdvised()
    {
        var advisor = new Advisor(_ => Task.FromResult(new FlowAdvice("answer", "never read", null)));
        var definition = Parse("""
            name: flow
            advisor:
              agent: advisor
              prompt: prompts/recommend.md
              tier: best
            steps:
              - name: think
                type: reason
                ask: true
                prompt: work.md
                outputs: work.json
            """);
        var runner = new FakeRunner(_starts).On("think", FlowStepResult.Asking(
            new FlowQuestion("q0", "ask", "think", "the agent asked", ["decide", "abort"])
            {
                AgentQuestions = [new DssHarness.Core.Agents.AgentQuestion("which way?", "two ways stand", "the map", "the route", ["left", "right"], "left", "it is shorter")],
            }));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), advisor: advisor);

        var end = await coordinator.EndsAsync(Token);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Empty(advisor.Asked);
        Assert.Equal("agent", coordinator.OpenQuestions.Single().Recommendation.By);
    }

    /// <summary>
    /// The advisor of a <c>pause</c> step's question is asked once the question has stood its moment with no answer, and never
    /// before: a person's answer within it ends the run with nothing asked or spent, the question saying so; once it is over
    /// the advisor is asked, once; and a pause of the run, which waits for the recommendation, has it asked at once. Red where
    /// the asking begins as the question is raised (FlowCoordinator.SeekAdvice), and where nothing hurries it
    /// (FlowCoordinator.PauseInOrderAsync).
    /// </summary>
    [Theory]
    [InlineData("answered")]
    [InlineData("stood")]
    [InlineData("paused")]
    public async Task APauseStepsAdvisor_IsAskedOnceItsQuestionHasStoodAMoment(string then)
    {
        var advisor = new Advisor(_ => Task.FromResult(new FlowAdvice("approve", "it is sound", null, Usd: 0.07, Tokens: 900)));
        var definition = Parse("""
            name: flow
            advisor:
              agent: advisor
              prompt: prompts/recommend.md
              tier: best
            steps:
              - name: approval
                type: pause
                question: 'Approve the plan?'
                options: [approve, revise]
            """);
        var clock = new TimerClock();
        var records = new Records();
        var coordinator = TestAdvice.Coordinator(definition, new FakeRunner(_starts), new RunnerFacts(), clock, records: records, advisor: advisor, adviceMoment: FlowCoordinator.AdviceMoment);

        var session = coordinator.RunAsync(Token);
        await ArmedAsync(clock);
        clock.Advance(FlowCoordinator.AdviceMoment - TimeSpan.FromSeconds(1));

        var asked = coordinator.OpenQuestions.Single();
        Assert.Empty(advisor.Asked);
        Assert.Equal(
            new FlowRecommendation(
                "sought",
                Why: "a recommendation is sought from the advisor once the question has stood 60 seconds with no answer, for a person who is there answers before one is worth paying for"),
            asked.Recommendation);

        switch (then)
        {
            case "answered":
                _ = await coordinator.Weighed(coordinator.OfferAnswerAsync(asked.Id, "approve"));
                break;
            case "stood":
                clock.Advance(TimeSpan.FromSeconds(1));
                break;
            default:
                coordinator.RequestPause("command");
                break;
        }

        var end = await coordinator.Ends(session);
        var question = coordinator.Questions.Single();

        if (then == "answered")
        {
            Assert.Equal(FlowRunStatus.Done, end.Status);
            Assert.Empty(advisor.Asked);
            Assert.Equal((0.0, 0L), (records.Last!.Spent.Usd, records.Last.Spent.Tokens));
            Assert.Equal(new FlowRecommendation("cancelled", Why: "no recommendation: the question was answered by a person before the advisor was asked"), question.Recommendation);
            return;
        }

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Single(advisor.Asked);
        Assert.Equal("approve", question.Recommendation.Answer);
    }

    /// <summary>
    /// A stop of the run within the moment a <c>pause</c> step's question stands asks no advisor and spends nothing, the
    /// question saying that none was asked yet. A resume within that moment waits what is left of it, counted from when the
    /// question was raised, and asks once; one past it asks at once. Red where a stop waits for the asking's end or has it
    /// asked, and where the moment is counted from the session's start (FlowCoordinator.SeekAdvice).
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task APauseStepsMoment_IsEndedByAStop_AndGoesOnInTheResume(bool within)
    {
        var advisor = new Advisor(_ => Task.FromResult(new FlowAdvice("approve", "it is sound", null, Usd: 0.07, Tokens: 900)));
        var definition = Parse("""
            name: flow
            advisor:
              agent: advisor
              prompt: prompts/recommend.md
              tier: best
            steps:
              - name: approval
                type: pause
                question: 'Approve the plan?'
                options: [approve, revise]
            """);
        var clock = new TimerClock();
        var records = new Records();
        var coordinator = TestAdvice.Coordinator(definition, new FakeRunner(_starts), new RunnerFacts(), clock, records: records, advisor: advisor, adviceMoment: FlowCoordinator.AdviceMoment);

        var session = coordinator.RunAsync(Token);
        await ArmedAsync(clock);
        clock.Advance(TimeSpan.FromSeconds(20));
        coordinator.RequestStop();

        Assert.Equal(FlowRunStatus.Stopped, (await coordinator.Ends(session)).Status);
        Assert.Empty(advisor.Asked);
        Assert.Equal((0.0, 0L), (records.Last!.Spent.Usd, records.Last.Spent.Tokens));
        Assert.Equal(
            new FlowRecommendation("deferred", Why: "the run was stopped before the advisor was asked: the recommendation is sought when the run is resumed with this question still open"),
            coordinator.OpenQuestions.Single().Recommendation);

        clock.Advance(TimeSpan.FromSeconds(within ? 10 : 40));
        var resumed = coordinator.RunAsync(Token);

        if (within)
        {
            // The rest of the moment, told by its length from what the session that stopped still held of the clock.
            await _starts.Until(clock.WaitingAsync(TimeSpan.FromSeconds(30)), "the resume never waited the rest of the moment");
            clock.Advance(TimeSpan.FromSeconds(29));
            Assert.Empty(advisor.Asked);
            clock.Advance(TimeSpan.FromSeconds(1));
        }

        Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(resumed)).Status);
        Assert.Single(advisor.Asked);
        Assert.Equal("approve", coordinator.Questions.Single().Recommendation.Answer);
    }

    /// <summary>
    /// A <c>pause</c> step its run's input answers at once is never advised: the input is weighed before the advisor is
    /// sought, so no advisor is started only to be ended.
    /// </summary>
    [Fact]
    public async Task APauseStepTheInputAnswers_IsNeverAdvised()
    {
        var advisor = new Advisor(_ => Task.FromResult(new FlowAdvice("approve", "never read", null)));
        var definition = Parse("""
            name: flow
            inputs:
              - name: preapproved
            advisor:
              agent: advisor
              prompt: prompts/recommend.md
              tier: best
            steps:
              - name: approval
                type: pause
                preAnswer:
                  - when: "input.preapproved == 'yes'"
                    answer: approve
                question: 'Approve the plan?'
                options: [approve, revise]
            """);
        var coordinator = TestAdvice.Coordinator(definition, new FakeRunner(_starts), new RunnerFacts(), new JumpingClock(), inputs: new Dictionary<string, string> { ["preapproved"] = "yes" }, advisor: advisor);

        var end = await coordinator.EndsAsync(Token);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Empty(advisor.Asked);
        Assert.Equal(FlowRecommendation.NotSought, coordinator.Questions.Single().Recommendation);
    }

    /// <summary>
    /// A run named 'r1' whose budget's reserve the advice of a pause step's question meets while a fold still runs: the
    /// budget's pause leaves the fold to finish, held until the test lets it end, and it then asks of its conflicting
    /// merge. Where <paramref name="holding"/>, a second pause step asks beside the first, its advice held until the test
    /// lets it answer, so the session lives on past the fold's question. The advisor recommends each other question's
    /// first answer at once, and weighs an idea - which it finds does not hold - once <paramref name="weighing"/> is opened.
    /// </summary>
    /// <param name="holding">Whether a second pause step asks.</param>
    /// <param name="weighing">What an idea's weighing waits for; null for nothing.</param>
    /// <param name="budget">The run's dollars: 50 are reached by the advice, and far more are not.</param>
    private (FlowCoordinator Coordinator, Records Records, Advisor Advisor, StepStarts.Gate Fold, StepStarts.Gate? Held) DrainingBudgetPause(bool holding, StepStarts.Gate? weighing = null, int budget = 50)
    {
        var definition = Parse($"""
            name: flow
            advisor:
              agent: advisor
              prompt: prompts/recommend.md
              tier: best
            budget:
              usd: {budget}
            steps:
              - name: work
                type: create-agent
                agent: worker.md
              - name: folding
                type: fold
                of: work
                dependsOn: [work]
              - name: approval
                type: pause
                question: 'Go on?'
                options: [go, stay]
                dependsOn: [work]{(holding ? "\n  - name: check\n    type: pause\n    question: 'Still?'\n    options: [yes, no]\n    dependsOn: [work]" : string.Empty)}
            """);
        var fold = new StepStarts.Gate(_starts);
        var held = holding ? new StepStarts.Gate(_starts) : null;
        var runner = new FakeRunner(_starts)
            .OnAsync("folding", async _ =>
            {
                await fold.Hand();
                return FlowStepResult.Standing(new FlowDryRun(RequestStanding.Refused, [], [], [RefusalKind.Conflict], "1 path conflicts") { Conflicting = ["src/a.cs"] });
            });

        // The approval's advice spends the run to its reserve; the check's waits for the test.
        var advisor = new Advisor(async call =>
        {
            if (call.Spelling == "check")
            {
                await held!.Hand();
            }

            if (call.Idea is not null)
            {
                await (weighing?.Hand() ?? Task.CompletedTask);
                return new FlowAdvice(call.Answers[0].Answer, "there is no such door", null) { Idea = new(FlowIdea.DoesNotHold, ["src/a.cs:1"]) };
            }

            return new FlowAdvice(call.Answers[0].Answer, $"advised for {call.Kind}", null, Usd: call.Spelling == "approval" ? 45.10 : 0);
        });
        var records = new Records();
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: records, runName: "r1", advisor: advisor);

        return (coordinator, records, advisor, fold, held);
    }

    /// <summary>What every launch of the advisor the fake client answers reports it used: output alone, so its cost at the kit's price is exact.</summary>
    private static readonly DssHarness.Core.Agents.AgentUsage AdviceTurn = new(0, 15_625, 0, 0, 0, 0);

    /// <summary>What one launch of the advisor costs at the kit's price for its model: 15,625 output tokens at 50 USD a million.</summary>
    private const double AdviceUsd = 0.78125;

    /// <summary>What the advisor spent on one question, as the measure it is charged on keeps it.</summary>
    private static FlowStepAdvice AdviceSpent => new("claude-opus-5-5", AdviceTurn.AllTokens, AdviceUsd, Charged: [new FlowAdvicesCharged(1, 1)]);

    /// <summary>Why the fake client recommends what it does.</summary>
    private const string WithinItsBounds = "it was given its own bounds to weigh the question in";

    /// <summary>
    /// The advisor runner's kit, its advisor's definition bounded - seven turns, two dollars, three minutes
    /// (<see cref="AdvisorRunnerTests.BoundedAdvisorLimits"/>) - and its fake client answering each launch as a client
    /// does: within the launch's bound in dollars it reports its turn (<see cref="AdviceTurn"/>) and recommends the
    /// question's first answer that takes no text, as the schema it was given spells them; under a bound that turn would
    /// pass, the launch's budget is spent and nothing is recommended.
    /// </summary>
    private static async Task<(OrchestrationKit Kit, AdvisorRunnerTests.Agents Agents)> ReadyAdvisorAsync(TempDirectory temp)
    {
        var (kit, agents) = await AdvisorRunnerTests.ReadyAsync(temp);
        AdvisorRunnerTests.WriteBoundedAdvisor(kit);
        agents.Says.Add(new DssHarness.Core.Agents.UsageReported(AdviceTurn, AdviceTurn));
        agents.Answer = request => request.Limits.MaxBudgetUsd is { } bound && bound < (decimal)AdviceUsd
            ? new DssHarness.Core.Agents.AgentRunResult(DssHarness.Core.Agents.AgentRunStatus.BudgetSpent, Model: request.Model, Error: $"its budget of {bound.ToString(System.Globalization.CultureInfo.InvariantCulture)} USD was spent")
            : new DssHarness.Core.Agents.AgentRunResult(DssHarness.Core.Agents.AgentRunStatus.Completed, StructuredOutput: new JsonObject { ["answer"] = FirstPlainAnswer(request), ["why"] = WithinItsBounds }.ToJsonString(), Model: request.Model);

        return (kit, agents);

        // The first answer of the shape that takes no text: a question whose answers are of both kinds offers its shapes
        // as anyOf.
        static string FirstPlainAnswer(DssHarness.Core.Agents.AgentStepRequest request)
        {
            var schema = JsonNode.Parse(request.Output!.Schema)!;
            var shapes = (schema["anyOf"]?.AsArray() ?? new JsonArray(schema)).OfType<JsonObject>();
            var plain = shapes.First(shape => shape["required"]!.AsArray().All(member => member!.GetValue<string>() != "text"));

            return plain["properties"]!["answer"]!["enum"]!.AsArray()[0]!.GetValue<string>();
        }
    }

    /// <summary>
    /// A run of <paramref name="definition"/> in the advisor runner's kit, its questions recommended by the advisor runner
    /// itself over the kit's fake client - the run held in memory, its advisor working in the kit's repository under the
    /// kit's orchestrator, as a run's does in its own. Where <paramref name="readsItsFiles"/>, the run reads its workflow
    /// files from the orchestrator's folder - the advisor's prompt and the bar read where the question is raised, a file the
    /// folder does not hold read as a step's plain prompt - so its advisor is launched; else the run reads none, and the
    /// asking is refused before any launch, the recommendation not obtained.
    /// </summary>
    private static FlowCoordinator AdvisedByTheRunner(OrchestrationKit kit, AdvisorRunnerTests.Agents agents, WorkflowDefinition definition, IFlowStepRunner runner, IFlowRecords? records = null, bool readsItsFiles = false, TimeProvider? clock = null)
    {
        var folder = Path.Combine(kit.Main, ".harness-config", "workflows", "flow");

        return TestAdvice.Coordinator(
            definition,
            runner,
            new RunnerFacts(),
            clock ?? new JumpingClock(),
            inputs: new Dictionary<string, string>(StringComparer.Ordinal) { ["request"] = "build the login" },
            records: records,
            runName: kit.Layout.Name,
            place: new FlowRunPlace(kit.Main, kit.Layout.Name, StartCommit: null, definition),
            advisor: AdvisorRunnerTests.Runner(kit, agents),
            workflowFile: readsItsFiles ? ((_, named) => File.Exists(Path.Combine(folder, named)) ? File.ReadAllText(Path.Combine(folder, named)) : "Do the work.") : null,
            workflowFileIfThere: readsItsFiles ? (named => File.Exists(Path.Combine(folder, named)) ? File.ReadAllText(Path.Combine(folder, named)) : null) : null);
    }

    /// <summary>The recommendation the fake client gives through the advisor runner, of <paramref name="answer"/>, with the model and the records of the launch <paramref name="asked"/>.</summary>
    private static FlowRecommendation Recommended(string answer, DssHarness.Core.Agents.AgentStepRequest asked)
        => new("given", answer, null, WithinItsBounds, "advisor", "advisor", asked.Model, asked.RecordDirectory);
}
