using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// A real engine's quiet, as a test's waits read it (<see cref="StepStarts"/>, <see cref="FlowCoordinator.LoopWaitsOn"/>):
/// a wait the run never ends fails once the engine waits on nothing but calls the test holds, and never while the engine's
/// own work goes on - each row waiting for a wait's end as it comes (<see cref="StepStartsTests.EndedAsync"/>), so a row
/// whose wait goes on fails rather than hold the test process.
/// </summary>
public sealed partial class FlowCoordinatorTests
{
    /// <summary>
    /// A wait for a start spelt otherwise than the run spells it, beside a step held on the test's hand, fails as the engine
    /// waits on that step's call alone - naming it, the one call the test holds, and every start made - and the session,
    /// once the test lets the step go, ends done. Red where the engine never says its loop waits (the wait then goes on for
    /// as long as the process lives, for the session never ends while the test holds its step, and the test holds it until
    /// the wait ends), or never counts a step's run among its calls in flight (the test's one held call is then more than
    /// the engine's none).
    /// </summary>
    [Fact]
    public async Task AWaitForAStartSpeltOtherwiseBesideAHeldStep_FailsAsTheEngineWaitsOnThatStepAlone()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: orient
            """);
        var runner = new FakeRunner();
        var held = runner.Hold("build");
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());
        var session = coordinator.RunAsync(TestContext.Current.CancellationToken);

        var started = runner.StartedAsync("build");
        await started;

        var misnamed = runner.StartedAsync("biuld");

        // The test's flow is held on the wait from here, as an await of it says: it does nothing to the run until it ends.
        _ = misnamed.GetAwaiter();
        await StepStartsTests.EndedAsync(misnamed.Task, "the wait for 'biuld', beside the held step,");
        var quiet = await Assert.ThrowsAsync<Xunit.Sdk.FailException>(() => misnamed.Task);
        Assert.Equal("'biuld' was never started: the run went quiet without it, its one call in flight held by the test; the run started, in order: build", quiet.Message);

        held.Done();
        Assert.Equal(FlowRunStatus.Done, (await runner.Starts.Ended(session, "the session never ended, its step let go")).Status);
    }

    /// <summary>
    /// A wait on the run's records - a snapshot that holds what it waits for, a change that says it - made before the engine,
    /// beside a step held on the test's hand, fails as the engine waits on that step alone, naming what it waited for in the
    /// words of the test's own call, folded to one line; and the session, once the test lets the step go, ends done. Red where
    /// the records' waits are not held by the starts of the run's runner (each then goes on for as long as the process lives,
    /// for the session never ends while the test holds its step, and the test holds it until the wait ends), or where the
    /// call's words are not said, or not folded.
    /// </summary>
    [Fact]
    public async Task AWaitOnTheRecordsBesideAHeldStep_FailsAsTheEngineWaitsOnThatStepAlone_NamingWhatItWaitedFor()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: orient
            """);
        var runner = new FakeRunner();
        var held = runner.Hold("build");
        var records = new Snapshots(runner.Starts);
        var failed = records.SeenAsync(snapshot => snapshot.Steps.Any(step => step.Instance == "build"
            && step.State == FlowInstanceState.Failed));
        var decided = records.SaidAsync(FlowChangeKind.Step, "a decision");
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: records);
        var session = coordinator.RunAsync(TestContext.Current.CancellationToken);

        var started = runner.StartedAsync("build");
        await started;

        // The test's flow is held on one wait at a time, as an await of it says: it does nothing to the run until it ends.
        _ = failed.GetAwaiter();
        await StepStartsTests.EndedAsync(failed.Task, "the wait on the snapshot, beside the held step,");
        var unwritten = await Assert.ThrowsAsync<Xunit.Sdk.FailException>(() => failed.Task);
        Assert.Equal("no snapshot written held snapshot => snapshot.Steps.Any(step => step.Instance == \"build\" && step.State == FlowInstanceState.Failed): the run went quiet without it, its one call in flight held by the test; the run started, in order: build", unwritten.Message);

        _ = decided.GetAwaiter();
        await StepStartsTests.EndedAsync(decided.Task, "the wait on the change, beside the held step,");
        var unsaid = await Assert.ThrowsAsync<Xunit.Sdk.FailException>(() => decided.Task);
        Assert.Equal("no change of kind 'step' saying 'a decision' was written: the run went quiet without it, its one call in flight held by the test; the run started, in order: build", unsaid.Message);

        held.Done();
        Assert.Equal(FlowRunStatus.Done, (await runner.Starts.Ended(session, "the session never ended, its step let go")).Status);
    }

    /// <summary>
    /// What looks at an engine is given to it whole, by one owner (<see cref="FlowCoordinator.Looks"/>): each of its hooks -
    /// at each snapshot, at each thing its schedule does, as each session begins and ends, at each turn of its loop's wait -
    /// is the looks' own. Red where the owner leaves any one unset or sets it from another, which a look of a test's would
    /// then never be told, or be told at the wrong moment.
    /// </summary>
    [Fact]
    public void WhatLooksAtAnEngine_SetsEachOfItsHooks_EachFromItsOwn()
    {
        var looks = new FlowLooks(
            Taken: (_, _) => { },
            Scheduled: (_, _) => { },
            BeforeTheDriveEnds: () => { },
            AsTheDriveBegins: () => { },
            AsTheLoopsWaitTurns: () => { });
        var engine = new FlowCoordinator(Parse("""
            name: flow
            steps:
              - name: build
                type: orient
            """), new FakeRunner(), new RunnerFacts())
        {
            Looks = looks,
        };

        Assert.Same(looks.Taken, engine.Taken);
        Assert.Same(looks.Scheduled, engine.Scheduled);
        Assert.Same(looks.BeforeTheDriveEnds, engine.BeforeTheDriveEnds);
        Assert.Same(looks.AsTheDriveBegins, engine.AsTheDriveBegins);
        Assert.Same(looks.AsTheLoopsWaitTurns, engine.AsTheLoopsWaitTurns);
        Assert.Equal(looks, engine.Looks);
    }

    /// <summary>
    /// A message posted to a loop that waits on its calls alone - here a pause asked as the loop begins its wait beside one
    /// step's call - keeps the engine from saying so from the moment it is posted, and the loop, woken by it, says it waits
    /// no more before it reads it: so none of the readings at the post, at the loop's next turn - its wait's end - and at the
    /// turn after - the message read - says the engine waits on its calls alone, and the session, once the step is let go, ends
    /// paused. Red where a message posted is not counted unread until read (the reading at the post says the one call), or
    /// where the loop's wait, ended, is still said to go on (the reading as the message is read says it).
    /// </summary>
    [Fact]
    public async Task AMessagePostedToALoopWaitingOnItsCallsAlone_KeepsItFromSayingSo_UntilItWaitsAgain()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: orient
            """);
        var runner = new FakeRunner();
        var held = runner.Hold("build");
        FlowCoordinator? engine = null;
        var reading = 0;
        int?[] read = [-1, -1, -1];
        var both = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        // Each reading is the engine's own, on the thread that turned its loop's wait: the first as the loop begins to wait
        // on the step's call alone - that thread the loop's, which nothing else turns while the test holds the step - and
        // the two after as that thread's next two turns. The look is told before the test's waits read the run, so the pause is
        // asked before they could read it quiet.
        void Turned()
        {
            if (engine is not { } made)
            {
                return;
            }

            if (reading is 1 or 2)
            {
                read[reading] = made.LoopWaitsOn()?.Calls;

                if (++reading == 3)
                {
                    both.SetResult();
                }

                return;
            }

            if (reading == 0 && made.LoopWaitsOn() is { Calls: 1 })
            {
                // The post turns the wait itself: that turn is none of the two after it.
                reading = -1;
                made.RequestPause("command");
                read[0] = made.LoopWaitsOn()?.Calls;
                reading = 1;
            }
        }

        engine = TestAdvice.Held(runner, (kept, looks) => new FlowCoordinator(definition, kept, new RunnerFacts(), new JumpingClock(), advisor: TestAdvice.None)
        {
            Looks = looks with { AsTheLoopsWaitTurns = Turned + looks.AsTheLoopsWaitTurns },
        });
        var session = engine.RunAsync(TestContext.Current.CancellationToken);

        var started = runner.StartedAsync("build");
        await started;
        await runner.Starts.Until(both.Task, "the loop never began to wait on the step alone, or never turned after the pause asked then");

        Assert.Equal([null, null, null], read);
        held.Done();
        Assert.Equal(FlowRunStatus.Paused, (await runner.Starts.Ended(session, "the session never ended, its step let go")).Status);
    }

    /// <summary>
    /// A step's time limit armed on the run's clock is a wait of the engine's, as a wake is: beside the step held on the test's
    /// hand, a wait for the stop the limit brings goes on while a flow of the test beside its own has still to move the clock,
    /// and ends as the clock passes the limit; the session, once the test lets the step go, ends failed. Red where the flow
    /// that moves the clock is not counted acting: the run is then read quiet, and the wait failed before the limit could pass.
    /// </summary>
    [Fact]
    public async Task AWaitForTheStopAStepsTimeLimitBrings_GoesOnWhileTheLimitIsArmed_AndEndsAsItPasses()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: build
                timeoutMinutes: 2
                retries: 0
            """);
        var runner = new FakeRunner();
        var held = runner.Hold("build");
        var records = new Snapshots(runner.Starts);
        var stopped = records.SaidAsync(FlowChangeKind.Step, "passed its timeoutMinutes (2): stopped");
        var clock = new TimerClock();
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: records);
        var session = coordinator.RunAsync(TestContext.Current.CancellationToken);

        await runner.StartedAsync("build");
        await runner.Starts.Until(clock.WaitingAsync(), "the step's time limit was never armed");

        // The test's flow is held on the wait from here, and a flow beside it moves the clock: until it has, the run waits on
        // the test's step and on the limit the clock has not passed yet.
        var moving = runner.Starts.Beside(async () =>
        {
            await StepStartsTests.GoesOnForTurnsAsync(stopped.Task, "the wait for the limit's stop, while the clock is to be moved,");
            await clock.AdvanceAsync(TimeSpan.FromMinutes(2));
        });
        _ = stopped.GetAwaiter();
        await moving;
        await StepStartsTests.EndedAsync(stopped.Task, "the wait for the limit's stop, the limit passed,");
        await stopped;

        held.Done();
        Assert.Equal(FlowRunStatus.Failed, (await runner.Starts.Ended(session, "the session never ended, its step let go")).Status);
    }

    /// <summary>
    /// A step's time limit armed on a clock the test alone moves is held as the step is: a wait for a start spelt otherwise,
    /// beside the limited step held on the test's hand, fails as the run goes quiet, naming the clock's wait too; and the limit
    /// of a step that ended in time, or that passed, is armed no more, so a wait beside the step after it fails naming the one
    /// call held and no wait of the clock. Red where a limit armed keeps the run from quiet, or where one that is over is still
    /// counted.
    /// </summary>
    /// <param name="passes">Whether the first step's limit passes, rather than its step ending in time.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AWaitBesideAStepWhoseLimitATestsClockHolds_FailsAsTheRunGoesQuiet_AndTheLimitIsCountedNoMoreOnceOver(bool passes)
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: build
                timeoutMinutes: 2
                retries: 0
                onFailure: continue
              - name: check
                type: orient
                dependsOn: [build]
            """);
        var runner = new FakeRunner();
        var building = runner.Hold("build");
        var checking = runner.Hold("check");
        var records = new Snapshots(runner.Starts);
        var clock = new TimerClock();
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: records);
        var session = coordinator.RunAsync(TestContext.Current.CancellationToken);

        await runner.StartedAsync("build");
        Assert.Equal(
            "'biuld' was never started: the run went quiet without it, its one call in flight held by the test, the one wait of its clock by a clock the test alone moves; the run started, in order: build",
            await QuietOfAsync(runner, "biuld"));

        if (passes)
        {
            var stopped = records.SaidAsync(FlowChangeKind.Step, "passed its timeoutMinutes (2): stopped");
            await clock.AdvanceAsync(TimeSpan.FromMinutes(2));
            await stopped;

            // Its runner goes on past the stop: the drain that bounds the wait for it is a wake of the loop's own.
            Assert.Equal(
                "'biuld' was never started: the run went quiet without it, its one call in flight held by the test, the one wait of its clock by a clock the test alone moves; the run started, in order: build",
                await QuietOfAsync(runner, "biuld"));
        }

        building.Done();
        await runner.StartedAsync("check");
        Assert.Equal(
            "'chekc' was never started: the run went quiet without it, its one call in flight held by the test; the run started, in order: build, check",
            await QuietOfAsync(runner, "chekc"));

        checking.Done();
        _ = await runner.Starts.Ended(session, "the session never ended, its steps let go");
    }

    /// <summary>What the wait for the start <paramref name="misnamed"/>, which the run never makes, fails saying within turns.</summary>
    private static async Task<string> QuietOfAsync(FakeRunner runner, string misnamed)
    {
        var waiting = runner.StartedAsync(misnamed);
        _ = waiting.GetAwaiter();
        await StepStartsTests.EndedAsync(waiting.Task, $"the wait for '{misnamed}'");
        return (await Assert.ThrowsAsync<Xunit.Sdk.FailException>(() => waiting.Task)).Message;
    }

    /// <summary>
    /// What a row offers its run's engine once the session has ended - which the engine keeps for the session after - is waited
    /// for no more than a start is: the row fails at once, saying no session is under way; and one offered while a session is
    /// under way that then ends is handed back by it. Red where an offer is waited for as a session's end is, of no session's
    /// drive: nothing ever weighs it, and the row holds the test process.
    /// </summary>
    [Fact]
    public async Task AnOfferMadeOnceTheSessionHasEnded_FailsItsRowAtOnce()
    {
        var runner = new FakeRunner();
        var coordinator = TestAdvice.Coordinator(Parse("""
            name: flow
            steps:
              - name: build
                type: orient
            """), runner, new RunnerFacts(), new JumpingClock());
        var held = runner.Hold("build");
        var session = coordinator.RunAsync(TestContext.Current.CancellationToken);
        await runner.StartedAsync("build");
        Assert.Equal(FlowHandedOver.Refused, (await coordinator.Weighed(coordinator.OfferAnswerAsync("q0", "go"))).How);
        held.Done();
        Assert.Equal(FlowRunStatus.Done, (await coordinator.Ends(session)).Status);

        var late = coordinator.Weighed(coordinator.OfferAnswerAsync("q0", "go"));
        await StepStartsTests.EndedAsync(late.Task, "the wait for an offer made once the session has ended");
        var failed = await Assert.ThrowsAsync<Xunit.Sdk.FailException>(() => late.Task);
        Assert.Equal("what was offered was never weighed, and no session of the run is under way; the run started, in order: build", failed.Message);
    }

    /// <summary>
    /// How often the loop waits is no work of the run's: a step whose answer is there before the loop looks for one costs what
    /// it costs where the loop waits for it, the answer given only once the run is quiet. So a count of a run's work says the
    /// same whichever comes first, its calls' answers or the loop's look. Red where what the loop reads as it begins to wait -
    /// the first of its retries and drains - is counted: the run that waits then costs a step more for each wait.
    /// </summary>
    [Fact]
    public async Task ALoopThatWaitsForAnAnswer_WorksNoMoreThanOneThatFindsItThere()
        => Assert.Equal(await WorkOfAsync(waits: false), await WorkOfAsync(waits: true));

    /// <summary>The steps of work a run of one step takes, whose answer is there as its runner is asked, or comes once the loop <paramref name="waits"/> for it.</summary>
    private static async Task<long> WorkOfAsync(bool waits)
    {
        var runner = new FakeRunner();
        var held = runner.Hold("build");
        var coordinator = TestAdvice.Coordinator(
            Parse("""
                name: flow
                steps:
                  - name: build
                    type: orient
                """),
            runner,
            new RunnerFacts(),
            new ManualClock());

        if (!waits)
        {
            held.Done();
        }

        return await DssHarness.Core.Work.CountedAsync(async () =>
        {
            var session = coordinator.RunAsync(TestContext.Current.CancellationToken);

            if (waits)
            {
                await runner.StartedAsync("build");
                Assert.Contains("the run went quiet without it", await QuietOfAsync(runner, "biuld"), StringComparison.Ordinal);
                held.Done();
            }

            Assert.Equal(FlowRunStatus.Done, (await coordinator.Ends(session)).Status);
        });
    }

    /// <summary>
    /// The budget's tick, due as the minutes a reason step runs would bring the run to its reserve, is a wait of the engine's
    /// clock: a wait the run never ends, beside that step held on the test's hand, fails naming it, the clock one the test alone
    /// moves. Red where the tick is not said: on a clock that passes by itself the run would then be read quiet while the tick
    /// is on its way.
    /// </summary>
    [Fact]
    public async Task TheBudgetsTick_IsAWaitOfTheClock()
    {
        var definition = Parse("""
            name: flow
            budget:
              minutes: 30
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
                timeoutMinutes: 600
            """);
        var runner = new FakeRunner();
        var held = runner.Hold("think");
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new TimerClock());
        var session = coordinator.RunAsync(TestContext.Current.CancellationToken);

        await runner.StartedAsync("think");
        Assert.Equal(
            "'thnik' was never started: the run went quiet without it, its one call in flight held by the test, each of the 2 waits of its clock by a clock the test alone moves; the run started, in order: think",
            await QuietOfAsync(runner, "thnik"));

        held.Done();
        Assert.Equal(FlowRunStatus.Done, (await coordinator.Ends(session)).Status);
    }

    /// <summary>
    /// While the loop awaits a safe pause's handoff turn - its agent deaf to the asking, then to its end - it waits on that call
    /// and on the bound of the clock the turn has, then on its drain's: a wait the run never ends fails naming both, where a clock
    /// the test alone moves holds the bound, though the loop is in none of its own waits for what the run learns; and once the
    /// drain has passed too, the pause goes on without the runner. Each bound stands on the clock before the loop says it waits by
    /// it, for a test told of one not armed yet moves its clock past it, and it is then armed for a time nothing brings (the hang
    /// of this row on Linux). Red where what the loop is parked on is not said: the wait then goes on for as long as the process
    /// lives, for the loop reads nothing until the turn is over.
    /// </summary>
    [Fact]
    public async Task AWaitBesideAPausesHandoffTurnItsAgentNeverAnswers_FailsAsTheRunGoesQuiet_InTheTurnAndInItsDrain()
    {
        const string Quiet = "'thnik' was never started: the run went quiet without it, its one call in flight held by the test, the one wait of its clock by a clock the test alone moves; the run started, in order: think";
        var definition = Parse("""
            name: flow
            steps:
              - name: think
                type: reason
                prompt: work.md
                outputs: work.json
            """);
        var runner = new FakeRunner();
        var held = runner.Hold("think");
        var clock = new TimerClock();
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock);
        var session = coordinator.RunAsync(TestContext.Current.CancellationToken);

        await runner.StartedAsync("think");

        // What the loop says it waits on just before each bound of the pause is armed: nothing yet.
        List<TimeSpan> armed = [];
        List<string> told = [];
        clock.BeforeArmed = bound =>
        {
            armed.Add(bound);

            if (coordinator.LoopWaitsOn() is { } early)
            {
                told.Add($"{bound}: {string.Join(", ", early.Due)}");
            }
        };
        coordinator.RequestPause("command");
        Assert.Equal(Quiet, await QuietOfAsync(runner, "thnik"));

        await clock.AdvanceAsync(TimeSpan.FromSeconds(180));
        Assert.Equal(Quiet, await QuietOfAsync(runner, "thnik"));

        await clock.AdvanceAsync(DssHarness.Core.Execution.PointOfNoReturn.SafePauseDrain);
        Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
        held.Done();
        Assert.Equal([TimeSpan.FromSeconds(180), DssHarness.Core.Execution.PointOfNoReturn.SafePauseDrain], armed);
        Assert.Empty(told);
    }

    /// <summary>
    /// A session its token ends waits for the askings it leaves, their advisor deaf to their end, on those calls and the drain's
    /// bound of the clock: a wait the run never ends fails naming them, and the session ends once the bound passes. Red where
    /// that wait is not said: a row beside it then holds the test process.
    /// </summary>
    [Fact]
    public async Task AWaitBesideTheAskingASessionsEndWaitsFor_FailsAsTheRunGoesQuiet()
    {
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
            """);
        var runner = new FakeRunner().On("think", _ => FlowStepResult.AtLimit("turns", "12 turns") with { StoredConversation = true });
        var records = new Snapshots(runner.Starts);
        var asking = new StepStarts.Gate<FlowAdvice>(runner.Starts);
        var asked = records.SeenAsync(snapshot => snapshot.WaitingOn.Count == 1);
        var clock = new TimerClock();
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, records: records, advisor: new HeldAdvisor(asking, deaf: true));
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var session = coordinator.RunAsync(ending.Token);

        await asked;
        await ending.CancelAsync();
        Assert.Equal(
            "'thnik' was never started: the run went quiet without it, its one call in flight held by the test, each of the 2 waits of its clock by a clock the test alone moves; the run started, in order: think",
            await QuietOfAsync(runner, "thnik"));

        await clock.AdvanceAsync(DssHarness.Core.Execution.PointOfNoReturn.SafePauseDrain);
        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await coordinator.Ends(session));
        asking.SetResult(new FlowAdvice(null, null, null, NotObtained: "too late"));
    }

    /// <summary>
    /// A session that never ends, waited for by its engine alone, fails as the run goes quiet, saying so; and the same wait ends
    /// with the session where the test lets its step go. Red where the engine is not known by the starts it tells: the wait is
    /// then the session's own, which nothing ends.
    /// </summary>
    [Fact]
    public async Task ASessionsEndWaitedForByItsEngine_FailsAsTheRunGoesQuiet_AndEndsWithTheSession()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: orient
            """);
        var runner = new FakeRunner();
        var held = runner.Hold("build");
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());
        var session = coordinator.RunAsync(TestContext.Current.CancellationToken);
        await runner.StartedAsync("build");

        var ends = coordinator.Ends(session);
        _ = ends.GetAwaiter();
        await StepStartsTests.EndedAsync(ends.Task, "the wait for the session's end, beside the held step,");
        var quiet = await Assert.ThrowsAsync<Xunit.Sdk.FailException>(() => ends.Task);
        Assert.Equal("the session never ended: the run went quiet without it, its one call in flight held by the test; the run started, in order: build", quiet.Message);

        held.Done();
        Assert.Equal(FlowRunStatus.Done, (await coordinator.Ends(session)).Status);
    }

    /// <summary>
    /// A pause that says all, asked while one is under way, wakes the loop once the guard of the pause's asks is let go of: what
    /// looks at the engine is told of the wake on the asker's thread, and another thread may ask of the engine there. Red where
    /// the loop is woken under the guard: the other thread waits on it for as long as the look goes on.
    /// </summary>
    [Fact]
    public async Task APauseAskedOfOneUnderWay_WakesTheLoopWithItsGuardLetGoOf()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: orient
            """);
        var runner = new FakeRunner();
        var held = runner.Hold("build");
        var records = new Snapshots(runner.Starts);
        var asker = 0;
        var askedBeside = false;
        FlowCoordinator? engine = null;

        void Turned()
        {
            if (Environment.CurrentManagedThreadId != asker)
            {
                return;
            }

            // The wake's own turn, on the thread that asked: another asks a pause here, which the guard holds back where it is held.
            asker = 0;
            var beside = TestThread.Start(() => engine!.RequestPause("command"), background: true);

            // It has nothing to wait for but the guard: held here, it would wait for as long as this look goes on.
            askedBeside = beside.Join(FlowServiceTests.Bound.Span);
        }

        engine = TestAdvice.Held(runner, (kept, looks) => new FlowCoordinator(definition, kept, new RunnerFacts(), new JumpingClock(), advisor: TestAdvice.None, records: records)
        {
            Looks = looks with { AsTheLoopsWaitTurns = Turned + looks.AsTheLoopsWaitTurns },
        });
        var underWay = records.SeenAsync(snapshot => snapshot.Pause is not null);
        var session = engine.RunAsync(TestContext.Current.CancellationToken);

        await runner.StartedAsync("build");
        engine.RequestPause("command");
        await underWay;

        asker = Environment.CurrentManagedThreadId;
        engine.RequestPause("command", all: true);
        Assert.True(askedBeside, "the pause asked on another thread waited on the guard the wake was made under");

        held.Done();
        Assert.Equal(FlowRunStatus.Paused, (await engine.Ends(session)).Status);
    }

    /// <summary>
    /// The bound of a dropped asking's end is a wait of the engine's clock while its advisor has not answered: beside an advisor
    /// deaf to its token, held on the test's hand, a wait the run never ends fails naming the clock's wait too; and once the
    /// advisor has answered, the bound - which says nothing any more - is counted no more, though its clock has not passed it.
    /// Red where the bound is not counted, or stays counted once the asking's end is posted.
    /// </summary>
    [Fact]
    public async Task TheBoundOfADroppedAskingsEnd_IsAWaitOfTheClock_UntilTheAdvisorAnswers()
    {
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
              - name: build
                type: orient
            """);
        var runner = new FakeRunner().On("think", run => run.Attempt == 1
            ? FlowStepResult.AtLimit("turns", "12 turns") with { StoredConversation = true }
            : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var held = runner.Hold("build");
        var records = new Snapshots(runner.Starts);
        var asking = new StepStarts.Gate<FlowAdvice>(runner.Starts);
        var asked = records.SeenAsync(snapshot => snapshot.WaitingOn.Count == 1);
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new TimerClock(), records: records, advisor: new HeldAdvisor(asking, deaf: true));
        var session = coordinator.RunAsync(TestContext.Current.CancellationToken);

        await runner.StartedAsync("build");
        await asked;

        // A person's answer ends the asking, whose advisor goes on.
        var answered = coordinator.OfferAnswerAsync(Assert.Single(coordinator.OpenQuestions).Id, "more");
        Assert.Equal(FlowHandedOver.Taken, (await runner.Starts.Ended(answered, "the answer was never weighed")).How);
        Assert.Contains(
            ", each of its 2 calls in flight held by the test, the one wait of its clock by a clock the test alone moves; ",
            await QuietOfAsync(runner, "biuld"),
            StringComparison.Ordinal);

        asking.SetResult(new FlowAdvice("more", "the step was nearly done", null, Model: "claude-opus-5-5", Directory: "steps/think/advice/1", Usd: 0.01, Tokens: 900));
        Assert.Contains(", its one call in flight held by the test; ", await QuietOfAsync(runner, "biuld"), StringComparison.Ordinal);

        held.Done();
        _ = await runner.Starts.Ended(session, "the session never ended, its step let go");
    }

    /// <summary>
    /// A step's own script that waits on the run is a call held on it, as one on the test's hand is: where the run never makes
    /// what it waits for, that wait fails first, saying so, the script goes on, and the test's own wait - for the session's
    /// end - ends with it. Red where the script is counted a flow of the test's, or a call at work: the step then waits on the
    /// run and the run on the step for as long as the process lives.
    /// </summary>
    [Fact]
    public async Task AWaitInsideAStepsOwnScript_FailsAsTheRunGoesQuiet_AndTheRunGoesOn()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: build
                type: orient
            """);
        var runner = new FakeRunner();
        string? said = null;
        _ = runner.OnAsync("build", async _ =>
        {
            said = (await Assert.ThrowsAsync<Xunit.Sdk.FailException>(async () => await runner.StartedAsync("chekc"))).Message;
            return FlowStepResult.Ended(passed: true, HarnessExit.Success);
        });
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock());
        var session = coordinator.RunAsync(TestContext.Current.CancellationToken);

        var ending = runner.Starts.Ended(session, "the session never ended");
        _ = ending.GetAwaiter();
        await StepStartsTests.EndedAsync(ending.Task, "the session whose step waits on a start never made,");

        Assert.Equal(FlowRunStatus.Done, (await ending).Status);
        Assert.Equal("'chekc' was never started: the run went quiet without it, its one call in flight held by the test; the run started, in order: build", said);
    }

    /// <summary>
    /// An asking of the run's advisor held on the test's hand is a call in flight as a step's run is: a wait the run never
    /// ends fails as the engine waits on the asking alone, and the session, once the test lets it answer, ends paused on the
    /// question it recommended on. Red where an asking is not counted among the engine's calls in flight - the test's held
    /// asking is then one more than the engine's none, and the wait goes on.
    /// </summary>
    [Fact]
    public async Task AWaitBesideAHeldAskingOfTheAdvisor_FailsAsTheEngineWaitsOnTheAskingAlone()
    {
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
            """);
        var runner = new FakeRunner().On("think", run => run.Attempt == 1
            ? FlowStepResult.AtLimit("turns", "12 turns") with { StoredConversation = true }
            : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        var asking = new StepStarts.Gate<FlowAdvice>(runner.Starts);
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), advisor: new HeldAdvisor(asking));
        var session = coordinator.RunAsync(TestContext.Current.CancellationToken);

        var misnamed = runner.StartedAsync("thnik");
        _ = misnamed.GetAwaiter();
        await StepStartsTests.EndedAsync(misnamed.Task, "the wait for 'thnik', beside the held asking,");
        var quiet = await Assert.ThrowsAsync<Xunit.Sdk.FailException>(() => misnamed.Task);
        Assert.Equal("'thnik' was never started: the run went quiet without it, its one call in flight held by the test; the run started, in order: think", quiet.Message);

        asking.SetResult(new FlowAdvice("more", "the step was nearly done", null, Model: "claude-opus-5-5", Directory: "steps/think/advice/1", Usd: 0.01, Tokens: 900));
        Assert.Equal(FlowRunStatus.Paused, (await runner.Starts.Ended(session, "the session never ended, its asking answered")).Status);
    }

    /// <summary>
    /// An asking of the run's advisor the test let answer is a call in flight no more: beside a step held on the test's hand,
    /// a wait the run never ends fails as the engine waits on that step alone, naming the one call the test holds; and the
    /// session, once the test lets the step go, ends paused on the question the asking recommended on. Red where an asking
    /// that ended is still counted in flight - the engine's two calls are then one more than the test holds, and the wait
    /// goes on.
    /// </summary>
    [Fact]
    public async Task AWaitBesideAHeldStep_AfterAnAskingOfTheAdvisorWasAnswered_FailsAsTheEngineWaitsOnThatStepAlone()
    {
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
              - name: build
                type: orient
            """);
        var runner = new FakeRunner().On("think", _ => FlowStepResult.AtLimit("turns", "12 turns") with { StoredConversation = true });
        var held = runner.Hold("build");
        var asking = new StepStarts.Gate<FlowAdvice>(runner.Starts);
        var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), advisor: new HeldAdvisor(asking));
        var session = coordinator.RunAsync(TestContext.Current.CancellationToken);

        var started = runner.StartedAsync("build");
        await started;
        asking.SetResult(new FlowAdvice("more", "the step was nearly done", null, Model: "claude-opus-5-5", Directory: "steps/think/advice/1", Usd: 0.01, Tokens: 900));

        var misnamed = runner.StartedAsync("biuld");
        _ = misnamed.GetAwaiter();
        await StepStartsTests.EndedAsync(misnamed.Task, "the wait for 'biuld', beside the held step, its asking answered,");
        var quiet = await Assert.ThrowsAsync<Xunit.Sdk.FailException>(() => misnamed.Task);
        Assert.StartsWith("'biuld' was never started: the run went quiet without it, its one call in flight held by the test; the run started, in order: ", quiet.Message, StringComparison.Ordinal);

        held.Done();
        Assert.Equal(FlowRunStatus.Paused, (await runner.Starts.Ended(session, "the session never ended, its step let go")).Status);
    }

    /// <summary>
    /// A read-only agent's deletion in flight is the engine's own work: while it goes on, a run whose every call the test
    /// holds is not quiet, and a wait the run never ends goes on; once the deletion ends, the wait fails, naming the one call
    /// the test holds. Red where a deletion is not counted in flight - the wait then fails while the deletion may still end
    /// the session in its own words.
    /// </summary>
    [Fact]
    public async Task AWaitBesideAHeldStep_GoesOnWhileAReadOnlyAgentsDeletionIsInFlight()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: plan
                type: reason
                prompt: prompts/plan.md
                outputs: schemas/plan.schema.json
              - name: build
                type: orient
                dependsOn: [plan]
            """);
        var runner = new FakeRunner();
        var held = runner.Hold("build");
        var deleting = new TaskCompletionSource<CommandOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        var deleted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var coordinator = TestAdvice.Coordinator(
            definition,
            runner,
            new RunnerFacts(),
            new JumpingClock(),
            deleteAgent: (_, _, _) =>
            {
                _ = deleted.TrySetResult();
                return deleting.Task;
            });
        var session = coordinator.RunAsync(TestContext.Current.CancellationToken);

        var started = runner.StartedAsync("build");
        await started;
        await runner.Starts.Until(deleted.Task, "the plan's agent was never asked to be deleted");

        var misnamed = runner.StartedAsync("biuld");
        _ = misnamed.GetAwaiter();
        await StepStartsTests.GoesOnForTurnsAsync(misnamed.Task, "the wait for 'biuld', while the plan's agent is deleted,");

        deleting.SetResult(new CommandOutcome(0, "deleted"));
        await StepStartsTests.EndedAsync(misnamed.Task, "the wait for 'biuld', the deletion over,");
        var quiet = await Assert.ThrowsAsync<Xunit.Sdk.FailException>(() => misnamed.Task);
        Assert.Equal("'biuld' was never started: the run went quiet without it, its one call in flight held by the test; the run started, in order: plan, build", quiet.Message);

        held.Done();
        Assert.Equal(FlowRunStatus.Done, (await runner.Starts.Ended(session, "the session never ended, its step let go")).Status);
    }

    /// <summary>An advisor whose every asking is held on the test's hand until it opens it (<see cref="StepStarts.Gate{T}"/>).</summary>
    /// <param name="asking">The hand.</param>
    /// <param name="deaf">Whether it goes on past its token.</param>
    private sealed class HeldAdvisor(StepStarts.Gate<FlowAdvice> asking, bool deaf = false) : IFlowAdvisorRunner
    {
        /// <inheritdoc/>
        public Task<FlowAdvice> AdviseAsync(FlowAdvisorCall call, CancellationToken cancellationToken)
            => asking.Hand(deaf ? CancellationToken.None : cancellationToken);
    }
}
