using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// A step raised by another step's ending, in memory over fake step runners: what raises a handler, by outcome and
/// code, every one that fits and one passed by; a failure a handler takes and one nothing handles; a group's handlers
/// raised by a member's failure that nothing inside handled; what a redirect resets, what is in flight, an agent left
/// open, and visits bounded; and a repeat bound by rounds and blocking, with its leftover.
/// </summary>
public sealed class FlowHandlerTests
{
    /// <summary>Parses a definition, refusing a file that does not read: these tests run one that does.</summary>
    private static WorkflowDefinition Parse(string text)
        => WorkflowFileParser.Parse("workflows/flow/flow.yml", text);

    /// <summary>A runner that answers each step as its test scripted it.</summary>
    private sealed class FakeRunner : IFlowStepRunner, IHoldsStepStarts, IKeepsStarts
    {
        private readonly Dictionary<string, Func<FlowStepRun, Task<FlowStepResult>>> _scripts = new(StringComparer.Ordinal);

        /// <summary>Every instance asked, in the order the coordinator started it.</summary>
        public List<string> Started { get; } = [];

        /// <inheritdoc/>
        System.Collections.IList IKeepsStarts.Started => Started;

        /// <summary>Answers <paramref name="step"/> with one result, every time it is asked.</summary>
        public FakeRunner On(string step, FlowStepResult result)
        {
            _scripts[step] = _ => Task.FromResult(result);
            return this;
        }

        /// <summary>Answers <paramref name="step"/> by its script, which sees how often the step has run.</summary>
        public FakeRunner On(string step, Func<int, FlowStepResult> script)
        {
            var asked = 0;
            _scripts[step] = _ => Task.FromResult(script(++asked));
            return this;
        }

        /// <summary>Answers <paramref name="step"/> by its script, which sees the whole run.</summary>
        public FakeRunner On(string step, Func<FlowStepRun, FlowStepResult> script)
        {
            _scripts[step] = run => Task.FromResult(script(run));
            return this;
        }

        /// <summary>Answers <paramref name="step"/> by a script that may hold the step open, on the task it answers.</summary>
        public FakeRunner OnAsync(string step, Func<FlowStepRun, Task<FlowStepResult>> script)
        {
            _scripts[step] = script;
            return this;
        }

        /// <inheritdoc/>
        public StepStarts Starts { get; } = new();

        /// <inheritdoc/>
        public Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
        {
            // What the runner keeps for its test, spelt as no step of what a row counts: the engine's own work is.
            var spelling = DssHarness.Core.Work.Uncounted(() => run.Spelling);

            Started.Add(spelling);
            var script = _scripts.GetValueOrDefault(run.Step.Name, _ => Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success)));

            Starts.Made(spelling);

            return script(run);
        }

        /// <inheritdoc/>
        public Task<string?> HandoffAsync(FlowStepRun run, CancellationToken cancellationToken)
            => Task.FromResult<string?>(null);
    }

    /// <summary>A step's output, read from JSON text.</summary>
    private static JsonNode? Output(string json)
        => JsonNode.Parse(json);

    /// <summary>The runners a workflow names, as a test answers them.</summary>
    private sealed class RunnerFacts : IFlowRunnerFacts
    {
        /// <inheritdoc/>
        public bool WritesTree(string runner) => false;
    }

    /// <summary>
    /// A run that ends done over a failure a handler took and one it passed over says both, the passed-over step by its whole
    /// spelling: a message never names a step by the key the run's records hold it by.
    /// </summary>
    [Fact]
    public async Task ARunDoneOverAHandledFailureAndOnePassedOver_SaysBoth_TheStepByItsSpelling()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: work
                steps:
                  - name: build
                    type: orient
                  - name: fix
                    type: orient
                    on: {step: build, outcome: failure, codes: [20]}
                  - name: tidy
                    type: orient
                    onFailure: continue
            """);
        var runner = new FakeRunner()
            .On("build", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)", output: Output("""{"passed": false}""")))
            .On("fix", FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("tidy", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "nothing to tidy"));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal("done; 1 failure was handled: build, by fix, and 1 step failed and was passed over: work.tidy", end.Summary);
        Assert.Equal(["work.tidy"], end.PassedOver);
    }

    /// <summary>
    /// A <c>then</c> filled from an input that names a step no scope around its handler declares ends the handler failed,
    /// its error naming the visit by its whole spelling both times it is named.
    /// </summary>
    [Fact]
    public async Task AThenFilledWithAStepNoScopeDeclares_FailsItsHandler_NamedByItsSpelling()
    {
        var definition = Parse("""
            name: flow
            inputs:
              - name: next
            steps:
              - name: work
                steps:
                  - name: build
                    type: orient
                  - name: fix
                    type: orient
                    on: {step: build, outcome: failure}
                    then: '{input.next}'
            """);
        var runner = new FakeRunner().On("build", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)"));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), inputs: new Dictionary<string, string> { ["next"] = "nowhere" });

        _ = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(
            (FlowInstanceState.Failed, "expression 'then' of 'work.fix': '{input.next}' names no step that a scope around 'work.fix' declares"),
            (coordinator.Instances["work.fix"].State, coordinator.Instances["work.fix"].Error));
    }

    /// <summary>
    /// A handler that ended done and whose <c>then</c> cannot be read ends failed in its attempt's entry as in its own
    /// record: one outcome, one code and one error. Red where the entry is left saying the attempt ended done.
    /// </summary>
    [Fact]
    public async Task AHandlerWhoseThenCannotBeRead_EndsFailedInItsAttemptAsInItsStep()
    {
        var definition = Parse("""
            name: flow
            inputs:
              - name: next
            steps:
              - name: build
                type: orient
              - name: fix
                type: orient
                on: {step: build, outcome: failure}
                then: '{input.next}'
            """);
        var runner = new FakeRunner().On("build", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)"));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), inputs: new Dictionary<string, string> { ["next"] = "nowhere" });

        _ = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        const string Why = "expression 'then' of 'fix': '{input.next}' names no step that a scope around 'fix' declares";
        var fix = coordinator.Instances["fix"];
        var attempt = Assert.Single(fix.Measure!.Attempts!);

        Assert.Equal((FlowInstanceState.Failed, HarnessExit.ConfigInvalid, Why), (fix.State, fix.Exit, fix.Error));
        Assert.Equal<(string?, int?, string?)>((nameof(FlowInstanceState.Failed), HarnessExit.ConfigInvalid, Why), (attempt.Outcome, attempt.Exit, attempt.Error));
    }

    /// <summary>A failure raises every handler that fits it, and the failure counts as handled: what depends on the source starts.</summary>
    [Fact]
    public async Task AFailingStepRaisesItsHandler_TheFailureCountsAsHandled_AndTheRunEndsDone()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: orient
              - name: fix
                type: orient
                on: {step: build, outcome: failure, codes: [20]}
              - name: after
                type: orient
                dependsOn: [build]
            """);
        var runner = new FakeRunner()
            .On("build", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)", output: Output("""{"passed": false}""")))
            .On("fix", FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["build", "fix", "after"], runner.Started);
        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal("done; 1 failure was handled: build, by fix", end.Summary);
        Assert.Equal(FlowInstanceState.Failed, coordinator.Instances["build"].State);
        Assert.Equal("fix", coordinator.Instances["build"].HandledBy);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["after"].State);
    }

    /// <summary>A handler that does not fit the ending is passed by: one never raised before is Skipped, with the reason, which satisfies what depends on it.</summary>
    [Fact]
    public async Task AHandlerThatDoesNotFitIsPassedBy_SkippedWithTheReason_SatisfyingWhatDependsOnIt()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: orient
              - name: fix
                type: orient
                on: {step: build, outcome: failure}
              - name: after
                type: orient
                dependsOn: [fix]
            """);
        var runner = new FakeRunner().On("build", FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        // The source ended done, and the handler that answers only failures never came into being: it is Skipped,
        // with the reason, and what depends on it runs.
        Assert.Equal(["build", "after"], runner.Started);
        Assert.Equal(FlowInstanceState.Skipped, coordinator.Instances["fix"].State);
        Assert.Equal("not raised: 'build' ended done", coordinator.Instances["fix"].SkippedBecause);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["after"].State);
        Assert.Equal(FlowRunStatus.Done, end.Status);
    }

    /// <summary>A handler that fits a success is raised by it, and one that fits only a failure is passed by as done.</summary>
    [Fact]
    public async Task ASuccessRaisesTheHandlerThatFitsIt_AndPassesTheOneThatAnswersOnlyFailures()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: orient
              - name: announce
                type: orient
                on: {step: build, outcome: success}
              - name: mend
                type: orient
                on: {step: build, outcome: failure}
            """);
        var runner = new FakeRunner().On("build", FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["build", "announce"], runner.Started);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["announce"].State);
        Assert.Equal(FlowInstanceState.Skipped, coordinator.Instances["mend"].State);
        Assert.Equal("not raised: 'build' ended done", coordinator.Instances["mend"].SkippedBecause);
    }

    /// <summary>Every handler that fits one ending is raised, in declaration order.</summary>
    [Fact]
    public async Task EveryHandlerThatFitsOneEndingIsRaised()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: orient
              - name: first-mender
                type: orient
                on: {step: build, outcome: failure, codes: [20]}
              - name: second-mender
                type: orient
                on: {step: build, outcome: end}
            """);
        var runner = new FakeRunner().On("build", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)"));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["build", "first-mender", "second-mender"], runner.Started);
        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal("done; 1 failure was handled: build, by first-mender", end.Summary);
    }

    /// <summary>A handler is never started by the schedule: what brings it into being is its source's ending.</summary>
    [Fact]
    public async Task AHandlerIsNeverStartedByTheSchedule()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: orient
                on: {step: other, outcome: failure}
              - name: other
                type: orient
            """);
        var runner = new FakeRunner();
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["other"], runner.Started);
        Assert.Equal(FlowInstanceState.Skipped, coordinator.Instances["build"].State);
    }

    /// <summary>A source the flow decided not to run leaves its handlers Skipped with it, which satisfies what depends on them.</summary>
    [Fact]
    public async Task ASkippedSourceLeavesItsHandlersSkippedWithIt()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: orient
                when: "1 == 2"
              - name: fix
                type: orient
                on: {step: build, outcome: failure}
              - name: after
                type: orient
                dependsOn: [fix]
            """);
        var runner = new FakeRunner();
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowInstanceState.Skipped, coordinator.Instances["fix"].State);
        Assert.Equal("not raised: 'build' was skipped", coordinator.Instances["fix"].SkippedBecause);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["after"].State);
    }

    /// <summary>A handler done with a then sends the run back: the target runs again as a new visit, and everything of its scope that depends on it with it.</summary>
    [Fact]
    public async Task AThenSendsTheRunBack_TheTargetRunsANewVisit_AndItsDependentsAreResetWithIt()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: orient
              - name: fix
                type: orient
                on: {step: build, outcome: failure}
                then: build
              - name: verify
                type: orient
                dependsOn: [build]
              - name: after
                type: orient
                dependsOn: [verify]
            """);
        // The runner is told which visit it runs, and fails the first.
        var visits = new List<int>();
        var runner = new FakeRunner()
            .On("build", run =>
            {
                visits.Add(run.Visit);
                return run.Visit == 1
                    ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)")
                    : FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        // The first visit of build failed; verify and after waited on the failure's settling, are part of what the
        // redirect resets, and run - once each, untouched by the reset for they had not started - after the target's
        // new visit.
        Assert.Equal([1, 2], visits);
        Assert.Equal(["build", "fix", "build+2", "verify", "after"], runner.Started);
        Assert.Equal(FlowInstanceState.Failed, coordinator.Instances["build"].State);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["build+2"].State);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["verify"].State);
        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(2, coordinator.Instances["build+2"].Visit);
    }

    /// <summary>A handler at its bound asks: more raises it once more, accept takes the source's ending as it stands, fail gives the handler up.</summary>
    [Fact]
    public async Task AHandlerAtItsBoundAsks_MoreRaisesOnceMore_AndAcceptTakesTheEnding()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: orient
                onFailure: stop
              - name: fix
                type: orient
                on: {step: build, outcome: failure}
                then: build
                maxVisits: 1
              - name: after
                type: orient
                dependsOn: [build]
            """);
        var runner = new FakeRunner()
            .On("build", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)"))
            .On("fix", FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var waiting = coordinator.RunAsync(TestContext.Current.CancellationToken);
        var first = await coordinator.Ends(waiting);

        // build failed, fix answered it once, build+2 failed again: fix is at its bound, and the run asks.
        Assert.Equal(FlowRunStatus.Paused, first.Status);
        var asked = AssertSingle(coordinator.OpenQuestions, question => question.Kind == "visitBound");
        Assert.Equal("'fix' has answered 'build' once, and 'build' failed again (20)", asked.Problem);

        Assert.True(coordinator.TryAnswer(asked.Id, "more", out _));
        var second = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        // One more visit was granted: fix+2 answers build's third failure, and the question comes again.
        Assert.Equal(FlowRunStatus.Paused, second.Status);
        var again = AssertSingle(coordinator.OpenQuestions, question => question.Kind == "visitBound");

        Assert.True(coordinator.TryAnswer(again.Id, "accept", out _));
        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        // The source's ending is taken as it stands: the failure counts as handled, and what depends on the source starts.
        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(["build", "fix", "build+2", "fix+2", "build+3", "after"], runner.Started);
        Assert.Equal(again.Id, coordinator.Instances["build+3"].HandledBy);
    }

    /// <summary>
    /// A handler whose <c>when</c> cannot be read, its visit made failed beside a handler at its bound, has that failure
    /// decided by the answer to the bound's question, whatever the answer, in the session that answers it: build ends twice,
    /// fix is at its bound the second time and the run asks, note's second visit is made failed for its when then - and once
    /// the question is answered, note's failure is decided as any is, its policy (<c>continue</c>) taking it, before
    /// anything else happens. <c>more</c> and <c>accept</c> raise again, which decides it as the ending waits on it; a
    /// <c>fail</c> gives the ending up, which decides it then - and after a success build then ends failed, its own
    /// <c>stop</c> deciding that failure, never counted handled by note's visit, which the success's raise made. The
    /// question is answered within a live session - another step running - and note's failure is read as soon as the
    /// answer is taken, so no session's start, which decides every failure owed, comes between. Red where the answer's raise
    /// finds the visit made already and leaves its failure owed (FlowCoordinator.RaiseFor), where the ending given up leaves
    /// it owed (FlowCoordinator.DecideWhatTheBoundLeftOwed), or where the failure after a success counts note's visit as its
    /// handler (FlowCoordinator.AnswerVisitBound, the raised-already branch of FlowCoordinator.RaiseFor).
    /// </summary>
    /// <param name="answer">The answer to the bound's question.</param>
    /// <param name="outcome">How build ends each time: <c>failure</c> or <c>success</c>, the outcome its handlers answer.</param>
    [Theory]
    [InlineData("more", "failure")]
    [InlineData("accept", "failure")]
    [InlineData("fail", "failure")]
    [InlineData("more", "success")]
    [InlineData("accept", "success")]
    [InlineData("fail", "success")]
    public async Task AVisitMadeFailedBesideAHandlerAtItsBound_IsDecidedInTheSessionThatAnswersTheBound(string answer, string outcome)
    {
        var definition = Parse($$"""
            name: flow
            steps:
              - name: build
                type: orient
                onFailure: stop
              - name: fix
                type: orient
                on: {step: build, outcome: {{outcome}}}
                then: build
                maxVisits: 1
              - name: note
                type: orient
                on: {step: build, outcome: {{outcome}}}
                when: build.go
                onFailure: continue
              - name: other
                type: orient
            """);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new FakeRunner();
        var other = new StepStarts.Gate(runner.Starts);
        _ = runner
            .On("build", outcome == "failure"
                ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)", output: Output("{}"))
                : FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("{}")))
            .On("fix", FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .OnAsync("other", async _ =>
            {
                await other.Hand();
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });
        var advisor = new EachAsked(runner.Starts);
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), advisor: advisor);
        var session = coordinator.RunAsync(cancel);

        // build+2 ended with fix at its bound: the run asks, and note's visit for that ending is made failed for its when,
        // its failure owed while the ending waits on the question.
        await advisor.NextAsync();
        var asked = AssertSingle(coordinator.OpenQuestions, question => question.Kind == "visitBound");
        Assert.Equal(
            (FlowInstanceState.Failed, HarnessExit.ConfigInvalid, FlowFailure.Owed, "build+2"),
            (coordinator.Instances["note+2"].State, coordinator.Instances["note+2"].Exit, coordinator.Instances["note+2"].Failure, coordinator.Instances["note+2"].RaisedBy?.Spelling));

        Assert.Equal(FlowHandedOver.Taken, (await coordinator.Weighed(coordinator.OfferAnswerAsync(asked.Id, answer))).How);

        // The answer decided note's failure in the session that took it: its policy took it, and nothing of it is owed.
        Assert.Equal((FlowInstanceState.Failed, FlowFailure.PassedOver), (coordinator.Instances["note+2"].State, coordinator.Instances["note+2"].Failure));

        other.SetResult();
        var ended = await coordinator.Ends(session);
        Assert.DoesNotContain("note+2", runner.Started);

        if (answer == "fail" && outcome == "success")
        {
            // build failed by the answer: no handler of a success answers that failure, so its own stop decides it and the
            // run ends failed - never handled by note's visit, which was made for the success.
            var build = coordinator.Instances["build+2"];
            Assert.Equal((FlowInstanceState.Failed, null, FlowFailure.EndedRun), (build.State, build.HandledBy, build.Failure));
            Assert.Equal(FlowRunStatus.Failed, ended.Status);
        }
    }

    /// <summary>
    /// A handler that answers every ending (<c>outcome: end</c>) is raised anew for the failure an answer <c>fail</c> makes of a
    /// success, its <c>when</c> read against that failure: build ends done twice, fix at its bound the second time, and log's
    /// second visit is made failed then, its <c>when</c> unread for the success (no question answered it, and build says no
    /// go); the answer fails build, and the failure's raise gives log a visit of its own - its <c>when</c> now true, for a
    /// visitBound question answered build's ending - which runs and handles the failure. Red where the failure's raise takes
    /// the visit the success made, which the answer decided, as its own (FlowCoordinator.RaisedForTheEnding): log runs never,
    /// and build's failure is counted handled by a visit made for the success.
    /// </summary>
    [Fact]
    public async Task AHandlerOfEveryEnding_IsRaisedAnewForTheFailureAFailAnswerMakesOfASuccess_ItsWhenReadAgainstIt()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: orient
                onFailure: continue
              - name: fix
                type: orient
                on: {step: build, outcome: success}
                then: build
                maxVisits: 1
              - name: log
                type: orient
                on: {step: build, outcome: end}
                when: build.question == 'visitBound' || build.go
                onFailure: continue
            """);
        var runner = new FakeRunner()
            .On("build", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("{}")))
            .On("fix", FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(TestContext.Current.CancellationToken)).Status);
        var asked = AssertSingle(coordinator.OpenQuestions, question => question.Kind == "visitBound");
        Assert.Equal((FlowInstanceState.Failed, FlowFailure.Owed), (coordinator.Instances["log+2"].State, coordinator.Instances["log+2"].Failure));

        Assert.True(coordinator.TryAnswer(asked.Id, "fail", out _));
        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        // log's visit for the success was decided by the answer, its policy passing it over; the failure raised one of its own.
        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(["build", "fix", "build+2", "log+3"], runner.Started);
        Assert.Equal((FlowInstanceState.Failed, FlowFailure.PassedOver), (coordinator.Instances["log+2"].State, coordinator.Instances["log+2"].Failure));
        var log = coordinator.Instances["log+3"];
        Assert.Equal((FlowInstanceState.Done, "build+2"), (log.State, log.RaisedBy?.Spelling));
        Assert.Equal((FlowInstanceState.Failed, (string?)"visitBound"), (coordinator.Instances["build+2"].State, coordinator.Instances["build+2"].EndedByQuestion));
    }

    /// <summary>
    /// The visits a bound's question left owed are decided in declaration order: build fails twice, fix at its bound the
    /// second time, and note's and mark's second visits are made failed beside it, their <c>when</c> unread then - each
    /// read the first time - and their policy <c>pause</c>; the answer <c>fail</c> gives the ending up, and the two
    /// failures are asked of in the order the workflow declares the two handlers. Red where the visits are decided in the
    /// order what the source raised is read in, newest first (FlowCoordinator.DecideWhatTheBoundLeftOwed).
    /// </summary>
    [Fact]
    public async Task TheVisitsABoundsQuestionLeftOwed_AreDecidedInDeclarationOrder()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: orient
                onFailure: continue
              - name: fix
                type: orient
                on: {step: build, outcome: failure}
                then: build
                maxVisits: 1
              - name: note
                type: orient
                on: {step: build, outcome: failure}
                when: build.go
                onFailure: pause
              - name: mark
                type: orient
                on: {step: build, outcome: failure}
                when: build.go
                onFailure: pause
            """);
        var builds = 0;
        var runner = new FakeRunner()
            .On("build", (FlowStepRun _) => FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)", output: Output(++builds == 1 ? """{"go": true}""" : "{}")))
            .On("fix", FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(TestContext.Current.CancellationToken)).Status);
        var asked = AssertSingle(coordinator.OpenQuestions, question => question.Kind == "visitBound");
        Assert.Equal((FlowFailure.Owed, FlowFailure.Owed), (coordinator.Instances["note+2"].Failure, coordinator.Instances["mark+2"].Failure));

        Assert.True(coordinator.TryAnswer(asked.Id, "fail", out _));

        // The answer decided both, each asking as its policy says, note first: no session's start came between.
        Assert.Equal(
            [coordinator.Instances["note+2"].Id, coordinator.Instances["mark+2"].Id],
            [.. coordinator.OpenQuestions.Where(question => question.Kind == "failure").Select(question => question.Instance)]);
        Assert.Equal(2, builds);
    }

    /// <summary>
    /// A visit made failed for its unread <c>when</c> beside a handler at its bound is decided in the session that answers
    /// the bound's question even where the raise that answer makes meets another bound and asks again: build fails twice,
    /// fix and mend at their bounds the second time - the run asks of fix, the first - and note's second visit is made
    /// failed then; <c>more</c> raises again, fix under the visit it grants and mend at its own bound, and before the run
    /// asks of mend, note's failure is decided, its policy (<c>continue</c>) taking it, so the new question owes nothing
    /// made beside the one answered. Each question is answered within a live session - another step running - so no
    /// session's start decides what it left. Red where the raise that asks again leaves the visit's failure owed
    /// (FlowCoordinator.RaiseFor).
    /// </summary>
    [Fact]
    public async Task AVisitMadeFailedBesideABound_IsDecidedBeforeTheRaiseThatAnswerMakesAsksAgain()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: orient
                onFailure: stop
              - name: fix
                type: orient
                on: {step: build, outcome: failure}
                then: build
                maxVisits: 1
              - name: mend
                type: orient
                on: {step: build, outcome: failure}
                maxVisits: 1
              - name: note
                type: orient
                on: {step: build, outcome: failure}
                when: build.go
                onFailure: continue
              - name: other
                type: orient
            """);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new FakeRunner();
        var other = new StepStarts.Gate(runner.Starts);
        var builds = 0;
        _ = runner
            .On("build", (FlowStepRun _) => ++builds <= 2
                ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)", output: Output("{}"))
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("fix", FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("mend", FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .OnAsync("other", async _ =>
            {
                await other.Hand();
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });
        var advisor = new EachAsked(runner.Starts);
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), advisor: advisor);
        var session = coordinator.RunAsync(cancel);

        // build+2 ended with fix and mend at their bounds: the run asks of fix, and note's visit for that ending is made
        // failed for its when, its failure owed while the ending waits on the question.
        await advisor.NextAsync();
        var asked = AssertSingle(coordinator.OpenQuestions, question => question.Kind == "visitBound");
        Assert.Equal("'fix' has answered 'build' once, and 'build' failed again (20)", asked.Problem);
        Assert.Equal(
            (FlowInstanceState.Failed, FlowFailure.Owed, "build+2"),
            (coordinator.Instances["note+2"].State, coordinator.Instances["note+2"].Failure, coordinator.Instances["note+2"].RaisedBy?.Spelling));

        Assert.Equal(FlowHandedOver.Taken, (await coordinator.Weighed(coordinator.OfferAnswerAsync(asked.Id, "more"))).How);

        // The raise the answer made meets mend's bound and asks of it: note's failure was decided before, in this session.
        await advisor.NextAsync();
        var again = AssertSingle(coordinator.OpenQuestions, question => question.Kind == "visitBound");
        Assert.Equal("'mend' has answered 'build' once, and 'build' failed again (20)", again.Problem);
        Assert.Equal((FlowInstanceState.Failed, FlowFailure.PassedOver), (coordinator.Instances["note+2"].State, coordinator.Instances["note+2"].Failure));

        Assert.Equal(FlowHandedOver.Taken, (await coordinator.Weighed(coordinator.OfferAnswerAsync(again.Id, "accept"))).How);
        other.SetResult();

        // Accepted without mend: fix's granted visit sends the run back to build, which passes.
        Assert.Equal(FlowRunStatus.Done, (await coordinator.Ends(session)).Status);
        Assert.Equal(3, builds);
        Assert.DoesNotContain("note+2", runner.Started);
    }

    /// <summary>
    /// What a step raised is read for one attempt's ending alone, never for every attempt's: build+2 fails attempt after
    /// attempt in place - fix at its bound each time, the run asks and is answered <c>fail</c>, build's own <c>pause</c> asks
    /// and is answered <c>retry</c> - and each ending makes note's visit failed for its unread <c>when</c> beside the bound,
    /// all within one session, another step running beside them; the engine's work over the rounds, counted at 10, 20 and
    /// 30 of them, is linear in them. Red where an ending's raises are looked up among every attempt's
    /// (FlowCoordinator.RaisedForEach over FlowRunKept.RaisedBy): the work grows with the square of the rounds.
    /// </summary>
    [Fact]
    public async Task WhatAStepRunAgainInPlaceRaised_IsReadForEachEnding_InWorkLinearInItsAttempts()
        => _ = await LinearWork.HoldsAsync(
            rounds => async () =>
            {
                var definition = Parse("""
                    name: flow
                    steps:
                      - name: build
                        type: orient
                        onFailure: pause
                      - name: fix
                        type: orient
                        on: {step: build, outcome: failure}
                        then: build
                        maxVisits: 1
                      - name: note
                        type: orient
                        on: {step: build, outcome: failure}
                        when: build.go
                        onFailure: continue
                      - name: other
                        type: orient
                    """);
                var cancel = TestContext.Current.CancellationToken;
                var runner = new FakeRunner();
                var other = new StepStarts.Gate(runner.Starts);
                var builds = 0;
                _ = runner
                    .On("build", (FlowStepRun _) => ++builds <= rounds + 1
                        ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)", output: Output("{}"))
                        : FlowStepResult.Ended(passed: true, HarnessExit.Success))
                    .On("fix", FlowStepResult.Ended(passed: true, HarnessExit.Success))
                    .OnAsync("other", async _ =>
                    {
                        await other.Hand();
                        return FlowStepResult.Ended(passed: true, HarnessExit.Success);
                    });
                var advisor = new EachAsked(runner.Starts);
                var advised = new AdviceTaken(runner.Starts);
                FlowCoordinator? coordinator = null;

                // The step beside them ends once the engine has taken build's last ending and walked what it freed, so no size
                // has the two endings the other way round, or taken as one; and each advice is asked, and ends, on the loop's
                // own thread: ended on another's, one asked as an answer is taken is read with that answer or a pass later, as
                // that thread has it, and the passes are counted.
                coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), advisor: advisor, startAsking: asking => asking(), taken: _ => advised.Changed(coordinator!), scheduled: (turn, run) =>
                {
                    if (turn.Kind == FlowTurnKind.Walked
                        && Volatile.Read(ref builds) == rounds + 2
                        && DssHarness.Core.Work.Uncounted(() => run.Created.Any(step => step is { Step.Name: "build", State: FlowInstanceState.Done })))
                    {
                        _ = other.TrySetResult();
                    }
                });
                var session = coordinator.RunAsync(cancel);

                for (var round = 0; round < rounds; round++)
                {
                    // Each round's two questions, in turn: the bound's, answered fail, then build's own failure, retried - each
                    // once the engine has taken its advice, so no answer cuts an advice off and the work is the same each round.
                    await advisor.NextAsync();
                    Assert.Equal(FlowHandedOver.Taken, (await coordinator.Weighed(coordinator.OfferAnswerAsync((await advised.OfAsync(coordinator, "visitBound")).Id, "fail"))).How);
                    await advisor.NextAsync();
                    Assert.Equal(FlowHandedOver.Taken, (await coordinator.Weighed(coordinator.OfferAnswerAsync((await advised.OfAsync(coordinator, "failure")).Id, "retry"))).How);
                }

                Assert.Equal(FlowRunStatus.Done, (await coordinator.Ends(session)).Status);
                Assert.Equal(rounds + 2, builds);
            },
            10,
            operations: true);

    /// <summary>A fail answer to the bound gives the handler up: the source's own onFailure decides.</summary>
    [Fact]
    public async Task AFailAnswerToTheBound_GivesTheHandlerUp_AndTheSourcesOwnPolicyDecides()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: orient
                onFailure: stop
              - name: fix
                type: orient
                on: {step: build, outcome: failure}
                then: build
                maxVisits: 1
            """);
        var runner = new FakeRunner()
            .On("build", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)"))
            .On("fix", FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        _ = await coordinator.EndsAsync(TestContext.Current.CancellationToken);
        var asked = AssertSingle(coordinator.OpenQuestions, question => question.Kind == "visitBound");

        Assert.True(coordinator.TryAnswer(asked.Id, "fail", out _));
        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Failed, end.Status);
        Assert.Equal("failed; 1 step failed: build+2", end.Summary);
    }

    /// <summary>
    /// A handler whose loop goes round outside its group meets its bound in a visit of the group that never raised it, nor the
    /// other handlers of that ending: where the failure is let stand there - answered fail, or the recovery's to take - each
    /// is drawn passed by, so the group ends. Red where the bound is met and none of them is drawn, and the group holds the run
    /// for ever (FlowCoordinator.AnswerVisitBound, FlowCoordinator.RaiseFor).
    /// </summary>
    /// <param name="recovers">Whether the workflow declares a recovery, which no bound is asked about then.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFailureLetStandAtAHandlersBound_PassesByWhatItNeverRaised_AndTheGroupEnds(bool recovers)
    {
        var definition = Parse($$"""
            name: flow{{(recovers ? "\nrecover:\n  onSuccess: failed-step\n  onFailure: pause\n  steps:\n    - name: diagnose\n      type: orient" : string.Empty)}}
            steps:
              - name: prepare
                type: orient
              - name: stage
                dependsOn: [prepare]
                steps:
                  - name: test
                    type: orient
                    onFailure: continue
                  - name: fix
                    type: orient
                    on: {step: test, outcome: failure}
                    then: prepare
                    maxVisits: 1
            """);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new FakeRunner().On("test", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)"));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());
        var end = await coordinator.EndsAsync(cancel);

        if (!recovers)
        {
            Assert.Equal(FlowRunStatus.Paused, end.Status);
            Assert.True(coordinator.TryAnswer(AssertSingle(coordinator.OpenQuestions, question => question.Kind == "visitBound").Id, "fail", out _));

            end = await coordinator.EndsAsync(cancel);
        }

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(["prepare", "stage.test", "stage.fix", "prepare+2", "stage+2.test"], runner.Started);
        Assert.Equal((FlowInstanceState.Done, FlowInstanceState.Skipped), (coordinator.Instances["stage+2"].State, coordinator.Instances["stage+2.fix"].State));
        Assert.Equal(
            recovers ? "not raised: its bound was met, and the failure of 'test' is decided without it" : "not raised: the failure of 'test' was let stand at the bound of 'fix'",
            coordinator.Instances["stage+2.fix"].SkippedBecause);
    }

    /// <summary>
    /// The engine sends the run back where the definition says a <c>then</c> goes, the reading the count and the check go by
    /// too: a step beside the handler, or one beside a group around it, in the iteration the handler stands in and no other.
    /// Red where the engine finds the step by a walk of its own (FlowCoordinator.ThenOf).
    /// </summary>
    /// <param name="then">The step the handler's <c>then</c> names.</param>
    /// <param name="sentBack">What runs once the handler has ended, to the round's end.</param>
    [Theory]
    [InlineData("test", "rounds#2.stage.test+2")]
    [InlineData("prepare", "rounds#2.prepare+2 rounds#2.stage+2.test")]
    public async Task TheRunGoesBackWhereTheDefinitionSaysAThenGoes(string then, string sentBack)
    {
        var definition = Parse($$"""
            name: flow
            steps:
              - name: rounds
                repeat: {until: iteration == 2, maxIterations: 2}
                steps:
                  - name: prepare
                    type: orient
                  - name: stage
                    dependsOn: [prepare]
                    steps:
                      - name: test
                        type: orient
                      - name: fix
                        type: orient
                        on: {step: test, outcome: failure}
                        then: {{then}}
            """);
        var cancel = TestContext.Current.CancellationToken;
        var tests = 0;
        var runner = new FakeRunner().On("test", (int asked) => (tests = asked) == 2
            ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)")
            : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());
        var end = await coordinator.EndsAsync(cancel);
        var tree = FlowScope.Of(definition);
        var (step, holder) = tree.ThenOf(tree.At("rounds.stage.fix")!)!.Value;

        Assert.Equal((FlowRunStatus.Done, 3), (end.Status, tests));
        Assert.Equal((then, then == "test" ? null : "stage"), (step.Name, holder?.Name));
        Assert.Equal(
            $"rounds#1.prepare rounds#1.stage.test rounds#2.prepare rounds#2.stage.test rounds#2.stage.fix {sentBack}".Split(' '),
            runner.Started);
    }

    /// <summary>
    /// A handler whose <c>when</c> cannot be read is failed in a visit of its own, and never in one past its bound: at the
    /// bound the bound is what is met, so the run asks about it there. Red where the <c>when</c> is read before the bound is
    /// looked at, and each ending of the source makes a visit more (FlowCoordinator.RaiseFor).
    /// </summary>
    [Fact]
    public async Task AHandlerWhoseWhenCannotBeRead_IsNeverMadePastItsBound()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: orient
              - name: note
                type: orient
                on: {step: build, outcome: failure}
                when: build.go
                maxVisits: 1
                onFailure: continue
              - name: fix
                type: orient
                on: {step: build, outcome: failure}
                then: build
            """);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new FakeRunner().On("build", (int asked) => asked < 3
            ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)", output: Output("{}"))
            : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());
        var asking = await coordinator.EndsAsync(cancel);
        var bound = AssertSingle(coordinator.OpenQuestions, question => question.Kind == "visitBound");

        Assert.Equal(FlowRunStatus.Paused, asking.Status);
        Assert.Equal(("build+2", "note"), (bound.AskedBy(coordinator), bound.Handler));
        Assert.True(coordinator.TryAnswer(bound.Id, "accept", out _));

        var end = await coordinator.EndsAsync(cancel);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(["build", "fix", "build+2", "fix+2", "build+3"], runner.Started);
        Assert.Equal(
            [("note", FlowInstanceState.Failed)],
            coordinator.Instances.Values.Where(instance => instance.Step.Name == "note").Select(instance => (instance.Spelling, instance.State)));
    }

    /// <summary>
    /// A handler whose <c>when</c> cannot be read fails in its visit and that failure is decided as any is: its own handlers
    /// are raised or passed by, so the group that holds them ends. On <c>end</c> the handler of it runs and takes its
    /// failure; on <c>success</c> it is passed by, Skipped, and the failure goes to its policy, passed over. Red where the
    /// failure goes to its policy alone, its handlers never drawn and the group never ended (FlowCoordinator.RaiseFor).
    /// </summary>
    /// <param name="outcome">The outcome of the handler that its own handler answers.</param>
    /// <param name="note">How its own handler ends.</param>
    /// <param name="passedOver">What the run passed over.</param>
    [Theory]
    [InlineData("end", FlowInstanceState.Done, "")]
    [InlineData("success", FlowInstanceState.Skipped, "stage.mend")]
    public async Task AHandlerWhoseWhenCannotBeRead_RaisesItsOwnHandlers_AndItsGroupEnds(string outcome, FlowInstanceState note, string passedOver)
    {
        var definition = Parse($$"""
            name: flow
            steps:
              - name: stage
                steps:
                  - name: work
                    type: orient
                  - name: mend
                    type: orient
                    on: {step: work, outcome: failure}
                    when: work.go
                    onFailure: continue
                  - name: note
                    type: orient
                    on: {step: mend, outcome: {{outcome}}}
            """);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new FakeRunner().On("work", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)", output: Output("{}")));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(cancel);

        Assert.Equal((FlowRunStatus.Done, FlowInstanceState.Done), (end.Status, coordinator.Instances["stage"].State));
        Assert.Equal((FlowInstanceState.Failed, HarnessExit.ConfigInvalid), (coordinator.Instances["stage.mend"].State, coordinator.Instances["stage.mend"].Exit));
        Assert.Equal(note, coordinator.Instances["stage.note"].State);
        Assert.Equal(passedOver.Split(' ', StringSplitOptions.RemoveEmptyEntries), end.PassedOver);
        Assert.Equal("mend", coordinator.Instances["stage.work"].HandledBy);
    }

    /// <summary>
    /// A handler's <c>when</c> reads each earlier handler of the same ending as the pass that decides them leaves it: one
    /// passed by is drawn Skipped, and one whose own <c>when</c> cannot be read has its visit failed for it, before the next
    /// one's <c>when</c> is read - so a <c>when</c> that asks how its sibling went reads it, and its handler is raised. Red
    /// where every handler is decided before any is drawn or made, which leaves the sibling missing, the later
    /// <c>when</c> unreadable and its visit failed for it (FlowCoordinator.RaiseFor).
    /// </summary>
    /// <param name="first">The first handler's own lines: on the failure build never comes to, or on its end with a <c>when</c> that cannot be read.</param>
    /// <param name="went">How the first handler stands, as the second's <c>when</c> asks it.</param>
    /// <param name="passedOver">What the run passed over.</param>
    [Theory]
    [InlineData("on: {step: build, outcome: failure}", "skipped", "")]
    [InlineData("on: {step: build, outcome: end}\n    when: build.go\n    onFailure: continue", "failed", "h1")]
    public async Task AHandlersWhen_ReadsEachEarlierHandlerOfItsEnding_AsThePassLeavesIt(string first, string went, string passedOver)
    {
        var definition = Parse($$"""
            name: flow
            steps:
              - name: build
                type: orient
              - name: h1
                type: orient
                {{first}}
              - name: h2
                type: orient
                on: {step: build, outcome: end}
                when: "h1.outcome == '{{went}}'"
            """);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new FakeRunner().On("build", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("{}")));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(cancel);

        Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        Assert.Equal(["build", "h2"], runner.Started);
        Assert.Equal((went, FlowInstanceState.Done), (coordinator.Instances["h1"].State.ToString().ToLowerInvariant(), coordinator.Instances["h2"].State));
        Assert.Equal(passedOver.Split(' ', StringSplitOptions.RemoveEmptyEntries), end.PassedOver);
    }

    /// <summary>
    /// An answer to a handler's bound given beforehand is the handler's own, or its groups', and is given its times and no
    /// more however often the handler's <c>then</c> makes its source anew: it is counted where the handler's visits are. Red
    /// where the answer is looked for at the step that asked (FlowCoordinator.ConfiguredFor), or counted by that step's
    /// instance, each new one given its times again (FlowCoordinator.CountedAt).
    /// </summary>
    [Fact]
    public async Task AnAnswerToAHandlersBoundGivenBeforehand_IsTheHandlers_AndRunsOutAcrossItsSourcesVisits()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: orient
                onFailure: stop
              - name: fix
                type: orient
                on: {step: build, outcome: failure}
                then: build
                maxVisits: 1
                answers:
                  visitBound: {answer: more, times: 2, then: fail}
            """);
        var cancel = TestContext.Current.CancellationToken;

        // It would pass at last, so a run whose answer never ran out ends too.
        var runner = new FakeRunner().On("build", (int asked) => asked < 7
            ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)")
            : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());
        var end = await coordinator.EndsAsync(cancel);

        Assert.Equal(FlowRunStatus.Failed, end.Status);
        Assert.Equal(["build", "fix", "build+2", "fix+2", "build+3", "fix+3", "build+4"], runner.Started);
        Assert.Equal(
            [("more", "step 'fix'"), ("more", "step 'fix'"), ("fail", "step 'fix'")],
            coordinator.Questions.Select(question => (question.Given.Single().Answer, question.Given.Single().Where)));
    }

    /// <summary>A handler that itself fails meets its own onFailure: continue passes it over, and the source's ending is followed as if the handler had ended.</summary>
    [Fact]
    public async Task AHandlerThatFailsMeetsItsOwnPolicy_ContinuePassesItOver_AndTheSourceIsHandled()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: orient
              - name: fix
                type: orient
                on: {step: build, outcome: failure}
                onFailure: continue
              - name: after
                type: orient
                dependsOn: [build]
            """);
        var runner = new FakeRunner()
            .On("build", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)"))
            .On("fix", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "its own work ended failed"));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.True(coordinator.Instances["fix"].PassedOver);
        Assert.Equal("fix", coordinator.Instances["build"].HandledBy);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["after"].State);
    }

    /// <summary>A group's handlers are raised by a member's failure that nothing inside the group handled, before the group's onFailure applies.</summary>
    [Fact]
    public async Task AGroupsHandlersAreRaisedByAMembersFailure_BeforeTheGroupsOnFailureApplies()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: gate
                steps:
                  - name: check
                    type: orient
              - name: cite
                type: orient
                on: {step: gate, outcome: failure, codes: [20]}
              - name: after
                type: orient
                dependsOn: [gate]
            """);
        var runner = new FakeRunner()
            .On("check", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)"))
            .On("cite", FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["gate.check", "cite", "after"], runner.Started);
        Assert.Equal(FlowInstanceState.Failed, coordinator.Instances["gate"].State);
        Assert.Equal("cite", coordinator.Instances["gate"].HandledBy);
        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal("done; 1 failure was handled: gate, by cite", end.Summary);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["after"].State);
    }

    /// <summary>A create-agent step visited again in the same scope, while the agent it made is live, is Done at once and makes nothing.</summary>
    [Fact]
    public async Task ACreateAgentVisitedAgainWhileItsAgentIsLive_IsDoneAtOnce()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: work
                type: orient
              - name: agent
                type: create-agent
                agent: maker
              - name: replan
                type: orient
                on: {step: work, outcome: failure, codes: [20]}
                then: agent
            """);
        var runner = new FakeRunner()
            .On("work", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)"))
            .On("agent", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"agent": "a1"}""")));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        // The agent step ran once and made its agent; the redirect visited it again and the engine ended the new
        // visit at once, for the agent it made is live.
        Assert.Equal(["work", "agent", "replan"], runner.Started);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["agent+2"].State);
        Assert.Equal("a1", coordinator.Instances["agent+2"].Made);
        Assert.Equal(FlowRunStatus.Done, end.Status);
    }

    /// <summary>A redirect that would leave a group while an agent made in it still has its worktree asks, naming each; stay gives the redirect up.</summary>
    [Fact]
    public async Task ARedirectThatWouldLeaveAnAgentOpenAsks_StayGivesItUp()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: plan
                type: orient
              - name: round
                dependsOn: [plan]
                steps:
                  - name: worker
                    type: create-agent
                    agent: maker
                  - name: check
                    type: orient
                  - name: fix
                    type: orient
                    on: {step: check, outcome: failure, codes: [20]}
                    then: plan
            """);
        var runner = new FakeRunner()
            .On("worker", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"agent": "a1"}""")))
            .On("check", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)"))
            .On("fix", FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var first = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        // The handler sends the run back past the group it lives in, and the agent made in it is still open. The
        // question is of the handler's ending: the handler stays done while it is open.
        Assert.Equal(FlowRunStatus.Paused, first.Status);
        var asked = AssertSingle(coordinator.OpenQuestions, question => question.Kind == "openAgents");
        Assert.Equal("'fix' would go back to 'plan', and agents 'a1', made since, are still open", asked.Problem);
        Assert.Equal(["yes", "no", "abort"], asked.Options);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["round.fix"].State);
        Assert.Equal(asked.Id, coordinator.Instances["round.fix"].WaitingQuestion);
        Assert.Equal(FlowInstanceState.Running, coordinator.Instances["round"].State);

        Assert.True(coordinator.TryAnswer(asked.Id, "no", out _));
        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        // The redirect is given up: the run goes on as if the handler named no then, the source's failure counts as
        // handled, and the group ends over its done handler.
        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal("fix", coordinator.Instances["round.check"].HandledBy);
        Assert.Equal("done; 1 failure was handled: check, by fix", end.Summary);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["round.fix"].State);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["round"].State);
    }

    /// <summary>
    /// A handler at its bound after a success asks of the source's ending and leaves it as it ended: done. accept takes
    /// the success as it stands without that handler - the others it fits are raised; fail fails the source with the
    /// question's words, and its own onFailure decides.
    /// </summary>
    [Fact]
    public async Task AVisitBoundAfterASuccess_LeavesTheSourceDone_AcceptGoesOn_FailFailsIt()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: orient
              - name: tell
                type: orient
                on: {step: build, outcome: success}
                maxVisits: 1
                then: build
              - name: note
                type: orient
                on: {step: build, outcome: success}
            """);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new FakeRunner();
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(cancel);

        // build, tell sending the run back, build again - and tell at its bound asks of that ending.
        Assert.Equal(FlowRunStatus.Paused, end.Status);
        var asked = AssertSingle(coordinator.OpenQuestions, question => question.Kind == "visitBound");
        Assert.Equal("build+2", asked.AskedBy(coordinator));
        Assert.Equal("'tell' has answered 'build' once, and 'build' ended done again", asked.Problem);
        var again = coordinator.Instances["build+2"];
        Assert.Equal(FlowInstanceState.Done, again.State);
        Assert.Equal(asked.Id, again.WaitingQuestion);
        Assert.Equal(["build", "tell", "note", "build+2"], runner.Started);

        Assert.True(coordinator.TryAnswer(asked.Id, "accept", out _));
        end = await coordinator.EndsAsync(cancel);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal("done", end.Summary);
        Assert.Equal(FlowInstanceState.Done, again.State);
        Assert.Null(again.WaitingQuestion);
        Assert.DoesNotContain(coordinator.Instances.Values, instance => instance.HandledBy is not null);
        Assert.Equal(["build", "tell", "note", "build+2", "note+2"], runner.Started);

        var failing = TestAdvice.Coordinator(definition, new FakeRunner(), new RunnerFacts(), new JumpingClock());
        _ = await failing.EndsAsync(cancel);
        var bound = AssertSingle(failing.OpenQuestions, question => question.Kind == "visitBound");
        Assert.True(failing.TryAnswer(bound.Id, "fail", out _));

        end = await failing.EndsAsync(cancel);

        var failed = failing.Instances["build+2"];
        Assert.Equal(FlowInstanceState.Failed, failed.State);
        Assert.Equal("visitBound", failed.EndedByQuestion);
        Assert.Equal(HarnessExit.CommandFailed, failed.Exit);
        Assert.Equal(bound.Problem, failed.Error);
        Assert.Equal(FlowRunStatus.Failed, end.Status);
        Assert.Equal(["build+2"], end.Failed);
    }

    /// <summary>
    /// A redirect's new visits are drawn by the schedule as the first were: the target's when is read again - here it
    /// now reads false, so the target is skipped unrun - and what depends on it, directly or through others, waits for
    /// it and runs after it, once.
    /// </summary>
    [Fact]
    public async Task ARedirectsNewVisits_ReadTheirWhenAgain_AndWaitForWhatTheyDependOn()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: gate
                type: orient
                when: '!(fix.skip ?? false)'
              - name: verify
                type: ci-read
                dependsOn: [gate]
              - name: report
                type: orient
                dependsOn: [verify]
                when: verify.ok
              - name: fix
                type: orient
                on: {step: verify, outcome: failure}
                then: gate
            """);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new FakeRunner()
            .On("verify", run => run.Visit == 1
                ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "the read failed", output: Output("""{"ok": false}"""))
                : FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"ok": true}""")))
            .On("fix", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"skip": true}""")));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(cancel);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(["gate", "verify", "fix", "verify+2", "report"], runner.Started);
        var again = coordinator.Instances["gate+2"];
        Assert.Equal(FlowInstanceState.Skipped, again.State);
        Assert.Equal("its when read false", again.SkippedBecause);
    }

    /// <summary>A step drawn again by a redirect reads, in its when, the visit it will be: {visit} is 2 for the second.</summary>
    [Fact]
    public async Task ARedirectedStepsWhen_ReadsTheVisitItWillBe()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: gate
                type: orient
                when: visit == 1
              - name: verify
                type: ci-read
                dependsOn: [gate]
              - name: fix
                type: orient
                on: {step: verify, outcome: failure}
                then: gate
            """);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new FakeRunner().On("verify", run => run.Visit == 1
            ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "the read failed")
            : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(cancel);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(["gate", "verify", "fix", "verify+2"], runner.Started);
        Assert.Equal(FlowInstanceState.Skipped, coordinator.Instances["gate+2"].State);
    }

    /// <summary>While a question of a source's ending is open - its handler at its bound after a success - what depends on the source waits for the answer.</summary>
    [Fact]
    public async Task AQuestionOfASourcesEnding_HoldsWhatDependsOnIt_UntilAnswered()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: orient
              - name: tell
                type: orient
                on: {step: build, outcome: success}
                maxVisits: 1
                then: build
              - name: after
                type: orient
                dependsOn: [build]
            """);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new FakeRunner();
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(cancel);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        var asked = AssertSingle(coordinator.OpenQuestions, question => question.Kind == "visitBound");
        Assert.Equal(["build", "tell", "after", "build+2"], runner.Started);

        Assert.True(coordinator.TryAnswer(asked.Id, "accept", out _));
        end = await coordinator.EndsAsync(cancel);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(["build", "tell", "after", "build+2", "after+2"], runner.Started);
    }

    /// <summary>What a redirect resets waits for the target's new visit: nothing that depends on it starts while it runs.</summary>
    [Fact]
    public async Task ARedirectsDependents_WaitForTheTargetsNewVisitToEnd()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: gate
                type: orient
              - name: verify
                type: ci-read
                dependsOn: [gate]
              - name: fix
                type: orient
                on: {step: verify, outcome: failure}
                then: gate
            """);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new FakeRunner();
        var held = new StepStarts.Gate<FlowStepResult>(runner.Starts, inline: true);
        var heldStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = runner
            .OnAsync("gate", run =>
            {
                if (run.Visit == 1)
                {
                    return Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
                }

                heldStarted.TrySetResult();
                return held.Hand();
            })
            .On("verify", run => run.Visit == 1
                ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "the read failed")
                : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var session = coordinator.RunAsync(cancel);
        await heldStarted.Task.WaitAsync(TestBound.Hang, cancel);
        await coordinator.SettledAsync(cancel);

        // The target's new visit runs; what depends on it has not started beside it.
        Assert.Equal(["gate", "verify", "fix", "gate+2"], runner.Started);

        held.SetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var end = await coordinator.Ends(session);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(["gate", "verify", "fix", "gate+2", "verify+2"], runner.Started);
    }

    /// <summary>
    /// A redirect that leaves a loop's visit while a member of one of its items - or of its iteration - is open leaves that
    /// member's handlers with it: each is drawn skipped in the item it stands in, a member of the visit left, and the new
    /// visit draws its own. Red where the visit a member's group is stands looked up by the loop's name in the scope around
    /// it, which holds it no more as the redirect leaves it: the engine fails there.
    /// </summary>
    /// <param name="loop">How the group loops.</param>
    /// <param name="inside">The scope of its first item or iteration.</param>
    [Theory]
    [InlineData("forEach: plan.items", "[0]")]
    [InlineData("repeat: {until: \"ask.answer == 'go'\", maxIterations: 2}", "#1")]
    public async Task ARedirectThatLeavesALoopsVisit_SkipsTheHandlersOfWhatIsOpenInIt(string loop, string inside)
    {
        var definition = Parse($$"""
            name: flow
            steps:
              - name: plan
                type: orient
              - name: check
                type: ci-read
                dependsOn: [plan]
              - name: fix
                type: orient
                on: {step: check, outcome: failure}
                then: plan
              - name: round
                dependsOn: [plan]
                {{loop}}
                steps:
                  - name: ask
                    type: pause
                    question: go on?
                    options: [go]
                  - name: noted
                    type: orient
                    on: {step: ask, outcome: success}
            """);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new FakeRunner()
            .On("plan", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"items": ["one"]}""")))
            .On("check", run => run.Visit == 1
                ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "the read failed")
                : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(cancel);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        var left = coordinator.Instances[$"round{inside}.noted"];
        Assert.Equal((FlowInstanceState.Skipped, "not raised: 'ask' was skipped"), (left.State, left.SkippedBecause));
        Assert.Same(coordinator.Instances["round"], left.GroupOf);
        var asked = Assert.Single(coordinator.OpenQuestions);
        Assert.Equal($"round+2{inside}.ask", asked.AskedBy(coordinator));

        Assert.True(coordinator.TryAnswer(asked.Id, "go", out _));
        end = await coordinator.EndsAsync(cancel);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(["plan", "check", "fix", "plan+2", "check+2", $"round+2{inside}.noted"], runner.Started);
        Assert.Same(coordinator.Instances["round+2"], coordinator.Instances[$"round+2{inside}.noted"].GroupOf);
    }

    /// <summary>
    /// A question withdrawn from the step that asked it leaves no step waiting on it: the one that waited beside it runs
    /// again, to ask itself where it still lacks the answer - or, sent back by the same redirect, is visited anew.
    /// </summary>
    /// <param name="both">Whether the redirect sends both steps back, or the one that asked alone.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AQuestionWithdrawnFromTheStepThatAskedIt_LeavesTheOneThatWaitedBesideItToGoOn(bool both)
    {
        var definition = Parse($"""
            name: flow
            steps:
              - name: plan
                type: orient
              - name: check
                type: ci-read
                dependsOn: [plan]
              - name: fix
                type: orient
                on: [step: check, outcome: failure]
                then: plan
              - name: first
                type: build
                dependsOn: [plan]
              - name: late
                type: orient
              - name: second
                type: test
                dependsOn: [{(both ? "plan, late" : "late")}]
            """.Replace("[step: check, outcome: failure]", "{step: check, outcome: failure}", StringComparison.Ordinal));
        var cancel = TestContext.Current.CancellationToken;
        var asked = new HashSet<string>(StringComparer.Ordinal);
        FlowCoordinator? run = null;

        FlowStepResult Asks(FlowStepRun step)
            => asked.Add(step.Step.Name)
                ? new FlowStepResult
                {
                    Asked = new FlowQuestion("x", FlowQuestions.BuildOutputs, step.Instance, "which file?", ["choose", "retry", "abort"]),
                    AskedBy = step.Step.Name == "second" ? [run!.Instances["first"].Id] : [],
                    Passed = false,
                    Exit = LegExit.Unwitnessed,
                }
                : FlowStepResult.Ended(passed: true, HarnessExit.Success);

        var runner = new FakeRunner()
            .On("first", Asks)
            .On("second", Asks)
            .OnAsync("late", async _ =>
            {
                // The second begins once the first has asked, so there is a question to wait on.
                await TestWaits.UntilAsync(() => run!.Instances.GetValueOrDefault("first")?.WaitingQuestion is not null, cancel);

                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            })
            .OnAsync("check", async step =>
            {
                await TestWaits.UntilAsync(() => step.Visit != 1 || run!.Instances.GetValueOrDefault("second")?.WaitingQuestion is not null, cancel);

                return step.Visit == 1 ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "the read failed") : FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });
        run = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await run.EndsAsync(cancel);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(("first", "withdrawn"), (Assert.Single(run.Questions).AskedBy(run), run.Questions.Single().State));
        Assert.Equal(["first", "first+2"], runner.Started.Where(step => step.StartsWith("first", StringComparison.Ordinal)));
        Assert.Equal(both ? ["second", "second+2"] : ["second", "second"], runner.Started.Where(step => step.StartsWith("second", StringComparison.Ordinal)));
    }

    /// <summary>
    /// A step that waits on a question another asked lets go of it as a redirect leaves it, and withdraws nothing: the question
    /// stays open and the step that asked it waits on it still, and the new visit, which lacks the same, waits on it again.
    /// </summary>
    [Fact]
    public async Task AStepThatWaitedOnAnothersQuestion_LeavesItOpenForTheOneThatAsked_AsItIsSentBack()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: first
                type: build
              - name: plan
                type: orient
              - name: check
                type: ci-read
                dependsOn: [plan]
              - name: fix
                type: orient
                on: {step: check, outcome: failure}
                then: plan
              - name: late
                type: orient
              - name: second
                type: test
                dependsOn: [plan, late]
            """);
        var cancel = TestContext.Current.CancellationToken;
        FlowCoordinator? run = null;

        FlowStepResult Asks(FlowStepRun step)
            => step.Answers.Count > 0 ? FlowStepResult.Ended(passed: true, HarnessExit.Success) : new FlowStepResult
            {
                Asked = new FlowQuestion("x", FlowQuestions.BuildOutputs, step.Instance, "which file?", ["choose", "retry", "abort"]),
                AskedBy = step.Step.Name == "second" ? [run!.Instances["first"].Id] : [],
                Passed = false,
                Exit = LegExit.Unwitnessed,
            };

        Task WaitsAsync(string step) => TestWaits.UntilAsync(() => run!.Instances.GetValueOrDefault(step)?.WaitingQuestion is not null, cancel, seen: () => $"'{step}' asks nothing");

        var runner = new FakeRunner()
            .On("first", Asks)
            .On("second", Asks)
            .OnAsync("late", async _ =>
            {
                await WaitsAsync("first");
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            })
            .OnAsync("check", async step =>
            {
                if (step.Visit > 1)
                {
                    return FlowStepResult.Ended(passed: true, HarnessExit.Success);
                }

                await WaitsAsync("second");
                return FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "the read failed");
            });
        run = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        Assert.Equal(FlowRunStatus.Paused, (await run.EndsAsync(cancel)).Status);

        var question = Assert.Single(run.Questions);
        Assert.Equal(("first", "open"), (question.AskedBy(run), question.State));
        Assert.Null(run.Instances["second"].WaitingQuestion);
        Assert.Equal([question.Id, question.Id], new[] { "first", "second+2" }.Select(step => run.Instances[step].WaitingQuestion));

        Assert.True(run.TryAnswer(question.Id, "choose", "1", out _));
        Assert.Equal(FlowRunStatus.Done, (await run.EndsAsync(cancel)).Status);
        Assert.Equal([FlowInstanceState.Done, FlowInstanceState.Done], new[] { "first", "second+2" }.Select(step => run.Instances[step].State));
    }

    /// <summary>
    /// A redirect back past a group leaves that group's visit whole: a question a member had open is withdrawn, the
    /// members that never ran are skipped, and nothing of the old visit runs - the new visit is drawn when what it
    /// depends on has run again, its members reading what the new visit of their source wrote.
    /// </summary>
    [Fact]
    public async Task ARedirectIntoAGroup_WithdrawsItsMembersQuestions_AndRunsNothingOfTheOldVisit()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: plan
                type: orient
              - name: check
                type: ci-read
                dependsOn: [plan]
              - name: fix
                type: orient
                on: {step: check, outcome: failure}
                then: plan
              - name: round
                dependsOn: [plan]
                steps:
                  - name: ask
                    type: pause
                    question: go on?
                    options: [go]
                  - name: extra
                    type: orient
                    when: plan.second
                  - name: after-ask
                    type: orient
                    dependsOn: [ask]
            """);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new FakeRunner()
            .On("plan", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output(run.Visit == 1 ? """{"second": false}""" : """{"second": true}""")))
            .On("check", run => run.Visit == 1
                ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "the read failed")
                : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(cancel);

        // The old visit's question was withdrawn and its waiting member skipped; the new visit asks its own and ran
        // the member whose when only the second plan meets.
        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Equal("withdrawn", coordinator.Questions.Single(question => question.AskedBy(coordinator) == "round.ask").State);
        Assert.Equal(FlowInstanceState.Skipped, coordinator.Instances["round.ask"].State);
        Assert.Equal(FlowInstanceState.Skipped, coordinator.Instances["round"].State);
        var asked = Assert.Single(coordinator.OpenQuestions);
        Assert.Equal("round+2.ask", asked.AskedBy(coordinator));
        Assert.Equal(["plan", "check", "fix", "plan+2", "check+2", "round+2.extra"], runner.Started);

        Assert.True(coordinator.TryAnswer(asked.Id, "go", out _));
        end = await coordinator.EndsAsync(cancel);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(["plan", "check", "fix", "plan+2", "check+2", "round+2.extra", "round+2.after-ask"], runner.Started);
        Assert.DoesNotContain(coordinator.Instances.Keys, id => id == "round.after-ask");
    }

    /// <summary>
    /// A redirect reaches every level of a group it resets: a block nested in it, open over a member waiting on a
    /// question, is no step running - the redirect is made at once, the question withdrawn and the nested visit left
    /// whole, never waiting for a person to answer what it withdraws.
    /// </summary>
    [Fact]
    public async Task ARedirectIntoAGroup_ReachesABlockNestedInIt_WithdrawingItsQuestion()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: plan
                type: orient
              - name: check
                type: ci-read
                dependsOn: [plan]
              - name: fix
                type: orient
                on: {step: check, outcome: failure}
                then: plan
              - name: round
                dependsOn: [plan]
                steps:
                  - name: review
                    steps:
                      - name: ask
                        type: pause
                        question: go on?
                        options: [go]
                      - name: after-ask
                        type: orient
                        dependsOn: [ask]
            """);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new FakeRunner()
            .On("check", run => run.Visit == 1
                ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "the read failed")
                : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(cancel);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Equal("withdrawn", coordinator.Questions.Single(question => question.AskedBy(coordinator) == "round.review.ask").State);
        Assert.Equal(FlowInstanceState.Skipped, coordinator.Instances["round.review.ask"].State);
        Assert.Equal(FlowInstanceState.Skipped, coordinator.Instances["round.review"].State);
        Assert.Equal(FlowInstanceState.Skipped, coordinator.Instances["round"].State);
        Assert.Equal("round+2.review.ask", Assert.Single(coordinator.OpenQuestions).AskedBy(coordinator));
        Assert.Equal(["plan", "check", "fix", "plan+2", "check+2"], runner.Started);
    }

    /// <summary>
    /// A redirect decided while what it resets is in flight freezes every level of a group it resets: a member of a block
    /// nested in it, freed meanwhile by its dependency, is not drawn, and nothing of the old visit runs.
    /// </summary>
    [Fact]
    public async Task ARedirectWaiting_FreezesABlockNestedInTheGroupItResets()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: plan
                type: orient
              - name: check
                type: ci-read
                dependsOn: [plan]
              - name: fix
                type: orient
                on: {step: check, outcome: failure}
                then: plan
              - name: round
                dependsOn: [plan]
                steps:
                  - name: slow
                    type: orient
                  - name: review
                    steps:
                      - name: early
                        type: orient
                      - name: late
                        type: orient
                        dependsOn: [early]
            """);
        var cancel = TestContext.Current.CancellationToken;

        // Made without asynchronous continuations: what a gate's completion posts to the session is posted before the
        // completion returns, so the session settles over it.
        var runner = new FakeRunner();
        var slow = new StepStarts.Gate<FlowStepResult>(runner.Starts, inline: true);
        var early = new StepStarts.Gate<FlowStepResult>(runner.Starts, inline: true);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = runner
            .On("check", run => run.Visit == 1
                ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "the read failed")
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .OnAsync("slow", run => run.Spelling == "round.slow" ? slow.Hand() : Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success)))
            .OnAsync("early", run =>
            {
                if (run.Spelling != "round.review.early")
                {
                    return Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
                }

                started.TrySetResult();
                return early.Hand();
            });
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var session = coordinator.RunAsync(cancel);
        await started.Task.WaitAsync(TestBound.Hang, cancel);

        // The check's failure, then its handler's end: the redirect is decided, and waits for slow and early.
        await coordinator.SettledAsync(cancel);
        await coordinator.SettledAsync(cancel);
        Assert.Contains("fix", runner.Started);

        early.SetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
        await coordinator.SettledAsync(cancel);

        Assert.DoesNotContain("round.review.late", runner.Started);

        slow.SetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var end = await coordinator.Ends(session);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.DoesNotContain("round.review.late", runner.Started);
        Assert.Contains("round+2.review.late", runner.Started);
    }

    /// <summary>
    /// A handler a redirect leaves before it ended took nothing: the failure it was raised for is not counted handled by
    /// it - the summary names only the failures a handler that ran took - and the source's record says the handler was
    /// left, so no resume settles the ending by it either.
    /// </summary>
    [Fact]
    public async Task AHandlerARedirectLeaves_SettlesNothing_ItsSourceNotCountedHandled()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: plan
                type: orient
              - name: verify
                type: ci-read
                dependsOn: [plan]
              - name: fix
                type: orient
                on: {step: verify, outcome: failure}
                then: plan
              - name: round
                dependsOn: [plan]
                steps:
                  - name: check
                    type: orient
                  - name: mend
                    type: pause
                    on: {step: check, outcome: failure}
                    question: mend it?
                    options: [go, stop]
            """);
        var cancel = TestContext.Current.CancellationToken;

        // Made without asynchronous continuations, so the session settles over what its completion posts.
        var runner = new FakeRunner();
        var verify = new StepStarts.Gate<FlowStepResult>(runner.Starts, inline: true);
        var verifying = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = runner
            .On("check", run => run.Spelling == "round.check"
                ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "the check failed")
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .OnAsync("verify", run =>
            {
                if (run.Visit != 1)
                {
                    return Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
                }

                verifying.TrySetResult();
                return verify.Hand();
            });
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        using var records = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: records);

        var session = coordinator.RunAsync(cancel);
        await verifying.Task.WaitAsync(TestBound.Hang, cancel);
        await coordinator.SettledAsync(cancel);
        await coordinator.SettledAsync(cancel);

        // The check failed and its handler asks; then verify fails, and fix sends the run back past the group.
        Assert.Equal("round.mend", Assert.Single(coordinator.OpenQuestions).AskedBy(coordinator));
        verify.SetResult(FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "the read failed"));

        var end = await coordinator.Ends(session);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal("done; 1 failure was handled: verify, by fix", end.Summary);
        Assert.Equal(FlowInstanceState.Skipped, coordinator.Instances["round.mend"].State);
        Assert.Null(coordinator.Instances["round.check"].HandledBy);
        Assert.Equal([new FlowHandlerState("mend", "left")], harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "round.check").Handlers);
    }

    /// <summary>
    /// An ending a redirect abandoned - it left one of its handlers before that one ended - is never rebuilt by a resume,
    /// whatever its other handlers did: here a sibling handler ran done, with a then, before the redirect; the resume, from
    /// the records alone, settles nothing by either, counts the source handled by neither and decides no redirect over
    /// the visit the run left.
    /// </summary>
    [Fact]
    public async Task AnEndingARedirectAbandoned_IsNeverRebuiltByAResume_ThoughASiblingHandlerRanDone()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: plan
                type: orient
              - name: verify
                type: ci-read
                dependsOn: [plan]
              - name: fix
                type: orient
                on: {step: verify, outcome: failure}
                then: plan
              - name: round
                dependsOn: [plan]
                steps:
                  - name: check
                    type: orient
                  - name: mend
                    type: pause
                    on: {step: check, outcome: failure}
                    question: mend it?
                    options: [go, stop]
                  - name: log
                    type: orient
                    on: {step: check, outcome: failure}
                    then: check
              - name: ship
                type: pause
                dependsOn: [round]
                question: ship it?
                options: [ship, hold]
            """);
        var cancel = TestContext.Current.CancellationToken;

        // Made without asynchronous continuations, so the session settles over what its completion posts.
        var runner = new FakeRunner();
        var verify = new StepStarts.Gate<FlowStepResult>(runner.Starts, inline: true);
        var verifying = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = runner
            .On("check", run => run.Spelling == "round.check"
                ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "the check failed")
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .OnAsync("verify", run =>
            {
                if (run.Visit != 1)
                {
                    return Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
                }

                verifying.TrySetResult();
                return verify.Hand();
            });
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var clock = new JumpingClock();

        using (var records = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: records);
            var session = coordinator.RunAsync(cancel);
            await verifying.Task.WaitAsync(TestBound.Hang, cancel);
            await coordinator.SettledAsync(cancel);
            await coordinator.SettledAsync(cancel);

            // The check failed: log ran done, and mend asks; then verify fails, and fix sends the run back past the
            // group, leaving mend before it ended.
            Assert.Equal(FlowInstanceState.Done, coordinator.Instances["round.log"].State);
            Assert.Equal("round.mend", Assert.Single(coordinator.OpenQuestions).AskedBy(coordinator));
            verify.SetResult(FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "the read failed"));

            var paused = await coordinator.Ends(session);

            Assert.Equal(FlowRunStatus.Paused, paused.Status);
            Assert.Equal("ship", Assert.Single(coordinator.OpenQuestions).AskedBy(coordinator));
        }

        Assert.Equal(
            [new FlowHandlerState("log", "raised"), new FlowHandlerState("mend", "left")],
            harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "round.check").Handlers!.OrderBy(handler => handler.Handler, StringComparer.Ordinal));

        var taken = new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!);

        using (var again = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var resumed = TestAdvice.Coordinator(definition, new FakeRunner(), new RunnerFacts(), clock, records: again, resume: taken);

            resumed.Takes(Assert.Single(resumed.OpenQuestions).Id, "ship");

            var done = await resumed.EndsAsync(cancel);

            Assert.Equal(FlowRunStatus.Done, done.Status);
            Assert.Equal("done; 1 failure was handled: verify, by fix", done.Summary);
            Assert.Null(resumed.Instances["round.check"].HandledBy);
            Assert.Equal(
                [new FlowHandlerState("log", "raised"), new FlowHandlerState("mend", "left")],
                harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "round.check").Handlers!.OrderBy(handler => handler.Handler, StringComparer.Ordinal));
        }

        // The one redirect the run decided is fix's: none was decided at the resume over the visit the run left.
        Assert.Equal(
            ["the run is sent to 'plan' by 'fix'"],
            SpeltRun.ReadEvents(layout).Events.Select(read => read.Detail).Where(detail => detail?.StartsWith("the run is sent to ", StringComparison.Ordinal) == true));
    }

    /// <summary>
    /// A redirect decided while another waits is kept, never dropped: redirects are made in the order they were decided,
    /// each once nothing it resets is running - here two items of a forEach each send the run back within their own
    /// item, and both go back.
    /// </summary>
    [Fact]
    public async Task ASecondRedirectWhileOneWaits_IsQueued_AndMadeInTurn()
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
                  - name: build
                    type: orient
                  - name: slow
                    type: orient
                    dependsOn: [build]
                  - name: tell
                    type: orient
                    on: {step: build, outcome: success}
                    when: source.n == 1
                    then: build
            """);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new FakeRunner();
        var held = new StepStarts.Gate<FlowStepResult>(runner.Starts, inline: true);
        var heldStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = runner
            .On("plan", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"list": ["a", "b"]}""")))
            .On("build", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output($$"""{"n": {{run.Visit}}}""")))
            .OnAsync("slow", run =>
            {
                if (run.Spelling != "items[0].slow")
                {
                    return Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
                }

                heldStarted.TrySetResult();
                return held.Hand();
            });
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var session = coordinator.RunAsync(cancel);
        await heldStarted.Task.WaitAsync(TestBound.Hang, cancel);
        await coordinator.SettledAsync(cancel);

        // The first item's redirect waits for its slow step; the second's, decided meanwhile, waits its turn.
        Assert.DoesNotContain("items[0].build+2", runner.Started);
        Assert.DoesNotContain("items[1].build+2", runner.Started);

        held.SetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var end = await coordinator.Ends(session);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Contains("items[0].build+2", runner.Started);
        Assert.Contains("items[1].build+2", runner.Started);
        Assert.Contains("items[1].slow+2", runner.Started);
    }

    /// <summary>A handler's bound counts the visits it was raised for, never the place-holder a pass-by leaves: a handler never raised is raised, not asked about.</summary>
    [Fact]
    public async Task TheVisitBound_CountsTheVisitsRaised_NotAHandlerPassedBy()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: check
                type: orient
              - name: again
                type: orient
                on: {step: check, outcome: success}
                maxVisits: 1
                then: check
              - name: fix
                type: orient
                on: {step: check, outcome: failure}
                maxVisits: 1
            """);
        var cancel = TestContext.Current.CancellationToken;

        // The first visit passes - fix is passed by - and the second fails, which fix has never answered.
        var runner = new FakeRunner().On("check", run => run.Visit == 1
            ? FlowStepResult.Ended(passed: true, HarnessExit.Success)
            : FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)"));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(cancel);

        Assert.Empty(coordinator.OpenQuestions);
        Assert.Equal(["check", "again", "check+2", "fix+2"], runner.Started);
        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal("done; 1 failure was handled: check, by fix", end.Summary);
    }

    /// <summary>
    /// A handler's bound is read without a walk of its visits, which a <c>forEach</c>'s items share by its place: a run of
    /// as many items as the size, each item's build failing and raising the item's own handler, takes work linear in its
    /// items - counted by the steps the run takes at 10, 20 and 30 items, never by a clock: an item's id and its name carry
    /// its index, one digit for the first ten and two for the next ninety, so from 10 to 30 they grow as the count does - and
    /// each item's handler is raised once, by its own item's build, within its own bound. Red where each ending counts its
    /// handler's raised visits by going over every visit of the handler's place, every item's (FlowCoordinator.RaisedVisits,
    /// FlowRunKept.RaisedIn).
    /// </summary>
    [Fact]
    public async Task AHandlersBoundAcrossAForEach_IsReadInWorkLinearInTheItems()
    {
        const int Size = 10;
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
                  - name: build
                    type: orient
                  - name: fix
                    type: orient
                    on: {step: build, outcome: failure}
                    maxVisits: 1
            """);

        foreach (var size in new[] { Size, 2 * Size, 3 * Size })
        {
            var ats = Enumerable.Range(0, size).Select(at => at.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToList();
            var runner = new FakeRunner()
                .On("plan", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output($$"""{"list": [{{string.Join(", ", ats.Select(at => $"\"i{at}\""))}}]}""")))
                .On("build", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "it did not build"));
            using var counting = new SessionSteps(runner, TestContext.Current.CancellationToken);
            var coordinator = TestAdvice.Coordinator(definition, counting, new RunnerFacts(), new JumpingClock());

            counted[size] = await DssHarness.Core.Work.CountedAsync(async () =>
            {
                var end = await counting.EndedAsync(coordinator, ["plan", .. ats.Select(at => $"items[{at}].build"), .. ats.Select(at => $"items[{at}].fix")]);
                Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
            }, operations: true);

            Assert.All(ats, at => Assert.Equal(
                (FlowInstanceState.Done, $"items[{at}].build"),
                (coordinator.Instances[$"items[{at}].fix"].State, coordinator.Instances[$"items[{at}].fix"].RaisedBy?.Spelling)));
        }

        _ = LinearWork.Grows(size => counted[size], Size, "a run of as many items as the size, each raising its own handler");
    }

    /// <summary>
    /// The most visits the recovery's maxVisits may give, and what it gives where the file names none, has one owner,
    /// <see cref="FlowRecover.MostVisits"/>: no file of the engine spells the number itself, so the range the definition's
    /// check holds the key to and the default the engine counts by cannot drift apart.
    /// </summary>
    [Fact]
    public void TheRecoverVisitBound_HasOneOwner()
    {
        var engine = Path.Combine(Prose.RepositoryRoot(), "src", "DssHarness.Core", "Orchestration");
        var spelt = FlowRecover.MostVisits.ToString(System.Globalization.CultureInfo.InvariantCulture);

        static bool Spells(string line, string number)
        {
            for (var at = line.IndexOf(number, StringComparison.Ordinal); at >= 0; at = line.IndexOf(number, at + 1, StringComparison.Ordinal))
            {
                var before = at == 0 ? ' ' : line[at - 1];
                var after = at + number.Length >= line.Length ? ' ' : line[at + number.Length];

                if (!char.IsLetterOrDigit(before) && before is not '_' and not '.' && !char.IsLetterOrDigit(after) && after is not '_' and not '.')
                {
                    return true;
                }
            }

            return false;
        }

        var spelling = Directory.EnumerateFiles(engine, "*.cs", SearchOption.AllDirectories)
            .SelectMany(file => File.ReadAllLines(file).Where(line => Spells(line, spelt)).Select(line => (Path.GetFileName(file), line.Trim())))
            .ToList();

        Assert.Equal([("WorkflowModels.cs", $"public const int MostVisits = {spelt};")], spelling);
    }

    /// <summary>
    /// The help, the README and the architecture say that a loop is held to its own bound, and that those bounds,
    /// amend.maxAddedIterations - the iterations and rounds plan updates add - and maxInstances are the only ones on a
    /// step's visits - one that is no loop refused only where it would pass that cap -
    /// that the recovery's maxVisits is counted for each step's failures and each issue on its
    /// own, and holds a line of fixes each brought about by the one before it too, and that a handler whose then sends the run back over its group is counted where its loop goes round.
    /// </summary>
    [Fact]
    public void TheHelpTheReadmeAndTheArchitecture_SayTheLoopsBoundsAndTheCapAreTheOnlyBounds()
    {
        var workflows = Prose.Words(DssHarness.Core.Help.HelpTopics.Render("workflows"));
        var readme = Prose.Document("README.md");
        var architecture = Prose.Document("docs", "architecture.md");

        Assert.Contains(
            "how often this handler may be raised in the scope its loop goes round in - its own, or, where its then sends the run back over a group around it, the scope that then goes back to - from 1 to 20; absent, 3; past it the run asks",
            workflows,
            StringComparison.Ordinal);
        Assert.Contains(
            $"how often the recovery may take one thing - the failures of one step in one scope, or one issue sent to fix - from 1 to {FlowRecover.MostVisits}; absent, {FlowRecover.MostVisits}; past it the run asks (recoveryBound), with the advisor's recommended fix. It bounds that loop alone: the recovery takes any number of steps' failures and issues, each counted on its own. The same number is the most fixes that may stand one behind the other, each brought about by the one before it, whatever each was for: a failure or an issue met behind that many is asked about too, and neither a round nor a plan update begins the count again",
            workflows,
            StringComparison.Ordinal);
        Assert.Contains(
            "a failure or an issue met where `maxVisits` fixes stand one behind the other, whatever each of them was for, is asked about in the same way, the question naming what was fixed before it, in order. `more`, or `fix`, gives one fix, and what is met behind that is asked about again; a configured `more` is counted along that line, never anew for each issue.",
            readme,
            StringComparison.Ordinal);
        Assert.Contains(
            "any number of issues, each counted on its own, and the same `maxVisits` is the most that may stand one behind the other.",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "A loop stops at its own bound - a repeat's, a handler's `maxVisits`, the recovery's - and those bounds, `amend.maxAddedIterations` (the iterations and rounds plan updates add over the run, but for one a person's own answer to a `disagreement` opens) and `maxInstances` are the only ones: a step visited again for what is no loop, a triage for each issue reported among them, is refused only where it would pass that cap, never for how often.",
            readme,
            StringComparison.Ordinal);
        Assert.Contains(
            "The loops' own bounds, `amend.maxAddedIterations` - the iterations and rounds plan updates add over the run, but for one a person's own answer to a `disagreement` opens (`FlowAmend.AddedIterationsAllowed`) - and `maxInstances` are the only bounds on the visits of a step: a step visited again for what is not a loop - a triage for each issue reported, a pause's changed answer, the always steps once per session, the planning step for each plan update - is refused only where it would pass that cap, never for how often, and each loop stops at the bound it declares - a repeat's, a handler's `maxVisits`, the recovery's - or where a person answers its question.",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "save where its `then` sends the run back over a group around it, which each turn makes anew, holding the handler again; there they are counted, and its `more` answers granted, in the scope that `then` goes back to, so that loop too ends at the handler's own bound.",
            architecture,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The help and the README say what maxInstances does to a step or a handler whose when cannot be read - recorded
    /// failed for that and counted, never refused, its when read before the cap is asked, and a new attempt of one made past
    /// the cap refused again while the run holds more than the cap allows - and the Orchestrators help says what the most
    /// left counts of a bound answered fix and of what a plan update draws again: a check, and the round one adds with
    /// what a group around it that had ended raises as it ends anew.
    /// </summary>
    [Fact]
    public void TheHelpAndTheReadme_SayWhatTheCapDoesToAWhenUnread_AndWhatTheMostLeftCountsOfWhatAnUpdateDrawsAgain()
    {
        Assert.Contains(
            $"A step or a handler whose when cannot be read is recorded failed for that ({HarnessExit.ConfigInvalid}) and counts, and is never refused: its when is read before the cap is asked, and it fails for its when alone - where its making passed the cap, a new attempt of it, a retry or a resume, is refused again while the run holds more than the cap allows.",
            Prose.Words(DssHarness.Core.Help.HelpTopics.Render("workflows")),
            StringComparison.Ordinal);
        Assert.Contains(
            $"A step or a handler whose `when` cannot be read is recorded failed for that ({HarnessExit.ConfigInvalid}) and counts, and is never refused: its `when` is read before the cap is asked, and it fails for its `when` alone - where its making passed the cap, a new attempt of it, a retry or a resume, is refused again while the run holds more than the cap allows.",
            Prose.Document("README.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            "each bound widened by every more it was answered, and every fix at a bound, every more the workflow's own answers will still give it with no person asked - named, with what writes them - and every iteration a plan update added, each piece of a plan update not carried out, a check a plan update draws again with what depends on it and what its new ending raises, and the round one adds to a work-item group with no repeat around it, as the check that opens it or the group drawn again - with what depends on it, what its new endings raise and, where a group around it had ended, all that group's new ending raises; what no numeric bound holds",
            Prose.Words(DssHarness.Core.Help.HelpTopics.Render("orchestrators")),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A loop is held to its own bound, and to maxInstances as every making is, which this run never nears: a handler at
    /// its maxVisits asks, and each more a person gives
    /// is one more turn of it - past a hundred visits of the step it sends the run back to, none of them refused - until
    /// the answer that ends it, after which the step's own onFailure decides.
    /// </summary>
    [Fact]
    public async Task AHandlersLoop_GoesOnForEveryMoreAPersonGives_PastAHundredVisits()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: orient
                onFailure: stop
              - name: fix
                type: orient
                on: {step: build, outcome: failure, codes: [20]}
                then: build
                maxVisits: 1
            """);
        var runner = new FakeRunner()
            .On("build", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)"))
            .On("fix", FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());
        const int more = 120;

        // The run asks at the handler's bound once for each of the target's failures past it, and each more grants one
        // more visit of fix, and so one more of build.
        for (var given = 0; given <= more; given++)
        {
            var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

            Assert.Equal(FlowRunStatus.Paused, end.Status);
            var asked = AssertSingle(coordinator.OpenQuestions, question => question.Kind == "visitBound");
            Assert.Equal($"'fix' has answered 'build' {DssHarness.Core.Output.ReportText.Times(given + 1)}, and 'build' failed again (20)", asked.Problem);

            if (!coordinator.TryAnswer(asked.Id, given < more ? "more" : "fail", out _))
            {
                Assert.Fail("the bound's answer was refused");
            }
        }

        var ended = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        // The first visit of build and one for each visit of fix: the one its bound gave, and one for each more.
        var builds = coordinator.Instances.Values.Where(instance => instance.Step.Name == "build").ToList();
        Assert.Equal(more + 2, builds.Count);
        Assert.Equal(more + 1, coordinator.Instances.Values.Count(instance => instance.Step.Name == "fix"));
        Assert.All(builds, build => Assert.Equal("leg 'windows' ended Red (20)", build.Error));
        Assert.Equal(FlowRunStatus.Failed, ended.Status);
    }

    /// <summary>
    /// A handler whose then sends the run back over the group it is in - each turn a new visit of that group, the
    /// handler in it again with none of its visits there - is held to its own maxVisits all the same: its visits are
    /// counted in the scope its loop goes round in, and at its bound the run asks, as at any handler's.
    /// </summary>
    [Fact]
    public async Task AHandlerWhoseThenSendsTheRunBackOverItsGroup_StopsAtItsOwnBound()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: prepare
                type: orient
              - name: stage
                dependsOn: [prepare]
                steps:
                  - name: test
                    type: orient
                    onFailure: stop
                  - name: fix
                    type: orient
                    on: {step: test, outcome: failure, codes: [20]}
                    then: prepare
                    maxVisits: 2
            """);
        // test fails at every visit the bound lets the loop make, and passes past them: a loop its bound did not stop
        // ends there, done, rather than going round for ever.
        var runner = new FakeRunner()
            .On("test", (int asked) => asked <= 10
                ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)")
                : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());
        var cancel = TestContext.Current.CancellationToken;

        var end = await coordinator.EndsAsync(cancel);

        // Two turns, each a new visit of prepare and of stage; test's third failure meets fix at its bound.
        Assert.Equal(["prepare", "stage.test", "stage.fix", "prepare+2", "stage+2.test", "stage+2.fix", "prepare+3", "stage+3.test"], runner.Started);
        Assert.Equal(FlowRunStatus.Paused, end.Status);
        var asked = AssertSingle(coordinator.OpenQuestions, question => question.Kind == "visitBound");
        Assert.Equal("'fix' has answered 'test' twice, and 'test' failed again (20)", asked.Problem);
        Assert.Equal("stage+3.test", asked.AskedBy(coordinator));

        // A more is one more turn of the same loop, counted where it goes round: one more visit of fix, then the question again.
        Assert.True(coordinator.TryAnswer(asked.Id, "more", out _));
        var again = await coordinator.EndsAsync(cancel);

        Assert.Equal(["prepare", "stage.test", "stage.fix", "prepare+2", "stage+2.test", "stage+2.fix", "prepare+3", "stage+3.test", "stage+3.fix", "prepare+4", "stage+4.test"], runner.Started);
        Assert.Equal(FlowRunStatus.Paused, again.Status);
        Assert.Equal("'fix' has answered 'test' 3 times, and 'test' failed again (20)", AssertSingle(coordinator.OpenQuestions, question => question.Kind == "visitBound").Problem);
    }

    /// <summary>A leftover that cannot be read fails its repeat as an unreadable until does: what a loop left is never dropped unsaid.</summary>
    [Fact]
    public async Task AnUnreadableLeftover_FailsItsRepeat_AsAnUnreadableUntilDoes()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: loop
                onFailure: continue
                repeat:
                  until: review.passed
                  rounds: 1
                  blocking: review.blocking
                  leftover: nowhere.left
                steps:
                  - name: review
                    type: orient
            """);
        var runner = new FakeRunner().On("review", FlowStepResult.Ended(
            passed: true,
            HarnessExit.Success,
            output: Output("""{"passed": false, "blocking": false}""")));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        _ = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        var loop = coordinator.Instances["loop"];
        Assert.Equal(FlowInstanceState.Failed, loop.State);
        Assert.Equal(HarnessExit.ConfigInvalid, loop.Exit);
        Assert.StartsWith("expression 'repeat.leftover' of 'loop#1': ", loop.Error, StringComparison.Ordinal);
        Assert.Null(loop.Leftover);
    }

    /// <summary>
    /// A blocking that cannot be read fails its repeat as an unreadable until does, by the one spelling of its key, whether the
    /// repeat decides once its iteration has ended or at a step of its own: it is never taken for one that is false, which would
    /// end the loop with nothing asked. Red where it is, or where the key is said without its repeat.
    /// </summary>
    /// <param name="decidesAt">The step the repeat decides at; null for one that decides once its iteration has ended.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("review")]
    public async Task AnUnreadableBlocking_FailsItsRepeat_AsAnUnreadableUntilDoes(string? decidesAt)
    {
        var definition = Parse($$"""
            name: flow
            steps:
              - name: loop
                onFailure: continue
                repeat:
                  until: review.passed
                  rounds: 1
                  blocking: review.absent{{(decidesAt is null ? "" : $"\n      decideAfter: {decidesAt}")}}
                steps:
                  - name: review
                    type: orient
            """);
        var runner = new FakeRunner().On("review", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"passed": false}""")));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        _ = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        var loop = coordinator.Instances["loop"];
        Assert.Equal((FlowInstanceState.Failed, (int?)HarnessExit.ConfigInvalid), (loop.State, loop.Exit));
        Assert.Equal("expression 'repeat.blocking' of 'loop#1': 'review.absent' reads nothing", loop.Error);
        Assert.Empty(coordinator.OpenQuestions);
        Assert.Equal(["loop#1.review"], runner.Started);
    }

    /// <summary>
    /// A repeat bound by rounds runs its first rounds on until alone; past them, a false blocking ends it with no question and its leftover said:
    /// to a person each loop by its name, a list it left in plain words. Red where a question is filled with the text a prompt is given, whose lists are JSON.
    /// </summary>
    /// <param name="left">What the loop leaves, as its step's output holds it.</param>
    /// <param name="said">What the question says of it.</param>
    [Theory]
    [InlineData("\"one function and one test\"", "loop: one function and one test")]
    [InlineData("[\"a.cs\",\"b.cs\"]", "loop: a.cs; b.cs")]
    [InlineData("[{\"file\":\"a.cs\",\"rows\":[1,2]}]", "loop: (file: a.cs, rows: (1; 2))")]
    public async Task ARoundsRepeatEndsWhereBlockingReadsFalse_WithItsLeftoverSaid(string left, string said)
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: loop
                repeat:
                  until: review.passed
                  rounds: 2
                  blocking: review.blocking
                  leftover: review.left
                steps:
                  - name: review
                    type: orient
              - name: after
                type: orient
                dependsOn: [loop]
              - name: tell
                type: pause
                dependsOn: [after]
                question: 'what is left: {run.leftover}'
                options: [ok]
            """);
        var runner = new FakeRunner().On("review", FlowStepResult.Ended(
            passed: true,
            HarnessExit.Success,
            output: Output($$"""{"passed": false, "blocking": false, "left": {{left}}}""")));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        // Two rounds ran on until alone; past them blocking read false, so the loop ended with no question.
        Assert.Equal(2, coordinator.Instances["loop"].Children.Count);
        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["loop"].State);
        Assert.Equal(left, coordinator.Instances["loop"].Leftover?.ToJsonString());

        // The run's leftover is what its loops left, as a question says it.
        var asked = AssertSingle(coordinator.OpenQuestions, question => question.Kind == "pause");
        Assert.Equal($"what is left:\n{said}", asked.Problem);
    }

    /// <summary>Past the rounds a true blocking runs on, and at the blockers' bound the run asks the loop's question.</summary>
    [Fact]
    public async Task PastTheRoundsATrueBlockingRunsOn_UntilTheBlockersBoundAsks()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: loop
                repeat:
                  until: review.passed
                  rounds: 2
                  blocking: review.blocking
                  blockersLimitRounds: 1
                steps:
                  - name: review
                    type: orient
            """);
        var runner = new FakeRunner().On("review", FlowStepResult.Ended(
            passed: true,
            HarnessExit.Success,
            output: Output("""{"passed": false, "blocking": true}""")));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        // Two rounds and one further iteration while blocking held: the fourth is past the bound, and the run asks.
        Assert.Equal(FlowRunStatus.Paused, end.Status);
        var asked = AssertSingle(coordinator.OpenQuestions, question => question.Kind == "loopBound");
        Assert.Equal("'loop' has run 3 iterations and its until still reads false; 2 rounds and 1 more while blocking holds (rounds, blockersLimitRounds)", asked.Problem);

        Assert.True(coordinator.TryAnswer(asked.Id, "accept", out _));
        var settled = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Done, settled.Status);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["loop"].State);
    }

    /// <summary>
    /// A handler that is a group, answered retry within the session, is raised again for the ending it answers - a new
    /// visit naming the same source, for the schedule never draws a handler - and the ending waits on that visit in the
    /// place of the one it replaced: what depends on the source starts once the new visit has ended, never while the
    /// failed one waits on its question, and never left waiting for ever once the failed one stands settled by the answer.
    /// </summary>
    [Fact]
    public async Task AGroupHandlerAnsweredRetry_IsRaisedAgainForItsEnding_WhichWaitsOnTheNewVisit()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: orient
              - name: fix
                on: {step: build, outcome: failure}
                onFailure: pause
                steps:
                  - name: attempt
                    type: orient
              - name: other
                type: orient
              - name: after
                type: orient
                dependsOn: [build]
            """);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new FakeRunner();
        var other = new StepStarts.Gate(runner.Starts);
        FlowCoordinator? coordinator = null;
        FlowInstanceState? fixAgainAtAfter = null;
        _ = runner
            .On("build", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)"))
            .On("attempt", (int asked) => asked == 1
                ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "its own work ended failed")
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .OnAsync("other", async _ =>
            {
                await other.Hand();
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            })
            .On("after", (FlowStepRun _) =>
            {
                fixAgainAtAfter = coordinator!.Instances.TryGetValue("fix+2", out var again) ? again.State : null;
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });
        var advisor = new Asked(runner.Starts);
        coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), advisor: advisor);

        // The session goes on while other runs: the answer is taken within it, where no session's start reads the ending
        // again.
        var session = coordinator.RunAsync(cancel);
        await advisor.Seen;
        var asked = Assert.Single(coordinator.OpenQuestions);
        Assert.Equal("fix", asked.AskedBy(coordinator));
        Assert.Null(coordinator.Instances["build"].HandledBy);
        Assert.DoesNotContain("after", runner.Started);

        Assert.Equal(FlowHandedOver.Taken, (await coordinator.Weighed(coordinator.OfferAnswerAsync(asked.Id, "retry"))).How);
        other.SetResult();
        var end = await coordinator.Ends(session);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal("done; 1 failure was handled: build, by fix", end.Summary);
        Assert.Equal(["fix.attempt", "fix+2.attempt", "after"], runner.Started.Where(started => started is not "build" and not "other"));
        Assert.Equal(FlowInstanceState.Done, fixAgainAtAfter);
        var fixAgain = coordinator.Instances["fix+2"];
        Assert.Equal((FlowInstanceState.Done, 2), (fixAgain.State, fixAgain.Visit));
        Assert.Same(coordinator.Instances["build"], fixAgain.RaisedBy);
        Assert.Equal(FlowInstanceState.Failed, coordinator.Instances["fix"].State);
        Assert.Equal("fix", coordinator.Instances["build"].HandledBy);
    }

    /// <summary>
    /// A handler that ended failed has not ended for the ending it answers until its failure is decided: its policy
    /// asking a person holds what depends on the source, and retry runs the handler again, the ending settled by that
    /// run's end - never settled at the failed end, before the person was heard.
    /// </summary>
    [Fact]
    public async Task AHandlerThatFailedAndAsks_HoldsWhatDependsOnItsSource_UntilItsRetryHasEnded()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: orient
              - name: fix
                type: orient
                on: {step: build, outcome: failure}
                onFailure: pause
              - name: after
                type: orient
                dependsOn: [build]
            """);
        var runner = new FakeRunner()
            .On("build", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)"))
            .On("fix", (int asked) => asked == 1
                ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "its own work ended failed")
                : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());
        var cancel = TestContext.Current.CancellationToken;

        var paused = await coordinator.EndsAsync(cancel);

        Assert.Equal(FlowRunStatus.Paused, paused.Status);
        Assert.Equal(["build", "fix"], runner.Started);
        Assert.Null(coordinator.Instances["build"].HandledBy);
        var asked = Assert.Single(coordinator.OpenQuestions);
        Assert.Equal(("fix", "failure"), (asked.AskedBy(coordinator), asked.Kind));

        Assert.True(coordinator.TryAnswer(asked.Id, "retry", out _));
        var end = await coordinator.EndsAsync(cancel);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal("done; 1 failure was handled: build, by fix", end.Summary);
        Assert.Equal(["build", "fix", "fix", "after"], runner.Started);
        Assert.Equal((FlowInstanceState.Done, 2), (coordinator.Instances["fix"].State, coordinator.Instances["fix"].Attempt));
    }

    /// <summary>
    /// A handler whose failure its own handler takes ends for the ending it answers once that handler has ended and its
    /// own ending is settled - the settling is the end, through the one owner of an ending's settling: what depends on the
    /// first source starts then, never beside the second handler's run, and never left waiting for ever.
    /// </summary>
    [Fact]
    public async Task AHandlerWhoseFailureItsOwnHandlerTakes_EndsForItsSourceOnceThatSettles()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: orient
              - name: fix
                type: orient
                on: {step: build, outcome: failure}
              - name: mend
                type: orient
                on: {step: fix, outcome: failure}
              - name: after
                type: orient
                dependsOn: [build]
            """);
        FlowCoordinator? coordinator = null;
        FlowInstanceState? mendAtAfter = null;
        var runner = new FakeRunner()
            .On("build", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)"))
            .On("fix", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "its own work ended failed"))
            .On("after", (FlowStepRun _) =>
            {
                mendAtAfter = coordinator!.Instances["mend"].State;
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });
        coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());
        var cancel = TestContext.Current.CancellationToken;

        var end = await coordinator.EndsAsync(cancel);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(["build", "fix", "mend", "after"], runner.Started);
        Assert.Equal(FlowInstanceState.Done, mendAtAfter);
        Assert.Equal(("fix", "mend"), (coordinator.Instances["build"].HandledBy, coordinator.Instances["fix"].HandledBy));
        Assert.Equal("done; 2 failures were handled: build, by fix, fix, by mend", end.Summary);
    }

    /// <summary>
    /// A handler that ended done and has a handler of its own sends the run back only once that one has ended, or was taken as it
    /// stands at its bound: the step runs again on what both left. Red where a handler's own end alone sends the run back.
    /// </summary>
    /// <param name="atItsBound">Whether the handler's handler has met its bound, and a person takes the ending without it.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AHandlersThen_SendsTheRunBack_OnlyOnceItsOwnHandlersHaveEnded(bool atItsBound)
    {
        var definition = Parse($$"""
            name: flow
            steps:
              - name: build
                type: orient
              - name: fix
                type: orient
                on: {step: build, outcome: failure}
                then: build
                maxVisits: 5
              - name: take-in
                type: orient
                on: {step: fix, outcome: success}
                maxVisits: {{(atItsBound ? 1 : 5)}}
            """);
        FlowCoordinator? coordinator = null;
        var builds = 0;
        List<string> standing = [];
        var runner = new FakeRunner()
            .On("build", (FlowStepRun _) =>
            {
                standing.AddRange(coordinator!.Instances.Values.Where(each => each.Step.Name == "take-in" && !FlowInstance.HasEnded(each.State)).Select(each => each.Spelling));
                return ++builds < 3
                    ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)")
                    : FlowStepResult.Ended(passed: true, HarnessExit.Success);
            })
            .On("fix", FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("take-in", FlowStepResult.Ended(passed: true, HarnessExit.Success));
        coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        if (atItsBound)
        {
            Assert.Equal(FlowRunStatus.Paused, end.Status);
            Assert.Equal(["build", "fix", "take-in", "build+2", "fix+2"], runner.Started);
            Assert.True(coordinator.TryAnswer(AssertSingle(coordinator.OpenQuestions, question => question.Kind == "visitBound").Id, "accept", out _));
            end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);
        }

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Empty(standing);
        Assert.Equal(atItsBound ? ["build", "fix", "take-in", "build+2", "fix+2", "build+3"] : ["build", "fix", "take-in", "build+2", "fix+2", "take-in+2", "build+3"], runner.Started);
    }

    /// <summary>
    /// Two handlers, one raised by the other's end, that both send the run back to the step whose failure raised the first never wait for
    /// each other: that step runs again, and the loop ends at the bound it had, a person asked.
    /// </summary>
    [Fact]
    public async Task HandlersThatBothSendTheRunBackToTheirFirstSource_NeverWaitForEachOther_AndEndAtTheirBound()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: orient
              - name: fix
                type: orient
                on: {step: build, outcome: failure}
                then: build
                maxVisits: 2
              - name: take-in
                type: orient
                on: {step: fix, outcome: success}
                then: build
                maxVisits: 2
            """);
        var runner = new FakeRunner().On("build", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)"));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(FlowRunStatus.Paused, end.Status);
        Assert.Equal(["build", "fix", "take-in", "build", "fix", "take-in", "build"], runner.Started.Select(started => started.Split('+')[0]));
        Assert.StartsWith("'fix' has answered 'build' twice", AssertSingle(coordinator.OpenQuestions, question => question.Kind == "visitBound").Problem, StringComparison.Ordinal);
    }

    /// <summary>
    /// Where a person gives a handler's own handler one more visit, and its <c>when</c> reads false by then, nothing is raised, and the
    /// ending above waits no more: the handler's <c>then</c> sends the run back in that session. Red where it waits for a visit nothing makes.
    /// </summary>
    [Fact]
    public async Task AVisitGivenThatNothingRaisesAnyMore_LeavesNoEndingWaiting()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: orient
              - name: fix
                type: orient
                on: {step: build, outcome: failure}
                then: build
                maxVisits: 5
              - name: take-in
                type: orient
                on: {step: fix, outcome: success}
                when: '!(other.done ?? false)'
                maxVisits: 1
              - name: other
                type: orient
              - name: long
                type: orient
                dependsOn: [other]
            """);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new FakeRunner();
        var other = new StepStarts.Gate(runner.Starts);
        var atLast = new StepStarts.Gate(runner.Starts);
        var builds = 0;
        _ = runner
            .On("build", (FlowStepRun _) => ++builds < 3
                ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)")
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .OnAsync("other", async _ =>
            {
                await other.Hand();
                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Output("""{"done": true}"""));
            })
            .OnAsync("long", async _ =>
            {
                await atLast.Hand();
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });
        var advisor = new EachAsked(runner.Starts);
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), advisor: advisor);
        var session = coordinator.RunAsync(cancel);
        await advisor.NextAsync();
        var asked = AssertSingle(coordinator.OpenQuestions, question => question.Kind == "visitBound");
        Assert.Equal("fix+2", asked.AskedBy(coordinator));

        // What depends on it starts once the run has read its end, and the answer given then is weighed after it.
        other.SetResult();
        _ = await runner.Starts.WaitAsync("long");
        Assert.Equal(FlowHandedOver.Taken, (await coordinator.Weighed(coordinator.OfferAnswerAsync(asked.Id, "more"))).How);
        await coordinator.SettledAsync(cancel);
        atLast.SetResult();

        Assert.Equal(FlowRunStatus.Done, (await coordinator.Ends(session)).Status);
        Assert.Equal(["build", "fix", "take-in", "build+2", "fix+2", "build+3"], runner.Started.Where(started => started is not "other" and not "long"));
    }

    /// <summary>
    /// A loop its decision ended leaves each step of the iteration not drawn one record that it never ran, a handler's as its
    /// source's - and a handler whose source is still at work is left to that ending. Red where a handler is drawn again
    /// beside the record its source's drew (FlowCoordinator.EndAtTheDecision).
    /// </summary>
    [Fact]
    public async Task ALoopEndedAtItsDecision_LeavesEachOfItsHandlersOneRecord()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: rounds
                repeat:
                  until: 'judge.done'
                  maxIterations: 3
                  decideAfter: judge
                steps:
                  - name: judge
                    type: orient
                  - name: rest
                    type: orient
                    dependsOn: [judge]
                  - name: mend
                    type: orient
                    on: {step: rest, outcome: failure}
                  - name: note
                    type: orient
                    on: {step: mend, outcome: end}
            """);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new FakeRunner().On("judge", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse("""{"done": true}""")));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());
        var end = await coordinator.EndsAsync(cancel);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(
            [
                ("rounds", FlowInstanceState.Done),
                ("rounds#1", FlowInstanceState.Done),
                ("rounds#1.judge", FlowInstanceState.Done),
                ("rounds#1.mend", FlowInstanceState.NotRun),
                ("rounds#1.note", FlowInstanceState.NotRun),
                ("rounds#1.rest", FlowInstanceState.NotRun),
            ],
            coordinator.Instances.Values.Select(instance => (instance.Spelling, instance.State)).OrderBy(instance => instance.Spelling, StringComparer.Ordinal));
    }

    /// <summary>
    /// A handler passed by leaves its own handlers as it ended, one after another, so a group that holds them ends: nothing
    /// else draws them, and a group ends only once each of its steps is drawn. Red where what a handler passed by raises is
    /// left undrawn, and the group with it for ever (FlowCoordinator.DrawPassedBy, FlowCoordinator.HandlersFollow).
    /// </summary>
    /// <param name="skipped">Whether the step the first handler answers is skipped; else it ends done.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AHandlerPassedBy_LeavesItsOwnHandlersSo_AndTheirGroupEnds(bool skipped)
    {
        var definition = Parse($$"""
            name: flow
            steps:
              - name: stage
                steps:
                  - name: work
                    type: orient{{(skipped ? "\n        when: 'false'" : string.Empty)}}
                  - name: mend
                    type: orient
                    on: {step: work, outcome: failure}
                  - name: note
                    type: orient
                    on: {step: mend, outcome: end}
                  - name: last
                    type: orient
                    on: {step: note, outcome: failure}
            """);
        var cancel = TestContext.Current.CancellationToken;
        var coordinator = TestAdvice.Coordinator(definition, new FakeRunner(), new RunnerFacts(), new JumpingClock());
        var end = await coordinator.EndsAsync(cancel);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(FlowInstanceState.Done, coordinator.Instances["stage"].State);
        Assert.Equal(
            [
                skipped ? "not raised: 'work' was skipped" : "not raised: 'work' ended done",
                "not raised: 'mend' was skipped",
                "not raised: 'note' was skipped",
            ],
            new[] { "stage.mend", "stage.note", "stage.last" }.Select(instance => coordinator.Instances[instance].SkippedBecause));
    }

    /// <summary>
    /// A handler's failure an answer decides settles the ending that handler answers through the one owner of a failure's
    /// settling: the handler's own handler at its bound, answered accept, takes the handler's failure as handled - and the
    /// ending of the step it answers, which waited on it alone, settles with it, so what depends on that step starts -
    /// never left waiting on a handler whose failure is settled. The answer is taken within the session, where no session's
    /// start reads the ending again.
    /// </summary>
    [Fact]
    public async Task AnAcceptAtAHandlersOwnBound_SettlesTheEndingThatHandlerAnswers()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: orient
              - name: fix
                type: orient
                on: {step: build, outcome: failure}
              - name: mend
                type: orient
                on: {step: fix, outcome: failure}
                maxVisits: 1
                then: build
              - name: other
                type: orient
              - name: after
                type: orient
                dependsOn: [build]
            """);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new FakeRunner();
        var other = new StepStarts.Gate(runner.Starts);
        _ = runner
            .On("build", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)"))
            .On("fix", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "its own work ended failed"))
            .OnAsync("other", async _ =>
            {
                await other.Hand();
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });
        var advisor = new Asked(runner.Starts);
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), advisor: advisor);

        // mend answered fix once and sent the run back; fix's second failure meets mend at its bound, while other runs.
        var session = coordinator.RunAsync(cancel);
        await advisor.Seen;
        var bound = Assert.Single(coordinator.OpenQuestions);
        Assert.Equal(("visitBound", "fix+2"), (bound.Kind, bound.AskedBy(coordinator)));
        Assert.Equal(["build", "fix", "mend", "build+2", "fix+2"], runner.Started.Where(started => started != "other"));

        Assert.Equal(FlowHandedOver.Taken, (await coordinator.Weighed(coordinator.OfferAnswerAsync(bound.Id, "accept"))).How);
        other.SetResult();
        var end = await coordinator.Ends(session);

        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(["build", "fix", "mend", "build+2", "fix+2", "after"], runner.Started.Where(started => started != "other"));
        Assert.Equal(bound.Id, coordinator.Instances["fix+2"].HandledBy);
        Assert.Equal("fix", coordinator.Instances["build+2"].HandledBy);
    }

    /// <summary>
    /// A source run again as a new attempt has an ending of its own, which raises its handlers anew: a handler an earlier
    /// attempt's ending raised answers that ending alone, so the new attempt's failure reads the handler's when again and
    /// raises its next visit - here one that runs, its when readable now - never taken as raised already and settled by the
    /// visit the earlier attempt left. The way in: a handler at its bound answered fail, the source's own onFailure pausing,
    /// and retry - the first attempt's ending had raised the handler whose when could not be read beside the bound's question.
    /// </summary>
    [Fact]
    public async Task ASourceRunAgainAsANewAttempt_RaisesItsHandlersAnewForThatAttemptsEnding()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: orient
                onFailure: pause
              - name: note
                type: orient
                on: {step: build, outcome: failure}
                when: build.go
                onFailure: continue
              - name: fix
                type: orient
                on: {step: build, outcome: failure}
                maxVisits: 1
                then: build
              - name: after
                type: orient
                dependsOn: [build]
            """);
        var cancel = TestContext.Current.CancellationToken;

        // build fails every time; only its third run writes the go its handler note reads.
        var runner = new FakeRunner()
            .On("build", (int asked) => FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)", output: Output(asked == 3 ? """{"go": true}""" : "{}")))
            .On("fix", FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());

        _ = await coordinator.EndsAsync(cancel);
        var bound = AssertSingle(coordinator.OpenQuestions, question => question.Kind == "visitBound");
        Assert.Equal("build+2", bound.AskedBy(coordinator));
        Assert.True(coordinator.TryAnswer(bound.Id, "fail", out _));

        _ = await coordinator.EndsAsync(cancel);
        var failure = AssertSingle(coordinator.OpenQuestions, question => question.Kind == "failure");
        Assert.True(coordinator.TryAnswer(failure.Id, "retry", out _));

        _ = await coordinator.EndsAsync(cancel);
        var again = AssertSingle(coordinator.OpenQuestions, question => question.Kind == "visitBound");
        Assert.True(coordinator.TryAnswer(again.Id, "accept", out _));

        var end = await coordinator.EndsAsync(cancel);

        // The second attempt's ending raised note again - its when read anew, true now - and the visit ran; the one the
        // first attempt's ending raised stands as it ended, the answer of that ending alone.
        Assert.Equal(FlowRunStatus.Done, end.Status);
        Assert.Equal(["build", "fix", "build+2", "build+2", "note+3", "after"], runner.Started);
        var first = coordinator.Instances["note+2"];
        var raisedAgain = coordinator.Instances["note+3"];
        Assert.Equal((FlowInstanceState.Failed, 1), (first.State, first.RaisedByAttempt));
        Assert.Equal((FlowInstanceState.Done, 2), (raisedAgain.State, raisedAgain.RaisedByAttempt));
        Assert.Same(coordinator.Instances["build+2"], raisedAgain.RaisedBy);
        Assert.Equal((2, "note"), (coordinator.Instances["build+2"].Attempt, coordinator.Instances["build+2"].HandledBy));
        Assert.DoesNotContain(coordinator.Instances.Keys, id => id == "note+4");
    }

    /// <summary>
    /// The help, the README and the architecture say what the engine does with a handler's ending: what depends on a step
    /// that failed waits for its handlers to end, their failures decided, what depends on one that ended done starts beside
    /// them, a handler made again is a new visit that ending waits on, a source run again as a new attempt raises its
    /// handlers anew, a fail answer at a handler's bound gives the ending up, the attempt an older raise answered is read
    /// once, and what the recovery put right, a retry and a handler a stop left NotRun are made again once from the
    /// records - the rules the tests above hold, in the words a reader meets.
    /// </summary>
    [Fact]
    public void TheHelpTheReadmeAndTheArchitecture_SayAnEndingWaitsOnItsHandlersDecidedEnd_AndOnAVisitMadeAgain()
    {
        var workflows = Prose.Words(DssHarness.Core.Help.HelpTopics.Render("workflows"));
        var readme = Prose.Document("README.md");
        var architecture = Prose.Document("docs", "architecture.md");

        Assert.Contains(
            "the schedule never starts it. What depends on a step that failed waits for each handler its failure raised to end - one that failed once its failure is decided, never while it asks, the recovery works on it or the run it stopped is still to resume - while what depends on a step that ended done starts beside the handlers its success raised. A handler with handlers of its own has ended once those have, so its then sends the run back only after them. A handler that is a group runs as any group does - with forEach once for each item, with repeat round after round until its until holds or its bound is met - and has ended once all of it has; in each of its steps no other ending raised, visit is the handler's own visit and source the step whose ending raised it. A handler made again, a group answered retry or one the recovery put right, is a new visit raised by the same ending, which waits on it; and a step run again as a new attempt raises its handlers anew, for that attempt's own ending. A fail answer at a handler's bound after a failure gives that ending up: the failure stands, and the ending waits on none of its handlers any more.",
            workflows,
            StringComparison.Ordinal);
        Assert.Contains(
            "failed-step, the step that gave it its failure, which runs again from where it stopped, once: the visit's own record says what it sent the run back to, whatever became of that since, and nothing is sent back into a work item a plan update is bringing to rest -",
            workflows,
            StringComparison.Ordinal);
        Assert.Contains(
            "A step that says `on` is a handler, raised by another step's ending: what depends on a step that failed waits for every handler of that ending to end - one that failed once its failure is decided, never while it asks, the recovery works on it or a run it stopped is still to resume - while what depends on a step that ended done starts beside the handlers its success raised. A handler with handlers of its own has ended once those have, so its `then` sends the run back only after them. A handler that is a group runs as any group does - with `forEach` once for each item, with `repeat` round after round until its `until` holds or its bound is met - and has ended once all of it has; in each of its steps no other ending raised, `visit` is the handler's own visit and `source` the step whose ending raised it. One answered `retry` is a new visit raised by the same ending, which waits on it, and a step run again as a new attempt raises its handlers anew, for that attempt's own ending. A `fail` answer at a handler's bound after a failure gives that ending up: the failure stands, and the ending waits on none of its handlers any more.",
            readme,
            StringComparison.Ordinal);
        Assert.Contains(
            "`failed-step`, the step that gave it its failure, which runs again from where it stopped, a handler (a step that says `on`) as a new visit raised by the ending it answers, which waits on it, once its agent has taken in what was put right - once: the visit's own record says what it sent the run back to, whatever became of that since, and nothing is sent back into a work item a plan update is bringing to rest -",
            readme,
            StringComparison.Ordinal);
        Assert.Contains(
            $"What depends on a step that failed waits until every handler raised for that ending has ended (`FlowCoordinator.Ended`): one that failed once its failure is decided - passed over, settled by its own handlers or by an answer - never while it is owed to what decides it, asks a person, is the recovery's, or stopped the run, which the next session runs again; a failure is unsettled from its end until then, as a resume reads one owed. A handler that has handlers of its own has ended for the ending it answers once those have, whether it ended done or failed (`FlowCoordinator.EndedForItsEnding`), so its `then` sends the run back on what they left: what another item's work mended is taken into an agent's tree before the tests run there again. What depends on a step that ended done starts beside the handlers its success raised, for a success is settled as it ends. A handler that is a group is made running by its raise, which opens it as the schedule opens any group, by what it declares: its items, its first iteration or its block (`FlowCoordinator.OpenByItsKind`, the one owner of that, read by a resume that finds a visit nothing of which was opened too), and every step in it reads that visit as `visit` and what raised it as `source`, in an item or an iteration of it as in a block (`FlowCoordinator.RaisedGroupOf`). Every way a handler's visit ends settles the ending through the one owner (`FlowCoordinator.MaybeSettle`) - a failure its handlers or an answer took as handled through `FlowCoordinator.Settle`, which says what took it and settles with it the ending its instance answers - and a handler made again - a group answered `retry`, or one the recovery put right going on as `failed-step` - is a new visit raised by the same ending, naming the same source and the same attempt of it, which the ending waits on in the place of the one it replaced (`FlowCoordinator.RaiseAgain`), as a resume rebuilds it.",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            $"A step run again as a new attempt has an ending of its own, which raises its handlers anew: each handler's visit records the attempt whose ending raised it (`{JsonNamingPolicy.CamelCase.ConvertName(nameof(FlowStepRecord.RaisedByAttempt))}`), and a raise answers that attempt's ending alone (`FlowCoordinator.RaisedFor`, which `FlowCoordinator.EndingOf` and `FlowInstance.{nameof(FlowInstance.RaisesOwed)}` read), so the new attempt's failure raises the handler's next visit, its `when` read again; a new attempt keeps none of the handler states the attempt before it ended with, nor an ending of it still waiting on them, nor what took its failure (`FlowCoordinator.NewAttempt`, through the one owner of undoing an ending, `FlowCoordinator.UndoTheEnding`, which an ended group put in progress again goes through too), and only a step that stands as an ending - done or failed - owes a raise or has an ending rebuilt (`FlowInstance.{nameof(FlowInstance.StandsAsAnEnding)}`). A `fail` answer at a handler's bound after a failure gives that ending up in the source's record, in one write: a handler it still owed is `passed`, one it raised is `left`, and the ending waits on none of them, in the session and at every resume (`FlowCoordinator.GiveUpTheEnding`).",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            $"What a visit of the recovery that ended done puts right runs again as decided from the records, once: the visit's done record starts the list of what it sent the run back to (`{JsonNamingPolicy.CamelCase.ConvertName(nameof(FlowStepRecord.Reruns))}`), and each redirect it decides puts the step in that list in the redirect's own write - with the question the redirect asks where it would leave an agent open, so no crash and no answer taken at once loses the question - and the rerun is owed until that record names it; for a handler, until a visit is raised again for the same ending in its place. A crash between the visit's done record and the rerun's leaves it to the resume, which makes it once; whatever becomes of the redirect after - made, given up by a `no`, or dropped, its question withdrawn, with a work item a plan update brings to rest (`FlowCoordinator.DropWhatItOwes`) - no session decides it again, for that one fact is what is read. Nothing is sent back into a work item a plan update is bringing or brought to rest, whatever the visit's record says it decided. Whether a rerun is decided has that one owner, which the rerun of a failed step and of a reporter both ask (`FlowCoordinator.RerunDecided`). A reporter of an issue a visit fixed runs again by the same fact of the visit that fixed it last, once - a `no` that visit was given is never asked again when another triage of the reporter ends - and never into a work item a plan update is bringing or brought to rest, whose work is done again in the item visited in its place (`FlowCoordinator.RerunOwed`, `FlowCoordinator.RunTheReporterAgain`, `FlowCoordinator.GoOnFromTheRecovery`). An answer the records hold and the session never carried out - a `no` or a `retry` written before a crash - finds its redirect's question restored with the redirect, and is carried out on it at the resume, for each redirect whose record names it - never through the one question its handler waits on, for a visit whose two redirects each ask waits on the newer, and an answer ends the wait on its own question alone - unless the handler had asked again for that redirect, which then waits on the question asked again. A redirect and the question it asks are one fact: a redirect dropped - with a work item a plan update brings to rest, or with a visit a redirect leaves, whose redirects still owed go with it, and every handler's inside it, whether the visit was open or had ended, never left asking a question withdrawn (`FlowCoordinator.Leave`) - leaves the run's records in one write before its question is withdrawn (`FlowCoordinator.DropRedirectsOf`, the one owner of dropping a redirect), so a crash between the two leaves a question that asks of no owed redirect, which the resume withdraws. A handler's group put in progress again for a plan update drops the redirect its ending decided the same way, and the ending it was raised for waits on it again: its source's record says so in the first write without the redirect, before the group's own says it in progress, and the question is withdrawn last - so the group's next end decides its `then` anew, whichever session reads it (`FlowCoordinator.PutInProgressAgain`, `FlowCoordinator.WaitAgainOn`) - with every other question that ending asked, its own handler's bound among them (`FlowCoordinator.WithdrawWhatItsEndingAsks`). A session keeps a write that failed and makes the change's later ones, so a file written after the state is no proof that the state landed: what rests on the state waits for it, by one owner (`FlowRunRecords.WaitForTheState`), owed until a write of the state is whole and written right after it - the question of a redirect answered or withdrawn; a plan update's entry that names the visit raised to plan it, names its `then` or says it done; and a step's record that says a redirect decided, made or let go, or is the first of a visit the state does not hold, which may stand in the place of one a redirect left (`FlowRunRecords.SaysMoreOfARedirect`). The record that follows the state is written as soon as the state is whole, whatever else of the change the disk refuses. The state in its turn says a redirect that asks no more asking still, until the answer that took its question is on the disk, and one that asks again asking its own question before, which the disk holds answered, until the new one is (`FlowRunRecords.RedirectsOf`); one that asks its first, its question in no whole write, is written only after its handler's own record holds that question (`FlowRunRecords.HoldWhatTheyAsk`), and a redirect whose question no record holds asks it again as the next session starts, never made unasked (`FlowCoordinator.AskAgainWhatNoRecordHolds`). A plan update's entry is written, under way and naming no visit, before the visit it raises is made, and neither the state nor the visit's own record says that visit before the entry is written, which would be read as the raise of the next update given that id. A session's start writes what the replay put in progress again before anything else. A redirect owed whose record names a question answered `retry` while the question its handler asked again for it is in play - the process ended between that question's write and the record that would name it - waits on that question. A redirect's first ask is named in the question's own write. A handler group made again for a retry is made before its failure stops standing - a crash between the two writes leaves that failure beside the new visit, which is the retry made - while a group the schedule draws says its retry in the very write that settles its failure (`{JsonNamingPolicy.CamelCase.ConvertName(nameof(FlowStepRecord.Retried))}`): the schedule, the one owner of drawing a group - its dependencies, its `when`, what holds it back - draws the new visit from that record, so a crash before the draw leaves the retry owed, which the resume's schedule draws, never a failure gone with no new visit owed for it; and a visit of the recovery answered `retry` is taken again only while it is still the newest taken for what it puts right (`FlowCoordinator.Retry`). A handler's visit a raise made that a failure's `stop` left NotRun before it started - the run ended before it - is put back by the resume that goes on with no failure standing to stop it, not started again under the same id and raised by the same ending, where that ending still waits on it: the schedule never draws a handler, and the visit never ran, held nothing and wrote nothing but its place in that ending (`FlowCoordinator.RedrawWhatTheStopLeft`).",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            "An ending the records leave waiting - a handler's own among them, which the ending it answers waits on, and each raise it still owes made - is rebuilt as its raise made it, from its source's record: the visit of each handler that record holds `raised` - the newest raised for that ending, so a visit made again in a failed one's place is the one waited on - in the order the workflow declares them (`FlowCoordinator.EndingOf`)",
            architecture,
            StringComparison.Ordinal);
    }

    /// <summary>An advisor that recommends nothing, and tells the test a question was asked of it.</summary>
    /// <param name="starts">The starts of the run's runner.</param>
    private sealed class Asked(StepStarts starts) : IFlowAdvisorRunner
    {
        private readonly TaskCompletionSource _seen = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Completes once a question has been asked of the advisor: it is open. A wait of the starts, as each of these is.</summary>
        public RunWait<bool> Seen => starts.Until(_seen.Task, "the advisor was never asked");

        /// <inheritdoc/>
        public Task<FlowAdvice> AdviseAsync(FlowAdvisorCall call, CancellationToken cancellationToken)
        {
            _ = _seen.TrySetResult();
            return Task.FromResult(new FlowAdvice(Answer: null, Why: null, Text: null, NotObtained: "no advice in this test"));
        }
    }

    /// <summary>An advisor that recommends nothing, and tells the test of each question asked of it, one at a time.</summary>
    /// <param name="starts">The starts of the run's runner.</param>
    private sealed class EachAsked(StepStarts starts) : IFlowAdvisorRunner
    {
        private readonly System.Collections.Concurrent.ConcurrentDictionary<int, TaskCompletionSource> _asked = [];
        private int _asks;
        private int _waits;

        /// <summary>Completes once the next question has been asked of the advisor: it is open.</summary>
        public RunWait<bool> NextAsync()
        {
            var next = Interlocked.Increment(ref _waits);
            return starts.Until(Ask(next).Task, $"the advisor was never asked a question {next}");
        }

        /// <summary>The asking of <paramref name="number"/>, made by whichever comes to it first, the advisor asked or the test that waits.</summary>
        private TaskCompletionSource Ask(int number) => _asked.GetOrAdd(number, static _ => new(TaskCreationOptions.RunContinuationsAsynchronously));

        /// <inheritdoc/>
        public Task<FlowAdvice> AdviseAsync(FlowAdvisorCall call, CancellationToken cancellationToken)
        {
            Ask(Interlocked.Increment(ref _asks)).SetResult();
            return Task.FromResult(new FlowAdvice(Answer: null, Why: null, Text: null, NotObtained: "no advice in this test"));
        }
    }

    /// <summary>
    /// The advices an engine takes, waited for by the change that says each is taken: an answer given to a question before then
    /// cancels its advice instead, which the engine records otherwise.
    /// </summary>
    /// <param name="starts">The starts of the run's runner.</param>
    private sealed class AdviceTaken(StepStarts starts)
    {
        private readonly Lock _gate = new();
        private (string Kind, TaskCompletionSource<FlowQuestion> Taken)? _waited;

        /// <summary>Told of each change <paramref name="engine"/> makes, as it is made.</summary>
        public void Changed(FlowCoordinator engine)
        {
            lock (_gate)
            {
                if (_waited is { } waited && TakenOf(engine, waited.Kind) is { } asked)
                {
                    _waited = null;
                    waited.Taken.SetResult(asked);
                }
            }
        }

        /// <summary>Completes with the open question of <paramref name="kind"/> once <paramref name="engine"/> has taken the advice sought for it, none obtained, in these rows. Awaited where it is asked for. One never taken fails saying each question of the run, as it stands then.</summary>
        public async Task<FlowQuestion> OfAsync(FlowCoordinator engine, string kind)
        {
            var taken = new TaskCompletionSource<FlowQuestion>(TaskCreationOptions.RunContinuationsAsynchronously);

            lock (_gate)
            {
                _waited = (kind, taken);
            }

            // Taken before the wait was kept, no change after it may say so.
            Changed(engine);

            try
            {
                return await starts.Until(taken.Task, $"the advice sought for a question of kind '{kind}' was never taken");
            }
            catch (Xunit.Sdk.FailException never)
            {
                throw Xunit.Sdk.FailException.ForFailure($"{never.Message}; it asked: {string.Join(", ", engine.Questions.Select(question => $"{question.Id} {question.Kind} {question.State}, its recommendation {question.Recommendation.State}, answered {question.Given.Count} times"))}");
            }
        }

        /// <summary>The open question of <paramref name="kind"/> whose advice was taken with none obtained; null where none is yet. Counted as no step of the engine's, for how often it is looked for is the test's.</summary>
        private static FlowQuestion? TakenOf(FlowCoordinator engine, string kind)
            => DssHarness.Core.Work.Uncounted(() => engine.OpenQuestions.SingleOrDefault(question => question.Kind == kind && question.Recommendation.State == "notObtained"));
    }

    /// <summary>Asserts exactly one open question fits, and answers with it.</summary>
    private static FlowQuestion AssertSingle(IReadOnlyList<FlowQuestion> open, Func<FlowQuestion, bool> fits)
    {
        var asked = open.Where(fits).ToList();

        if (asked.Count != 1)
        {
            throw new InvalidOperationException($"expected exactly one open question to fit, found {asked.Count}");
        }

        return asked[0];
    }
}

/// <summary>
/// What an ending owes, on disk: the source's own record lists each handler as owed, raised, done or passed, and a
/// redirect the run owes is written to <c>flow.json</c> before the first reset - a pause finds it owed, and the resume
/// makes it.
/// </summary>
public sealed class FlowHandlerRecordsTests
{
    /// <summary>Parses a definition, refusing a file that does not read: these tests run one that does.</summary>
    private static WorkflowDefinition Parse(string text)
        => WorkflowFileParser.Parse("workflows/flow/flow.yml", text);

    /// <summary>The run's records as a test watches them: each write passed on, and a signal once a snapshot holds what the test waits for.</summary>
    private sealed class Watched(StepStarts starts, IFlowRecords inner, Func<FlowSnapshot, bool> waitsFor) : RecordsOver(inner)
    {
        private readonly TaskCompletionSource _seen = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Completes once a snapshot written holds what the test waits for: a wait of the starts of the run's runner.</summary>
        public RunWait<bool> Seen => starts.Until(_seen.Task, "no snapshot written held what the test watches for");

        /// <summary>Has the test do <paramref name="act"/> once a snapshot written holds what it waits for, in a flow of the test beside its own (<see cref="StepStarts.Beside"/>).</summary>
        /// <param name="act">What the test does then, such as opening a hand.</param>
        public void Once(Action act)
            => _ = starts.Beside(async () =>
            {
                await Seen;
                act();
            });

        /// <inheritdoc/>
        public override void Write(FlowChangeKind kind, FlowSnapshot snapshot, string? instance = null, string? from = null, string? to = null, int? attempt = null, string? detail = null)
        {
            base.Write(kind, snapshot, instance, from, to, attempt, detail);

            if (waitsFor(snapshot.Said()))
            {
                _ = _seen.TrySetResult();
            }
        }
    }

    /// <summary>A runner that answers each step as its test scripted it, holding open the steps the test wants to time.</summary>
    private sealed class Runner : IFlowStepRunner, IHoldsStepStarts, IKeepsStarts
    {
        private readonly Dictionary<string, Func<FlowStepRun, Task<FlowStepResult>>> _scripts = new(StringComparer.Ordinal);
        private readonly Dictionary<string, StepStarts.Gate<FlowStepResult>> _gates = new(StringComparer.Ordinal);

        /// <inheritdoc/>
        public StepStarts Starts { get; } = new();

        /// <summary>Every instance asked, in the order the coordinator started it.</summary>
        public List<string> Started { get; } = [];

        /// <inheritdoc/>
        System.Collections.IList IKeepsStarts.Started => Started;

        /// <summary>Answers <paramref name="step"/> with one result, every time it is asked.</summary>
        public Runner On(string step, FlowStepResult result)
        {
            _scripts[step] = _ => Task.FromResult(result);
            return this;
        }

        /// <summary>Holds <paramref name="step"/> open until the test completes it.</summary>
        public void Hold(string step)
        {
            var gate = new StepStarts.Gate<FlowStepResult>(Starts);
            _scripts[step] = _ => gate.Hand();
            _gates[step] = gate;
        }

        /// <summary>Completes a held <paramref name="step"/> as failed.</summary>
        public void Fail(string step)
            => _ = _gates[step].TrySetResult(FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "it broke"));

        /// <summary>Completes a held <paramref name="step"/> as passed.</summary>
        public bool Release(string step)
            => _gates[step].TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));

        /// <summary>Answers <paramref name="step"/> by its script, which sees the whole run.</summary>
        public Runner On(string step, Func<FlowStepRun, FlowStepResult> script)
        {
            _scripts[step] = run => Task.FromResult(script(run));
            return this;
        }

        /// <summary>Answers <paramref name="step"/> by a script that may hold the step open, on the task it answers.</summary>
        public Runner OnAsync(string step, Func<FlowStepRun, Task<FlowStepResult>> script)
        {
            _scripts[step] = script;
            return this;
        }

        /// <summary>Holds <paramref name="step"/> open until its work is cancelled - a stop - or the test completes it.</summary>
        public void HoldHearingTheStop(string step)
        {
            Hold(step);
            _ = _hearing.Add(step);
        }

        private readonly HashSet<string> _hearing = new(StringComparer.Ordinal);

        /// <inheritdoc/>
        public async Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
        {
            // What the runner keeps for its test, spelt as no step of what a row counts: the engine's own work is.
            var spelling = DssHarness.Core.Work.Uncounted(() => run.Spelling);

            Started.Add(spelling);
            var hearing = _hearing.Contains(run.Step.Name) ? _gates[run.Step.Name] : null;
            var script = _scripts.GetValueOrDefault(run.Step.Name, _ => Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success)));

            Starts.Made(spelling);

            return hearing is not null ? await hearing.Hand(cancellationToken) : await script(run);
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
    /// A handler that is a group is made running in its first record: a crash right after that record is written leaves
    /// a visit the resume takes up, whose block is drawn and run - never one that never starts, holding the ending it was
    /// raised for open for ever.
    /// </summary>
    [Fact]
    public async Task AGroupHandlersFirstRecord_IsOneTheResumeRuns_ACrashRightAfterItNeverLeavesItUnstarted()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: work
                type: orient
              - name: mend
                on: {step: work, outcome: failure}
                steps:
                  - name: fix
                    type: orient
              - name: after
                type: orient
                dependsOn: [work]
            """);
        var runner = new Runner()
            .On("work", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)"))
            .On("fix", FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var (harness, layout, records, clock) = Records("r1", temp.Path, definition);
        var crashing = new CrashingRecords(records, _ => false, picksStep: (instance, _) => instance == "mend");

        using (records)
        {
            _ = await TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: crashing).EndsAsync(TestContext.Current.CancellationToken);
            Assert.True(crashing.Ended);
        }

        // On disk: the handler's one record, and nothing of its block.
        Assert.Equal(nameof(FlowInstanceState.Running), harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "mend").State);
        Assert.DoesNotContain(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps, step => step.Instance == "mend.fix");

        var taken = new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!);
        var again = new Runner().On("fix", FlowStepResult.Ended(passed: true, HarnessExit.Success));

        using (var resumedRecords = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var resumed = TestAdvice.Coordinator(definition, again, new RunnerFacts(), clock, records: resumedRecords, resume: taken);
            var end = await resumed.EndsAsync(TestContext.Current.CancellationToken);

            Assert.Equal(FlowRunStatus.Done, end.Status);
            Assert.Equal(["mend.fix", "after"], again.Started);
            Assert.Equal(FlowInstanceState.Done, resumed.Instances["mend"].State);
            Assert.Equal("mend", resumed.Instances["work"].HandledBy);
        }
    }

    /// <summary>
    /// A chain of handlers, each raised by the end of the one before, is waited for whole, whichever session made which part of it: the
    /// step the first of them sends the run back to runs again once the last has ended, though the process ended after any change of
    /// the chain. Red where a handler's own end alone sends the run back.
    /// </summary>
    /// <param name="step">The step at whose change the process ends; none where it never does.</param>
    /// <param name="to">The state it turned to.</param>
    [Theory]
    [InlineData(null, null)]
    [InlineData("fix", nameof(FlowInstanceState.Done))]
    [InlineData("take-in", nameof(FlowInstanceState.NotStarted))]
    [InlineData("take-in", nameof(FlowInstanceState.Running))]
    [InlineData("take-in", nameof(FlowInstanceState.Done))]
    [InlineData("note", nameof(FlowInstanceState.NotStarted))]
    [InlineData("note", nameof(FlowInstanceState.Done))]
    public async Task AChainOfHandlers_IsWaitedForWhole_ByTheThenOfItsFirst_AlsoByASessionThatTakesTheRunUp(string? step, string? to)
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: orient
              - name: fix
                type: orient
                on: {step: build, outcome: failure}
                then: build
              - name: take-in
                type: orient
                on: {step: fix, outcome: success}
              - name: note
                type: orient
                on: {step: take-in, outcome: end}
              - name: after
                type: orient
                dependsOn: [build]
            """);
        var cancel = TestContext.Current.CancellationToken;
        var (harness, layout, records, clock) = Records("r1", temp.Path, definition);
        var crashing = new CrashingRecords(records, _ => false, picksStep: (instance, state) => step is not null && instance == step && state == to);
        FlowSessionEnd end;

        using (records)
        {
            end = await TestAdvice.Coordinator(definition, Scripted(), new RunnerFacts(), clock, records: crashing).EndsAsync(cancel);
        }

        Assert.Equal(step is not null, crashing.Ended);

        if (step is not null)
        {
            var taken = new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!);
            using var again = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock);
            end = await TestAdvice.Coordinator(definition, Scripted(), new RunnerFacts(), clock, records: again, resume: taken).EndsAsync(cancel);
        }

        Assert.Equal((FlowRunStatus.Done, "done; 1 failure was handled: build, by fix"), (end.Status, end.Summary));

        // What the disk holds: the second build began after the last of the chain had ended, once.
        var events = SpeltRun.ReadEvents(layout).Events.ToList();
        Assert.True(At("note", FlowInstanceState.Done) < At("build+2", FlowInstanceState.Running));
        Assert.DoesNotContain(events, read => read.Instance is "build+3" or "fix+2" or "take-in+2" or "note+2");

        int At(string instance, FlowInstanceState state) => Assert.Single(Enumerable.Range(0, events.Count), at => events[at].Instance == instance && events[at].To == state.ToString() && events[at].From != events[at].To);

        Runner Scripted() => new Runner()
            .On("build", run => run.Visit == 1
                ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)")
                : FlowStepResult.Ended(passed: true, HarnessExit.Success));
    }

    /// <summary>
    /// A handler that waits for a person beneath one with a <c>then</c> holds what that one sends the run back to: the run pauses on its
    /// question, names it, and goes back only once it is answered - in that session or in the one that takes the run up.
    /// </summary>
    /// <param name="resumed">Whether another session takes the run up before the answer.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AHandlerThatAsksBeneathOneWithAThen_HoldsTheRunBack_TillItIsAnswered(bool resumed)
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: orient
              - name: fix
                type: orient
                on: {step: build, outcome: failure}
                then: build
              - name: take-in
                type: pause
                on: {step: fix, outcome: success}
                question: take it in?
                options: [go, stop]
            """);
        var cancel = TestContext.Current.CancellationToken;
        var (harness, layout, records, clock) = Records("r1", temp.Path, definition);
        var runner = new Runner().On("build", run => run.Visit == 1
            ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)")
            : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        FlowSessionEnd end;

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: records);
            end = await coordinator.EndsAsync(cancel);
            Waits(coordinator);

            if (!resumed)
            {
                Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions[0].Id, "go", out _));
                end = await coordinator.EndsAsync(cancel);
            }
        }

        if (resumed)
        {
            var taken = new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!);
            using var again = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock);
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: again, resume: taken);
            Waits(coordinator);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions[0].Id, "go", out _));
            end = await coordinator.EndsAsync(cancel);
        }

        Assert.Equal((FlowRunStatus.Done, "done; 1 failure was handled: build, by fix"), (end.Status, end.Summary));
        Assert.Equal(["build", "fix", "build+2"], runner.Started.Where(started => started != "take-in"));

        void Waits(FlowCoordinator coordinator)
        {
            Assert.Equal(FlowRunStatus.Paused, end.Status);
            Assert.Equal("take-in", Assert.Single(coordinator.OpenQuestions).AskedBy(coordinator));
            Assert.DoesNotContain("build+2", runner.Started);
        }
    }

    /// <summary>
    /// A redirect that leaves a group whose handler still waits for one of its own sends the run on once: the session that takes the run
    /// up settles nothing of the group left, so that handler's <c>then</c> sends nothing back again. Red where the ending above the one
    /// left stands in the records as one that waits.
    /// </summary>
    [Fact]
    public async Task AGroupLeftWhileAHandlersOwnHandlerAsks_IsSettledByNoSession()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: plan
                type: orient
              - name: verify
                type: ci-read
                dependsOn: [plan]
              - name: back
                type: orient
                on: {step: verify, outcome: failure}
                then: plan
              - name: round
                dependsOn: [plan]
                steps:
                  - name: build
                    type: orient
                  - name: fix
                    type: orient
                    on: {step: build, outcome: failure}
                    then: plan
                  - name: take-in
                    type: pause
                    on: {step: fix, outcome: success}
                    question: take it in?
                    options: [go, stop]
              - name: ship
                type: pause
                dependsOn: [round]
                question: ship it?
                options: [ship, hold]
            """);
        var cancel = TestContext.Current.CancellationToken;
        var (harness, layout, records, clock) = Records("r1", temp.Path, definition);
        var runner = new Runner();
        runner.Hold("verify");
        _ = runner.On("build", run => run.Spelling == "round.build"
            ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)")
            : FlowStepResult.Ended(passed: true, HarnessExit.Success));

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: records);
            var session = coordinator.RunAsync(cancel);
            await coordinator.SettledAsync(cancel);
            await coordinator.SettledAsync(cancel);
            Assert.Equal("round.take-in", Assert.Single(coordinator.OpenQuestions).AskedBy(coordinator));
            runner.Fail("verify");
            _ = runner.On("verify", FlowStepResult.Ended(passed: true, HarnessExit.Success));
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
            Assert.Equal("ship", Assert.Single(coordinator.OpenQuestions).AskedBy(coordinator));
        }

        var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps;
        Assert.Equal([new FlowHandlerState("take-in", "left")], steps.Single(step => step.Instance == "round.fix").Handlers);
        Assert.Equal([new FlowHandlerState("fix", "left")], steps.Single(step => step.Instance == "round.build").Handlers);

        var taken = new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!);

        using (var again = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var resumed = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: again, resume: taken);
            Assert.True(resumed.TryAnswer(Assert.Single(resumed.OpenQuestions).Id, "ship", out _));
            Assert.Equal(FlowRunStatus.Done, (await resumed.EndsAsync(cancel)).Status);
        }

        Assert.Equal(
            ["the run is sent to 'plan' by 'back'"],
            SpeltRun.ReadEvents(layout).Events.Select(read => read.Detail).Where(detail => detail?.StartsWith("the run is sent to ", StringComparison.Ordinal) == true));
    }

    /// <summary>
    /// A redirect that leaves a visit leaves the handler raised for that visit's ending with it, its question withdrawn: two steps
    /// fail beside each other, the handler of one asks, and that of the other sends the run back to the first, whose new visit
    /// passes. The run then waits for nobody but what comes after, whichever write of the first session the process ended at, and the
    /// handler left sends the run back nowhere. Red where that question stands open, for an ending that is over, or where the records say that ending
    /// waits still.
    /// </summary>
    /// <param name="asker">
    /// What asks for the visit's failure: a <c>step</c> or a <c>group</c> that is its handler, the <c>recovery</c>, or the recovery its <c>handler</c>'s own
    /// failure is handed to: that handler has ended, and not for the ending it answers.
    /// </param>
    [Theory]
    [InlineData("step")]
    [InlineData("group")]
    [InlineData("recovery")]
    [InlineData("handler")]
    public async Task AVisitLeftWhileItsHandlerAsks_TakesTheHandlersQuestionWithIt_AtEveryWriteOfIt(string asker)
    {
        const string Asks = "type: pause\n{0}question: which way?\n{0}options: [retry, continue]\n";
        string Asking(int indent) => new string(' ', indent) + string.Format(System.Globalization.CultureInfo.InvariantCulture, Asks, new string(' ', indent));
        var prep = "  - name: prep\n    on: {step: scan, outcome: failure}\n    then: make\n";
        var definition = Parse((asker is "recovery" or "handler" ? "name: flow\nrecover:\n  onSuccess: failed-step\n  onFailure: pause\n  steps:\n    - name: which\n" + Asking(6) : "name: flow\n") + """
            steps:
              - name: make
                type: orient
              - name: scan
                type: orient
                dependsOn: [make]

            """ + (asker switch { "step" => prep + Asking(4), "group" => prep + "    steps:\n      - name: which\n" + Asking(8), "handler" => prep + "    type: orient\n    onFailure: recover\n", _ => "    onFailure: recover\n" }) + """
              - name: side
                type: orient
                dependsOn: [make]
              - name: back
                type: orient
                on: {step: side, outcome: failure}
                then: scan
              - name: ship
                type: pause
                dependsOn: [scan, side]
                question: ship it?
                options: [ship, hold]
            """);
        var cancel = TestContext.Current.CancellationToken;
        var cuts = 0;

        // The first round is cut nowhere, and says how many writes there are to cut at.
        for (var (cut, writes) = (0, 1); cut <= writes; cut++)
        {
            using var temp = new TempDirectory();
            var (harness, layout, records, clock) = Records("r1", temp.Path, definition);
            var runner = new Runner()
                .On("scan", run => Ended(run.Spelling != "scan"))
                .On("prep", _ => Ended(passed: false))
                .On("side", run => Ended(run.Spelling != "side"));
            var written = 0;
            var cutting = new CrashingRecords(records, _ => false, picksRun: _ => ++written == cut);
            FlowCoordinator last;

            using (records)
            {
                last = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: cutting);
                _ = await last.EndsAsync(cancel);
            }

            writes = cut == 0 ? written : writes;
            using var again = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock);

            if (cutting.Ended)
            {
                cuts++;
                last = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: again, resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!));

                // Ended at its last writes the first session left nothing to run: it waits on the one question already.
                if (last.OpenQuestions.Count != 1 || last.OpenQuestions.Single().AskedBy(last) != "ship")
                {
                    Assert.Equal(FlowRunStatus.Paused, (await last.EndsAsync(cancel)).Status);
                }
            }

            Assert.True(last.OpenQuestions.Count == 1 && last.OpenQuestions.Single().AskedBy(last) == "ship", $"cut at write {cut}: {string.Join("; ", last.OpenQuestions.Select(question => $"{question.AskedBy(last)} asks '{question.Problem}'"))}");
            Assert.Equal(1, runner.Started.Count(started => started == "make"));

            // Ended between the handler's last record and its source's, the process leaves a handler passed by, which settles that ending.
            if (cut == 0 && asker != "recovery")
            {
                Assert.Equal([new FlowHandlerState("prep", "left")], harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "scan").Handlers);
            }
        }

        Assert.True(cuts > 5, $"the process was ended at {cuts} writes");

        static FlowStepResult Ended(bool passed)
            => passed ? FlowStepResult.Ended(passed: true, HarnessExit.Success) : FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)");
    }

    /// <summary>
    /// What is raised for a failure after a redirect was decided that leaves the failed step waits with that step: nothing of it is
    /// made or begun while the redirect waits for another step to end, and it goes as the redirect is made. Red where its first
    /// step runs meanwhile, for a failure that is over.
    /// </summary>
    /// <param name="recovered">Whether the recovery takes that failure, and not a handler's group.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhatIsRaisedForAStepARedirectIsToLeave_BeginsNothing(bool recovered)
    {
        const string Work = "    steps:\n      - name: begin\n        type: orient\n      - name: ends\n        type: orient\n        dependsOn: [begin]\n";
        var definition = Parse((recovered ? "name: flow\nrecover:\n  onSuccess: failed-step\n  onFailure: pause\n" + Work.Replace("\n  ", "\n", StringComparison.Ordinal)[2..] : "name: flow\n") + """
            steps:
              - name: make
                type: orient
              - name: scan
                type: orient
                dependsOn: [make]
              - name: back
                type: orient
                on: {step: scan, outcome: failure}
                then: make
              - name: long
                type: ci-read
                dependsOn: [make]
              - name: side
                type: ci-read
                dependsOn: [make]

            """ + (recovered ? "    onFailure: recover\n" : "  - name: mend\n    on: {step: side, outcome: failure}\n" + Work));
        var cancel = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        var (_, _, records, clock) = Records("r1", temp.Path, definition);
        var runner = new Runner().On("scan", run => run.Spelling == "scan"
            ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)")
            : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        runner.Hold("long");
        runner.Hold("side");

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: records);
            var session = coordinator.RunAsync(cancel);
            await coordinator.SettledAsync(cancel);
            await coordinator.SettledAsync(cancel);
            Assert.Contains("back", runner.Started);

            runner.Fail("side");
            _ = runner.On("side", FlowStepResult.Ended(passed: true, HarnessExit.Success));
            await coordinator.SettledAsync(cancel);
            await coordinator.SettledAsync(cancel);
            Assert.DoesNotContain("make+2", runner.Started);
            Assert.DoesNotContain(runner.Started, started => started.EndsWith("begin", StringComparison.Ordinal));

            runner.Release("long");
            Assert.Equal(FlowRunStatus.Done, (await coordinator.Ends(session)).Status);
        }

        Assert.DoesNotContain(runner.Started, started => started.EndsWith("begin", StringComparison.Ordinal));
        Assert.Equal(["make", "make+2"], runner.Started.Where(started => started.StartsWith("make", StringComparison.Ordinal)));
    }

    /// <summary>
    /// A handler's loop whose first record was the last the process wrote is opened by the session that takes the run up, and nothing of it begins
    /// while a redirect is owed that is to leave the step it was raised for, which read the group before it held a step; that redirect given up,
    /// it runs. Red where its first step runs while a person is still asked whether the run goes back.
    /// </summary>
    [Fact]
    public async Task AGroupCutBeforeItIsOpened_ForAStepARedirectIsToLeave_BeginsNothingOnceTakenUp()
    {
        // The redirect asks about the agent it would leave open, so it is owed as the run is taken up; what goes on beside the question is long's.
        var definition = Parse("""
            name: flow
            steps:
              - name: make
                type: orient
              - name: block
                dependsOn: [make]
                steps:
                  - name: worker
                    type: create-agent
                    agent: maker
                  - name: check
                    type: orient
                    dependsOn: [worker]
                  - name: back
                    type: orient
                    on: {step: check, outcome: failure}
                    then: make
              - name: long
                type: ci-read
              - name: side
                type: ci-read
                dependsOn: [make]
              - name: mend
                on: {step: side, outcome: failure}
                repeat: {until: iteration == 1, maxIterations: 2}
                steps:
                  - name: begin
                    type: orient
            """);
        var cancel = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        var (harness, layout, records, clock) = Records("r1", temp.Path, definition);
        var agents = 0;
        FlowStepResult Made(FlowStepRun _) => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["agent"] = $"a{++agents}" });
        var runner = new Runner().On("worker", Made).On("check", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)"));
        runner.Hold("long");
        runner.Hold("side");
        var cutting = new CrashingRecords(records, _ => false, picksStep: (instance, to) => instance == "mend" && to == FlowInstanceState.Running.ToString());

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: cutting);
            var session = coordinator.RunAsync(cancel);
            await coordinator.SettledAsync(cancel);
            await coordinator.SettledAsync(cancel);
            Assert.Equal("openAgents", Assert.Single(coordinator.OpenQuestions).Kind);
            runner.Fail("side");
            await coordinator.SettledAsync(cancel);
            await coordinator.SettledAsync(cancel);
            Assert.True(cutting.Ended, "the process ended as the group's first record was written");
            Assert.True(runner.Release("long"));
            _ = await coordinator.Ends(session);
        }

        var taken = new Runner().On("worker", Made);
        taken.Hold("long");
        using var again = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock);
        var resumed = TestAdvice.Coordinator(definition, taken, new RunnerFacts(), clock, records: again, resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!));
        var going = resumed.RunAsync(cancel);
        await resumed.SettledAsync(cancel);
        await resumed.SettledAsync(cancel);
        Assert.Equal(["long"], taken.Started);
        Assert.True(taken.Release("long"));
        Assert.Equal(FlowRunStatus.Paused, (await resumed.Ends(going)).Status);
        Assert.True(resumed.TryAnswer(Assert.Single(resumed.OpenQuestions).Id, "no", out _));

        Assert.Equal(FlowRunStatus.Done, (await resumed.EndsAsync(cancel)).Status);
        Assert.Equal(["long", "mend#1.begin"], taken.Started);
    }

    /// <summary>
    /// A redirect that leaves a group takes back what the recovery asks of each step that failed in it, not of the last alone.
    /// Red where the older of two questions stands.
    /// </summary>
    /// <param name="handler">Whether the group is the handler of a step the redirect leaves, and not left itself.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AGroupLeftWhileTheRecoveryAsksOfTwoOfItsSteps_TakesBothQuestionsWithIt(bool handler)
    {
        var definition = Parse("""
            name: flow
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: which
                  type: pause
                  question: which way?
                  options: [retry, continue]
            steps:
              - name: make
                type: orient

            """ + (handler ? "  - name: scan\n    type: orient\n    dependsOn: [make]\n  - name: block\n    on: {step: scan, outcome: failure}\n" : "  - name: block\n    dependsOn: [make]\n") + """
                steps:
                  - name: one
                    type: orient
                    onFailure: recover
                  - name: two
                    type: orient
                    onFailure: recover
              - name: side
                type: ci-read
                dependsOn: [make]
              - name: back
                type: orient
                on: {step: side, outcome: failure}
                then: make
              - name: ship
                type: pause
                dependsOn: [SOURCE, side]
                question: ship it?
                options: [ship, hold]
            """.Replace("SOURCE", handler ? "scan" : "block", StringComparison.Ordinal));
        var cancel = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        var (_, _, records, clock) = Records("r1", temp.Path, definition);
        FlowStepResult First(FlowStepRun run) => run.Spelling.StartsWith("block.", StringComparison.Ordinal)
            ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)")
            : FlowStepResult.Ended(passed: true, HarnessExit.Success);
        var runner = new Runner().On("one", First).On("two", First).On("scan", run => FlowStepResult.Ended(passed: run.Spelling != "scan", run.Spelling == "scan" ? HarnessExit.CommandFailed : HarnessExit.Success, error: run.Spelling == "scan" ? "leg 'windows' ended Red (20)" : null));
        runner.Hold("side");

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: records);
            var session = coordinator.RunAsync(cancel);
            await coordinator.SettledAsync(cancel);
            await coordinator.SettledAsync(cancel);
            Assert.Equal(2, coordinator.OpenQuestions.Count);

            runner.Fail("side");
            _ = runner.On("side", FlowStepResult.Ended(passed: true, HarnessExit.Success));
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
            Assert.Equal("ship", Assert.Single(coordinator.OpenQuestions).AskedBy(coordinator));
        }
    }

    /// <summary>
    /// A raise is said in its source's own record before the handler's visit's first record is written, so a crash
    /// between the two leaves the raise said and no visit of it - never a raise owed beside the visit it made: the run's
    /// status reads the raise as still owed, named by the visit the resume raises, and the resume makes it once, the
    /// handler run and the failure it was raised for handled.
    /// </summary>
    [Fact]
    public async Task ARaiseIsSaidBeforeItsVisitIsRecorded_ACrashBetweenLeavesItOwed_AndTheResumeMakesItOnce()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: orient
              - name: fix
                type: orient
                on: {step: build, outcome: failure}
              - name: after
                type: orient
                dependsOn: [build]
            """);
        var runner = new Runner().On("build", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)"));
        var (harness, layout, records, clock) = Records("r1", temp.Path, definition);

        // The process ends at the write that says the raise while no visit of it is made yet.
        var crashing = new CrashingRecords(records, _ => false, picksRun: run =>
            run.Steps.Any(step => step.Instance == "build" && step.Handlers?.Contains(new FlowHandlerState("fix", "raised")) == true)
            && run.Steps.All(step => step.Instance != "fix"));

        using (records)
        {
            _ = await TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: crashing).EndsAsync(TestContext.Current.CancellationToken);
            Assert.True(crashing.Ended);
        }

        var flow = harness.OrchestrationStore.ReadFlow(layout)!;

        Assert.Equal([new FlowHandlerState("fix", "raised")], harness.OrchestrationStore.ReadSpeltStepRecord(layout, layout.StepRecordFile("build"))!.Handlers);
        Assert.DoesNotContain(flow.Steps, step => step.Is("fix"));
        Assert.Equal(
            "left      at least 1 step instance, at most 2 step instances (the engine's bounds); 1 handler an ending owes a raise: fix",
            FlowStatus.Facts(flow.PlacedIn(definition), questions: null, updates: null, new FlowEngineState(FlowEngineState.None, null, []), clock.GetUtcNow())
                .First(fact => fact.StartsWith("left", StringComparison.Ordinal)));

        var taken = new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!);
        var again = new Runner();

        using (var resumedRecords = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var resumed = TestAdvice.Coordinator(definition, again, new RunnerFacts(), clock, records: resumedRecords, resume: taken);
            var end = await resumed.EndsAsync(TestContext.Current.CancellationToken);

            Assert.Equal(FlowRunStatus.Done, end.Status);
            Assert.Equal("done; 1 failure was handled: build, by fix", end.Summary);
            Assert.Equal(["fix", "after"], again.Started);
        }

        Assert.Equal([new FlowHandlerState("fix", "done")], harness.OrchestrationStore.ReadSpeltStepRecord(layout, layout.StepRecordFile("build"))!.Handlers);
    }

    /// <summary>
    /// An ending of two handlers both passed by, the process ended once the first one's Skipped visit was recorded: the
    /// session that takes the run up draws the second, the group that holds them ends, and what depends on the group runs;
    /// the one drawn already stands as it was drawn. As this build leaves the records, the source's record holds both owed -
    /// written so before either was drawn - and the second is decided again, passed by for the reason its ending gives. As
    /// a build that wrote each pass-by in the source's record before the handler's visit left them, the record says both
    /// passed by and the run holds no visit of the second: it is drawn passed by, beside the raises still owed. Red where
    /// the ending is not written owed before its handlers are drawn (FlowCoordinator.RaiseFor), and where only handlers
    /// owed or raised are read back (FlowCoordinator.GoOnWhereTheRunStood, DrawWhatItPassedBy): either leaves the second
    /// undrawn and its group open for ever.
    /// </summary>
    /// <param name="saidPassed">Whether the source's record says both handlers passed by, as an earlier build left it.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AHandlerARecordSaysPassedBy_WithNoVisitOfIt_IsDrawnByTheSessionThatTakesTheRunUp_AndItsGroupEnds(bool saidPassed)
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: stage
                steps:
                  - name: build
                    type: orient
                  - name: fix
                    type: orient
                    on: {step: build, outcome: failure}
                  - name: note
                    type: orient
                    on: {step: build, outcome: failure}
              - name: after
                type: orient
                dependsOn: [stage]
            """);
        var (harness, layout, records, clock) = Records("r1", temp.Path, definition);
        var crashing = new CrashingRecords(records, _ => false, picksStep: (instance, _) => instance == "stage.fix");

        using (records)
        {
            _ = await TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), clock, records: crashing).EndsAsync(TestContext.Current.CancellationToken);
            Assert.True(crashing.Ended);
        }

        // Build ended done, both handlers passed by, and the process ended once fix's Skipped visit was recorded: build's
        // record holds both owed, and note has no visit.
        var flow = harness.OrchestrationStore.ReadFlow(layout)!;
        var build = flow.Steps.Single(step => step.Is("stage.build"));
        Assert.Equal([new FlowHandlerState("fix", "owed"), new FlowHandlerState("note", "owed")], build.Handlers);

        if (saidPassed)
        {
            build = build with { Handlers = [new FlowHandlerState("fix", "passed"), new FlowHandlerState("note", "passed")] };
            harness.OrchestrationStore.WriteFlow(layout, flow with { Steps = [.. flow.Steps.Select(step => step.Instance == build.Instance ? build : step)] });
            harness.OrchestrationStore.WriteStepRecord(Path.Combine(layout.InstanceDirectory(build.Instance, build.Agent), OrchestratorLayout.StepRecordFileName), build);
        }

        Assert.Equal(
            [("stage.build", nameof(FlowInstanceState.Done)), ("stage.fix", nameof(FlowInstanceState.Skipped))],
            harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Where(step => step.Instance.StartsWith("stage.", StringComparison.Ordinal)).Select(step => (step.Instance, step.State)));

        var again = new Runner();

        using (var resumedRecords = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var resumed = TestAdvice.Coordinator(definition, again, new RunnerFacts(), clock, records: resumedRecords, resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!));
            var end = await resumed.EndsAsync(TestContext.Current.CancellationToken);

            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
            Assert.Equal(["after"], again.Started);
            Assert.Equal(
                [
                    (FlowInstanceState.Skipped, "not raised: 'build' ended done"),
                    (FlowInstanceState.Skipped, saidPassed ? "not raised: the ending of 'build' passed it by" : "not raised: 'build' ended done"),
                    (FlowInstanceState.Done, null),
                ],
                new[] { "stage.fix", "stage.note", "stage" }.Select(id => (resumed.Instances[id].State, resumed.Instances[id].SkippedBecause)));
        }
    }

    /// <summary>
    /// The handlers a source owed, left in its record where a redirect left it and withdrew its bound's question - never
    /// passed by, so nothing draws them - are decided by the ending of the new visit the redirect draws, in the session and
    /// in one that takes the run up alike: build fails again in stage's second visit, fix is at its bound there - counted
    /// where its <c>then</c> goes back to - and the run asks; check then fails, and checkfix sends the run back, leaving
    /// build - to prep, which resets build itself, or to prepare, which resets the whole stage around it. The new build ends
    /// done, which passes fix and note by, and report, after note, runs after it: the same order with a crash as the new prep
    /// starts as without one, and no visit of fix or note drawn but those, so none counted against the caps. Red where the
    /// giving up passes them by (FlowCoordinator.GiveUpTheEnding through FlowCoordinator.LetTheBoundGo): the session that
    /// takes the run up draws the left source's handlers passed by at once (FlowCoordinator.GoOnWhereTheRunStood) - note
    /// skipped for the ending the redirect left and report run before the new build has ended, or, in the stage left whole,
    /// a visit of each drawn into the scope the redirect left. The same where the records taken up are as an earlier release
    /// wrote them, the left handlers said passed, as its giving up said them: red where the session that takes them up
    /// draws a source a redirect left passed by (FlowCoordinator.LeftByARedirectAround).
    /// </summary>
    /// <param name="resumed">Whether the process ends as the new prep starts, and a session takes the run up from its records.</param>
    /// <param name="enclosing">Whether checkfix sends the run back to prepare, leaving the stage build is in, rather than to prep inside it.</param>
    /// <param name="earlierRelease">Whether the records taken up say the left handlers passed, as an earlier release wrote them.</param>
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, true)]
    public async Task WhatALeftSourcePassedByInItsRecord_IsDecidedByTheNewVisitsEnding_WithAResumeOrWithout(bool resumed, bool enclosing, bool earlierRelease)
    {
        using var temp = new TempDirectory();
        const string Stage = """
            name: flow
            steps:
              - name: prepare
                type: orient
              - name: stage
                dependsOn: [prepare]
                steps:
                  - name: prep
                    type: orient
                  - name: build
                    type: orient
                    dependsOn: [prep]
                  - name: fix
                    type: orient
                    on: {step: build, outcome: failure}
                    then: prepare
                    maxVisits: 1
                  - name: note
                    type: orient
                    on: {step: build, outcome: failure}
                  - name: report
                    type: orient
                    dependsOn: [note]
            """;
        var definition = Parse(enclosing
            ? Stage + """

                  - name: check
                    type: orient
                    dependsOn: [prepare]
                  - name: checkfix
                    type: orient
                    on: {step: check, outcome: failure}
                    then: prepare
                """
            : Stage + """

                      - name: check
                        type: orient
                      - name: checkfix
                        type: orient
                        on: {step: check, outcome: failure}
                        then: prep
                """);
        var (harness, layout, records, clock) = Records("r1", temp.Path, definition);
        var runner = new Runner();
        var asked = new AskedOfABound(runner.Starts, records);
        var builds = 0;
        var checks = 0;
        var preps = 0;
        _ = runner
            .On("build", _ => ++builds <= 2
                ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)")
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .OnAsync("check", async _ =>
            {
                if (++checks != 2)
                {
                    return FlowStepResult.Ended(passed: true, HarnessExit.Success);
                }

                // Stage's second visit: check fails once the run has asked about fix's bound, so its redirect withdraws that.
                await asked.Seen;
                return FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "it did not check");
            });
        var crashing = new CrashingRecords(asked, _ => false, picksStep: (instance, to) => resumed
            && to == nameof(FlowInstanceState.Running)
            && StepNameOf(instance!) == "prep"
            && ++preps == 3);
        (string, FlowInstanceState, string?)[] decided =
        [
            ("fix", FlowInstanceState.Skipped, "not raised: 'build' ended done"),
            ("note", FlowInstanceState.Skipped, "not raised: 'build' ended done"),
        ];

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: crashing);
            var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);
            Assert.Equal(resumed, crashing.Ended);

            if (!resumed)
            {
                Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
                var names = runner.Started.Select(spelt => coordinator.Instances[spelt].Step.Name).ToList();
                Assert.Equal(["prep", "build", "report"], names.Skip(names.LastIndexOf("checkfix") + 1).Where(InTheStage));
                Assert.Equal(decided, SkippedVisitsOf(coordinator, "fix", "note"));
                Assert.Equal(4, VisitsOf(coordinator));
                return;
            }
        }

        // The records hold build's second visit left by checkfix's redirect, its question withdrawn and both handlers
        // left in its record alone, and the new prep begun.
        var flow = harness.OrchestrationStore.ReadFlow(layout)!;
        var left = flow.Steps.Single(step => step.Handlers is [_, ..] && step.Handlers.All(held => held.State == "left"));
        Assert.Equal(["fix", "note"], left.Handlers!.Select(held => held.Handler));

        if (earlierRelease)
        {
            // As an earlier release wrote them: what the withdrawn question's giving up left owed said passed.
            left = left with { Handlers = [.. left.Handlers!.Select(held => held with { State = "passed" })] };
            harness.OrchestrationStore.WriteFlow(layout, flow with { Steps = [.. flow.Steps.Select(step => step.Instance == left.Instance ? left : step)] });
            harness.OrchestrationStore.WriteStepRecord(Path.Combine(layout.InstanceDirectory(left.Instance, left.Agent), OrchestratorLayout.StepRecordFileName), left);
        }

        var again = new Runner();

        using (var resumedRecords = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var taken = TestAdvice.Coordinator(definition, again, new RunnerFacts(), clock, records: resumedRecords, resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!));
            var end = await taken.EndsAsync(TestContext.Current.CancellationToken);

            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
            Assert.Equal(["prep", "build", "report"], again.Started.Select(spelt => taken.Instances[spelt].Step.Name).Where(InTheStage));
            Assert.Equal(decided, SkippedVisitsOf(taken, "fix", "note"));
            Assert.Equal(4, VisitsOf(taken));
        }

        // The steps of the stage the new build is in: check runs again beside them where the redirect goes back to prepare.
        static bool InTheStage(string name)
            => name is "prep" or "build" or "report";

        // Every visit of fix and note in the run: the first stage's, which ran, and the new build's, which passed them by.
        static int VisitsOf(FlowCoordinator coordinator)
            => coordinator.Instances.Values.Count(instance => instance.Step.Name is "fix" or "note");
    }

    /// <summary>
    /// A redirect that leaves a source standing on its handler's bound, withdrawing the question, has the failure of the
    /// visit that ending made failed for its unread <c>when</c> decided in the same session, as an answer would: build fails
    /// again, fix is at its bound and the run asks, note's second visit is made failed for its when, its failure owed while
    /// the ending waits; check then fails and checkfix sends the run back to prep, leaving build. note's failure is decided
    /// then - its policy, <c>continue</c>, passes it over - and the new build runs, the run done. Red where the withdrawal
    /// leaves that failure owed to the next resume (FlowCoordinator.Leave, DecideWhatTheBoundLeftOwed).
    /// </summary>
    [Fact]
    public async Task AVisitMadeFailedBesideABoundARedirectWithdraws_IsDecidedInThatSession()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: prep
                type: orient
              - name: build
                type: orient
                dependsOn: [prep]
              - name: check
                type: orient
              - name: fix
                type: orient
                on: {step: build, outcome: failure}
                then: build
                maxVisits: 1
              - name: note
                type: orient
                on: {step: build, outcome: failure}
                when: build.go
                onFailure: continue
              - name: checkfix
                type: orient
                on: {step: check, outcome: failure}
                then: prep
            """);
        var (_, _, records, clock) = Records("r1", temp.Path, definition);
        var runner = new Runner();
        var asked = new AskedOfABound(runner.Starts, records);
        var builds = 0;
        _ = runner
            .On("build", _ => ++builds <= 2
                ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)", output: JsonNode.Parse("{}"))
                : FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse("{}")))
            .OnAsync("check", async _ =>
            {
                // check fails once the run has asked about fix's bound, so its redirect withdraws that question.
                await asked.Seen;
                return FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "it did not check");
            });

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: asked);
            var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

            // build's second visit was left by checkfix's redirect, and note's visit for that ending passed over by its policy.
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
            Assert.Equal(coordinator.Instances["checkfix"].Id, coordinator.Instances["build+2"].LeftBy);
            var note = coordinator.Instances["note+2"];
            Assert.Equal((FlowInstanceState.Failed, HarnessExit.ConfigInvalid, FlowFailure.PassedOver, "build+2"), (note.State, note.Exit, note.Failure, note.RaisedBy?.Spelling));
            Assert.Empty(coordinator.OpenQuestions);
        }
    }

    /// <summary>Each visit of the named handlers that was skipped - its handler, its state and why - by the handler's name.</summary>
    private static IEnumerable<(string, FlowInstanceState, string?)> SkippedVisitsOf(FlowCoordinator coordinator, params string[] handlers)
        => coordinator.Instances.Values
            .Where(instance => handlers.Contains(instance.Step.Name, StringComparer.Ordinal) && instance.State == FlowInstanceState.Skipped)
            .OrderBy(instance => instance.Step.Name, StringComparer.Ordinal)
            .Select(instance => (instance.Step.Name, instance.State, instance.SkippedBecause));

    /// <summary>The name of the step an instance's spelling names: its last part, without the visit it counts.</summary>
    private static string StepNameOf(string spelt)
    {
        var last = spelt[(spelt.LastIndexOf('.') + 1)..];
        var visit = last.IndexOf('+', StringComparison.Ordinal);
        return visit < 0 ? last : last[..visit];
    }

    /// <summary>The run's records, each write passed on, and a signal once a question about a handler's bound is written open.</summary>
    private sealed class AskedOfABound(StepStarts starts, IFlowRecords inner) : RecordsOver(inner)
    {
        private readonly TaskCompletionSource _seen = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Completes once a written question about a handler's bound stands open.</summary>
        public RunWait<bool> Seen => starts.Until(_seen.Task, "no question about a handler's bound was ever written open");

        /// <inheritdoc/>
        public override void Question(IReadOnlyList<FlowQuestionEntry> questions, IReadOnlyList<FlowRefusedAnswer>? refused)
        {
            base.Question(questions, refused);

            if (questions.Any(question => question.Kind == "visitBound" && question.State == "open"))
            {
                _ = _seen.TrySetResult();
            }
        }
    }

    /// <summary>
    /// What an ending raised is read back in one walk of what its source raised, never one for each handler: build fails,
    /// raising as many handlers as the size, the process ends as the first of them starts, and the records say each raise
    /// owed beside the visit it made - the engine that takes the run up reads each raised, and
    /// what the ending still owes, in work linear in its handlers, counted at 10, 20 and 30. Red where each handler's raise
    /// is looked for among all its source raised (FlowCoordinator.RaisesOwedBy, the replay's reading of a raise made).
    /// </summary>
    [Fact]
    public async Task AWideEndingTakenUpAgain_IsReadInWorkLinearInItsHandlers()
    {
        const int Size = 10;
        var counted = new Dictionary<int, long>();

        foreach (var size in new[] { Size, 2 * Size, 3 * Size })
        {
            using var temp = new TempDirectory();
            var handlers = Enumerable.Range(1, size).Select(at => DeepFlow.Name("h", at)).ToList();
            var definition = Parse(
                "name: flow\nsteps:\n  - name: build\n    type: orient\n"
                + string.Concat(handlers.Select(name => $"  - name: {name}\n    type: orient\n    on: {{step: build, outcome: failure}}\n")));
            var (harness, layout, records, clock) = Records("r1", temp.Path, definition);

            // The process ends at the first handler's start, which never reaches the disk: every visit is made, none begun.
            var crashing = new CrashingRecords(records, _ => false, lands: false, picksStep: (instance, to) => to == nameof(FlowInstanceState.Running) && handlers.Contains(instance!, StringComparer.Ordinal));

            using (records)
            {
                _ = await TestAdvice.Coordinator(definition, new Runner().On("build", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "it did not build")), new RunnerFacts(), clock, records: crashing).EndsAsync(TestContext.Current.CancellationToken);
                Assert.True(crashing.Ended);
            }

            var flow = harness.OrchestrationStore.ReadFlow(layout)!;
            var build = flow.Steps.Single(step => step.Is("build"));
            Assert.Equal(handlers.Select(name => new FlowHandlerState(name, "raised")), build.Handlers!);
            build = build with { Handlers = [.. handlers.Select(name => new FlowHandlerState(name, "owed"))] };
            harness.OrchestrationStore.WriteFlow(layout, flow with { Steps = [.. flow.Steps.Select(step => step.Instance == build.Instance ? build : step)] });
            harness.OrchestrationStore.WriteStepRecord(Path.Combine(layout.InstanceDirectory(build.Instance, build.Agent), OrchestratorLayout.StepRecordFileName), build);
            var resume = new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!);

            using var again = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock);
            FlowCoordinator resumed = null!;
            counted[size] = DssHarness.Core.Work.Counted(() => resumed = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), clock, records: again, resume: resume));

            // Each raise is read made, its visit the one the ending waits on, none owed beside it.
            Assert.All(handlers, name => Assert.Equal(FlowInstanceState.NotStarted, resumed.Instances[name].State));
            Assert.Equal(handlers.Select(name => new FlowHandlerState(name, "raised")), resumed.Instances["build"].Handlers);
        }

        _ = LinearWork.Grows(size => counted[size], Size, "the reading back of an ending as wide as the size, its raises made");
    }

    /// <summary>
    /// An answer <c>fail</c> to a handler's bound is carried out whole wherever a crash cuts the writes it makes: build ends
    /// twice - failed, or done - fix at its bound the second time and, where note is declared, note's second visit made
    /// failed for its unread <c>when</c>; the answer is taken, and the process ends at each of the writes its carrying makes
    /// in turn, that write never landing - the questions file's writes landing, so a question build's policy asks is on
    /// disk before the record after it. The session that takes the run up ends it as the session that was never cut does:
    /// build's second ending failed, given up with fix passed by and note left, and its own policy deciding that failure -
    /// <c>continue</c>, handled by no visit and nothing asked, or <c>pause</c>, asking once - note's failure passed over, and
    /// nothing run again. Red where a write made before the change is whole says the ending given up and names no question
    /// (FlowCoordinator.CarryingOut, FlowCoordinator.QuestionStillNamed): note's decision, or the giving up's own write,
    /// leaves a record whose failure stands decided by nothing, or a success given up and never failed; and red where the
    /// ending given up is first written after the question the policy asks (GiveUpTheEnding's write): the resume takes that
    /// question as what build waits on, its ending never given up.
    /// </summary>
    /// <param name="outcome">How build ends each time: <c>failure</c> or <c>success</c>, the outcome its handlers answer.</param>
    /// <param name="policy">Build's own <c>onFailure</c>: <c>continue</c>, or <c>pause</c>, which asks.</param>
    /// <param name="beside">Whether note, whose visit is made failed beside the bound and decided as the answer is carried out, is declared.</param>
    [Theory]
    [InlineData("failure", "continue", true)]
    [InlineData("success", "continue", true)]
    [InlineData("failure", "pause", false)]
    [InlineData("failure", "pause", true)]
    public async Task AnAnswerFailAtABound_IsCarriedOutWhole_WhereverACrashCutsTheWritesItMakes(string outcome, string policy, bool beside)
    {
        var note = beside
            ? $$"""

                  - name: note
                    type: orient
                    on: {step: build, outcome: {{outcome}}}
                    when: build.go
                    onFailure: continue
                """
            : string.Empty;
        var definition = Parse($$"""
            name: flow
            steps:
              - name: build
                type: orient
                onFailure: {{policy}}
              - name: fix
                type: orient
                on: {step: build, outcome: {{outcome}}}
                then: build
                maxVisits: 1{{note}}
            """);
        var cancel = TestContext.Current.CancellationToken;
        var built = outcome == "failure"
            ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)", output: JsonNode.Parse("{}"))
            : FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse("{}"));

        // Where it ends with no cut: each cut is held to the same.
        (FlowRunStatus Status, FlowInstanceState Build, FlowFailure? Failure, string? HandledBy, string Handlers, string? EndedByQuestion, FlowInstanceState? Note, FlowFailure? NoteFailure, string Open, int Started)? whole = null;

        for (var cut = 0; ; cut++)
        {
            using var temp = new TempDirectory();
            var (harness, layout, records, clock) = Records("r1", temp.Path, definition);
            var armed = false;
            var writes = 0;
            var crashing = new CrashingRecords(records, _ => false, lands: false, picksRun: _ => armed && ++writes == cut);
            FlowCoordinator ending;
            FlowRunStatus status;
            var again = new Runner();

            using (records)
            {
                var first = TestAdvice.Coordinator(definition, new Runner().On("build", built), new RunnerFacts(), clock, records: crashing);

                Assert.Equal(FlowRunStatus.Paused, (await first.EndsAsync(cancel)).Status);
                var asked = Assert.Single(first.OpenQuestions, question => question.Kind == "visitBound");

                if (beside)
                {
                    Assert.Equal((FlowInstanceState.Failed, FlowFailure.Owed), (first.Instances["note+2"].State, first.Instances["note+2"].Failure));
                }

                armed = true;
                first.Takes(asked.Id, "fail");

                if (cut > 0 && !crashing.Ended)
                {
                    // Every write the answer's carrying makes was cut at, in turn.
                    Assert.True(cut > 1);
                    break;
                }

                ending = first;
                status = cut == 0 ? (await first.EndsAsync(cancel)).Status : default;
            }

            if (cut > 0)
            {
                var taken = new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!);

                using var resumedRecords = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock);
                ending = TestAdvice.Coordinator(definition, again, new RunnerFacts(), clock, records: resumedRecords, resume: taken);
                status = (await ending.EndsAsync(cancel)).Status;
            }

            var build = ending.Instances["build+2"];
            var noted = ending.Instances.GetValueOrDefault("note+2");
            (FlowRunStatus Status, FlowInstanceState Build, FlowFailure? Failure, string? HandledBy, string Handlers, string? EndedByQuestion, FlowInstanceState? Note, FlowFailure? NoteFailure, string Open, int Started) stands = (
                status,
                build.State,
                build.Failure,
                build.HandledBy,
                string.Join(", ", build.Handlers.Select(held => $"{held.Handler} {held.State}")),
                build.EndedByQuestion,
                noted?.State,
                noted?.Failure,
                string.Join(", ", ending.OpenQuestions.Select(question => question.Kind)),
                again.Started.Count);

            if (whole is null)
            {
                // A fail after a failure leaves fix passed by and note left; a fail after a success fails build, whose
                // failure passes both by, for they answer a success.
                var handlers = outcome == "success" ? "fix passed, note passed" : beside ? "fix passed, note left" : "fix passed";
                Assert.Equal(
                    policy == "pause"
                        ? (FlowRunStatus.Paused, FlowInstanceState.Paused, (FlowFailure?)null, (string?)null, handlers, (string?)"visitBound", beside ? FlowInstanceState.Failed : (FlowInstanceState?)null, beside ? FlowFailure.PassedOver : (FlowFailure?)null, "failure", 0)
                        : (stands.Status, FlowInstanceState.Failed, (FlowFailure?)FlowFailure.PassedOver, (string?)null, handlers, (string?)"visitBound", (FlowInstanceState?)FlowInstanceState.Failed, (FlowFailure?)FlowFailure.PassedOver, string.Empty, 0),
                    stands);
                whole = stands;
            }
            else
            {
                Assert.Equal(whole.Value, stands);
            }
        }
    }

    /// <summary>
    /// An answer to a bound is carried out whole, and once, wherever a crash cuts the writes it makes: a handler at its
    /// bound, after a failure and after a success, answered <c>more</c> and <c>accept</c>, and a loop at its bound - read at its
    /// iteration's end, and at a deciding step - answered both; the process ends at each write of a step from the answer to
    /// the session's end in turn, that write never landing. The session that takes the run up ends it as the one never cut
    /// does: every instance in the same state, its failure left alike, its handlers the same, and nothing asked again. Red
    /// where an <c>accept</c> at a handler's bound is written without the question before the handlers it raises are
    /// decided (FlowCoordinator.CarryingOut): the handler it passed by is asked about again.
    /// </summary>
    /// <param name="asks">What asks: a handler after a <c>failure</c> or a <c>success</c>, a <c>loop</c>, or one that decides at a <c>step</c>.</param>
    /// <param name="answer">The answer: <c>more</c> or <c>accept</c>.</param>
    [Theory]
    [InlineData("failure", "accept")]
    [InlineData("failure", "more")]
    [InlineData("success", "accept")]
    [InlineData("success", "more")]
    [InlineData("loop", "accept")]
    [InlineData("loop", "more")]
    [InlineData("step", "accept")]
    [InlineData("step", "more")]
    public async Task AnAnswerAtABound_IsCarriedOutWhole_AndOnce_WhereverACrashCutsTheWritesItMakes(string asks, string answer)
    {
        var definition = Parse(asks is "loop" or "step"
            ? $$"""
                name: flow
                steps:
                  - name: rounds
                    repeat:
                      until: 'review.clean ?? false'
                      maxIterations: 1{{(asks == "step" ? "\n      decideAfter: review" : string.Empty)}}
                    steps:
                      - name: review
                        type: orient
                      - name: revise
                        type: orient
                        dependsOn: [review]
                  - name: after
                    type: orient
                    dependsOn: [rounds]
                """
            : $$"""
                name: flow
                steps:
                  - name: build
                    type: orient
                    onFailure: continue
                  - name: fix
                    type: orient
                    on: {step: build, outcome: {{asks}}}
                    when: build.again
                    then: build
                    maxVisits: 1
                  - name: note
                    type: orient
                    on: {step: build, outcome: {{asks}}}
                  - name: after
                    type: orient
                    dependsOn: [build]
                """);
        var cancel = TestContext.Current.CancellationToken;

        // Build sends the run back twice, and the loop's review is clean in its second iteration.
        Runner Scripted()
            => new Runner()
                .On("build", (FlowStepRun run) => FlowStepResult.Ended(passed: asks == "success", asks == "success" ? HarnessExit.Success : HarnessExit.CommandFailed, output: new JsonObject { ["again"] = run.Visit < 3 }))
                .On("review", (FlowStepRun run) => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["clean"] = run.Iteration > 1 }));

        (FlowRunStatus Status, string Steps, string Asked)? whole = null;

        for (var cut = 0; ; cut++)
        {
            using var temp = new TempDirectory();
            var (harness, layout, records, clock) = Records("r1", temp.Path, definition);
            var armed = false;
            var writes = 0;
            var crashing = new CrashingRecords(records, _ => false, lands: false, picksStep: (_, _) => armed && ++writes == cut);
            FlowCoordinator ending;
            FlowRunStatus status;

            using (records)
            {
                ending = TestAdvice.Coordinator(definition, Scripted(), new RunnerFacts(), clock, records: crashing);
                Assert.Equal(FlowRunStatus.Paused, (await ending.EndsAsync(cancel)).Status);
                var asked = Assert.Single(ending.OpenQuestions);
                armed = true;
                Assert.True(ending.TryAnswer(asked.Id, answer, out var problem), problem);
                status = (await ending.EndsAsync(cancel)).Status;

                if (cut > 0 && !crashing.Ended)
                {
                    // Every write of a step after the answer was cut at, in turn.
                    Assert.True(cut > 1);
                    break;
                }
            }

            if (cut > 0)
            {
                var taken = new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!);

                using var resumedRecords = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock);
                ending = TestAdvice.Coordinator(definition, Scripted(), new RunnerFacts(), clock, records: resumedRecords, resume: taken);
                status = (await ending.EndsAsync(cancel)).Status;
            }

            (FlowRunStatus Status, string Steps, string Asked) stands = (
                status,
                // A visit of the last step the run went back past is left out: whether it began before that is a race of the two.
                string.Join("; ", ending.Instances.Values
                    .Where(instance => instance.Step.Name != "after" || instance.LeftBy is null)
                    .OrderBy(instance => instance.Spelling, StringComparer.Ordinal)
                    .Select(instance => $"{instance.Spelling} {instance.State} {instance.Failure} {instance.HandledBy} [{string.Join(", ", instance.Handlers.Select(held => $"{held.Handler} {held.State}"))}]")),
                string.Join("; ", ending.Questions.Select(question => $"{question.Kind} {question.State} {string.Join(", ", question.Given.Select(given => given.Answer))}")));

            if (whole is null)
            {
                Assert.Equal(FlowRunStatus.Done, stands.Status);
                Assert.Equal($"{(asks is "loop" or "step" ? "loopBound" : "visitBound")} answered {answer}", stands.Asked);
                Assert.Equal(answer == "more", ending.Instances.Values.Any(instance => instance.Spelling is "fix+2" or "rounds#2.review"));
                whole = stands;
            }
            else
            {
                Assert.True(whole.Value == stands, $"cut at write {cut}: {stands} and not {whole.Value}");
            }
        }
    }

    /// <summary>
    /// What an ending owes its handlers survives a crash at any write, and is made once: a step that ends done, one that ends
    /// failed and one that is skipped, each with a handler that has a handler of its own, and an always step with one; the
    /// process ends at each write of a step in turn, from the first that says a step ended, that write never landing. The
    /// session that takes the run up ends every step of the group as the run never cut does - each handler raised has one
    /// visit, each passed by or following its source is drawn - and every ending of the always step, which each session runs
    /// again, has its own handler's. Red where a step's done record names no handler it owes
    /// (FlowCoordinator.End), and where what a skipped step left its handlers is not told from its record
    /// (FlowCoordinator.DrawWhatACutLeftToTheirSources): the handler is lost, or its group never ends.
    /// </summary>
    [Fact]
    public async Task WhatAnEndingOwesItsHandlers_IsMadeOnce_WhereverACrashCutsTheRunsWrites()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: stage
                steps:
                  - name: work
                    type: orient
                  - name: fix
                    type: orient
                    on: {step: work, outcome: success}
                  - name: tidy
                    type: orient
                    on: {step: fix, outcome: end}
                  - name: idle
                    type: orient
                    when: 'false'
                  - name: mend
                    type: orient
                    on: {step: idle, outcome: failure}
                  - name: note
                    type: orient
                    on: {step: mend, outcome: end}
                  - name: broken
                    type: orient
                    onFailure: continue
                  - name: patch
                    type: orient
                    on: {step: broken, outcome: failure}
              - name: after
                type: orient
                dependsOn: [stage]
              - name: last
                type: orient
                always: true
              - name: close
                type: orient
                on: {step: last, outcome: success}
                maxVisits: 5
            """);
        var cancel = TestContext.Current.CancellationToken;
        string? whole = null;

        for (var cut = 0; ; cut++)
        {
            using var temp = new TempDirectory();
            var (harness, layout, records, clock) = Records("r1", temp.Path, definition);
            var (ended, writes) = (false, 0);
            var crashing = new CrashingRecords(records, _ => false, lands: false, picksStep: (_, to) =>
            {
                ended |= to is nameof(FlowInstanceState.Done) or nameof(FlowInstanceState.Failed) or nameof(FlowInstanceState.Skipped);
                return ended && ++writes == cut;
            });

            static Runner Scripted()
                => new Runner().On("broken", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "it broke"));

            FlowCoordinator ending;
            FlowSessionEnd end;

            using (records)
            {
                ending = TestAdvice.Coordinator(definition, Scripted(), new RunnerFacts(), clock, records: crashing);
                end = await ending.EndsAsync(cancel);

                if (cut > 0 && !crashing.Ended)
                {
                    // Every write of a step after the first ending was cut at, in turn.
                    Assert.True(cut > 12, $"{cut} cuts");
                    break;
                }
            }

            if (cut > 0)
            {
                var taken = new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!);

                using var resumedRecords = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock);
                ending = TestAdvice.Coordinator(definition, Scripted(), new RunnerFacts(), clock, records: resumedRecords, resume: taken);
                end = await ending.EndsAsync(cancel);
            }

            Assert.True(FlowRunStatus.Done == end.Status, $"cut at write {cut}: {end.Status} {end.Summary}");

            var stands = string.Join("; ", ending.Instances.Values
                .Where(instance => instance.Step.Name is not ("last" or "close"))
                .OrderBy(instance => instance.Spelling, StringComparer.Ordinal)
                .Select(instance => $"{instance.Spelling} {instance.State} {instance.HandledBy} {instance.SkippedBecause} [{string.Join(", ", instance.Handlers.Select(held => $"{held.Handler} {held.State}"))}]"));
            var lasts = ending.Instances.Values.Where(instance => instance.Step.Name == "last").ToList();
            var closes = ending.Instances.Values.Where(instance => instance.Step.Name == "close").ToList();

            whole ??= stands;
            Assert.True(whole == stands, $"cut at write {cut}: {stands} and not {whole}");
            Assert.All(lasts, last => Assert.Equal((FlowInstanceState.Done, new FlowHandlerState("close", "done")), (last.State, Assert.Single(last.Handlers))));
            Assert.All(closes, close => Assert.Equal(FlowInstanceState.Done, close.State));
            Assert.True(lasts.Count is 1 or 2 && closes.Count == lasts.Count, $"cut at write {cut}: {lasts.Count} endings of last, {closes.Count} visits of close");
        }
    }

    /// <summary>
    /// A step an earlier build recorded done in a write that said nothing of its handlers, cut off before the write that
    /// did, owes them all the same: its record names none of the handlers its scope declares for it, and the session that takes the run
    /// up raises the one that fits, once, and passes the other by. Red where such a record is read as owing nothing
    /// (FlowCoordinator.LeftItsHandlersUntold): no step draws them, and their group never ends.
    /// </summary>
    [Fact]
    public async Task ADoneRecordThatNamesNoneOfItsHandlers_OwesThemToTheSessionThatTakesTheRunUp()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: stage
                steps:
                  - name: work
                    type: orient
                  - name: fix
                    type: orient
                    on: {step: work, outcome: success}
                  - name: mend
                    type: orient
                    on: {step: work, outcome: failure}
            """);
        var cancel = TestContext.Current.CancellationToken;
        var (harness, layout, records, clock) = Records("r1", temp.Path, definition);
        var crashing = new CrashingRecords(records, _ => false, picksStep: (instance, to) => instance == "stage.work" && to == nameof(FlowInstanceState.Done));

        using (records)
        {
            _ = await TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), clock, records: crashing).EndsAsync(cancel);
            Assert.True(crashing.Ended);
        }

        // The done record itself says both owed; an earlier build's said neither.
        var flow = harness.OrchestrationStore.ReadFlow(layout)!;
        var work = flow.Steps.Single(step => step.Is("stage.work"));
        Assert.Equal(nameof(FlowInstanceState.Done), work.State);
        Assert.Equal([new FlowHandlerState("fix", "owed"), new FlowHandlerState("mend", "owed")], work.Handlers);
        work = work with { Handlers = null };
        harness.OrchestrationStore.WriteFlow(layout, flow with { Steps = [.. flow.Steps.Select(step => step.Instance == work.Instance ? work : step)] });
        harness.OrchestrationStore.WriteStepRecord(Path.Combine(layout.InstanceDirectory(work.Instance, work.Agent), OrchestratorLayout.StepRecordFileName), work);

        var again = new Runner();

        using var resumedRecords = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock);
        var resumed = TestAdvice.Coordinator(definition, again, new RunnerFacts(), clock, records: resumedRecords, resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!));
        var end = await resumed.EndsAsync(cancel);

        Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        Assert.Equal(["stage.fix"], again.Started);
        Assert.Equal(
            [(FlowInstanceState.Done, null), (FlowInstanceState.Skipped, "not raised: 'work' ended done"), (FlowInstanceState.Done, null)],
            new[] { "stage.fix", "stage.mend", "stage" }.Select(id => (resumed.Instances[id].State, resumed.Instances[id].SkippedBecause)));
    }

    /// <summary>
    /// A visit made failed for its unread <c>when</c> is its own raise, read so across a crash and the resume that goes on
    /// from it: an ending with three handlers - the first, tell, whose <c>when</c> cannot be read, its visit made failed for
    /// it as the handlers are decided, its first record naming build and the attempt - is cut off at the ending's second
    /// write, which never lands: the records hold all three owed, tell's visit beside its raise. The session that takes the
    /// run up passes tell's failure over once, reads tell raised, makes fix and note, which run once, and - each of the three
    /// ended - settles the ending, writing all three done. Red where the resume reads tell's raise as still owed (FlowCoordinator.RaiseFor, the raised-already branch):
    /// a second visit of tell is made.
    /// </summary>
    [Fact]
    public async Task AVisitMadeFailedForItsWhen_IsItsOwnRaise_AcrossACrashAndItsResume()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: orient
              - name: tell
                type: orient
                on: {step: build, outcome: failure}
                when: build.go
                onFailure: continue
              - name: fix
                type: orient
                on: {step: build, outcome: failure}
              - name: note
                type: orient
                on: {step: build, outcome: failure}
              - name: after
                type: orient
                dependsOn: [build]
            """);
        var runner = new Runner().On("build", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)", output: JsonNode.Parse("{}")));
        var (harness, layout, records, clock) = Records("r1", temp.Path, definition);
        var crashing = new CrashingRecords(records, _ => false, lands: false, picksRun: run => run.Steps.Any(step => step.Instance == "build" && step.Handlers is { } held && held.Any(handler => handler.State == "raised")));

        using (records)
        {
            _ = await TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: crashing).EndsAsync(TestContext.Current.CancellationToken);
            Assert.True(crashing.Ended);
        }

        // The ending's first write, all three owed, and tell's visit beside it: its raise said by its own record alone.
        Assert.Equal(
            [new FlowHandlerState("tell", "owed"), new FlowHandlerState("fix", "owed"), new FlowHandlerState("note", "owed")],
            harness.OrchestrationStore.ReadSpeltStepRecord(layout, layout.StepRecordFile("build"))!.Handlers);
        Assert.Equal(
            [("tell", nameof(FlowInstanceState.Failed), "owed", "build")],
            harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Where(step => step.Instance is "tell" or "fix" or "note").Select(step => (step.Instance, step.State, step.Failure, step.RaisedBy)));

        var taken = new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!);
        var again = new Runner();

        using (var resumedRecords = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var resumed = TestAdvice.Coordinator(definition, again, new RunnerFacts(), clock, records: resumedRecords, resume: taken);
            var end = await resumed.EndsAsync(TestContext.Current.CancellationToken);

            Assert.Equal(FlowRunStatus.Done, end.Status);
            Assert.Equal(["fix", "note", "after"], again.Started);
            Assert.Equal(
                [("tell", FlowInstanceState.Failed, (FlowFailure?)FlowFailure.PassedOver), ("fix", FlowInstanceState.Done, null), ("note", FlowInstanceState.Done, null)],
                resumed.Instances.Values.Where(instance => instance.Step.Name is "tell" or "fix" or "note").Select(instance => (instance.Spelling, instance.State, instance.Failure)));
        }

        // Every handler of the ending ended - tell passed over, fix and note done - so the ending is settled, each done.
        Assert.Equal(
            [new FlowHandlerState("tell", "done"), new FlowHandlerState("fix", "done"), new FlowHandlerState("note", "done")],
            harness.OrchestrationStore.ReadSpeltStepRecord(layout, layout.StepRecordFile("build"))!.Handlers);
    }

    /// <summary>
    /// An ending whose handlers' <c>when</c> cannot be read is written in writes, and entries of its handlers in them, linear
    /// in its handlers: build fails with nothing its handlers read, each handler's visit is made failed for its when - its
    /// own first record its raise - and its policy (<c>continue</c>) passes it over, the source's record written twice in the
    /// pass however many there are; counted at 10, 20 and 30. Red where each visit made failed has the source's whole
    /// record written again before it (FlowCoordinator.RaiseFor): the entries those writes hold grow with the square of the
    /// handlers.
    /// </summary>
    [Fact]
    public async Task AnEndingWhoseHandlersWhensCannotBeRead_IsWrittenInWorkLinearInItsHandlers()
    {
        const int Size = 10;
        var counted = new Dictionary<int, long>();

        foreach (var size in new[] { Size, 2 * Size, 3 * Size })
        {
            using var temp = new TempDirectory();
            var handlers = Enumerable.Range(1, size).Select(at => DeepFlow.Name("h", at)).ToList();
            var definition = Parse(
                "name: flow\nsteps:\n  - name: build\n    type: orient\n"
                + string.Concat(handlers.Select(name => $"  - name: {name}\n    type: orient\n    on: {{step: build, outcome: failure}}\n    when: build.go\n    onFailure: continue\n")));
            var (_, _, records, clock) = Records("r1", temp.Path, definition);
            var written = 0L;

            // Every write counts one, and each of the source's own counts the entries of its handlers it holds.
            void Look(FlowSnapshot run, string? instance)
                => written += 1 + (instance == "build" ? run.Steps.Single(step => step.Instance == "build").Handlers?.Count ?? 0 : 0);

            using (records)
            {
                _ = await TestAdvice.Coordinator(definition, new Runner().On("build", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "it did not build", output: JsonNode.Parse("{}"))), new RunnerFacts(), clock, records: new Inspected(records, Look)).EndsAsync(TestContext.Current.CancellationToken);
            }

            counted[size] = written;
        }

        _ = LinearWork.Grows(size => counted[size], Size, "the writes of an ending whose handlers' whens cannot be read, and the entries of its handlers they hold");
    }

    /// <summary>
    /// A visit made failed for its unread <c>when</c> as an ending's handlers are decided, the process ended before the
    /// ending's second write, has its failure decided once by the session that takes the run up, and the handler passed by
    /// after it is drawn: build fails, h1's <c>when</c> cannot be read - its visit made failed, its own record its raise - and the
    /// process ends as h2, which answers a success, would be drawn passed by. The next session decides h1's failure as its
    /// records leave it owed - its policy, <c>pause</c>, asks once - and decides the ending again, finding h1's visit made,
    /// its failure decided already, and drawing h2. Red where a raised visit is decided again as the ending's raise finds it
    /// unless its failure is still owed (FlowCoordinator.OwesItsDecision in RaiseFor): a second question about h1.
    /// </summary>
    [Fact]
    public async Task AVisitMadeFailedForItsWhen_BeforeTheEndingsSecondWrite_IsDecidedOnceByTheSessionThatTakesTheRunUp()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: orient
              - name: h1
                type: orient
                on: {step: build, outcome: failure}
                when: build.go
                onFailure: pause
              - name: h2
                type: orient
                on: {step: build, outcome: success}
            """);
        var runner = new Runner().On("build", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)", output: JsonNode.Parse("{}")));
        var (harness, layout, records, clock) = Records("r1", temp.Path, definition);
        var crashing = new CrashingRecords(records, _ => false, lands: false, picksStep: (instance, _) => instance == "h2");

        using (records)
        {
            _ = await TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: crashing).EndsAsync(TestContext.Current.CancellationToken);
            Assert.True(crashing.Ended);
        }

        // h1's visit made failed beside its raise owed, its failure owed; h2 still owed, never drawn.
        Assert.Equal(
            [new FlowHandlerState("h1", "owed"), new FlowHandlerState("h2", "owed")],
            harness.OrchestrationStore.ReadSpeltStepRecord(layout, layout.StepRecordFile("build"))!.Handlers);
        Assert.Equal(
            [("h1", nameof(FlowInstanceState.Failed), "owed")],
            harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Where(step => step.Instance.StartsWith('h')).Select(step => (step.Instance, step.State, step.Failure)));

        var again = new Runner();

        using (var resumedRecords = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var resumed = TestAdvice.Coordinator(definition, again, new RunnerFacts(), clock, records: resumedRecords, resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!));
            var end = await resumed.EndsAsync(TestContext.Current.CancellationToken);

            Assert.Equal(FlowRunStatus.Paused, end.Status);
            Assert.Empty(again.Started);
            Assert.Equal(["failure"], resumed.OpenQuestions.Select(question => question.Kind));
            Assert.Equal(
                (FlowInstanceState.Skipped, "not raised: 'build' ended failed"),
                (resumed.Instances["h2"].State, resumed.Instances["h2"].SkippedBecause));
        }
    }

    /// <summary>The run's records, each write passed on after the test has looked at the run it writes whole and the instance it is about, by their spellings.</summary>
    private sealed class Inspected(IFlowRecords inner, Action<FlowSnapshot, string?> look) : RecordsOver(inner)
    {
        /// <inheritdoc/>
        public override void Write(FlowChangeKind kind, FlowSnapshot snapshot, string? instance = null, string? from = null, string? to = null, int? attempt = null, string? detail = null)
        {
            look(snapshot.Said(), snapshot.Said(instance));
            base.Write(kind, snapshot, instance, from, to, attempt, detail);
        }
    }

    /// <summary>The run's records, made whole in <paramref name="directory"/> under run <paramref name="run"/>.</summary>
    private static (HarnessFactory Harness, OrchestratorLayout Layout, FlowRunRecords Records, ManualClock Clock) Records(string run, string directory, WorkflowDefinition definition)
    {
        var harness = new HarnessFactory();
        var store = new OrchestrationStore(harness.FileSystem, harness.Output);
        var layout = OrchestratorLayout.Of(new HarnessLayout(directory, directory), run);
        var clock = new ManualClock();

        return (harness, layout, new FlowRunRecords(harness.FileSystem, store, layout, FlowRunContext.Of(run, definition, startedAt: clock.GetUtcNow()), clock), clock);
    }

    /// <summary>An ending's record says what it owes and owes no longer: each handler owed, raised, then done, and the failure handled.</summary>
    [Fact]
    public async Task AnEndingsRecordSaysWhatItOwes_AndTheFailureHandled()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: orient
              - name: fix
                type: orient
                on: {step: build, outcome: failure}
            """);
        var runner = new Runner()
            .On("build", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)"))
            .On("fix", FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var (harness, layout, records, clock) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: records);

            _ = await coordinator.EndsAsync(TestContext.Current.CancellationToken);
        }

        var build = harness.OrchestrationStore.ReadSpeltStepRecord(layout, layout.StepRecordFile("build"));

        Assert.NotNull(build);
        Assert.Equal("fix", Assert.Single(build.Handlers ?? []).Handler);
        Assert.Equal("done", build.Handlers![0].State);
        Assert.Equal("fix", build.HandledBy);

        var flow = harness.OrchestrationStore.ReadFlow(layout);

        Assert.NotNull(flow);
        Assert.Null(flow.Redirects);
        Assert.Equal("fix", flow.Steps.Single(step => step.Is("build")).HandledBy);

        // The report says what handled the failure, apart from the steps passed over: the failed attempt by its id - the
        // step and its attempt - with its code, its error and the handler that took it.
        var left = FlowReports.Write(harness.FileSystem, new FlowRunReportSource(layout, flow), "done; 1 failure was handled: build, by fix", 0, clock.GetUtcNow());
        var report = harness.FileSystem.ReadAllText(layout.ReportFile).Replace("\r\n", "\n");

        Assert.EndsWith("\n## Errors\n\n- build@1, exit 20: leg 'windows' ended Red (20) (handled by fix)\n", report, StringComparison.Ordinal);
        Assert.Empty(left);
    }

    /// <summary>A redirect the run owes is written to flow.json before the first reset, and a pause that finds it owed leaves it to the resume to make.</summary>
    [Fact]
    public async Task ARedirectOwedIsWrittenBeforeTheFirstReset_AMadeOnceAtTheResume()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: work
                type: orient
              - name: round
                steps:
                  - name: member
                    type: orient
              - name: fix
                type: orient
                on: {step: work, outcome: failure}
                then: round
            """);
        var runner = new Runner()
            .On("work", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)"))
            .On("fix", FlowStepResult.Ended(passed: true, HarnessExit.Success));
        runner.Hold("member");
        var (harness, layout, records, clock) = Records("r1", temp.Path, definition);

        using (records)
        {
            var watched = new Watched(runner.Starts, records, snapshot => snapshot.Redirects is { Count: > 0 });
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: watched);
            var session = coordinator.RunAsync(TestContext.Current.CancellationToken);

            // The group is in flight when the handler ends done and names it: the redirect is owed, and nothing it
            // resets is cancelled.
            await watched.Seen;
            coordinator.RequestPause("interrupt");
            _ = runner.Release("member");
            var end = await coordinator.Ends(session);

            Assert.Equal(FlowRunStatus.Paused, end.Status);

            var owed = Assert.Single(harness.OrchestrationStore.ReadSpeltFlow(layout)?.Redirects ?? []);

            Assert.NotNull(owed);
            Assert.Equal("fix", owed.Handler);
            Assert.Equal("round", owed.Target);
            Assert.Contains("round", owed.Steps, StringComparer.Ordinal);

            // The resume makes what the pause found owed: the group's visit ended where it stood, and a new one begins.
            var done = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

            Assert.Equal(FlowRunStatus.Done, done.Status);
            Assert.Null(harness.OrchestrationStore.ReadSpeltFlow(layout)?.Redirects);
            Assert.Equal(FlowInstanceState.Done, coordinator.Instances["round"].State);
            Assert.Equal(FlowInstanceState.Done, coordinator.Instances["round+2"].State);
            Assert.Contains("round+2.member", ((Runner)runner).Started, StringComparer.Ordinal);
        }
    }

    /// <summary>A pause that finds a redirect owed leaves it to the resume to make - even a resume by another engine, from the records alone.</summary>
    [Fact]
    public async Task ARedirectOwedIsMadeByAResumeFromTheRecordsAlone()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: work
                type: orient
              - name: round
                steps:
                  - name: member
                    type: orient
              - name: fix
                type: orient
                on: {step: work, outcome: failure}
                then: round
            """);
        var runner = new Runner()
            .On("work", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)"))
            .On("fix", FlowStepResult.Ended(passed: true, HarnessExit.Success));
        runner.Hold("member");
        var (harness, layout, records, clock) = Records("r1", temp.Path, definition);

        using (records)
        {
            var watched = new Watched(runner.Starts, records, snapshot => snapshot.Redirects is { Count: > 0 });
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: watched);
            var session = coordinator.RunAsync(TestContext.Current.CancellationToken);

            // The redirect is owed once the handler has ended done and named the group in flight.
            await watched.Seen;
            coordinator.RequestPause("interrupt");
            _ = runner.Release("member");
            var end = await coordinator.Ends(session);

            Assert.Equal(FlowRunStatus.Paused, end.Status);
            Assert.Single(harness.OrchestrationStore.ReadSpeltFlow(layout)?.Redirects ?? []);
        }

        var taken = new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!);

        using (var again = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var resumed = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), clock, records: again, resume: taken);
            var done = await resumed.EndsAsync(TestContext.Current.CancellationToken);

            Assert.Equal(FlowRunStatus.Done, done.Status);
            Assert.Null(harness.OrchestrationStore.ReadSpeltFlow(layout)?.Redirects);
            Assert.Equal(FlowInstanceState.Done, resumed.Instances["round+2"].State);
            Assert.Contains("round+2.member", resumed.Instances.Keys, StringComparer.Ordinal);
        }
    }

    /// <summary>
    /// A session that takes a run up names its agents past every one the run's records hold, though no directory stands of
    /// them: the first session's agent, whose making wrote none here, keeps its name, and the second's is the next.
    /// </summary>
    [Fact]
    public async Task ARunTakenUp_NamesItsAgentsPastThoseItsRecordsHold()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: first
                type: create-agent
                agent: worker.md
              - name: between
                type: orient
                dependsOn: [first]
              - name: second
                type: create-agent
                agent: worker.md
                dependsOn: [between]
            """);
        var runner = new Runner();
        runner.Hold("between");
        var (harness, layout, records, clock) = Records("r1", temp.Path, definition);

        using (records)
        {
            var watched = new Watched(runner.Starts, records, snapshot => snapshot.Said().Steps.Any(step => step.Instance == "between" && step.State == FlowInstanceState.Running));
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: watched);
            var session = coordinator.RunAsync(TestContext.Current.CancellationToken);

            await watched.Seen;
            coordinator.RequestPause("interrupt");
            _ = runner.Release("between");
            _ = await coordinator.Ends(session);

            Assert.Equal("a1", coordinator.Instances["first"].Made);

            // The pause came before 'second' was drawn: the session made no instance of it, so no agent for it.
            Assert.DoesNotContain("second", coordinator.Instances.Keys);
        }

        Assert.False(harness.FileSystem.DirectoryExists(layout.AgentDirectory("a1")));
        var taken = new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!);

        using (var again = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var resumed = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), clock, records: again, resume: taken);
            _ = await resumed.EndsAsync(TestContext.Current.CancellationToken);

            Assert.Equal(("a1", "a2"), (resumed.Instances["first"].Made, resumed.Instances["second"].Made));
        }
    }

    /// <summary>
    /// A hard stop leaves a redirect owed as a pause does: one waiting on a member of its set still in flight is not made
    /// by the stop, and the resume - from the records alone - makes it: the target runs again exactly once, and the
    /// member the stop stopped never runs again beside its new visit.
    /// </summary>
    [Fact]
    public async Task AHardStop_LeavesARedirectOwed_TheResumeMakesIt_TheTargetRunningAgainOnce()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: implement
                type: orient
              - name: verify
                type: orient
                dependsOn: [implement]
              - name: slow
                type: orient
                dependsOn: [implement]
              - name: mend
                type: orient
                on: {step: verify, outcome: failure}
                then: implement
            """);
        var runner = new Runner()
            .On("verify", run => run.Visit == 1
                ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)")
                : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        runner.HoldHearingTheStop("slow");
        var (harness, layout, records, clock) = Records("r1", temp.Path, definition);

        using (records)
        {
            var watched = new Watched(runner.Starts, records, snapshot => snapshot.Redirects is { Count: > 0 });
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: watched);
            var session = coordinator.RunAsync(TestContext.Current.CancellationToken);

            // The redirect waits for slow, a member of its set in flight; the hard stop stops slow and makes nothing.
            await watched.Seen;
            coordinator.RequestStop();
            var end = await coordinator.Ends(session);

            Assert.Equal(FlowRunStatus.Stopped, end.Status);
            Assert.Equal("implement", Assert.Single(harness.OrchestrationStore.ReadSpeltFlow(layout)?.Redirects ?? []).Target);
        }

        var taken = new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!);
        var again = new Runner()
            .On("verify", run => FlowStepResult.Ended(passed: true, HarnessExit.Success));

        using (var records2 = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var resumed = TestAdvice.Coordinator(definition, again, new RunnerFacts(), clock, records: records2, resume: taken);
            var done = await resumed.EndsAsync(TestContext.Current.CancellationToken);

            Assert.Equal(FlowRunStatus.Done, done.Status);
            Assert.Equal(["implement+2", "verify+2", "slow+2"], again.Started);
            Assert.Equal(FlowInstanceState.Skipped, resumed.Instances["slow"].State);
            Assert.Null(harness.OrchestrationStore.ReadSpeltFlow(layout)?.Redirects);
        }
    }

    /// <summary>
    /// A crash right after a handler's failed end is written - its failure owed, the recovery its policy - leaves records
    /// the resume completes to the run the session would have made: the recovery takes the failure, the handler runs
    /// again as a new visit raised by the ending it answers, and that ending settles as the new visit ends - never what
    /// depends on the source failed as unable to start beside an ending that waits for ever. One outcome whether or not
    /// a crash fell between the two writes.
    /// </summary>
    [Fact]
    public async Task ACrashAfterAHandlersFailedEnd_TheResumeRecoversItAndRunsItAgain_AsTheSessionWould()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: mend
                  type: orient
            steps:
              - name: fold
                type: orient
              - name: reconcile
                type: orient
                on: {step: fold, outcome: failure}
                onFailure: recover
              - name: after
                type: orient
                dependsOn: [fold]
            """);
        var runner = new Runner()
            .On("fold", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)"))
            .On("reconcile", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "its own work ended failed"));
        var (harness, layout, records, clock) = Records("r1", temp.Path, definition);
        var crashing = new CrashingRecords(records, _ => false, picksStep: (instance, to) => instance == "reconcile" && to == nameof(FlowInstanceState.Failed));

        using (records)
        {
            _ = await TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: crashing).EndsAsync(TestContext.Current.CancellationToken);
            Assert.True(crashing.Ended);
        }

        // On disk: the handler's failure owed, and nothing after it.
        var flow = harness.OrchestrationStore.ReadSpeltFlow(layout)!;
        Assert.Equal(FlowStepRecord.NameOf(FlowFailure.Owed), flow.Steps.Single(step => step.Instance == "reconcile").Failure);
        Assert.DoesNotContain(flow.Steps, step => step.Instance is "recover" or "after");

        var taken = new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!);
        var again = new Runner();

        using (var resumedRecords = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var resumed = TestAdvice.Coordinator(definition, again, new RunnerFacts(), clock, records: resumedRecords, resume: taken);
            var end = await resumed.EndsAsync(TestContext.Current.CancellationToken);

            Assert.Equal(FlowRunStatus.Done, end.Status);
            Assert.Equal("done; 1 failure was handled: fold, by reconcile", end.Summary);
            Assert.Equal(["recover.mend", "reconcile+2", "after"], again.Started);
            Assert.Same(resumed.Instances["fold"], resumed.Instances["reconcile+2"].RaisedBy);
            Assert.Equal("reconcile", resumed.Instances["fold"].HandledBy);
        }
    }

    /// <summary>
    /// A handler that is a group whose failure stopped the run has not ended for the ending it answers - the resume goes
    /// on with it, as a group stands open over such a member - so the source is not counted handled when the run stops, and
    /// the resume takes the handler up where it stood, the visit that failed going on with its failed step run again, which
    /// the ending still waits on: what depends on the source starts once it has ended.
    /// </summary>
    [Fact]
    public async Task AGroupHandlerWhoseFailureStoppedTheRun_IsTakenUpByTheResume_ItsEndingWaitingOnIt()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: orient
              - name: fix
                on: {step: build, outcome: failure}
                onFailure: stop
                steps:
                  - name: attempt
                    type: orient
              - name: after
                type: orient
                dependsOn: [build]
            """);
        var runner = new Runner()
            .On("build", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)"))
            .On("attempt", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "its own work ended failed"));
        var (harness, layout, records, clock) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: records);
            var stopped = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

            Assert.Equal(FlowRunStatus.Failed, stopped.Status);
            Assert.Equal("failed; 1 step failed: fix", stopped.Summary);
            Assert.Equal(["build", "fix.attempt"], runner.Started);
            Assert.Null(coordinator.Instances["build"].HandledBy);
        }

        var taken = new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!);
        var again = new Runner();

        using (var resumedRecords = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var resumed = TestAdvice.Coordinator(definition, again, new RunnerFacts(), clock, records: resumedRecords, resume: taken);
            var end = await resumed.EndsAsync(TestContext.Current.CancellationToken);

            Assert.Equal(FlowRunStatus.Done, end.Status);
            Assert.Equal("done; 1 failure was handled: build, by fix", end.Summary);
            Assert.Equal(["fix.attempt", "after"], again.Started);
            Assert.Same(resumed.Instances["build"], resumed.Instances["fix"].RaisedBy);
            Assert.Equal(FlowInstanceState.Done, resumed.Instances["fix"].State);
            Assert.DoesNotContain("fix+2", resumed.Instances.Keys);
        }
    }

    /// <summary>
    /// A resume beside an open question is not refused where the group handler it raises again, which failed by itself - its
    /// until could not be read - and stopped the run, has members that all end as they are drawn: the start makes the schedule's whole round over what it freed - the
    /// members drawn and skipped by their when, the group ended, its ending settled - and what depends on the source, which
    /// that ending frees, is a step that starts, as it is in every pass. A round that drew and never ended a group would
    /// find nothing to start and refuse the run where it can go on.
    /// </summary>
    [Fact]
    public async Task AResumeBesideAQuestion_WhoseRaisedAgainGroupEndsAsItIsDrawn_RunsWhatThatEndingFrees()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: asker
                type: pause
                question: what now?
                options: [stay, go]
              - name: build
                type: orient
              - name: fix
                on: {step: build, outcome: failure}
                onFailure: stop
                repeat:
                  until: visit == 2 || attempt.go
                  maxIterations: 2
                steps:
                  - name: attempt
                    type: orient
                    when: visit == 1
              - name: after
                type: orient
                dependsOn: [build]
            """);
        var runner = new Runner()
            .On("build", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)"))
            .On("attempt", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse("{}")));
        var (harness, layout, records, clock) = Records("r1", temp.Path, definition);

        using (records)
        {
            // The first visit of the handler reads its visit 1, runs its attempt, and cannot read its until: the run stops beside the question.
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: records);
            _ = await coordinator.EndsAsync(TestContext.Current.CancellationToken);
            Assert.Equal(["build", "fix#1.attempt"], runner.Started);
            Assert.Equal(FlowFailure.EndedRun, coordinator.Instances["fix"].Failure);
            Assert.Equal("asker", Assert.Single(coordinator.OpenQuestions).AskedBy(coordinator));
        }

        var taken = new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!);
        var again = new Runner();

        using (var resumedRecords = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            // The resume raises the handler again: its second visit's attempt is skipped as it is drawn, the visit ends, the
            // failure is handled by it, and what depends on build runs beside the question still open.
            var resumed = TestAdvice.Coordinator(definition, again, new RunnerFacts(), clock, records: resumedRecords, resume: taken);
            _ = await resumed.EndsAsync(TestContext.Current.CancellationToken);

            Assert.Equal(["after"], again.Started);
            Assert.Equal((FlowInstanceState.Skipped, "its when read false"), (resumed.Instances["fix+2#1.attempt"].State, resumed.Instances["fix+2#1.attempt"].SkippedBecause));
            Assert.Equal((FlowInstanceState.Done, "fix"), (resumed.Instances["fix+2"].State, resumed.Instances["build"].HandledBy));
            Assert.Equal("asker", Assert.Single(resumed.OpenQuestions).AskedBy(resumed));
        }
    }

    /// <summary>
    /// A group that fails leaves each step of it not drawn one record that it never ran, its handlers' among them: one whose
    /// source was not drawn follows it, and a handler of that one too; and one whose source is still at work is left to that
    /// ending, which raises it - its one visit, the first - or passes it by. Red where a handler its source's record drew is
    /// drawn again (FlowCoordinator.NotRunTheUndrawn), or one whose source is at work is not left to it
    /// (FlowCoordinator.LeftToTheirSources).
    /// </summary>
    /// <param name="fails">Whether the step at work as the group fails ends failed.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AGroupThatFails_LeavesEachOfItsHandlersOneRecord(bool fails)
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: stage
                onFailure: continue
                steps:
                  - name: first
                    type: orient
                  - name: second
                    type: orient
                    dependsOn: [first]
                  - name: follows
                    type: orient
                    on: {step: second, outcome: failure}
                  - name: after
                    type: orient
                    on: {step: follows, outcome: failure}
                  - name: work
                    type: orient
                  - name: mend
                    type: orient
                    on: {step: work, outcome: failure}
                    maxVisits: 1
            """);
        var cancel = TestContext.Current.CancellationToken;
        var failure = FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)");
        var runner = new Runner();
        var work = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner.On("first", failure).OnAsync("work", _ => work.Hand());
        FlowCoordinator coordinator;

        using var temp = new TempDirectory();
        var (_, _, records, clock) = Records("r1", temp.Path, definition);

        using (records)
        {
            var watched = new Watched(runner.Starts, records, snapshot => snapshot.Steps.Any(step => step.Instance == "stage.second" && step.State == FlowInstanceState.NotRun));

            coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: watched);

            var session = coordinator.RunAsync(cancel);

            await watched.Seen;
            work.SetResult(fails ? failure : FlowStepResult.Ended(passed: true, HarnessExit.Success));

            var end = await coordinator.Ends(session);

            Assert.Equal(FlowRunStatus.Done, end.Status);
        }

        Assert.Equal(
            [
                ("stage", FlowInstanceState.Failed),
                ("stage.after", FlowInstanceState.NotRun),
                ("stage.first", FlowInstanceState.Failed),
                ("stage.follows", FlowInstanceState.NotRun),
                ("stage.mend", fails ? FlowInstanceState.Done : FlowInstanceState.Skipped),
                ("stage.second", FlowInstanceState.NotRun),
                ("stage.work", fails ? FlowInstanceState.Failed : FlowInstanceState.Done),
            ],
            coordinator.Instances.Values.Select(instance => (instance.Spelling, instance.State)).OrderBy(instance => instance.Spelling, StringComparer.Ordinal));
        Assert.Equal(
            ["'second': 'stage.first' failed and its group took the failure", "'second': 'stage.first' failed and its group took the failure"],
            new[] { "stage.follows", "stage.after" }.Select(instance => coordinator.Instances[instance].NotRunBecause));
        Assert.Equal(fails ? ["first", "work", "mend"] : ["first", "work"], runner.Started.Select(instance => instance["stage.".Length..]));
    }

    /// <summary>
    /// The ending of a handler is rebuilt by the resume as any ending is: a handler whose failure its own handler takes
    /// has ended for its source only once that ending settles, so a stop while the second handler runs leaves both endings
    /// waiting, and the resume rebuilds each from its source's record - the second handler runs again, the first's
    /// failure is handled, and the first source settles with it - never what depends on the first source failed as unable
    /// to start beside an ending nothing rebuilt.
    /// </summary>
    [Fact]
    public async Task AHandlersOwnEnding_IsRebuiltByTheResume_AndSettlesTheEndingItAnswers()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: orient
              - name: fix
                type: orient
                on: {step: build, outcome: failure}
              - name: mend
                type: orient
                on: {step: fix, outcome: failure}
              - name: after
                type: orient
                dependsOn: [build]
            """);
        var runner = new Runner()
            .On("build", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)"))
            .On("fix", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "its own work ended failed"));
        runner.HoldHearingTheStop("mend");
        var (harness, layout, records, clock) = Records("r1", temp.Path, definition);

        using (records)
        {
            var watched = new Watched(runner.Starts, records, snapshot => snapshot.Steps.Any(step => step.Instance == "mend" && step.State == FlowInstanceState.Running));
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: watched);
            var session = coordinator.RunAsync(TestContext.Current.CancellationToken);

            await watched.Seen;
            coordinator.RequestStop();
            var stopped = await coordinator.Ends(session);

            Assert.Equal(FlowRunStatus.Stopped, stopped.Status);
            Assert.Equal(["build", "fix", "mend"], runner.Started);
            Assert.Null(coordinator.Instances["build"].HandledBy);
        }

        var taken = new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!);
        var again = new Runner();

        using (var resumedRecords = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var resumed = TestAdvice.Coordinator(definition, again, new RunnerFacts(), clock, records: resumedRecords, resume: taken);
            var end = await resumed.EndsAsync(TestContext.Current.CancellationToken);

            Assert.Equal(FlowRunStatus.Done, end.Status);
            Assert.Equal("done; 2 failures were handled: build, by fix, fix, by mend", end.Summary);
            Assert.Equal(["mend", "after"], again.Started);
        }
    }

    /// <summary>
    /// A raise a handler's own ending owes is made by the resume as any ending's is: a handler that ends done while a
    /// pause records what it left running is written owing its own handler, raises nothing then, and the session that
    /// goes on - another engine, from the records alone - raises it once, never leaving it unraised for ever.
    /// </summary>
    [Fact]
    public async Task ARaiseAHandlersEndingOwesAtAPause_IsMadeByTheResume()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: orient
              - name: fix
                type: orient
                on: {step: build, outcome: failure}
              - name: note
                type: orient
                on: {step: fix, outcome: success}
              - name: after
                type: orient
                dependsOn: [build]
            """);
        var runner = new Runner()
            .On("build", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)"));
        runner.Hold("fix");
        var (harness, layout, records, clock) = Records("r1", temp.Path, definition);

        using (records)
        {
            var watched = new Watched(runner.Starts, records, snapshot => snapshot.Steps.Any(step => step.Instance == "fix" && step.State == FlowInstanceState.Running));
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: watched);
            var session = coordinator.RunAsync(TestContext.Current.CancellationToken);

            await watched.Seen;
            coordinator.RequestPause("interrupt");
            _ = runner.Release("fix");
            var paused = await coordinator.Ends(session);

            Assert.Equal(FlowRunStatus.Paused, paused.Status);
            Assert.Equal(["build", "fix"], runner.Started);
            Assert.Equal(
                new FlowHandlerState("note", "owed"),
                Assert.Single(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "fix").Handlers ?? []));
        }

        var taken = new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!);
        var again = new Runner();

        using (var resumedRecords = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var resumed = TestAdvice.Coordinator(definition, again, new RunnerFacts(), clock, records: resumedRecords, resume: taken);
            var end = await resumed.EndsAsync(TestContext.Current.CancellationToken);

            Assert.Equal(FlowRunStatus.Done, end.Status);
            Assert.Equal(["after", "note"], again.Started.Order(StringComparer.Ordinal));
            Assert.Same(resumed.Instances["fix"], resumed.Instances["note"].RaisedBy);
            Assert.Equal(FlowInstanceState.Done, resumed.Instances["note"].State);
        }
    }

    /// <summary>
    /// A group handler answered retry between sessions has its new visit, raised by the ending it answers, in the run's
    /// records; a resume that takes the run up from them rebuilds that ending waiting on the new visit - the one reading
    /// of an ending's handlers, the newest visit raised for it - never on the failed one it replaced, which a resume reads
    /// back unsettled and would hold the ending for ever.
    /// </summary>
    [Fact]
    public async Task AGroupHandlersRetryInTheRecords_IsWhatTheResumesRebuiltEndingWaitsOn()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: orient
              - name: fix
                on: {step: build, outcome: failure}
                onFailure: pause
                steps:
                  - name: attempt
                    type: orient
              - name: after
                type: orient
                dependsOn: [build]
            """);
        var runner = new Runner()
            .On("build", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)"))
            .On("attempt", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "its own work ended failed"));
        var (harness, layout, records, clock) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: records);
            var paused = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

            Assert.Equal(FlowRunStatus.Paused, paused.Status);
            Assert.True(coordinator.TryAnswer(Assert.Single(coordinator.OpenQuestions).Id, "retry", out var problem), problem);
        }

        // The new visit is in the records, raised by build, its block not begun running yet.
        var written = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "fix+2");
        Assert.Equal((nameof(FlowInstanceState.Running), "build"), (written.State, written.RaisedBy));

        var taken = new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!);
        var again = new Runner();

        using (var resumedRecords = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var resumed = TestAdvice.Coordinator(definition, again, new RunnerFacts(), clock, records: resumedRecords, resume: taken);
            var end = await resumed.EndsAsync(TestContext.Current.CancellationToken);

            Assert.Equal(FlowRunStatus.Done, end.Status);
            Assert.Equal("done; 1 failure was handled: build, by fix", end.Summary);
            Assert.Equal(["fix+2.attempt", "after"], again.Started);
            Assert.Equal(FlowInstanceState.Failed, resumed.Instances["fix"].State);
        }
    }

    /// <summary>
    /// Which attempt's ending raised a handler's visit is in that visit's own record, so a resume reads the raise as the
    /// session that made it held it: a source run again as a new attempt, its failure asking at the handler's bound when
    /// the session ends, is taken up by another engine from the records alone, and the answer raises the handler anew for
    /// the new attempt's ending - its next visit, which runs - never the visit the earlier attempt's ending raised.
    /// </summary>
    [Fact]
    public async Task ARaisesAttemptIsInItsRecord_TheResumeRaisesTheHandlerAnewForANewAttemptsEnding()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: orient
                onFailure: pause
              - name: note
                type: orient
                on: {step: build, outcome: failure}
                when: build.go
                onFailure: continue
              - name: fix
                type: orient
                on: {step: build, outcome: failure}
                maxVisits: 1
                then: build
              - name: after
                type: orient
                dependsOn: [build]
            """);
        var cancel = TestContext.Current.CancellationToken;
        var asked = 0;
        var runner = new Runner()
            .On("build", (FlowStepRun _) => FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)", output: JsonNode.Parse(++asked == 3 ? """{"go": true}""" : "{}")));
        var (harness, layout, records, clock) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: records);

            foreach (var (kind, answer) in new[] { ("visitBound", "fail"), ("failure", "retry") })
            {
                _ = await coordinator.EndsAsync(cancel);
                Assert.True(coordinator.TryAnswer(Assert.Single(coordinator.OpenQuestions, question => question.Kind == kind).Id, answer, out var problem), problem);
            }

            var paused = await coordinator.EndsAsync(cancel);
            Assert.Equal(FlowRunStatus.Paused, paused.Status);
            Assert.Equal(["build", "fix", "build+2", "build+2"], runner.Started);
        }

        // On disk: the visit the first attempt's ending raised says so, and the second attempt's ending asks at the bound.
        Assert.Equal(("build+2", 1), (harness.OrchestrationStore.ReadSpeltStepRecord(layout, layout.StepRecordFile("note+2"))!.RaisedBy, harness.OrchestrationStore.ReadSpeltStepRecord(layout, layout.StepRecordFile("note+2"))!.RaisedByAttempt));
        Assert.Equal(2, harness.OrchestrationStore.ReadSpeltStepRecord(layout, layout.StepRecordFile("build+2"))!.Attempt);

        var taken = new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!);
        var again = new Runner();

        using (var resumedRecords = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var resumed = TestAdvice.Coordinator(definition, again, new RunnerFacts(), clock, records: resumedRecords, resume: taken);
            var bound = Assert.Single(resumed.OpenQuestions);
            Assert.Equal(("visitBound", "build+2"), (bound.Kind, bound.AskedBy(resumed)));
            Assert.True(resumed.TryAnswer(bound.Id, "accept", out var problem), problem);
            var end = await resumed.EndsAsync(cancel);

            Assert.Equal(FlowRunStatus.Done, end.Status);
            Assert.Equal(["note+3", "after"], again.Started);
            Assert.Equal((FlowInstanceState.Done, 2), (resumed.Instances["note+3"].State, resumed.Instances["note+3"].RaisedByAttempt));
            Assert.Equal("note", resumed.Instances["build+2"].HandledBy);
        }

        Assert.Equal(2, harness.OrchestrationStore.ReadSpeltStepRecord(layout, layout.StepRecordFile("note+3"))!.RaisedByAttempt);
    }

    /// <summary>
    /// The rerun a visit of the recovery that ended done owes the step it put right is decided from the records: a crash
    /// right after the visit's done record leaves the rerun owed - no redirect of it in the records, the step still its
    /// scope's visit - and the resume decides it, the step running again as a new visit and what depends on it after; a
    /// crash right after the redirect's own record leaves the rerun made, and the resume makes it once - never a second
    /// redirect beside the one the records hold.
    /// </summary>
    [Theory]
    [InlineData("the visit's done record")]
    [InlineData("the redirect's record")]
    public async Task ARecoveryDonesRerunOfAStep_IsDecidedFromTheRecords_TheResumeMakingItOnce(string crashAfter)
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: mend
                  type: orient
            steps:
              - name: build
                type: orient
                onFailure: recover
              - name: after
                type: orient
                dependsOn: [build]
            """);
        var runner = new Runner().On("build", (FlowStepRun run) => run.Visit == 1
            ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)")
            : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var (harness, layout, records, clock) = Records("r1", temp.Path, definition);
        var crashing = crashAfter == "the redirect's record"
            ? new CrashingRecords(records, _ => false, picksRun: run => run.Redirects?.Any(redirect => redirect.Handler == "recover") == true)
            : new CrashingRecords(records, _ => false, picksStep: (instance, to) => instance == "recover" && to == nameof(FlowInstanceState.Done));
        var cancel = TestContext.Current.CancellationToken;

        using (records)
        {
            _ = await TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: crashing).EndsAsync(cancel);
            Assert.True(crashing.Ended);
        }

        // On disk: the visit done, the step it put right failed and its scope's visit still, and no new visit of it.
        var flow = harness.OrchestrationStore.ReadSpeltFlow(layout)!;
        Assert.Equal(nameof(FlowInstanceState.Done), flow.Steps.Single(step => step.Instance == "recover").State);
        Assert.Equal(crashAfter == "the redirect's record" ? new[] { "recover" } : [], (flow.Redirects ?? []).Select(redirect => redirect.Handler));
        Assert.DoesNotContain(flow.Steps, step => step.Instance is "build+2" or "after");

        var taken = new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!);
        var again = new Runner().On("build", FlowStepResult.Ended(passed: true, HarnessExit.Success));

        using (var resumedRecords = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var resumed = TestAdvice.Coordinator(definition, again, new RunnerFacts(), clock, records: resumedRecords, resume: taken);
            var end = await resumed.EndsAsync(cancel);

            Assert.Equal(FlowRunStatus.Done, end.Status);
            Assert.Equal(["build+2", "after"], again.Started);
            Assert.Equal("recover", resumed.Said(resumed.Instances["build"].LeftBy));
            Assert.DoesNotContain(resumed.Instances.Keys, id => id == "build+3");
        }

        // One redirect decided over the whole run, by whichever session made it: none beside the one the records held.
        Assert.Equal(
            ["the run is sent to 'build' by 'recover'"],
            SpeltRun.ReadEvents(layout).Events.Select(read => read.Detail).Where(detail => detail?.StartsWith("the run is sent to ", StringComparison.Ordinal) == true));
    }

    /// <summary>
    /// The state's writes failing from the one that drops a redirect with the visit another leaves, and every other write
    /// going through: the question the dropped redirect asked is withdrawn only once a state without it is written
    /// (FlowRunRecords.WaitForTheState), and no record says a visit left before then, so the disk holds both redirects, the
    /// question open. The session that takes the run up makes the first and drops the other with its question, as the one
    /// before would have. Red where the withdrawal is written all the same: the take-up refuses the run for good.
    /// </summary>
    [Fact]
    public async Task ARedirectDroppedAsTheStateCannotBeWritten_KeepsItsQuestionOpen_AndTheNextSessionDropsBoth()
    {
        using var temp = new TempDirectory();
        var definition = Parse(LeavingAnAskingHandler);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new Runner()
            .On("watch", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)"))
            .On("check", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)"));
        runner.Hold("fix");
        var (harness, layout, records, clock) = Records("r1", temp.Path, definition);
        records.Dispose();
        var files = RedirectsHeld.OnceNoneAsks(harness.FileSystem);

        using (var failing = new FlowRunRecords(files, new OrchestrationStore(files, harness.Output), layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var watched = new Watched(runner.Starts, failing, run => run.Redirects?.Any(redirect => redirect.Handler == "back") == true);
            watched.Once(() => runner.Release("fix"));
            var met = await Assert.ThrowsAnyAsync<Exception>(async () => await TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: watched).EndsAsync(cancel));
            Assert.Contains(files.Failure, KnownCauses.EachKept(met));
        }

        Assert.Equal(["back", "work.fix"], harness.OrchestrationStore.ReadSpeltFlow(layout)!.Redirects!.Select(redirect => redirect.Handler));
        Assert.Equal("open", Asked().State);

        var again = new Runner();

        using (var resumedRecords = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var resumed = TestAdvice.Coordinator(definition, again, new RunnerFacts(), clock, records: resumedRecords, resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!));
            var end = await resumed.EndsAsync(cancel);

            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
            Assert.Equal(["work+2.check", "work+2.slow"], again.Started);
            Assert.Null(resumed.Instances["make"].LeftBy);
        }

        Assert.Equal("withdrawn", Asked().State);

        FlowQuestionEntry Asked() => Assert.Single(harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Questions, question => question.Kind == "openAgents");
    }

    /// <summary>A handler in a group another handler's redirect resets, whose own redirect would leave an agent open.</summary>
    private const string LeavingAnAskingHandler = """
        name: flow
        steps:
          - name: make
            steps:
              - name: worker
                type: create-agent
                agent: maker
          - name: work
            dependsOn: [make]
            steps:
              - name: check
                type: orient
              - name: fix
                type: orient
                on: {step: check, outcome: failure}
                then: make
              - name: slow
                type: orient
                dependsOn: [check]
          - name: watch
            type: orient
            dependsOn: [make]
          - name: back
            type: orient
            on: {step: watch, outcome: failure}
            then: work
        """;

    /// <summary>
    /// A redirect whose handler an earlier redirect leaves goes with that visit, dropped with the question it asks: the
    /// handler <c>fix</c>, in the group <c>work</c> another handler's redirect resets, ends while that redirect waits for
    /// quiet, and its own redirect back to <c>make</c> - which would leave the agent that group made open - asks; the earlier
    /// redirect is then made, and leaving <c>fix</c> drops its redirect and withdraws the question, in that order - never a
    /// redirect left owed asking a question withdrawn, which would hold it and everything it holds back for ever in the
    /// session, and be made from a visit the run left at a resume, resetting <c>make</c> and what depends on it. The new
    /// visit of <c>work</c> runs and the run ends done, whether in the session or across a resume.
    /// </summary>
    [Theory]
    [InlineData("in the session")]
    [InlineData("across a resume")]
    public async Task ARedirectWhoseHandlerAnEarlierRedirectLeaves_IsDroppedWithItsQuestion_AndNeverMade(string where)
    {
        using var temp = new TempDirectory();
        var definition = Parse(LeavingAnAskingHandler);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new Runner()
            .On("watch", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)"))
            .On("check", run => run.Spelling == "work.check"
                ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)")
                : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        runner.Hold("fix");
        var (harness, layout, records, clock) = Records("r1", temp.Path, definition);

        // Across a resume the process ends at the write that says back's redirect made: work left, the redirect gone.
        IFlowRecords written = where == "in the session"
            ? records
            : new CrashingRecords(records, _ => false, picksRun: run => run.Steps.Any(step => step is { Instance: "work", LeftBy: "back" }) && run.Redirects?.Any(redirect => redirect.Handler == "back") != true);

        using (records)
        {
            // fix ends once back's redirect to work is owed, waiting for fix to end.
            var watched = new Watched(runner.Starts, written, run => run.Redirects?.Any(redirect => redirect.Handler == "back") == true);
            watched.Once(() => runner.Release("fix"));
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: watched);
            var ended = await coordinator.EndsAsync(cancel);

            Assert.True(FlowRunStatus.Done == ended.Status, ended.Summary);
            Assert.Equal("back", coordinator.Said(coordinator.Instances["work"].LeftBy));
            Assert.Null(coordinator.Instances["make"].LeftBy);
            Assert.True(written is not CrashingRecords crashing || crashing.Ended);
        }

        // On disk: fix's redirect was dropped and its question withdrawn - one fact, gone together.
        var flow = harness.OrchestrationStore.ReadFlow(layout)!;
        Assert.True(flow.Redirects is null or []);
        var asked = Assert.Single(harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Questions, question => question.Kind == "openAgents");
        Assert.Equal(("withdrawn", "work.fix"), (asked.State, asked.RaisedBy?.Step));

        if (where == "across a resume")
        {
            var again = new Runner();

            using (var resumedRecords = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
            {
                var resumed = TestAdvice.Coordinator(definition, again, new RunnerFacts(), clock, records: resumedRecords, resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!));
                var end = await resumed.EndsAsync(cancel);

                Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
                Assert.Equal(["work+2.check", "work+2.slow"], again.Started);
                Assert.Null(resumed.Instances["make"].LeftBy);
            }
        }

        // make was never reset: no redirect but back's was ever made.
        Assert.Equal(
            ["the run was sent to 'work', resetting 1 of its scope"],
            SpeltRun.ReadEvents(layout).Events.Select(read => read.Detail).Where(detail => detail?.StartsWith("the run was sent to ", StringComparison.Ordinal) == true));
    }

    /// <summary>
    /// The rerun a visit of the recovery that ended done owes a handler it put right is decided from the records too: a
    /// crash right after the visit's done record leaves the handler's failed visit the newest raised for the ending it
    /// answers, and the resume raises it again - a new visit naming the same source, which that ending waits on, the
    /// failure it answers handled once it has ended; a crash right after the new visit's first record leaves the rerun
    /// made, and the resume raises nothing more - the new visit runs, once.
    /// </summary>
    [Theory]
    [InlineData("the visit's done record")]
    [InlineData("the new visit's record")]
    public async Task ARecoveryDonesRerunOfAHandler_IsDecidedFromTheRecords_TheResumeMakingItOnce(string crashAfter)
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: mend
                  type: orient
            steps:
              - name: fold
                type: orient
              - name: reconcile
                type: orient
                on: {step: fold, outcome: failure}
                onFailure: recover
              - name: after
                type: orient
                dependsOn: [fold]
            """);
        var runner = new Runner()
            .On("fold", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)"))
            .On("reconcile", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "its own work ended failed"));
        var (harness, layout, records, clock) = Records("r1", temp.Path, definition);
        var crashing = crashAfter == "the new visit's record"
            ? new CrashingRecords(records, _ => false, picksStep: (instance, _) => instance == "reconcile+2")
            : new CrashingRecords(records, _ => false, picksStep: (instance, to) => instance == "recover" && to == nameof(FlowInstanceState.Done));
        var cancel = TestContext.Current.CancellationToken;

        using (records)
        {
            _ = await TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: crashing).EndsAsync(cancel);
            Assert.True(crashing.Ended);
        }

        var flow = harness.OrchestrationStore.ReadSpeltFlow(layout)!;
        Assert.Equal(nameof(FlowInstanceState.Done), flow.Steps.Single(step => step.Instance == "recover").State);
        Assert.Equal(crashAfter == "the new visit's record" ? new[] { "reconcile+2" } : [], flow.Steps.Where(step => step.Instance == "reconcile+2").Select(step => step.Instance));
        Assert.DoesNotContain(flow.Steps, step => step.Instance == "after");

        var taken = new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!);
        var again = new Runner();

        using (var resumedRecords = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var resumed = TestAdvice.Coordinator(definition, again, new RunnerFacts(), clock, records: resumedRecords, resume: taken);
            var end = await resumed.EndsAsync(cancel);

            Assert.Equal(FlowRunStatus.Done, end.Status);
            Assert.Equal("done; 1 failure was handled: fold, by reconcile", end.Summary);
            Assert.Equal(["reconcile+2", "after"], again.Started);
            Assert.Same(resumed.Instances["fold"], resumed.Instances["reconcile+2"].RaisedBy);
            Assert.DoesNotContain(resumed.Instances.Keys, id => id == "reconcile+3");
        }
    }

    /// <summary>
    /// A handler raised for an ending that a failure's stop left NotRun - it never started, held nothing and wrote nothing
    /// but its place in its source's ending - is put back by the resume that goes on with no failure standing to stop it,
    /// under the same id and raised by the same ending, which already waits on it: it runs, the failure it answers is
    /// handled, and what depends on that step starts - never an ending waiting for ever on a visit nothing makes again, and
    /// what depends on its source failed as unable to start at every resume.
    /// </summary>
    [Fact]
    public async Task AHandlerAStopLeftNotRun_IsPutBackByTheResume_AndTheEndingItAnswersSettles()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: orient
              - name: lint
                type: orient
              - name: fix
                type: orient
                on: {step: build, outcome: failure}
              - name: after
                type: orient
                dependsOn: [build]
            """);
        var cancel = TestContext.Current.CancellationToken;
        var (harness, layout, records, clock) = Records("r1", temp.Path, definition);
        var runner = new Runner();
        var watched = new Watched(runner.Starts, records, snapshot => snapshot.Steps.Any(step => step is { Instance: "lint", State: FlowInstanceState.Failed }));

        // lint's failure stops the run while build still runs: build's failure then raises fix, which the stop leaves NotRun.
        _ = runner
            .On("lint", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)"))
            .OnAsync("build", async _ =>
            {
                await watched.Seen;
                return FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)");
            });

        using (records)
        {
            var stopped = await TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: watched).EndsAsync(cancel);
            Assert.Equal(FlowRunStatus.Failed, stopped.Status);
        }

        var fix = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "fix");
        Assert.Equal((nameof(FlowInstanceState.NotRun), nameof(FlowNotRunCause.RunEnded), "build"), (fix.State, fix.NotRunCause, fix.RaisedBy));
        Assert.Equal([new FlowHandlerState("fix", "raised")], harness.OrchestrationStore.ReadSpeltStepRecord(layout, layout.StepRecordFile("build"))!.Handlers);

        var taken = new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!);
        var again = new Runner();

        using (var resumedRecords = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var resumed = TestAdvice.Coordinator(definition, again, new RunnerFacts(), clock, records: resumedRecords, resume: taken);
            var end = await resumed.EndsAsync(cancel);

            Assert.Equal(FlowRunStatus.Done, end.Status);
            Assert.Equal("done; 1 failure was handled: build, by fix", end.Summary);
            Assert.Equal(["lint", "fix", "after"], again.Started);
            var putBack = resumed.Instances["fix"];
            Assert.Equal((FlowInstanceState.Done, 1, 1), (putBack.State, putBack.Visit, putBack.RaisedByAttempt));
            Assert.Same(resumed.Instances["build"], putBack.RaisedBy);
            Assert.DoesNotContain(resumed.Instances.Keys, id => id == "fix+2");
        }
    }

    /// <summary>
    /// A handler that is a group opens as any group does, by what it declares: one over a list runs its steps once for each
    /// item of it, and the ending it answers is settled as the last ends - or at once, over a list of nothing. Red where an
    /// ending opens a group it raises as a block whatever it declares, which runs its steps once, for no item
    /// (FlowCoordinator.RaiseVisit).
    /// </summary>
    /// <param name="list">The list it goes over.</param>
    /// <param name="mended">The steps of it that run.</param>
    [Theory]
    [InlineData("two", new[] { "fix[0].mend", "fix[1].mend" })]
    [InlineData("none", new string[0])]
    public async Task AHandlerOverAList_RunsItsStepsForEachItemOfIt_AndItsEndingIsSettledWithThem(string list, string[] mended)
    {
        var definition = Parse($$"""
            name: flow
            steps:
              - name: plan
                type: orient
              - name: build
                type: orient
                dependsOn: [plan]
              - name: fix
                on: {step: build, outcome: failure}
                forEach: plan.{{list}}
                steps:
                  - name: mend
                    type: orient
              - name: after
                type: orient
                dependsOn: [build]
            """);
        var runner = new Runner()
            .On("plan", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse("""{"two": ["one", "two"], "none": []}""")))
            .On("build", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)"));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        Assert.Equal(["plan", "build", .. mended, "after"], runner.Started);
        Assert.Equal((FlowInstanceState.Done, "fix"), (coordinator.Instances["fix"].State, coordinator.Instances["build"].HandledBy));
    }

    /// <summary>
    /// A step of a handler that is a group reads what raised the handler as <c>source</c> whatever the group is - a block, one
    /// over a list, one that repeats - and in a group inside it as in its own place. Red where a step in an item or an
    /// iteration is told of no ending, since neither was raised by one itself (FlowCoordinator.RaisedGroupOf).
    /// </summary>
    /// <param name="shape">What the handler says of how it runs.</param>
    /// <param name="scope">The scope its steps stand in.</param>
    [Theory]
    [InlineData("maxVisits: 1", "fix")]
    [InlineData("forEach: plan.one", "fix[0]")]
    [InlineData("repeat: {until: mend.sound, maxIterations: 2}", "fix#1")]
    public async Task AStepOfAGroupHandler_ReadsWhatRaisedIt_InAnItemAndInAnIterationToo(string shape, string scope)
    {
        var definition = Parse($$"""
            name: flow
            steps:
              - name: plan
                type: orient
              - name: build
                type: orient
                dependsOn: [plan]
              - name: fix
                on: {step: build, outcome: failure}
                {{shape}}
                steps:
                  - name: mend
                    type: orient
                    when: source.step == 'build'
                  - name: within
                    dependsOn: [mend]
                    steps:
                      - name: check
                        type: orient
                        when: source.step == 'build' && visit == 1
            """);
        var runner = new Runner()
            .On("plan", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse("""{"one": ["one"]}""")))
            .On("build", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)"))
            .On("mend", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse("""{"sound": true}""")));
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock());

        var end = await coordinator.EndsAsync(TestContext.Current.CancellationToken);

        Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        Assert.Equal(["plan", "build", $"{scope}.mend", $"{scope}.within.check"], runner.Started);
    }

    /// <summary>
    /// A repeat's visit whose own record is all the process wrote of its opening - running, no iteration of it recorded -
    /// makes its first iteration in the session that takes the run up, goes round as it would have, and what depends on it
    /// runs. Red where the resume leaves it holding none, with nothing of it that would ever run or end
    /// (FlowCoordinator.CompleteWhatTheSessionBeforeLeftAsync).
    /// </summary>
    [Fact]
    public async Task ARepeatsVisitTheProcessEndedInAsItOpened_MakesItsFirstIterationAtTheResume()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: round
                repeat:
                  until: check.go
                  maxIterations: 2
                steps:
                  - name: check
                    type: orient
              - name: after
                type: orient
                dependsOn: [round]
            """);
        var cancel = TestContext.Current.CancellationToken;
        var passes = FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse("""{"go": true}"""));
        var (harness, layout, records, clock) = Records("r1", temp.Path, definition);

        using (records)
        {
            var cutting = new CrashingRecords(records, _ => false, picksStep: (instance, to) => instance == "round" && to == nameof(FlowInstanceState.Running));
            _ = await TestAdvice.Coordinator(definition, new Runner().On("check", passes), new RunnerFacts(), clock, records: cutting).EndsAsync(cancel);
            Assert.True(cutting.Ended, "the process ended where the test put its end");
        }

        Assert.Equal([("round", nameof(FlowInstanceState.Running))], harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Select(step => (step.Instance, step.State)));

        var again = new Runner().On("check", passes);

        using (var resumedRecords = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var resumed = TestAdvice.Coordinator(definition, again, new RunnerFacts(), clock, records: resumedRecords, resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!));
            var end = await resumed.EndsAsync(cancel);

            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
            Assert.Equal(["round#1.check", "after"], again.Started);
        }
    }

    /// <summary>
    /// A group handler that failed by itself - its until could not be read - and stopped the run is raised again by the resume before its failure stops standing, each
    /// in its own write: a crash between the two leaves the failure standing beside the new visit's record, which the next
    /// resume reads as the retry made - the new visit runs once - and a crash right after the second leaves the new visit
    /// made and the failure gone; either way the ending the handler answers waits on the new visit and settles with it,
    /// never a failure gone with no new visit made for it.
    /// </summary>
    [Theory]
    [InlineData("the new visit's record")]
    [InlineData("the failure's clearing")]
    public async Task AGroupHandlersRetryAtAResume_IsMadeOnce_WhereverACrashCutsItsWrites(string crashAfter)
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: orient
              - name: fix
                on: {step: build, outcome: failure}
                onFailure: stop
                repeat:
                  until: attempt.go
                  maxIterations: 2
                steps:
                  - name: attempt
                    type: orient
              - name: after
                type: orient
                dependsOn: [build]
            """);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new Runner()
            .On("build", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)"))
            .On("attempt", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse("{}")));
        var (harness, layout, records, clock) = Records("r1", temp.Path, definition);

        using (records)
        {
            var stopped = await TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: records).EndsAsync(cancel);
            Assert.Equal(FlowRunStatus.Failed, stopped.Status);
        }

        // The first resume ends at the write the test picks, the session going on in memory alone.
        using (var cut = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var crashing = crashAfter == "the new visit's record"
                ? new CrashingRecords(cut, _ => false, picksStep: (instance, _) => instance == "fix+2")
                : new CrashingRecords(cut, _ => false, picksStep: (instance, to) => instance == "fix" && to == nameof(FlowInstanceState.Failed));
            var first = TestAdvice.Coordinator(definition, new Runner().On("attempt", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse("""{"go": true}"""))), new RunnerFacts(), clock, records: crashing, resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!));
            _ = await first.EndsAsync(cancel);
            Assert.True(crashing.Ended);
        }

        var flow = harness.OrchestrationStore.ReadSpeltFlow(layout)!;
        Assert.Equal(
            crashAfter == "the new visit's record" ? FlowStepRecord.NameOf(FlowFailure.EndedRun) : null,
            harness.OrchestrationStore.ReadSpeltStepRecord(layout, layout.StepRecordFile("fix"))!.Failure);
        Assert.Equal(nameof(FlowInstanceState.Running), flow.Steps.Single(step => step.Instance == "fix+2").State);

        var again = new Runner().On("attempt", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse("""{"go": true}""")));

        using (var resumedRecords = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var resumed = TestAdvice.Coordinator(definition, again, new RunnerFacts(), clock, records: resumedRecords, resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!));
            var end = await resumed.EndsAsync(cancel);

            Assert.Equal(FlowRunStatus.Done, end.Status);
            Assert.Equal("done; 1 failure was handled: build, by fix", end.Summary);
            Assert.Equal(["fix+2#1.attempt", "after"], again.Started);
            Assert.DoesNotContain(resumed.Instances.Keys, id => id == "fix+3");
        }
    }

    /// <summary>
    /// A group the schedule draws that failed by itself - its until could not be read -, run again as a retry - at the resume after its failure stopped the run, or by a
    /// <c>retry</c> answer to its failure's question - is opened again by the schedule, whose new visit is drawn after the
    /// write that settles the visit that failed: that write says the retry (<see cref="FlowStepRecord.Retried"/>), so a
    /// crash right after it leaves the new visit owed, and the next resume draws it - the group runs again once and what
    /// depends on it starts after - never a failure gone, no question waiting and no new visit drawn, with what depends on
    /// the group waiting for ever.
    /// </summary>
    [Theory]
    [InlineData("stop")]
    [InlineData("pause")]
    public async Task APlainGroupsRetry_IsInTheRecordThatSettlesItsFailure_ACrashBeforeItsNewVisitIsDrawnLeavesItOwed(string onFailure)
    {
        using var temp = new TempDirectory();
        var definition = Parse($"""
            name: flow
            steps:
              - name: round
                onFailure: {onFailure}
                repeat:
                  until: check.go
                  maxIterations: 2
                steps:
                  - name: check
                    type: orient
              - name: after
                type: orient
                dependsOn: [round]
            """);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new Runner().On("check", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse("{}")));
        var (harness, layout, records, clock) = Records("r1", temp.Path, definition);

        using (records)
        {
            var ended = await TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: records).EndsAsync(cancel);
            Assert.Equal(onFailure == "stop" ? FlowRunStatus.Failed : FlowRunStatus.Paused, ended.Status);
        }

        // The retry, carried out where the test picks it: the resume of the stopped run, or the answer to the question; the
        // process ends at the first write of the visit that failed from there, which lands, and the session goes on in memory.
        var settling = false;

        using (var cut = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var cutting = new CrashingRecords(cut, _ => false, picksStep: (instance, _) => settling && instance == "round");
            var first = TestAdvice.Coordinator(definition, new Runner().On("check", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse("""{"go": true}"""))), new RunnerFacts(), clock, records: cutting, resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!));
            settling = true;

            if (onFailure == "pause")
            {
                var asked = Assert.Single(first.OpenQuestions);
                Assert.Equal(("failure", "round"), (asked.Kind, asked.AskedBy(first)));
                Assert.True(first.TryAnswer(asked.Id, "retry", out var problem), problem);
            }
            else
            {
                _ = await first.EndsAsync(cancel);
            }

            Assert.True(cutting.Ended);
        }

        // On disk: the visit that failed stands settled - no failure ending the run, no question waited on - and says its
        // retry; its new visit was never drawn.
        var failed = harness.OrchestrationStore.ReadSpeltStepRecord(layout, layout.StepRecordFile("round"))!;
        Assert.Equal((nameof(FlowInstanceState.Failed), null, null, true), (failed.State, failed.Failure, failed.Question, failed.Retried));
        Assert.DoesNotContain(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps, step => step.Instance == "round+2");

        var again = new Runner().On("check", FlowStepResult.Ended(passed: true, HarnessExit.Success, output: JsonNode.Parse("""{"go": true}""")));

        using (var resumedRecords = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var resumed = TestAdvice.Coordinator(definition, again, new RunnerFacts(), clock, records: resumedRecords, resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!));
            var end = await resumed.EndsAsync(cancel);

            Assert.Equal(FlowRunStatus.Done, end.Status);
            Assert.Equal(["round+2#1.check", "after"], again.Started);
            Assert.Equal(FlowInstanceState.Failed, resumed.Instances["round"].State);
            Assert.DoesNotContain(resumed.Instances.Keys, id => id == "round+3");
        }
    }

    /// <summary>
    /// A visit of the recovery whose failure was answered retry is taken again once: the answer is written, then the next
    /// visit, then the failed visit's record - a crash right after the next visit's first record leaves the failed visit
    /// still waiting on its answered question, which the resume carries out again, and the next visit made in its place is
    /// that retry: it runs, the step it puts right runs again, and no third visit is taken beside it.
    /// </summary>
    [Fact]
    public async Task ARecoveryVisitsRetryCarriedOutAgainAtAResume_TakesTheRecoveryOnce()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: mend
                  type: orient
            steps:
              - name: build
                type: orient
                onFailure: recover
              - name: after
                type: orient
                dependsOn: [build]
            """);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new Runner()
            .On("build", (FlowStepRun run) => run.Visit == 1
                ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)")
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("mend", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "its own work ended failed"));
        var (harness, layout, records, clock) = Records("r1", temp.Path, definition);
        var crashing = new CrashingRecords(records, _ => false, picksStep: (instance, _) => instance == "recover+2");

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: crashing);
            var paused = await coordinator.EndsAsync(cancel);
            Assert.Equal(FlowRunStatus.Paused, paused.Status);
            var asked = Assert.Single(coordinator.OpenQuestions);
            Assert.Equal(("failure", "recover"), (asked.Kind, asked.AskedBy(coordinator)));
            Assert.True(coordinator.TryAnswer(asked.Id, "retry", out var problem), problem);
            Assert.True(crashing.Ended);
        }

        Assert.NotNull(harness.OrchestrationStore.ReadSpeltStepRecord(layout, layout.StepRecordFile("recover"))!.Question);
        Assert.Equal(nameof(FlowInstanceState.Running), harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "recover+2").State);

        var again = new Runner().On("build", FlowStepResult.Ended(passed: true, HarnessExit.Success));

        using (var resumedRecords = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var resumed = TestAdvice.Coordinator(definition, again, new RunnerFacts(), clock, records: resumedRecords, resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!));
            var end = await resumed.EndsAsync(cancel);

            Assert.Equal(FlowRunStatus.Done, end.Status);
            Assert.Equal(["recover+2.mend", "build+2", "after"], again.Started);
            Assert.DoesNotContain(resumed.Instances.Keys, id => id == "recover+3");
        }
    }

    /// <summary>
    /// A fail answer at a handler's bound, after a failure, decides that the failure stands unhandled: the ending no longer
    /// waits on the handlers it raised before the bound was met - one whose <c>when</c> could not be read among them - and
    /// the source's record says it (each such handler <c>left</c>), so a session that takes the run up rebuilds no ending
    /// that never waited in the session and settles nothing on it: the failure its policy decided - here the stop that
    /// ended the run, which a failure a person answered fail keeps standing - is never said to be one a handler took.
    /// </summary>
    [Fact]
    public async Task AFailAnswerAtAHandlersBoundAfterAFailure_EndsTheEndingsWaitOnItsRaisedHandlers_InTheSourcesRecord()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: orient
                onFailure: stop
              - name: note
                type: orient
                on: {step: build, outcome: failure}
                when: build.go
                onFailure: continue
              - name: fix
                type: orient
                on: {step: build, outcome: failure}
                maxVisits: 1
                then: build
              - name: after
                type: orient
                dependsOn: [build]
            """);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new Runner().On("build", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)", output: JsonNode.Parse("{}")));
        var (harness, layout, records, clock) = Records("r1", temp.Path, definition);

        // build+2's failure meets fix's bound beside note+2, raised with its when unreadable; the answer fail leaves the
        // failure to its policy, whose stop ends the run.
        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: records);
            _ = await coordinator.EndsAsync(cancel);
            var bound = Assert.Single(coordinator.OpenQuestions);
            Assert.Equal(("visitBound", "build+2"), (bound.Kind, bound.AskedBy(coordinator)));
            Assert.True(coordinator.TryAnswer(bound.Id, "fail", out var problem), problem);
            Assert.Null(coordinator.Instances["build+2"].HandledBy);
        }

        // On disk: the failure stands, the stop it ended the run with, and the ending says it waits on none of its handlers.
        var failed = harness.OrchestrationStore.ReadSpeltStepRecord(layout, layout.StepRecordFile("build+2"))!;
        Assert.Equal((nameof(FlowInstanceState.Failed), FlowStepRecord.NameOf(FlowFailure.EndedRun)), (failed.State, failed.Failure));
        Assert.Equal([new FlowHandlerState("fix", "passed"), new FlowHandlerState("note", "left")], failed.Handlers);
        Assert.Equal((nameof(FlowInstanceState.Failed), FlowStepRecord.NameOf(FlowFailure.PassedOver)), (harness.OrchestrationStore.ReadSpeltStepRecord(layout, layout.StepRecordFile("note+2"))!.State, harness.OrchestrationStore.ReadSpeltStepRecord(layout, layout.StepRecordFile("note+2"))!.Failure));

        var again = new Runner();

        using (var resumedRecords = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var resumed = TestAdvice.Coordinator(definition, again, new RunnerFacts(), clock, records: resumedRecords, resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!));
            var end = await resumed.EndsAsync(cancel);

            // The run stays stopped on the failure the answer kept standing, and nothing took it.
            Assert.Equal(FlowRunStatus.Failed, end.Status);
            Assert.Empty(again.Started);
            Assert.Null(resumed.Instances["build+2"].HandledBy);
        }

        var standing = harness.OrchestrationStore.ReadSpeltStepRecord(layout, layout.StepRecordFile("build+2"))!;
        Assert.Equal((null, FlowStepRecord.NameOf(FlowFailure.EndedRun)), (standing.HandledBy, standing.Failure));
        Assert.Equal([new FlowHandlerState("fix", "passed"), new FlowHandlerState("note", "left")], standing.Handlers);
    }

    /// <summary>
    /// A redirect that asks before it goes names its question in the question's own write, and waits on the answer the
    /// questions file holds: a <c>stay</c> written, and the process ended before the change it makes reached the step's
    /// record, is carried out at the resume - the redirect is given up, the step put right counted handled by the recovery
    /// - never a redirect made in its place, its group reset and run again over the answer a person gave. The redirect
    /// resets a step not drawn yet, which no step record holds: its record links that step, and the resume reads it there.
    /// </summary>
    [Fact]
    public async Task AStayWrittenAndNotCarriedOut_IsCarriedOutAtTheResume_AndTheRedirectIsNeverMade()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: mend
                  type: orient
            steps:
              - name: round
                onFailure: recover
                steps:
                  - name: worker
                    type: create-agent
                    agent: maker
                  - name: check
                    type: orient
                    dependsOn: [worker]
              - name: after
                type: orient
                dependsOn: [round]
            """);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new Runner().On("check", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)"));
        var (harness, layout, records, clock) = Records("r1", temp.Path, definition);
        var answering = false;
        var crashing = new CrashingRecords(records, _ => false, lands: false, picksStep: (_, _) => answering);

        // The recovery put the group right, and its redirect back to it - which would leave the group's agent open - asks.
        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: crashing);
            var paused = await coordinator.EndsAsync(cancel);
            Assert.Equal(FlowRunStatus.Paused, paused.Status);
            var asked = Assert.Single(coordinator.OpenQuestions);
            Assert.Equal(("openAgents", "recover"), (asked.Kind, asked.AskedBy(coordinator)));
            Assert.Equal(asked.Id, Assert.Single(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Redirects!).Question);

            var owed = Assert.Single(harness.OrchestrationStore.ReadFlow(layout)!.Redirects!);
            Assert.Equal([SpeltRun.KeyOf("round"), SpeltRun.KeyOf("after")], owed.Steps);
            Assert.Equal<FlowInstanceLink>([new FlowInstanceLink(SpeltRun.KeyOf("round"), null, "round"), new FlowInstanceLink(SpeltRun.KeyOf("after"), null, "after")], owed.Links!);
            Assert.DoesNotContain(coordinator.Instances.Keys, id => id == "after");

            // The answer reaches the questions file; the process ends at the first write of the change it makes.
            answering = true;
            Assert.True(coordinator.TryAnswer(asked.Id, "no", out var problem), problem);
            Assert.True(crashing.Ended);
        }

        Assert.Equal("answered", Assert.Single(harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Questions).State);
        Assert.NotNull(harness.OrchestrationStore.ReadSpeltStepRecord(layout, layout.StepRecordFile("recover"))!.Question);

        var again = new Runner();

        using (var resumedRecords = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var resumed = TestAdvice.Coordinator(definition, again, new RunnerFacts(), clock, records: resumedRecords, resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!));
            var end = await resumed.EndsAsync(cancel);

            Assert.Equal(FlowRunStatus.Done, end.Status);
            Assert.Equal(["after"], again.Started);
            Assert.Equal("recover", resumed.Instances["round"].HandledBy);
            Assert.Null(resumed.Instances["round"].LeftBy);
            Assert.DoesNotContain(resumed.Instances.Keys, id => id == "round+2");
        }
    }

    /// <summary>
    /// A redirect being made is never dropped as one the visits it leaves decided: a handler whose <c>then</c> sends the
    /// run back over the group it is in leaves itself with that group, and its redirect - the one being made - goes on,
    /// said made once and never said given up; the group's new visit runs, and the run ends done.
    /// </summary>
    [Fact]
    public async Task AHandlersRedirectOverItsOwnGroup_IsMade_NeverDroppedAsTheRedirectOfAVisitItLeaves()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            steps:
              - name: round
                steps:
                  - name: check
                    type: orient
                  - name: fix
                    type: orient
                    on: {step: check, outcome: failure}
                    then: round
                  - name: slow
                    type: orient
                    dependsOn: [check]
            """);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new Runner().On("check", run => run.Spelling == "round.check"
            ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)")
            : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var (harness, layout, records, clock) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: records);
            var end = await coordinator.EndsAsync(cancel);

            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
            Assert.Equal("round.fix", coordinator.Said(coordinator.Instances["round"].LeftBy));
            Assert.Equal(["round.check", "round.fix", "round+2.check", "round+2.slow"], runner.Started);
        }

        Assert.Equal(
            ["the run was sent to 'round', resetting 1 of its scope"],
            SpeltRun.ReadEvents(layout).Events.Select(read => read.Detail).Where(detail => detail?.StartsWith("the run was ", StringComparison.Ordinal) == true));
    }

    /// <summary>
    /// A redirect and the question it asks are one fact, though the process ended between the question's write and the
    /// redirect's record that would name it: the redirect's record names the one answered <c>retry</c> before the question
    /// asked again - and the resume has the redirect wait on the question its handler asked, which is still open, never make
    /// it at once over a question nobody answered. The answer <c>stay</c> then gives it up: the group is not reset, and what
    /// depends on it runs.
    /// </summary>
    [Fact]
    public async Task ARedirectWhoseRecordNamesNotTheQuestionItsHandlerJustAsked_WaitsOnThatQuestion_AtTheResume()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: mend
                  type: orient
            steps:
              - name: round
                onFailure: recover
                steps:
                  - name: worker
                    type: create-agent
                    agent: maker
                  - name: check
                    type: orient
                    dependsOn: [worker]
              - name: after
                type: orient
                dependsOn: [round]
            """);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new Runner().On("check", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)"));
        var (harness, layout, records, clock) = Records("r1", temp.Path, definition);

        // Asked again, the process ends at the questions' write that holds the new question, before the redirect's record.
        var crashing = new CrashingRecords(records, _ => false, picksQuestions: questions => questions.Count(question => question.Kind == "openAgents") == 2);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: crashing);
            var paused = await coordinator.EndsAsync(cancel);
            Assert.Equal(FlowRunStatus.Paused, paused.Status);
            var asked = Assert.Single(coordinator.OpenQuestions);
            Assert.Equal(("openAgents", "recover"), (asked.Kind, asked.AskedBy(coordinator)));

            // The agent is still open, so the redirect asks again.
            Assert.True(coordinator.TryAnswer(asked.Id, "yes", out var problem), problem);
            Assert.True(crashing.Ended);
        }

        var flow = harness.OrchestrationStore.ReadFlow(layout)!;
        var questions = harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Questions.Where(question => question.Kind == "openAgents").ToList();

        // On disk: the redirect still names the question answered retry; the one asked again is open.
        Assert.Equal(questions[0].Id, Assert.Single(flow.Redirects!).Question);
        Assert.Equal(["answered", "open"], questions.Select(question => question.State));

        var again = new Runner();

        using (var resumedRecords = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition, startedAt: clock.GetUtcNow()), clock))
        {
            var resumed = TestAdvice.Coordinator(definition, again, new RunnerFacts(), clock, records: resumedRecords, resume: new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!));

            // Asked again just before the process ended, the question owes its recommendation, which the session seeks: the
            // redirect waits on the question meanwhile, and nothing is reset.
            Assert.Equal(FlowRunStatus.Paused, (await resumed.EndsAsync(cancel)).Status);
            Assert.Empty(again.Started);

            // The redirect waits on the question still open, which the answer stay gives up.
            var open = Assert.Single(resumed.OpenQuestions);
            Assert.Equal(questions[^1].Id, open.Id);
            Assert.True(resumed.TryAnswer(open.Id, "no", out var problem), problem);
            var end = await resumed.EndsAsync(cancel);

            Assert.Equal(FlowRunStatus.Done, end.Status);
            Assert.Equal(["after"], again.Started);
            Assert.Equal("recover", resumed.Instances["round"].HandledBy);
            Assert.Null(resumed.Instances["round"].LeftBy);
            Assert.DoesNotContain(resumed.Instances.Keys, id => id == "round+2");
        }
    }

    /// <summary>
    /// A redirect that asks before it goes is the one its question asks of from the moment the question is made: an
    /// answer the workflow configured for it, taken at once as the question is raised, finds the redirect and gives it up -
    /// the run goes on as if the visit named no rerun, the step put right counted handled by the recovery - where a
    /// redirect that named its question only once the ask returned would miss that answer and wait for ever on a question
    /// already answered.
    /// </summary>
    [Fact]
    public async Task AConfiguredOpenAgentsAnswerTakenAtOnce_FindsTheRedirectThatAsked()
    {
        using var temp = new TempDirectory();
        var definition = Parse("""
            name: flow
            answers:
              openAgents: 'no'
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: mend
                  type: orient
            steps:
              - name: round
                onFailure: recover
                steps:
                  - name: worker
                    type: create-agent
                    agent: maker
                  - name: check
                    type: orient
                    dependsOn: [worker]
              - name: after
                type: orient
                dependsOn: [round]
            """);
        var cancel = TestContext.Current.CancellationToken;
        var runner = new Runner().On("check", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)"));
        var (harness, layout, records, clock) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: records);
            var end = await coordinator.EndsAsync(cancel);

            Assert.True(FlowRunStatus.Done == end.Status, $"{end.Summary} | asked: {string.Join("; ", coordinator.OpenQuestions.Select(question => $"{question.Kind}: {question.Problem}"))}");
            Assert.Equal(["round.worker", "round.check", "recover.mend", "after"], runner.Started);
            Assert.Equal("recover", coordinator.Instances["round"].HandledBy);
            Assert.DoesNotContain(coordinator.Instances.Keys, id => id == "round+2");
        }

        var answered = Assert.Single(harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Questions);
        Assert.Equal(("openAgents", "answered", "no"), (answered.Kind, answered.State, answered.Answers[^1].Answer));
    }
}
