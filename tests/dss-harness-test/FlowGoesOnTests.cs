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

    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(60);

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
    /// unmeasured, saying how often it was tried, and never as a new attempt. Between them it goes on in its attempt.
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
        Assert.Null(step.Measure!.Attempts!.Single().Again);
        Assert.Equal([(1, 0), .. Enumerable.Repeat((1, 1), waits.Length + 1)], steps.Asked);
        Assert.Equal(waits, clock.Waits.Select(wait => (int)wait.TotalSeconds));

        if (ends is FlowInstanceState.Failed)
        {
            Assert.Equal((LegExit.InputsMoved, "after 4 attempts: git is silent. It says nothing of the work."), (step.Exit, step.Error));
        }
    }

    private static FlowRunRecords Records(HarnessFactory harness, OrchestratorLayout layout)
        => new(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", Definition));

    /// <summary>The step: at its limit first, then - answered - not answered by the machine <paramref name="silences"/> times, and done after.</summary>
    private sealed class Steps(int silences) : IFlowStepRunner, IFlowStreamAccount
    {
        private int _silent;

        /// <summary>Each run asked: its attempt, and how many answers it goes on with.</summary>
        public List<(int Attempt, int Answers)> Asked { get; } = [];

        /// <summary>The handoff each run that goes on was given.</summary>
        public List<string?> Handoffs { get; } = [];

        /// <summary>Whether a run that goes on and is answered by the machine is at work until something ends it.</summary>
        public bool Holds { get; init; }

        /// <summary>Whether a launch of it began by then.</summary>
        public bool Launches { get; init; }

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

            var answers = run.Answers.Count(given => given.Attempt == run.Attempt);
            Asked.Add((run.Attempt, answers));

            if (answers == 0)
            {
                run.Events.LaunchBegan(true);
                return Task.FromResult(FlowStepResult.AtLimit("turns", "12 turns") with { StoredConversation = true });
            }

            Handoffs.Add(run.Handoff);

            if (Holds && _silent >= silences)
            {
                return HeldAsync(run, cancellationToken);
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
