using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>The rows of <see cref="StepStarts"/>, the way a row of the engine whose runner holds them waits on its starts, its records and what else it hands them.</summary>
public sealed class StepStartsTests
{
    /// <summary>
    /// The turns of the thread pool a wait nothing has ended is watched for (<see cref="GoesOnForTurnsAsync"/>): a count, never a
    /// clock. Never how long one is given to end: what ends it runs on another thread, which a busy machine may hold back for
    /// longer than any count of turns another one makes meanwhile.
    /// </summary>
    internal const int Turns = 100_000;

    /// <summary>The test's own flow as the row begins, no session's: one a row begins on its flow makes what the row does there after it that engine's.</summary>
    private readonly ExecutionContext _test = ExecutionContext.Capture()!;

    /// <summary>What an engine whose loop waits on <paramref name="calls"/> calls alone, nothing of its clock's due, says of its wait; null where it says none.</summary>
    private static Func<FlowLoopWait?> On(Func<int?> calls)
        => () => calls() is { } alone ? new FlowLoopWait(alone, [], TimeProvider.System) : null;

    /// <summary>Holds the test's flow on <paramref name="waiting"/>, as an await of it on that flow would.</summary>
    private void AsTheTest<T>(RunWait<T> waiting) => ExecutionContext.Run(_test, _ => waiting.GetAwaiter(), state: null);

    /// <summary>
    /// A wait for a start that was made, by its name or by another name of the same start, ends at once; a wait for one the
    /// session it waits in never makes fails as that session ends, and one begun while no session is under way fails at once,
    /// each naming what it waited for and every start made before, in order - never by a clock. Red where such a wait goes on
    /// past its session's end, or fails naming nothing: a row whose run spells a step otherwise, or whose session ended without
    /// it, then holds the test process for as long as it lives, as rows of an earlier engine did (the hangs of the plan told
    /// rows on Linux and macOS). Where the wait goes on, this row fails (<see cref="EndedAsync"/>).
    /// </summary>
    [Fact]
    public async Task AWaitForAStartItsSessionNeverMade_FailsAsTheSessionEnds_NamingItAndEveryStartMadeBefore()
    {
        var starts = new StepStarts();
        starts.Made("plan");
        var planned = starts.WaitAsync("plan");
        await EndedAsync(planned.Task, "the wait for 'plan', made before it,");
        await planned;

        var checking = starts.WaitAsync("check");
        await EndedAsync(checking.Task, "the wait for 'check', begun while no session was under way,");
        var idle = await Assert.ThrowsAsync<Xunit.Sdk.FailException>(() => checking.Task);
        Assert.Equal("'check' was never started, and no session of the run is under way; the run started, in order: plan", idle.Message);

        // An engine that never says it waits on its calls alone: only the session's end fails the wait.
        var engine = new object();
        starts.SessionBegan(engine, On(() => null));
        var waiting = starts.WaitAsync("build");
        starts.Made("think", "think@1");
        var thinking = starts.WaitAsync("think@1");
        await EndedAsync(thinking.Task, "the wait for 'think@1', made by another name of its start,");
        await thinking;
        Assert.False(waiting.IsCompleted, "the wait ended while its session went on");

        starts.SessionEnded(engine);
        await EndedAsync(waiting.Task, "the wait for 'build', whose session ended without it,");
        var ended = await Assert.ThrowsAsync<Xunit.Sdk.FailException>(() => waiting.Task);
        Assert.Equal("'build' was never started: the session it waited in ended without it; the run started, in order: plan, think", ended.Message);
    }

    /// <summary>
    /// A wait handed the session it waits in, driven on another thread, waits for that session however it stands as the wait
    /// begins, and fails as it ends without the start. Red where it fails before its session has begun, or goes on past its end
    /// - which this row tells (<see cref="EndedAsync"/>), never holding the process.
    /// </summary>
    [Fact]
    public async Task AWaitHandedItsSession_FailsAsThatSessionEnds_ThoughNoneHadBegunAsItBegan()
    {
        var starts = new StepStarts();
        var session = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var waiting = starts.WaitAsync("build", session.Task);
        Assert.False(waiting.IsCompleted, "the wait ended before its session did");

        session.SetResult();
        await EndedAsync(waiting.Task, "the wait for 'build', whose session ended without it,");
        var ended = await Assert.ThrowsAsync<Xunit.Sdk.FailException>(() => waiting.Task);
        Assert.Equal("'build' was never started: its session ended without it; the run started none", ended.Message);
    }

    /// <summary>
    /// A call held on a hand the test opens is counted held no more, so a run whose engine still says the call is in flight
    /// is not quiet; once the engine says its loop waits on no call at all, the wait the test awaits fails, saying so - never
    /// by a clock. Red where an opened hand still counts its call held (the wait fails while the engine's call works on), or
    /// where a run quiet with no call in flight is never read quiet (the wait goes on for as long as the process lives).
    /// </summary>
    [Fact]
    public async Task AWaitTheTestAwaits_FailsOnceTheRunIsQuietWithNoCall_NotWhileAnOpenedHandsCallWorks()
    {
        var starts = new StepStarts();
        int? calls = 1;
        var engine = new object();
        starts.SessionBegan(engine, On(() => calls));
        var gate = new StepStarts.Gate(starts);
        var handed = gate.Hand(TestContext.Current.CancellationToken);
        gate.SetResult();
        await EndedAsync(handed, "the call held on the hand the test opened");

        var waiting = starts.WaitAsync("build");

        // The test's flow is held on the wait from here, as an await of it says: it does nothing to the run until the wait ends.
        AsTheTest(waiting);
        await GoesOnForTurnsAsync(waiting.Task, "the wait for 'build', while the call let go of works on,");

        calls = 0;
        starts.LoopTurned();
        await EndedAsync(waiting.Task, "the wait for 'build', in a run quiet with no call in flight,");
        var quiet = await Assert.ThrowsAsync<Xunit.Sdk.FailException>(() => waiting.Task);
        Assert.Equal("'build' was never started: the run went quiet without it, with no call in flight; the run started none", quiet.Message);
        starts.SessionEnded(engine);
    }

    /// <summary>
    /// A call is counted held on the test's hand only while it waits there: one whose token ends lets go of it, one handed a
    /// token already ended never holds it, and one handed a hand already opened holds nothing; so beside the engine's one
    /// call in flight none of those makes the run quiet, and a wait the run never ends goes on, until a call that does wait
    /// on a shut hand is held, and then it fails. Red where a call its token ends, or one whose token had ended, still counts
    /// held, or where an opened hand counts a call it never holds - the wait then fails while the engine's call works on.
    /// </summary>
    [Fact]
    public async Task ACallIsCountedHeld_OnlyWhileItWaitsOnAShutHand_NotOnceItsTokenEnds()
    {
        var starts = new StepStarts();
        var engine = new object();
        starts.SessionBegan(engine, On(() => 1));
        using var ends = new CancellationTokenSource();
        var gate = new StepStarts.Gate(starts);
        var letGo = gate.Hand(ends.Token);
        await ends.CancelAsync();
        await EndedAsync(letGo, "the call held on the hand, its token ended,");

        var written = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var waiting = starts.Until(written.Task, "the change 'Done' was never written");
        AsTheTest(waiting);
        await GoesOnForTurnsAsync(waiting.Task, "the wait on the change, the one call whose token ended let go,");

        _ = gate.Hand(ends.Token);
        await GoesOnForTurnsAsync(waiting.Task, "the wait on the change, beside a call handed a token already ended,");

        var opened = new StepStarts.Gate(starts);
        opened.SetResult();
        await EndedAsync(opened.Hand(TestContext.Current.CancellationToken), "a call handed a hand already opened");
        await GoesOnForTurnsAsync(waiting.Task, "the wait on the change, beside a call handed a hand already opened,");

        var held = new StepStarts.Gate(starts);
        _ = held.Hand(TestContext.Current.CancellationToken);
        await EndedAsync(waiting.Task, "the wait on the change, the engine's call held,");
        var quiet = await Assert.ThrowsAsync<Xunit.Sdk.FailException>(() => waiting.Task);
        Assert.Equal("the change 'Done' was never written: the run went quiet without it, its one call in flight held by the test; the run started none", quiet.Message);

        held.SetResult();
        gate.SetResult();
        starts.SessionEnded(engine);
    }

    /// <summary>
    /// A run is read quiet only where every one of these holds: no flow of the test acts (a flow beside its own that has not
    /// ended keeps it from it), every engine driving says its loop waits on its calls alone (one that says otherwise keeps it
    /// from it), and every call in flight is held on the test's hand (one more in flight than held keeps it from it); then a
    /// wait on anything the run gives fails, saying what never came and how many calls the test holds. Red where any one of
    /// the three is not weighed - the wait then fails while the run may still act - or where the run, quiet, is never read so.
    /// </summary>
    [Fact]
    public async Task ARunIsQuiet_OnlyWhereNoFlowActsTheEngineWaitsOnItsCallsAloneAndTheTestHoldsEach()
    {
        var starts = new StepStarts();
        int? calls = null;
        var engine = new object();
        starts.SessionBegan(engine, On(() => calls));
        var written = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var waiting = starts.Until(written.Task, "the change 'Done' was never written");

        // Each look below has one of the three alone keep the run from quiet.
        AsTheTest(waiting);
        await GoesOnForTurnsAsync(waiting.Task, "the wait on the change, while the engine waits on more than its calls,");

        var acting = new TaskCompletionSource();
        var beside = starts.Beside(() => acting.Task);
        calls = 1;
        var gate = new StepStarts.Gate(starts);
        _ = gate.Hand(TestContext.Current.CancellationToken);
        await GoesOnForTurnsAsync(waiting.Task, "the wait on the change, while a flow beside the test's own acts,");

        calls = 2;
        acting.SetResult();
        await EndedAsync(beside, "the flow beside the test's own");
        await GoesOnForTurnsAsync(waiting.Task, "the wait on the change, while one of the engine's two calls works,");

        _ = gate.Hand(TestContext.Current.CancellationToken);
        await EndedAsync(waiting.Task, "the wait on the change, in a run whose every call the test holds,");
        var quiet = await Assert.ThrowsAsync<Xunit.Sdk.FailException>(() => waiting.Task);
        Assert.Equal("the change 'Done' was never written: the run went quiet without it, each of its 2 calls in flight held by the test; the run started none", quiet.Message);

        gate.SetResult();
        starts.SessionEnded(engine);
    }

    /// <summary>
    /// A call held on the test's hand counts against the engine whose session it was made in: one an ended session left held
    /// stands for no call of an engine that drives after it, so beside that engine's one working call the run is not quiet and
    /// a wait the run never ends goes on; once that engine's call too is held, the wait fails. Red where the held hands are
    /// weighed against the driving engines' calls in one sum - the ended session's hold then stands for the new engine's
    /// working call, and the wait fails while that call may still end it.
    /// </summary>
    [Fact]
    public async Task AHoldAnEndedSessionLeft_StandsForNoCallOfAnEngineThatDrivesAfterIt()
    {
        var starts = new StepStarts();
        var first = new object();
        starts.SessionBegan(first, On(() => 1));
        var deaf = new StepStarts.Gate(starts);
        _ = deaf.Hand(TestContext.Current.CancellationToken);
        starts.SessionEnded(first);

        var second = new object();
        starts.SessionBegan(second, On(() => 1));
        var written = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var waiting = starts.Until(written.Task, "the change 'Done' was never written");
        AsTheTest(waiting);
        await GoesOnForTurnsAsync(waiting.Task, "the wait on the change, while the second engine's one call works,");

        var held = new StepStarts.Gate(starts);
        _ = held.Hand(TestContext.Current.CancellationToken);
        await EndedAsync(waiting.Task, "the wait on the change, the second engine's call held,");
        var quiet = await Assert.ThrowsAsync<Xunit.Sdk.FailException>(() => waiting.Task);
        Assert.Equal("the change 'Done' was never written: the run went quiet without it, its one call in flight held by the test; the run started none", quiet.Message);

        held.SetResult();
        deaf.SetResult();
        starts.SessionEnded(second);
    }

    /// <summary>
    /// A wait on what the run gives fails, saying what never came, as the last session under way when it began ends without
    /// it; one begun while no session is under way - a record's, made before the session that writes it - waits for the next
    /// session, and fails as that one ends without it. Red where such a wait outlives the sessions it waited in: a record
    /// never written then holds the test process for as long as it lives, for no engine drives to be read quiet.
    /// </summary>
    [Fact]
    public async Task AWaitOnWhatTheRunGives_FailsAsTheLastSessionItWaitedInEnds_OneBegunBeforeAnyWaitingForTheNext()
    {
        var starts = new StepStarts();
        var never = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var early = starts.Until(never.Task, "the change 'Done' was never written");
        var engine = new object();
        starts.SessionBegan(engine, On(() => null));
        var late = starts.Until(never.Task, "the change 'Failed' was never written");
        await GoesOnForTurnsAsync(early.Task, "the wait begun before the session, while it goes on,");
        Assert.False(late.IsCompleted, "the wait begun in the session ended while it went on");

        starts.SessionEnded(engine);
        await EndedAsync(early.Task, "the wait begun before the session, the session ended,");
        await EndedAsync(late.Task, "the wait begun in the session, the session ended,");
        var before = await Assert.ThrowsAsync<Xunit.Sdk.FailException>(() => early.Task);
        var within = await Assert.ThrowsAsync<Xunit.Sdk.FailException>(() => late.Task);
        Assert.Equal("the change 'Done' was never written: the session it waited in ended without it; the run started none", before.Message);
        Assert.Equal("the change 'Failed' was never written: the session it waited in ended without it; the run started none", within.Message);
    }

    /// <summary>
    /// A call its token ends is let go of by the hand that held it before the call goes on, so the engine told of its end reads
    /// no call held where the one left works of its own: a wait beside it goes on, and fails once that one is held too. Red
    /// where the call goes on first: for that moment its hold stands for the call at work, and the run is read quiet while
    /// that call may still bring what is waited for.
    /// </summary>
    [Fact]
    public async Task ACallItsTokenEnds_IsLetGoOfBeforeItGoesOn_NeverStandingForAnotherAtWork()
    {
        var starts = new StepStarts();
        var calls = 2;
        var engine = new object();
        starts.SessionBegan(engine, On(() => Volatile.Read(ref calls)));
        using var ending = new CancellationTokenSource();
        var ended = new StepStarts.Gate(starts).Hand(ending.Token).ContinueWith(
            _ =>
            {
                Volatile.Write(ref calls, 1);
                starts.LoopTurned();
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
        var written = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var waiting = starts.Until(written.Task, "the change 'Done' was never written");
        AsTheTest(waiting);

        // The token ends the call on this thread, and the call tells the engine of its end before this returns.
        ending.Cancel();
        Assert.True(ended.IsCompletedSuccessfully, "the call its token ended went on after the token");
        await GoesOnForTurnsAsync(waiting.Task, "the wait on the change, while the call left works,");

        var held = new StepStarts.Gate(starts);
        _ = held.Hand(TestContext.Current.CancellationToken);
        await EndedAsync(waiting.Task, "the wait on the change, the call left held,");
        var quiet = await Assert.ThrowsAsync<Xunit.Sdk.FailException>(() => waiting.Task);
        Assert.Equal("the change 'Done' was never written: the run went quiet without it, its one call in flight held by the test; the run started none", quiet.Message);

        held.SetResult();
        starts.SessionEnded(engine);
    }

    /// <summary>
    /// A call kept until its step is asked for its handoff is held on the run as one on the test's hand is: beside it a wait for
    /// a start spelt otherwise fails as the run goes quiet; and once the asking has come the call goes on, held no more, so a
    /// wait beside it goes on while it works. Red where such a call is not counted held - the asking comes only once the
    /// test goes on, and the test waits for ever - or where it is counted so past its asking.
    /// </summary>
    [Fact]
    public async Task ACallKeptUntilItsStepIsAskedForItsHandoff_IsHeldUntilThen_AndNoLonger()
    {
        var starts = new StepStarts();
        var engine = new object();
        starts.SessionBegan(engine, On(() => 1));
        var handoff = new DssHarness.Core.Agents.AgentHandoffSignal(TimeSpan.FromMinutes(1));
        var kept = starts.AskedAsync(handoff, TestContext.Current.CancellationToken);
        var misnamed = starts.WaitAsync("biuld");
        AsTheTest(misnamed);
        await EndedAsync(misnamed.Task, "the wait for 'biuld', beside the call kept until its asking,");
        var quiet = await Assert.ThrowsAsync<Xunit.Sdk.FailException>(() => misnamed.Task);
        Assert.Equal("'biuld' was never started: the run went quiet without it, its one call in flight held by the test; the run started none", quiet.Message);

        handoff.Ask("the run is pausing");
        await EndedAsync(kept, "the call kept until its asking");
        Assert.Equal("the run is pausing", (await kept).Why);

        var waiting = starts.WaitAsync("build");
        AsTheTest(waiting);
        await GoesOnForTurnsAsync(waiting.Task, "the wait for 'build', while the call asked works,");
        starts.SessionEnded(engine);
    }

    /// <summary>
    /// An asking that has come keeps the run from quiet until the call that waits for it goes on: beside it, a wait goes on
    /// though the call is still counted held. Red where the asking is passed over: the wait is then failed while the call is
    /// about to go on.
    /// </summary>
    [Fact]
    public async Task AnAskingThatHasCome_KeepsTheRunFromQuiet_UntilItsCallGoesOn()
    {
        var starts = new StepStarts();
        var engine = new object();
        int? calls = null;
        starts.SessionBegan(engine, On(() => calls));
        var handoff = new DssHarness.Core.Agents.AgentHandoffSignal(TimeSpan.FromMinutes(1));

        // The run is read inside the asking's own completion, before the call hears of it: this listener is the first, and goes
        // on only once the run was read.
        var read = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        RunWait<string>? waiting = null;
        _ = handoff.WhenAsked.ContinueWith(
            _ =>
            {
                calls = 1;
                starts.LoopTurned();
                read.SetResult(waiting!.IsCompleted);
                calls = null;
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
        var kept = starts.AskedAsync(handoff, TestContext.Current.CancellationToken);
        waiting = starts.WaitAsync("build");
        AsTheTest(waiting);
        handoff.Ask();
        await EndedAsync(read.Task, "the reading of the run as the asking came");
        Assert.False(await read.Task, "the wait for 'build' was failed as the asking came");
        await EndedAsync(kept, "the call kept until its asking");
        starts.SessionEnded(engine);
    }

    /// <summary>
    /// A call held on the test's hand that ends by its step's asking, or by its own token, is let go of by the hand before it goes
    /// on, so its hold never stands for another call at work: a wait beside that one goes on, and fails once it is held too. Red
    /// where the hand goes on counting it - the wait is then failed while the other call may still end it.
    /// </summary>
    /// <param name="asked">Whether its step's asking ends it, rather than its token.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACallHeldUnlessItsStepIsAsked_IsLetGoOfHoweverItEnds(bool asked)
    {
        var starts = new StepStarts();
        var engine = new object();
        starts.SessionBegan(engine, On(() => 1));
        using var ending = new CancellationTokenSource();
        var handoff = new DssHarness.Core.Agents.AgentHandoffSignal(TimeSpan.FromMinutes(1));
        var ended = new StepStarts.Gate<string>(starts).HandAsync(handoff, asking => asking.Why, ending.Token);

        if (asked)
        {
            handoff.Ask("asked");
            await EndedAsync(ended, "the call, its step asked,");
            Assert.Equal("asked", await ended);
        }
        else
        {
            await ending.CancelAsync();
            await EndedAsync(ended, "the call, its token ended,");
            _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ended);
        }

        var waiting = starts.WaitAsync("build");
        AsTheTest(waiting);
        await GoesOnForTurnsAsync(waiting.Task, "the wait for 'build', while another call works,");

        var hand = new StepStarts.Gate<string>(starts);
        var held = hand.HandAsync(new(TimeSpan.FromMinutes(1)), asking => asking.Why, TestContext.Current.CancellationToken);
        await EndedAsync(waiting.Task, "the wait for 'build', that call held,");
        var quiet = await Assert.ThrowsAsync<Xunit.Sdk.FailException>(() => waiting.Task);
        Assert.Equal("'build' was never started: the run went quiet without it, its one call in flight held by the test; the run started none", quiet.Message);

        hand.SetResult("handed");
        await EndedAsync(held, "the call the hand held");
        Assert.Equal("handed", await held);
        starts.SessionEnded(engine);
    }

    /// <summary>
    /// A call's wait on the run whose own token has ended holds the call no more, whether the token ended before the call awaited
    /// it or after: beside another call at work, a wait of the test's goes on. Red where the wait still counts its call held -
    /// that hold then stands for the call at work, and the test's wait is failed while it may still end it.
    /// </summary>
    /// <param name="awaited">Whether the call awaits its wait before the token ends, rather than after.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACallsWaitWhoseTokenEnded_HoldsTheCallNoMore(bool awaited)
    {
        var starts = new StepStarts();
        var engine = new object();
        starts.SessionBegan(engine, On(() => 1));
        using var ending = new CancellationTokenSource();
        var never = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

        // This flow is a call's of the engine's: what it awaits holds that call.
        var calls = starts.Until(never.Task, "the change 'Running' was never written").WaitAsync(ending.Token);

        if (awaited)
        {
            _ = calls.GetAwaiter();
            await ending.CancelAsync();
        }
        else
        {
            await ending.CancelAsync();
            _ = calls.GetAwaiter();
        }

        await EndedAsync(calls.Task, "the call's wait, its token ended,");
        var waiting = starts.WaitAsync("build");
        AsTheTest(waiting);
        await GoesOnForTurnsAsync(waiting.Task, "the wait for 'build', while another call works,");
        starts.SessionEnded(engine);
    }

    /// <summary>
    /// A wait for either of two fails, saying what never came, as the session it waited in ends without both. Red where it is
    /// not held for that session: it then goes on for as long as the process lives, for no engine drives to be read quiet.
    /// </summary>
    [Fact]
    public async Task AWaitForEitherOfTwo_FailsAsTheSessionItWaitedInEnds()
    {
        var starts = new StepStarts();
        var engine = new object();
        starts.SessionBegan(engine, On(() => null));
        var never = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var either = starts.EitherAsync("build", never.Task, "neither 'build' was started nor the other came");
        await GoesOnForTurnsAsync(either.Task, "the wait for either, while its session goes on,");
        starts.SessionEnded(engine);
        await EndedAsync(either.Task, "the wait for either, its session ended,");
        var ended = await Assert.ThrowsAsync<Xunit.Sdk.FailException>(() => either.Task);
        Assert.Equal("neither 'build' was started nor the other came: the session it waited in ended without it; the run started none", ended.Message);
    }

    /// <summary>
    /// Every file of a class of rows whose runner holds its run's starts - by the starts or a holder of them it names, or as a
    /// part of a class another file of which does - holds a step's call and an asking on a hand of them
    /// (<see cref="StepStarts.Gate{T}"/>, <see cref="StepStarts.AskedAsync"/>), never on a source of its own the starts cannot
    /// count, nor on its handoff's asking bare, nor on a delay without end, and hands none out as a raw task: beside a call held so the run is never read quiet,
    /// and a wait for what it never gives holds the test process. Nor does any flow of theirs await such a source, or a session's
    /// end, with neither a bound nor the starts, or compose two waits into one outside them. Read of the sources; the one
    /// result of its own that stays is a fake runner's, which its stop ends and its hand is passed on to, and the one asking
    /// read bare tells a test a turn began, no call held on it.
    /// </summary>
    [Fact]
    public void ARunnerThatHoldsItsStarts_HoldsItsCallsOnTheirHands_AndItsRowsAwaitNothingUnbounded()
    {
        Assert.Contains("FlowCoordinatorTests.Caps.cs", RowsOfTheStarts().Select(file => file.Name));
        Assert.Contains("FlowResumeTests.cs", RowsOfTheStarts().Select(file => file.Name));
        Assert.Equal(
            [
                "FlowPauseTests.cs: var ended = new TaskCompletionSource<FlowStepResult>();",
                "FlowPauseTests.cs: _ = run.Telling?.Handoff.WhenAsked.ContinueWith(_ => turning.TrySetResult(), cancellationToken, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);",
            ],
            RowsOfTheStarts().SelectMany(file => Unheld(file.Lines).Select(line => $"{file.Name}: {line}")));
    }

    /// <summary>
    /// The reading of <see cref="ARunnerThatHoldsItsStarts_HoldsItsCallsOnTheirHands_AndItsRowsAwaitNothingUnbounded"/> says each
    /// form a call or a row is held in with neither a hand of the starts nor a bound, and none of those that have one. Red where a
    /// form is passed over, which would leave the reading green over a row that can hang.
    /// </summary>
    /// <param name="refused">Whether the last of the lines is held so.</param>
    /// <param name="lines">The lines of a source.</param>
    [Theory]
    [InlineData(true, "var held = new TaskCompletionSource<FlowStepResult>();")]
    [InlineData(true, "var answered = new TaskCompletionSource<FlowAdvice>();")]
    [InlineData(true, "await Task.Delay(Timeout.Infinite, over);")]
    [InlineData(true, "await runner.Starts.Until(Task.WhenAny(one, other), \"neither came\");")]
    [InlineData(true, "await begun.Task;")]
    [InlineData(true, "await runner.Begun.Task.ConfigureAwait(false);")]
    [InlineData(true, "await begun[at].Task.WaitAsync(cancel);")]
    [InlineData(false, "await begun.Task.WaitAsync(Bound, Token);")]
    [InlineData(false, "await begun.Task.WaitAsync(TimeSpan.FromSeconds(30), cancel);")]
    [InlineData(false, "await begun.Task.WaitAsync(TestBound.Hang, cancel);")]
    [InlineData(true, "await new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously).Task;")]
    [InlineData(true, "var before = failed[at].Task;", "await before.ConfigureAwait(false);")]
    [InlineData(false, "var before = failed[at].Task;", "await before.WaitAsync(Bound, Token);")]
    [InlineData(true, "_ = await run.Telling!.Handoff.WhenAsked.WaitAsync(token);")]
    [InlineData(true, "_ = await coordinator.RunAsync(Token);")]
    [InlineData(true, "Assert.Equal(FlowRunStatus.Done, (await coordinator.RunAsync(cancel).WaitAsync(cancel)).Status);")]
    [InlineData(true, "_ = await TestAdvice.Coordinator(definition, runner, facts).RunAsync(Token);")]
    [InlineData(false, "_ = await coordinator.RunAsync(Token).WaitAsync(Bound, Token);")]
    [InlineData(false, "_ = await coordinator.EndsAsync(Token);")]
    [InlineData(true, "_ = await Assert.ThrowsAsync<HarnessException>(() => coordinator.RunAsync(Token));")]
    [InlineData(true, "var session = coordinator.RunAsync(Token);", "Assert.Equal(FlowRunStatus.Done, (await session).Status);")]
    [InlineData(true, "var session = coordinator.RunAsync(Token);", "_ = await session.WaitAsync(Token);")]
    [InlineData(true, "var session = Task.Run(() => coordinator.RunAsync(Token), Token);", "await session;")]
    [InlineData(true, "var session = coordinator.RunAsync(Token);", "_ = await Assert.ThrowsAsync<HarnessException>(() => session);")]
    [InlineData(false, "var session = coordinator.RunAsync(Token);", "_ = await coordinator.Ends(session);")]
    [InlineData(false, "var session = coordinator.RunAsync(Token);", "_ = await session.WaitAsync(Bound, Token);")]
    [InlineData(true, "Assert.Equal(FlowHandedOver.Taken, (await engine.OfferAnswerAsync(asked.Id, \"retry\")).How);")]
    [InlineData(true, "Assert.Equal(FlowHandedOver.Taken, (await engine.OfferAmendmentAsync(\"do less\").WaitAsync(Token)).How);")]
    [InlineData(false, "Assert.Equal(FlowHandedOver.Taken, (await engine.OfferAnswerAsync((await AskedAsync(engine)).Id, \"retry\").WaitAsync(Bound, Token)).How);")]
    [InlineData(false, "Assert.Equal(FlowHandedOver.Taken, (await engine.Weighed(engine.OfferAnswerAsync(asked.Id, \"retry\"))).How);")]
    [InlineData(false, "Assert.Equal(FlowRunStatus.Done, (await Task.Run(() => coordinator.RunAsync(Token), Token).WaitAsync(Bound, Token)).Status);")]
    [InlineData(true, "Assert.Equal(FlowRunStatus.Done, (await Task.Run(() => coordinator.RunAsync(Token), Token).WaitAsync(Token)).Status);")]
    [InlineData(true, "public Task Seen => _seen.Task;")]
    [InlineData(true, "public Task<bool> SeenAsync(string name) => _seen[name].Task;")]
    [InlineData(false, "public RunWait<bool> Seen => starts.Until(_seen.Task, \"it never came\");")]
    [InlineData(true, "_ = await _asked.Reader.ReadAsync(cancellationToken);")]
    [InlineData(true, "while (true)", "{", "await Task.Delay(1, cancellationToken);")]
    [InlineData(false, "while (true)", "{", "await Task.Delay(10, bound.Token);")]
    [InlineData(false, "while (true)", "{", "}", "await Task.Delay(1, cancellationToken);")]
    public void TheReadingOfTheRowsOfTheStarts_SaysEachFormHeldWithNeitherAHandNorABound(bool refused, params string[] lines)
        => Assert.Equal(refused ? [lines[^1]] : [], Unheld(lines));

    /// <summary>
    /// A run waits on the hold its step has as its start is told, whatever the row that start wakes gives the step at once:
    /// opening that hold ends that run, and the other is the next run's. Red where the runner tells the start first and only
    /// then takes the hold: the run waits on the next one's, and opening its own ends nobody.
    /// </summary>
    [Fact]
    public async Task ARunIsHeldByTheHoldItsStartFound_NotByOneTheRowItWokePutThere()
    {
        var runner = new FlowPlanUpdateTests.FakeRunner();
        var first = runner.Hold("build");
        StepStarts.Gate<FlowStepResult>? next = null;
        runner.Starts.AsMade = _ => next ??= runner.Hold("build");
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", "name: flow\nsteps:\n  - name: build\n    type: orient\n");
        var coordinator = TestAdvice.Coordinator(definition, runner, new FlowPlanUpdateTests.RunnerFacts(), new JumpingClock());
        var session = coordinator.RunAsync(TestContext.Current.CancellationToken);

        await runner.StartedAsync("build");
        _ = first.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));

        Assert.Equal(FlowRunStatus.Done, (await runner.Starts.Ended(session, "the session never ended, its step's own hold open")).Status);
        Assert.NotNull(next);
    }

    /// <summary>
    /// A session that ends otherwise than done writes into the test's output each step whose failure ended the run, with its error, before the row that waits for it goes
    /// on; one that ends done writes nothing. Red where a row over a run that must end done shows, as it fails, a status alone.
    /// </summary>
    [Fact]
    public async Task ASessionThatEndsOtherwiseThanDone_IsWrittenIntoTheTestsOutput_WithEachStepThatFailedAndWhy()
    {
        var token = TestContext.Current.CancellationToken;
        var output = TestContext.Current.TestOutputHelper!;
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", "name: flow\nsteps:\n  - name: read\n    type: orient\n  - name: build\n    type: orient\n    dependsOn: [read]\n");

        FlowCoordinator Over(FlowStepResult built)
            => TestAdvice.Coordinator(definition, new FlowPlanUpdateTests.FakeRunner().On("build", _ => built), new FlowPlanUpdateTests.RunnerFacts(), new JumpingClock());

        Assert.Equal(FlowRunStatus.Done, (await Over(FlowStepResult.Ended(passed: true, HarnessExit.Success)).EndsAsync(token)).Status);
        Assert.Equal(string.Empty, output.Output);

        var end = await Over(FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "the compiler met no file")).EndsAsync(token);
        Assert.Equal(FlowRunStatus.Failed, end.Status);
        Assert.Equal($"the session ended Failed: {end.Summary}\n  build ({HarnessExit.CommandFailed}): the compiler met no file", output.Output.TrimEnd().ReplaceLineEndings("\n"));
    }

    /// <summary>
    /// Every runner of a test's tells a start last: what it answers from is taken, and what it keeps of the run kept, before the
    /// row that start wakes acts. Told first, the row may give the step another hold, or read what is not kept yet, before the
    /// runner's own thread goes on - on a slow machine alone (<see cref="ARunIsHeldByTheHoldItsStartFound_NotByOneTheRowItWokePutThere"/>).
    /// Read of the sources.
    /// </summary>
    [Fact]
    public void ARunnerTellsAStart_OnceItHoldsAllItAnswersFromAndHasKeptTheRun()
        => Assert.Empty(RowsOfTheStarts().SelectMany(file => TakenLate(file.Lines).Select(line => $"{file.Name}: {line}")));

    /// <summary>
    /// The reading of <see cref="ARunnerTellsAStart_OnceItHoldsAllItAnswersFromAndHasKeptTheRun"/> says each form a runner takes
    /// what it answers from, or keeps a run, in after it told the start, and none before it or of another member.
    /// </summary>
    /// <param name="late">Whether the last of the lines is late.</param>
    /// <param name="lines">The lines of a source.</param>
    [Theory]
    [InlineData(true, "_starts.Made(run.Spelling);", "if (_gates.TryGetValue(run.Step.Name, out var gate))")]
    [InlineData(true, "Starts.Made(DssHarness.Core.Work.Uncounted(() => run.Spelling));", "", "return _scripts.GetValueOrDefault(run.Step.Name, _ => Done)(run);")]
    [InlineData(true, "starts.Made(spelling);", "if (_deaf.Contains(run.Step.Name))")]
    [InlineData(true, "_starts.Made(spelling);", "return _heldTurns.ContainsKey(run.Step.Name) ? ended.Task : Answers();")]
    [InlineData(true, "_starts.Made(spelling);", "Runs.Add(run);")]
    [InlineData(true, "_begun.Made(spelling);", "Given[run.Attempt] = run.Handoff;")]
    [InlineData(true, "_starts.Made(spelling);", "return _gates[run.Step.Name].Hand(cancellationToken);")]
    [InlineData(false, "var gate = _gates.GetValueOrDefault(run.Step.Name);", "Runs.Add(run);", "_starts.Made(spelling);")]
    [InlineData(false, "_starts.Made(spelling);", "// _gates.TryGetValue(run.Step.Name, out var gate)")]
    [InlineData(false, "_starts.Made(spelling);", "return script(run);")]
    [InlineData(false, "            _starts.Made(spelling);", "        }", "", "        public Runner On(string step)", "            _scripts[step] = script;")]
    public void TheReadingOfTheRowsOfTheStarts_SaysWhatARunnerTakesOrKeepsLate(bool late, params string[] lines)
        => Assert.Equal(late ? [lines[^1]] : [], TakenLate(lines));

    /// <summary>
    /// Each of <paramref name="lines"/>, trimmed, that reads or writes a table of the runner's own - a hold, a script, a run kept -
    /// after a line of the same member told a start.
    /// </summary>
    private static IEnumerable<string> TakenLate(IEnumerable<string> lines)
    {
        var tells = Reading($@"\b(?:\w*[sS]tarts|_begun)\.{nameof(StepStarts.Made)}\(");
        var table = Reading(@"(?<![\w.])(?:_\w+|[A-Z]\w*)(?:\.(?:TryGetValue|GetValueOrDefault|Contains|ContainsKey|Add|TryAdd|Remove)\(|\[)");
        var member = Reading(@"^ +(?:public|private|internal|protected)\b");
        var told = false;

        foreach (var line in lines.Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal)))
        {
            told &= !member.IsMatch(line);

            if (told && table.IsMatch(line))
            {
                yield return line.Trim();
            }

            told |= tells.IsMatch(line);
        }
    }

    /// <summary>
    /// Every row that watches its records for what comes after its watch begins, begins it before it lets go what that comes of:
    /// a call of its runner it holds, the session, an answer, a stop. Begun after, the run may have written it already, on a
    /// thread of its own, and a run with nothing left to do goes quiet without writing it again: a watch no run ends. Read of
    /// the sources, but <see cref="FlowResumeTests"/>', whose watches are answered by what was written before them too.
    /// </summary>
    [Fact]
    public void AWatchOfWhatIsWrittenAfterIt_IsBegunBeforeWhatItWatchesForIsLetGo()
        => Assert.Empty(RowsOfTheStarts()
            .Where(file => file.Name != $"{nameof(FlowResumeTests)}.cs")
            .SelectMany(file => BegunLate(file.Lines).Select(line => $"{file.Name}: {line}")));

    /// <summary>
    /// The reading of <see cref="AWatchOfWhatIsWrittenAfterIt_IsBegunBeforeWhatItWatchesForIsLetGo"/> says a watch begun after a
    /// call is let go, with nothing awaited between, and none begun before it, after an await, or beside a call another flow
    /// lets go.
    /// </summary>
    /// <param name="late">Whether the last of the lines begins its watch late.</param>
    /// <param name="lines">The lines of a source.</param>
    [Theory]
    [InlineData(true, "held.SetResult(done);", "var seen = records.SeenAsync(Holds);")]
    [InlineData(true, "held.SetResult(done);", "Assert.Empty(asked);", "await records.SeenAsync(Holds);")]
    [InlineData(true, "gate.Done();", "var said = records.SaidAsync(kind, \"q1\");")]
    [InlineData(true, "gate.Fail(1);", "using (records)", "{", "    var seen = records.SeenAsync(Holds);")]
    [InlineData(true, "var session = coordinator.RunAsync(Token);", "var seen = records.SeenAsync(Holds);")]
    [InlineData(true, "Assert.True(coordinator.TryAnswer(\"q1\", \"skip\", out _));", "var seen = records.SeenAsync(Holds);")]
    [InlineData(true, "_ = await coordinator.Weighed(coordinator.OfferAnswerAsync(\"q1\", \"retry\"));", "var seen = records.SeenAsync(Holds);")]
    [InlineData(true, "coordinator.RequestStop();", "var seen = records.SeenAsync(Holds);")]
    [InlineData(false, "var seen = records.SeenAsync(Holds);", "held.SetResult(done);")]
    [InlineData(false, "gate.Done();", "await first;", "var seen = records.SeenAsync(Holds);")]
    [InlineData(false, "scheduled: turn =>", "{", "    _ = walked.TrySetResult();", "});", "var seen = records.SeenAsync(Holds);")]
    [InlineData(false, "    gate.Done();", "}", "", "private static async Task OtherAsync()", "{", "    var seen = records.SeenAsync(Holds);")]
    public void TheReadingOfTheRowsOfTheStarts_SaysAWatchBegunLate(bool late, params string[] lines)
        => Assert.Equal(late ? [lines[^1].Trim()] : [], BegunLate(lines));

    /// <summary>
    /// Each of <paramref name="lines"/>, trimmed, that begins a watch of what a run writes from then on, where a line before it
    /// in the same block or one around it let go of what the run waited on, and none between awaited anything.
    /// </summary>
    private static IEnumerable<string> BegunLate(IEnumerable<string> lines)
    {
        var watches = Reading(@"\w\.(?:SeenAsync|SaidAsync|FlushedIn)\(");
        var letsGo = Reading(
            $@"\.(?:{nameof(TaskCompletionSource.SetResult)}|{nameof(TaskCompletionSource.TrySetResult)}|{nameof(TaskCompletionSource.SetException)}|Done|End|Fail|Ask|Release"
            + $@"|{nameof(FlowCoordinator.RunAsync)}|{nameof(FlowCoordinator.TryAnswer)}|{nameof(FlowCoordinator.OfferAnswerAsync)}|{nameof(FlowCoordinator.OfferAmendmentAsync)}"
            + $@"|{nameof(FlowCoordinator.AmendmentHandedOver)}|{nameof(FlowCoordinator.RequestStop)})\(");

        // The blocks around the line that let go since they last awaited, the innermost on top, by how far each is indented.
        var let = new Stack<int>();

        foreach (var line in lines.Where(line => line.Trim() is [_, ..] said && !said.StartsWith("//", StringComparison.Ordinal)))
        {
            var indent = line.Length - line.TrimStart().Length;
            var said = line.Trim();

            // A line less indented ended every block deeper than it: what one let go, another flow or an earlier member did.
            while (let.TryPeek(out var deeper) && deeper > indent)
            {
                _ = let.Pop();
            }

            if (let.Count > 0 && watches.IsMatch(line))
            {
                yield return said;
            }

            if (said.Contains("await ", StringComparison.Ordinal))
            {
                let.Clear();
            }

            if (letsGo.IsMatch(line))
            {
                let.Push(indent);
            }
        }
    }

    /// <summary>The sources of the rows whose runners hold their starts, by name: each file that names the starts or a holder of them, and every other part of a class it declares.</summary>
    private static List<(string Name, string[] Lines)> RowsOfTheStarts()
    {
        var files = Directory.EnumerateFiles(Path.Combine(Prose.RepositoryRoot(), "tests", "dss-harness-test"), "*.cs")
            .Select(file => (Name: Path.GetFileName(file), Lines: File.ReadAllLines(file)))
            .OrderBy(file => file.Name, StringComparer.Ordinal)
            .ToList();

        // The owner itself, what hands an engine to it, and these rows of its own are no rows of a run's.
        string[] owners = [$"{nameof(StepStarts)}.cs", $"{nameof(StepStartsTests)}.cs", $"{nameof(TestAdvice)}.cs"];
        var holds = Reading($@"\b({nameof(StepStarts)}|{nameof(IHoldsStepStarts)}|{nameof(SessionSteps)}|{nameof(FlowPlanUpdateTests)}\.{nameof(FlowPlanUpdateTests.FakeRunner)})\b");
        var part = Reading(@"\bpartial class (\w+)");
        var named = files.Where(file => !owners.Contains(file.Name, StringComparer.Ordinal)
            && file.Lines.Any(line => holds.IsMatch(line))).ToList();
        var parts = named.SelectMany(PartsOf).ToHashSet(StringComparer.Ordinal);
        return [.. files.Where(file => named.Contains(file) || PartsOf(file).Any(parts.Contains))];

        IEnumerable<string> PartsOf((string Name, string[] Lines) file)
            => file.Lines.Select(line => part.Match(line)).Where(match => match.Success).Select(match => match.Groups[1].Value);
    }

    /// <summary>
    /// Each of <paramref name="lines"/>, trimmed, that holds a call, or awaits, with neither a hand of the starts nor a bound: a
    /// source of a step's or an advice's answer, a delay without end, an asking for a handoff read bare, two waits composed into
    /// one, a source's task handed out raw by a member of a class - which whoever awaits it cannot be seen to await - a read of
    /// a channel, a poll that loops for ever under no bound's token, and an await of a source, of a task read off one, of a session begun or driven, or of an answer offered to the loop,
    /// with no bound. What a name was given is read in the member it stands in.
    /// </summary>
    private static IEnumerable<string> Unheld(IEnumerable<string> lines)
    {
        const string Unbounded = @"(?!\.WaitAsync\((?:[Bb]ound|TestBound|TimeSpan))";
        string[] raw =
        [
            $"{nameof(TaskCompletionSource)}<{nameof(FlowStepResult)}>",
            $"{nameof(TaskCompletionSource)}<{nameof(FlowAdvice)}>",
            $"{nameof(Timeout)}.{nameof(Timeout.Infinite)}",
            $"{nameof(StepStarts.Until)}({nameof(Task)}.{nameof(Task.WhenAny)}(",
            $"await new {nameof(TaskCompletionSource)}",
            $".{nameof(DssHarness.Core.Agents.AgentHandoffSignal.WhenAsked)}",
            $".{nameof(System.Threading.Channels.Channel<int>.Reader)}.{nameof(System.Threading.Channels.ChannelReader<int>.ReadAsync)}(",
        ];
        var handedOut = Reading(@"\bTask(?:<.*>)? \w+(?:\(.*\))? => [\w.\[\]!]+\.Task\b");
        var endless = Reading(@"^( *)while \(true\)");
        var polls = Reading($@"\b{nameof(Task)}\.{nameof(Task.Delay)}\((?!.*\bbound\.Token\))");
        string? looping = null;
        var bare = Reading(
            $@"await [\w.\[\]!]+\.Task\b{Unbounded}(?=[;).,])"
            + $@"|await [^;]*(?<!\bEnd(?:s|ed)\((?:Task\.Run\(\(\) => )?[\w.]*)\.{nameof(FlowCoordinator.RunAsync)}\([\w.]*\)(?:, \w+\)|(?!, \w+\))){Unbounded}(?=[;).,])"
            + $@"|await [\w.!]+\.(?:{nameof(FlowCoordinator.OfferAnswerAsync)}|{nameof(FlowCoordinator.OfferAmendmentAsync)})\((?:[^()]|\((?:[^()]|\([^()]*\))*\))*\){Unbounded}(?=[;).,])");
        var given = Reading($@"\b(\w+) = (?:[\w.\[\]!]+\.Task;|.*\.{nameof(FlowCoordinator.RunAsync)}\([\w.]*\)(?:, \w+\))?;)");
        var member = Reading(@"^    (?:public|private|internal|protected)\b");
        var names = new List<System.Text.RegularExpressions.Regex>();

        foreach (var line in lines)
        {
            if (member.IsMatch(line))
            {
                names.Clear();
            }

            if (endless.Match(line) is { Success: true } loops)
            {
                looping = loops.Groups[1].Value;
            }
            else if (looping is not null && line == looping + "}")
            {
                looping = null;
            }

            if (raw.Any(held => line.Contains(held, StringComparison.Ordinal)) || bare.IsMatch(line) || names.Any(name => name.IsMatch(line))
                || handedOut.IsMatch(line) || (looping is not null && polls.IsMatch(line)))
            {
                yield return line.Trim();
            }

            if (given.Match(line) is { Success: true } gives)
            {
                names.Add(Reading($@"(?:await |\(\) => ){gives.Groups[1].Value}\b{Unbounded}(?=[;).,])"));
            }
        }
    }

    /// <summary>A reading of a line of a source.</summary>
    private static System.Text.RegularExpressions.Regex Reading(string pattern)
        => new(pattern, System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>
    /// A wait that has come, its flow about to act, keeps the run from quiet: beside it, another wait awaited goes on, for what
    /// that flow does may bring it - here the first's source completed and not yet heard of by its starts as the run is read -
    /// and it fails once that flow has gone on, acted and ended. Red where a wait that has come is passed over: the other is
    /// then failed though the flow of the first has still to act.
    /// </summary>
    [Fact]
    public async Task AWaitThatHasCome_KeepsTheRunFromQuiet_UntilItsFlowHasGoneOnAndEnded()
    {
        var starts = new StepStarts();
        var engine = new object();
        int? calls = 1;
        starts.SessionBegan(engine, On(() => calls));

        // The run is read inside the source's own completion, before the wait on it hears of it: this listener is the first.
        var come = new TaskCompletionSource<bool>();
        _ = come.Task.ContinueWith(
            _ =>
            {
                calls = 0;
                starts.LoopTurned();
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
        var first = starts.Until(come.Task, "the change 'Running' was never written");
        var goes = new TaskCompletionSource();
        var beside = starts.Beside(async () =>
        {
            await first;
            await goes.Task;
        });
        var written = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var waiting = starts.Until(written.Task, "the change 'Done' was never written");
        AsTheTest(waiting);

        come.SetResult(true);
        await GoesOnForTurnsAsync(waiting.Task, "the wait on the change, while the flow of the wait that came may act,");

        goes.SetResult();
        await EndedAsync(beside, "the flow of the wait that came");
        await EndedAsync(waiting.Task, "the wait on the change, that flow ended,");
        var quiet = await Assert.ThrowsAsync<Xunit.Sdk.FailException>(() => waiting.Task);
        Assert.Equal("the change 'Done' was never written: the run went quiet without it, with no call in flight; the run started none", quiet.Message);
        starts.SessionEnded(engine);
    }

    /// <summary>
    /// What the loop gives just before it says it waits is seen by the look that hears it say so: here the wait's source is
    /// completed inside the engine's own answer that its loop waits on nothing else, as a loop does that answers while the
    /// look's thread is put aside, and the wait ends with what came. Red where the look asks whether the wait has come before
    /// it asks the engine: it is then failed as never come, though its answer is there.
    /// </summary>
    [Fact]
    public async Task WhatTheLoopGivesJustBeforeItSaysItWaits_EndsItsWait_NeverFailedAsQuiet()
    {
        var starts = new StepStarts();
        var engine = new object();
        var written = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        starts.SessionBegan(engine, On(() =>
        {
            _ = written.TrySetResult("Done");
            return 0;
        }));
        var waiting = starts.Until(written.Task, "the change 'Done' was never written");
        AsTheTest(waiting);

        await EndedAsync(waiting.Task, "the wait on the change, written as the engine said it waits,");
        Assert.Equal("Done", await waiting.Task);
        starts.SessionEnded(engine);
    }

    /// <summary>
    /// An asking that comes just before the engine says it waits keeps the run from quiet, as one that came before the look
    /// does: here it comes inside the engine's own answer, its call not yet gone on and still counted held, and a wait beside
    /// it goes on. Red where the look reads the askings before it asks the engine: the wait is then failed though the call
    /// asked is about to go on.
    /// </summary>
    [Fact]
    public async Task AnAskingThatComesJustBeforeTheLoopSaysItWaits_KeepsTheRunFromQuiet()
    {
        var starts = new StepStarts();
        var engine = new object();
        var handoff = new DssHarness.Core.Agents.AgentHandoffSignal(TimeSpan.FromMinutes(1));
        using var came = new ManualResetEventSlim();
        using var read = new ManualResetEventSlim();

        // The first to hear of the asking, on the thread that asks: the call that waits for it hears of it only once the run was read.
        _ = handoff.WhenAsked.ContinueWith(
            _ =>
            {
                came.Set();
                read.Wait(TestContext.Current.CancellationToken);
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
        Task? asking = null;
        starts.SessionBegan(engine, On(() =>
        {
            if (asking is not null)
            {
                return null;
            }

            asking = Task.Run(() => handoff.Ask(), CancellationToken.None);
            came.Wait(TestContext.Current.CancellationToken);
            return 1;
        }));
        var kept = starts.AskedAsync(handoff, TestContext.Current.CancellationToken);
        var waiting = starts.WaitAsync("build");
        AsTheTest(waiting);
        read.Set();

        await GoesOnForTurnsAsync(waiting.Task, "the wait for 'build', the asking come as the engine said it waits,");
        await EndedAsync(kept, "the call kept until its asking");
        await asking!;
        starts.SessionEnded(engine);
    }

    /// <summary>
    /// A wait for a start or for anything else the run gives is one wait: it ends with the start's name as the start is made,
    /// ended already as the making returns, so no look at the run after it reads the run quiet without it; with none where the
    /// other came; and it fails, saying what never came, as the run goes quiet without either. Red where the start does not end
    /// it as it is made - a look made at once then fails it though the start was.
    /// </summary>
    [Fact]
    public async Task AWaitForEitherOfTwo_EndsWithTheFirstToCome_AndFailsOnceTheRunIsQuietWithoutBoth()
    {
        var starts = new StepStarts();
        var engine = new object();
        int? calls = 1;
        starts.SessionBegan(engine, On(() => calls));
        var other = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = starts.EitherAsync("build", other.Task, "neither 'build' was started nor the other came");
        AsTheTest(started);
        starts.Made("build");
        calls = 0;
        starts.LoopTurned();
        await EndedAsync(started.Task, "the wait for either, 'build' made,");
        Assert.Equal("build", await started.Task);

        other.SetResult(1);
        var came = starts.EitherAsync("check", other.Task, "neither 'check' was started nor the other came");
        await EndedAsync(came.Task, "the wait for either, the other come,");
        Assert.Null(await came.Task);

        var never = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var neither = starts.EitherAsync("check", never.Task, "neither 'check' was started nor the other came");
        AsTheTest(neither);
        await EndedAsync(neither.Task, "the wait for either, in a run quiet without both,");
        var quiet = await Assert.ThrowsAsync<Xunit.Sdk.FailException>(() => neither.Task);
        Assert.Equal("neither 'check' was started nor the other came: the run went quiet without it, with no call in flight; the run started, in order: build", quiet.Message);
        starts.SessionEnded(engine);
    }

    /// <summary>
    /// A wait handed a session that has ended already fails as it is made, saying so: a wait has what it says its end by from its
    /// making, so none is ended before it can say it. Red where it is not: the ended session ends the wait as it is made, unsaid,
    /// and it then goes on for as long as the process lives.
    /// </summary>
    [Fact]
    public async Task AWaitHandedASessionThatHasEnded_FailsAsItIsMade()
    {
        var starts = new StepStarts();
        starts.Made("plan");
        var waiting = starts.WaitAsync("build", Task.CompletedTask);
        await EndedAsync(waiting.Task, "the wait for 'build', handed an ended session,");
        var ended = await Assert.ThrowsAsync<Xunit.Sdk.FailException>(() => waiting.Task);
        Assert.Equal("'build' was never started: its session ended without it; the run started, in order: plan", ended.Message);
    }

    /// <summary>
    /// A wait whose length is no whole number of milliseconds is held by the timer a delay of that length arms, which is cut to
    /// whole ones - as a budget's reserve shared by the steps that run gives. Red where the two lengths are asked to be one: the
    /// run is then never quiet, and a row beside it holds the test process.
    /// </summary>
    [Fact]
    public async Task AWaitOfAPartOfAMillisecond_IsHeldByTheTimerItsDelayArms()
    {
        var clock = new TimerClock();
        var bound = TimeSpan.FromMinutes(9) / 7;
        var due = new FlowClockWait(bound, clock.GetUtcNow() + bound);
        Assert.NotEqual(0, bound.Ticks % TimeSpan.TicksPerMillisecond);
        Assert.False(clock.Holds([due]));

        using var ends = new CancellationTokenSource();
        var delay = Task.Delay(bound, clock, ends.Token);
        Assert.True(clock.Holds([due]));
        Assert.False(clock.Holds([due, due]));
        await ends.CancelAsync();
        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => delay);
        Assert.False(clock.Holds([due]));
    }

    /// <summary>
    /// A wait of the engine's clock is held where a timer stands for it on a clock the test alone moves: a run whose calls are
    /// all held and whose clock is such a one is quiet, and a wait it never ends fails, saying the clock's too; on a clock that
    /// passes by itself, or once the test's has moved past the wait, it goes on, for what the wait brings is on its way. One the
    /// engine says before it arms it is held from its arming on, however far the clock was moved between, with nothing more said:
    /// so no such wait holds the test process. Red where a clock's wait is not weighed; where it is weighed by when it was said
    /// to be due, or not read again as it is armed; or where one timer stands for two waits.
    /// </summary>
    [Fact]
    public async Task AWaitOfTheClock_KeepsTheRunFromQuiet_UnlessAClockTheTestAloneMovesHoldsIt()
    {
        var starts = new StepStarts();
        var engine = new object();
        var clock = new TimerClock();
        var due = new FlowClockWait(TimeSpan.FromMinutes(2), clock.GetUtcNow() + TimeSpan.FromMinutes(2));
        var run = TimeProvider.System;
        FlowClockWait[] said = [due];
        starts.SessionBegan(engine, () => new FlowLoopWait(0, said, run));
        var written = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var waiting = starts.Until(written.Task, "the change 'Done' was never written");
        AsTheTest(waiting);
        await GoesOnForTurnsAsync(waiting.Task, "the wait on the change, while the system's clock passes,");

        run = clock;
        using var passed = clock.CreateTimer(_ => { }, null, due.Bound, Timeout.InfiniteTimeSpan);
        await clock.AdvanceAsync(due.Bound);
        starts.LoopTurned();
        await GoesOnForTurnsAsync(waiting.Task, "the wait on the change, the clock's wait passed and on its way,");

        // Said, and the clock moved past it, before it is armed.
        said = [due with { At = clock.GetUtcNow() + due.Bound }, due with { At = clock.GetUtcNow() + due.Bound }];
        starts.LoopTurned();
        await clock.AdvanceAsync(due.Bound);
        using var armed = clock.CreateTimer(_ => { }, null, due.Bound, Timeout.InfiniteTimeSpan);
        await GoesOnForTurnsAsync(waiting.Task, "the wait on the change, one of the clock's two waits not armed yet,");

        using var second = clock.CreateTimer(_ => { }, null, due.Bound, Timeout.InfiniteTimeSpan);
        await EndedAsync(waiting.Task, "the wait on the change, the clock's wait held by the test's clock,");
        var quiet = await Assert.ThrowsAsync<Xunit.Sdk.FailException>(() => waiting.Task);
        Assert.Equal("the change 'Done' was never written: the run went quiet without it, with no call in flight, each of the 2 waits of its clock by a clock the test alone moves; the run started none", quiet.Message);
        starts.SessionEnded(engine);
    }

    /// <summary>
    /// Waits until <paramref name="waiting"/> has ended, however it ended, and goes on as it does: whoever calls this has seen
    /// what ends it happen. One that never ends fails the row rather than hold the test process, at the bound of the rows that
    /// drive the service (<see cref="FlowServiceTests.Bound"/>), which only a wait gone wrong meets.
    /// </summary>
    /// <param name="waiting">A wait whose cause has happened.</param>
    /// <param name="what">The wait, as the failure names it.</param>
    internal static async Task EndedAsync(Task waiting, string what)
    {
        await waiting.WaitAsync(FlowServiceTests.Bound).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        Assert.True(waiting.IsCompleted, $"{what} never ended");
    }

    /// <summary>
    /// Gives <paramref name="waiting"/> <see cref="Turns"/> turns of the thread pool, and fails the row where it ended in them:
    /// a wait nothing has ended yet goes on, as far as a count of turns can tell, never a clock.
    /// </summary>
    /// <param name="waiting">A wait whose cause has not happened.</param>
    /// <param name="what">The wait, as the failure names it.</param>
    internal static async Task GoesOnForTurnsAsync(Task waiting, string what)
    {
        for (var turn = 0; turn < Turns && !waiting.IsCompleted; turn++)
        {
            await Task.Yield();
        }

        Assert.False(waiting.IsCompleted, $"{what} ended");
    }
}
