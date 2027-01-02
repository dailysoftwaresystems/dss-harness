using DssHarness.Core.Execution;
using DssHarness.Core.Git;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// A reasoning step that goes on with an answer, whose question of its own the machine does not answer before a launch: the
/// wait is the run's, kept in its records, and the same attempt goes on - its conversation and what the answer gave it paid
/// for once - whatever ends the session in that wait.
/// </summary>
public sealed class FlowGoesOnTests
{
    private static readonly WorkflowDefinition Definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
        name: flow
        steps:
          - name: think
            type: reason
            prompt: work.md
            outputs: work.json
        """);

    private static readonly TestBound Bound = TestBound.Hang;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>What ends the session in the wait.</summary>
    public enum Ends
    {
        /// <summary>A pause is asked.</summary>
        Paused,

        /// <summary>A stop is asked.</summary>
        Stopped,

        /// <summary>The process ends.</summary>
        Crashed,
    }

    /// <summary>
    /// A pause, a stop and a crash in the wait each leave the attempt to go on: the resume runs that very attempt, with the
    /// answer it goes on with and the handoff it held, and no engine's account in its place. Red where the resume makes a new
    /// attempt, whose conversation is begun and paid again.
    /// </summary>
    [Theory]
    [InlineData(Ends.Paused)]
    [InlineData(Ends.Stopped)]
    [InlineData(Ends.Crashed)]
    public async Task ASessionEndedInTheWait_LeavesTheSameAttemptToGoOn(Ends how)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var first = new Steps(silences: 1) { Clock = TimeProvider.System };
        string? held;

        using (var written = Records(harness, layout))
        {
            var waiting = new InTheWait(written, crashes: how is Ends.Crashed);
            var coordinator = TestAdvice.Coordinator(Definition, first, new RunnerFacts(), records: waiting);
            waiting.Waits = () =>
            {
                if (how is Ends.Paused)
                {
                    coordinator.RequestPause("interrupt");
                }
                else
                {
                    coordinator.RequestStop();
                }
            };

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.RunAsync(Token).WaitAsync(Bound, Token)).Status);
            held = $"Written by the engine: {coordinator.Instances["think"].Handoff!.Why}.";
            Assert.True(coordinator.TryAnswer("q1", "more", out var problem), problem);
            _ = await coordinator.RunAsync(Token).WaitAsync(Bound, Token);
            Assert.True(waiting.Waited);
        }

        Assert.Equal([(1, 0), (1, 1)], first.Asked);
        var second = new Steps(silences: 0) { Clock = TimeProvider.System };

        using (var written = Records(harness, layout))
        {
            var resume = new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(Definition, harness.OrchestrationStore.ReadDefinition(layout)!);
            var coordinator = TestAdvice.Coordinator(Definition, second, new RunnerFacts(), records: written, resume: resume);

            Assert.Equal(FlowRunStatus.Done, (await coordinator.RunAsync(Token).WaitAsync(Bound, Token)).Status);

            var entry = Assert.Single(coordinator.Instances["think"].Measure!.Attempts!);
            Assert.Equal((1, "Done", (string?)null, (int?)null), (entry.N, entry.Outcome, entry.Again, entry.Unanswered));
        }

        Assert.Equal([(1, 1)], second.Asked);
        Assert.Equal([held], second.Handoffs);
    }

    /// <summary>
    /// What the record holds is whether a launch began since the answer: a pause, a stop and a crash while the step that goes
    /// on is at work before its launch - loading, bringing its tree - leave that attempt to go on, in its first try and in
    /// the one after a wait; once a launch began they end the attempt as they end every other, and the resume makes the next.
    /// Red where the attempt goes on only where a wait was written.
    /// </summary>
    [Theory]
    [InlineData(Ends.Paused, false, false)]
    [InlineData(Ends.Stopped, false, false)]
    [InlineData(Ends.Crashed, false, false)]
    [InlineData(Ends.Paused, true, false)]
    [InlineData(Ends.Stopped, true, false)]
    [InlineData(Ends.Crashed, true, false)]
    [InlineData(Ends.Paused, false, true)]
    [InlineData(Ends.Stopped, false, true)]
    [InlineData(Ends.Crashed, false, true)]
    [InlineData(Ends.Paused, true, true)]
    [InlineData(Ends.Stopped, true, true)]
    [InlineData(Ends.Crashed, true, true)]
    public async Task ASessionEndedBeforeTheLaunch_LeavesTheSameAttemptToGoOn_AndAfterItTheNext(Ends how, bool waited, bool launched)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var clock = new JumpingClock();
        var first = new Steps(silences: waited ? 1 : 0) { Holds = true, Launches = launched, Clock = clock };
        string? held;

        using (var written = Records(harness, layout))
        {
            var ending = new Until(written);
            var coordinator = TestAdvice.Coordinator(Definition, first, new RunnerFacts(), clock, records: ending);

            Assert.Equal(FlowRunStatus.Paused, (await coordinator.RunAsync(Token).WaitAsync(Bound, Token)).Status);
            held = $"Written by the engine: {coordinator.Instances["think"].Handoff!.Why}.";
            Assert.True(coordinator.TryAnswer("q1", "more", out var problem), problem);

            var session = coordinator.RunAsync(Token);
            await first.AtWork.Task.WaitAsync(Bound, Token);
            ending.Crashed = how is Ends.Crashed;

            if (how is Ends.Paused)
            {
                coordinator.RequestPause("interrupt");
            }
            else
            {
                coordinator.RequestStop();
            }

            _ = await session.WaitAsync(Bound, Token);
        }

        var second = new Steps(silences: 0) { Clock = clock };

        using (var written = Records(harness, layout))
        {
            var resume = new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(Definition, harness.OrchestrationStore.ReadDefinition(layout)!);
            var coordinator = TestAdvice.Coordinator(Definition, second, new RunnerFacts(), clock, records: written, resume: resume, streamAccount: first);

            _ = await coordinator.RunAsync(Token).WaitAsync(Bound, Token);
        }

        Assert.Equal([launched ? (2, 0) : (1, 1)], second.Asked);

        if (!launched)
        {
            Assert.Equal([held], second.Handoffs);
        }
    }

    /// <summary>
    /// An answer is never taken beside a session of its run, whose loop alone changes it: it is refused as a defect of the caller, changes
    /// nothing, and the same answer is taken once it is handed to the session. Red where it changes the run under the loop.
    /// </summary>
    [Fact]
    public async Task AnAnswerGivenBesideASession_IsADefectOfItsCaller_AndTakenWhereItIsHandedOver()
    {
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
              - name: write
                type: commit
                message: what was done
                onFailure: stop
            """);
        var steps = new Steps(silences: 0) { Clock = TimeProvider.System };
        var coordinator = TestAdvice.Coordinator(definition, steps, new RunnerFacts());

        var session = coordinator.RunAsync(Token);
        await steps.Writes.Task.WaitAsync(Bound, Token);
        var refused = Assert.Throws<InvalidOperationException>(() => coordinator.TryAnswer("q1", "more", out _));
        Assert.Equal("'q1' was answered beside a session of its run, whose loop alone changes it: hand the answer to the session (OfferAnswerAsync)", refused.Message);
        Assert.Equal("q1", Assert.Single(coordinator.OpenQuestions).Id);

        Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAnswerAsync("q1", "more")));
        Assert.Empty(coordinator.OpenQuestions);
        steps.Written.SetResult();
        _ = await session.WaitAsync(Bound, Token);
    }

    /// <summary>
    /// A run that a failure's <c>stop</c> ends while the answered step waits for its claim, not started since, leaves its
    /// attempt to go on too: the launch that asked was before the answer, and is none since it. Red where what that launch
    /// said is read as this one's.
    /// </summary>
    [Fact]
    public async Task ARunEndedBetweenTheAnswerAndTheStart_LeavesTheSameAttemptToGoOn()
    {
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
              - name: write
                type: commit
                message: what was done
                onFailure: stop
            """);
        var steps = new Steps(silences: 0) { Clock = TimeProvider.System };
        var coordinator = TestAdvice.Coordinator(definition, steps, new RunnerFacts());

        var session = coordinator.RunAsync(Token);
        await steps.Writes.Task.WaitAsync(Bound, Token);
        Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAnswerAsync("q1", "more")));
        steps.Written.SetResult();
        Assert.Equal(FlowRunStatus.Failed, (await session.WaitAsync(Bound, Token)).Status);

        var think = coordinator.Instances["think"];
        Assert.Equal([(1, 0)], steps.Asked);
        Assert.Equal((FlowInstanceState.NotRun, FlowStepAttempt.GoesOn), (think.State, think.Measure!.Attempts!.Single().Again));
    }

    /// <summary>
    /// The waits are the retry table's, 10, 30 and 60 s, and counted over the sessions: once they are spent the step fails,
    /// unmeasured, saying how often it was tried, and never as a new attempt. Between them it goes on in its attempt, and its
    /// failure leaves the answer to the attempt that runs it again.
    /// </summary>
    [Theory]
    [InlineData(2, FlowInstanceState.Done, new[] { 10, 30 })]
    [InlineData(9, FlowInstanceState.Failed, new[] { 10, 30, 60 })]
    public async Task TheWaits_AreTheRetryTables_InOneAttempt(int silences, FlowInstanceState ends, int[] waits)
    {
        var steps = new Steps(silences) { Clock = TimeProvider.System };
        var clock = new JumpingClock();
        var coordinator = TestAdvice.Coordinator(Definition, steps, new RunnerFacts(), clock);

        _ = await coordinator.RunAsync(Token).WaitAsync(Bound, Token);
        Assert.True(coordinator.TryAnswer("q1", "more", out var problem), problem);
        _ = await coordinator.RunAsync(Token).WaitAsync(Bound, Token);

        var step = coordinator.Instances["think"];
        Assert.Equal((ends, 1), (step.State, step.Attempt));
        Assert.Equal(ends is FlowInstanceState.Failed ? FlowStepAttempt.GoesOn : null, step.Measure!.Attempts!.Single().Again);
        Assert.Equal([(1, 0), .. Enumerable.Repeat((1, 1), waits.Length + 1)], steps.Asked);
        Assert.Equal(waits, clock.Waits.Select(wait => (int)wait.TotalSeconds));

        if (ends is FlowInstanceState.Failed)
        {
            Assert.Equal((LegExit.InputsMoved, "after 4 attempts: git is silent. It says nothing of the work."), (step.Exit, step.Error));
        }
    }

    /// <summary>What runs a failed step again.</summary>
    public enum Again
    {
        /// <summary>A person answers its failure <c>retry</c>.</summary>
        Retried,

        /// <summary>Its failure ended the run, and the next session takes the run up.</summary>
        Resumed,
    }

    /// <summary>
    /// A step that failed with no launch begun since its answer - the machine did not answer it until its waits were spent, or
    /// something refused it - runs again as a new attempt that goes on with that answer, and so does the one after it, in a
    /// session that reads the run from its records: the conversation is paid for once. Once a launch of it began, the attempt
    /// after it is a start of its own. Red where the answer is served to the attempt it was given in alone.
    /// </summary>
    [Theory]
    [InlineData(Again.Retried, 4)]
    [InlineData(Again.Retried, 0)]
    [InlineData(Again.Resumed, 4)]
    [InlineData(Again.Resumed, 0)]
    public async Task AStepThatFailedBeforeALaunchOnItsAnswer_IsRunAgainWithIt(Again how, int silences)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var definition = how is Again.Resumed ? Definition : WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                onFailure: pause
            """);
        var ran = new List<(int, int)>();

        // What the machine did not answer goes by itself: where the step asks, the run tries it again once its wait is over, beside the open question.
        var byItself = how is Again.Retried && silences > 0 ? 1 : 0;

        for (var session = 1; session <= 5; session++)
        {
            var last = session == 5;
            var steps = new Steps(silences: session == 2 ? silences : 0) { Refuses = session is 2 or 3, BreaksOff = session == 4, Clock = TimeProvider.System };
            using var written = Records(harness, layout, definition);
            var resume = session == 1 ? null : new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!);
            var coordinator = TestAdvice.Coordinator(definition, steps, new RunnerFacts(), new JumpingClock(), records: written, resume: resume);

            if (session > 1 && coordinator.OpenQuestions is [var open])
            {
                Assert.True(coordinator.TryAnswer(open.Id, session == 2 ? "more" : "retry", out var problem), problem);
            }

            var ended = await coordinator.RunAsync(Token).WaitAsync(Bound, Token);
            ran.AddRange(steps.Asked.Distinct());

            var expected = last ? FlowRunStatus.Done : how is Again.Retried || session == 1 ? FlowRunStatus.Paused : FlowRunStatus.Failed;
            Assert.Equal((session, expected), (session, ended.Status));

            if (last)
            {
                Assert.Equal(
                    [(1, null, null), .. Enumerable.Range(2, 2 + byItself).Select(at => (at, (string?)null, (int?)1)), (4 + byItself, null, null)],
                    coordinator.Instances["think"].Measure!.Attempts!.Select(entry => (entry.N, entry.Again, entry.GoesOnFrom)));
            }
        }

        Assert.Equal([(1, 0), (1, 1), .. Enumerable.Range(2, 2 + byItself).Select(at => (at, 1)), (4 + byItself, 0)], ran);
    }

    /// <summary>
    /// A step another process's launch held before its own, going on with an answer, waits for that launch and then goes on with the same answer, by the run's own <c>retry</c> as by a person's: its
    /// paid conversation is not begun anew. Red where the hold alone is kept of what its runner said, and the next attempt is given no answer.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AStepHeldByAnotherLaunch_GoesOnWithItsAnswerOnceThatHasEnded(bool person)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(temp.Path, temp.Path), "r1");
        var steps = new Steps(silences: 0) { Clock = TimeProvider.System };

        using (var first = Records(harness, layout))
        {
            var paused = await TestAdvice.Coordinator(Definition, steps, new RunnerFacts(), records: first).RunAsync(Token).WaitAsync(Bound, Token);
            Assert.Equal(FlowRunStatus.Paused, paused.Status);
        }

        FlowCoordinator? coordinator = null;
        Task<FlowWeighed>? given = null;
        var looks = 0;
        steps.Held = new LaunchHold(
            "run r2 (pid 12)",
            () =>
            {
                if (!person)
                {
                    return ++looks < 3;
                }

                given ??= coordinator!.OfferAnswerAsync(Assert.Single(coordinator.OpenQuestions).Id, "retry");
                return true;
            },
            _ => null);

        using var written = Records(harness, layout);
        var resume = new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(Definition, harness.OrchestrationStore.ReadDefinition(layout)!);
        coordinator = TestAdvice.Coordinator(Definition, steps, new RunnerFacts(), new JumpingClock(), records: written, resume: resume);
        Assert.True(coordinator.TryAnswer(Assert.Single(coordinator.OpenQuestions).Id, "more", out var problem), problem);

        var ended = await coordinator.RunAsync(Token).WaitAsync(Bound, Token);

        Assert.Equal(FlowRunStatus.Done, ended.Status);
        Assert.Equal([(1, 0), (1, 1), (2, 1)], steps.Asked);
    }

    /// <summary>
    /// An attempt that goes on with an answer, and whose runner is never asked - its prompt's file could not be read, or does not
    /// fill - leaves that answer to the attempt that runs it again. Red where the engine's own ending takes it away, and the
    /// conversation is paid for again.
    /// </summary>
    /// <param name="reads">Whether the prompt's file is read, and does not fill.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AStepWhosePromptFailsOnItsAnswer_IsRunAgainWithIt(bool reads)
    {
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                onFailure: pause
            """);
        var broken = false;
        var steps = new Steps(silences: 0) { Clock = TimeProvider.System };
        var coordinator = TestAdvice.Coordinator(
            definition,
            steps,
            new RunnerFacts(),
            new JumpingClock(),
            workflowFile: (_, file) => !broken || file != "work.md" ? "Think." : reads ? "Think of {steps.nobody.output.what}." : throw new IOException("the disk did not answer"));

        Assert.Equal(FlowRunStatus.Paused, (await coordinator.RunAsync(Token).WaitAsync(Bound, Token)).Status);
        broken = true;
        Assert.True(coordinator.TryAnswer("q1", "more", out var problem), problem);
        Assert.Equal(FlowRunStatus.Paused, (await coordinator.RunAsync(Token).WaitAsync(Bound, Token)).Status);
        Assert.Equal(reads ? HarnessExit.ConfigInvalid : HarnessExit.FileFailed, coordinator.Instances["think"].Exit);
        broken = false;
        Assert.True(coordinator.TryAnswer("q2", "retry", out problem), problem);
        Assert.Equal(FlowRunStatus.Done, (await coordinator.RunAsync(Token).WaitAsync(Bound, Token)).Status);

        Assert.Equal([(1, 0), (2, 1)], steps.Asked);
    }

    /// <summary>
    /// A step its time limit ended before a launch on its answer goes on with that answer as it runs again; one it ended after
    /// that launch begins anew. Red where the time limit's end, which its runner is cancelled for, takes the answer away.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AStepItsTimeLimitEndedBeforeItsLaunch_IsRunAgainWithItsAnswer(bool launched)
    {
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                timeoutMinutes: 1
                onFailure: pause
            """);
        var clock = new TimerClock();
        var steps = new Steps(silences: 0) { Holds = true, Launches = launched, Clock = clock };
        var coordinator = TestAdvice.Coordinator(definition, steps, new RunnerFacts(), clock);

        Assert.Equal(FlowRunStatus.Paused, (await coordinator.RunAsync(Token).WaitAsync(Bound, Token)).Status);
        Assert.True(coordinator.TryAnswer("q1", "more", out var problem), problem);
        var session = coordinator.RunAsync(Token);
        await steps.AtWork.Task.WaitAsync(Bound, Token);
        await clock.WaitingAsync(TimeSpan.FromMinutes(1)).WaitAsync(Bound, Token);
        await clock.AdvanceAsync(TimeSpan.FromMinutes(1)).WaitAsync(Bound, Token);
        Assert.Equal(FlowRunStatus.Paused, (await session.WaitAsync(Bound, Token)).Status);
        Assert.Equal((FlowInstanceState.Paused, HarnessExit.Incomplete), (coordinator.Instances["think"].State, coordinator.Instances["think"].Exit));

        steps.Holds = false;
        Assert.True(coordinator.TryAnswer("q2", "retry", out problem), problem);
        Assert.Equal(FlowRunStatus.Done, (await coordinator.RunAsync(Token).WaitAsync(Bound, Token)).Status);
        Assert.Equal([(1, 0), (1, 1), (2, launched ? 0 : 1)], steps.Asked);
    }

    private static FlowRunRecords Records(HarnessFactory harness, OrchestratorLayout layout, WorkflowDefinition? definition = null)
        => new(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition ?? Definition));

    /// <summary>The step: at its limit first, then - answered - not answered by the machine <paramref name="silences"/> times, and done after.</summary>
    private sealed class Steps(int silences) : IFlowStepRunner, IFlowStreamAccount
    {
        private int _silent;

        /// <summary>Each run asked: its attempt, and how many answers it goes on with.</summary>
        public List<(int Attempt, int Answers)> Asked { get; } = [];

        /// <summary>The handoff each run that goes on was given.</summary>
        public List<string?> Handoffs { get; } = [];

        /// <summary>Whether a run that goes on and is answered by the machine is at work until something ends it.</summary>
        public bool Holds { get; set; }

        /// <summary>Whether a launch of it began by then.</summary>
        public bool Launches { get; init; }

        /// <summary>Whether a run that goes on and is answered by the machine is refused before its launch.</summary>
        public bool Refuses { get; init; }

        /// <summary>Another process's launch the first run that goes on is held by, before its own; null for none.</summary>
        public LaunchHold? Held { get; set; }

        /// <summary>Whether a run that goes on fails once its launch began.</summary>
        public bool BreaksOff { get; init; }

        /// <summary>When a launch began is read from it.</summary>
        public required TimeProvider Clock { get; init; }

        /// <summary>Done once a run is at work so.</summary>
        public TaskCompletionSource AtWork { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Done once the step beside it, which writes the main tree, is at work.</summary>
        public TaskCompletionSource Writes { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Lets that step fail.</summary>
        public TaskCompletionSource Written { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private DateTimeOffset? _began;

        /// <inheritdoc/>
        public string? Account(FlowStepRun run) => null;

        /// <inheritdoc/>
        public Task<FlowCutAttempt?> AttemptOf(FlowStepRun run, CancellationToken cancellationToken)
            => Task.FromResult<FlowCutAttempt?>(new FlowCutAttempt(new FlowStepAttempt(run.Attempt), [], null) { LaunchBeganAt = _began });

        /// <inheritdoc/>
        public Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
        {
            if (run.Step.Type == "commit")
            {
                return WritesAsync();
            }

            var answers = run.Answers.Count(run.Holds);
            Asked.Add((run.Attempt, answers));

            if (answers == 0 && run.Attempt > 1)
            {
                return Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            }

            if (answers == 0)
            {
                run.Events.LaunchBegan(true);
                return Task.FromResult(FlowStepResult.AtLimit("turns", "12 turns") with { StoredConversation = true });
            }

            Handoffs.Add(run.Handoff);

            if (Held is { } hold)
            {
                Held = null;
                return Task.FromResult(FlowStepResult.Ended(passed: false, HarnessExit.FileFailed, "git was refused") with { HeldBy = hold, NothingBegan = true, KeepsItsAnswer = true });
            }

            if (Holds && _silent >= silences)
            {
                return HeldAsync(run, cancellationToken);
            }

            if (BreaksOff)
            {
                run.Events.LaunchBegan(true);
                return Task.FromResult(FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it broke off"));
            }

            if (Refuses && _silent >= silences)
            {
                return Task.FromResult(FlowStepResult.Ended(passed: false, HarnessExit.ConfigInvalid, "its schema does not read") with { KeepsItsAnswer = true });
            }

            return Task.FromResult(_silent++ < silences
                ? FlowStepResult.Refused(Unanswered.Ending(GitFailure.Of("git is silent"))!) with { GoesOn = true }
                : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        }

        private async Task<FlowStepResult> WritesAsync()
        {
            Writes.TrySetResult();
            await Written.Task;
            return FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it was not written");
        }

        /// <summary>At work until the engine stops it, or asks its agent for a handoff.</summary>
        private async Task<FlowStepResult> HeldAsync(FlowStepRun run, CancellationToken cancellationToken)
        {
            if (Launches)
            {
                _began = Clock.GetUtcNow();
                run.Events.LaunchBegan(true);
            }

            AtWork.TrySetResult();
            var stopped = new TaskCompletionSource();
            using var ends = cancellationToken.Register(() => stopped.TrySetResult());
            _ = await Task.WhenAny(stopped.Task, run.Telling?.Handoff.WhenAsked ?? Task.Delay(Timeout.InfiniteTimeSpan, CancellationToken.None));

            return FlowStepResult.Ended(passed: false, HarnessExit.Cancelled, "stopped");
        }

        /// <inheritdoc/>
        public Task<string?> HandoffAsync(FlowStepRun run, CancellationToken cancellationToken) => Task.FromResult<string?>(null);
    }

    /// <summary>The run's records, none written once the process has <see cref="Crashed"/>.</summary>
    private sealed class Until(IFlowRecords inner) : RecordsOver(inner)
    {
        public volatile bool Crashed;

        /// <inheritdoc/>
        public override void Write(FlowChangeKind kind, FlowSnapshot snapshot, string? instance = null, string? from = null, string? to = null, int? attempt = null, string? detail = null)
        {
            if (!Crashed)
            {
                base.Write(kind, snapshot, instance, from, to, attempt, detail);
            }
        }
    }

    /// <summary>The run's records, which end the session as the wait is written: by what the test asks then, or nothing written after.</summary>
    private sealed class InTheWait(IFlowRecords inner, bool crashes) : RecordsOver(inner)
    {
        public Action? Waits { get; set; }

        public bool Waited { get; private set; }

        /// <inheritdoc/>
        public override void Write(FlowChangeKind kind, FlowSnapshot snapshot, string? instance = null, string? from = null, string? to = null, int? attempt = null, string? detail = null)
        {
            if (Waited && crashes)
            {
                return;
            }

            base.Write(kind, snapshot, instance, from, to, attempt, detail);

            if (!Waited && detail?.StartsWith("goes on with its answer in 10 s: git is silent", StringComparison.Ordinal) == true)
            {
                Waited = true;
                Waits!();
            }
        }
    }

    private sealed class RunnerFacts : IFlowRunnerFacts
    {
        /// <inheritdoc/>
        public bool WritesTree(string runner) => false;
    }
}
