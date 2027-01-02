using System.Collections.Concurrent;
using DssHarness.Core.Execution;
using DssHarness.Core.Waiting;

namespace DssHarness.Tests;

/// <summary>
/// The harness's one way of trying again: while the failure can change - a cause that passes waited out as long as it
/// lasts, as long as it says; a failure retried while it is new - and stopped where it cannot, never at a count of tries
/// or a cap on a wait of the code's own. Every wait is told as it begins and every five minutes while it lasts.
/// </summary>
public sealed class RetryingTests
{
    private const string Checks = "the forge's checks";
    private const string Busy = "the forge is busy";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// A cause that passes is tried again for as long as it lasts - fifty times here, then the answer - each wait told as
    /// it begins, saying how long the run has waited and when it tries again. A passing cause is never counted: the
    /// fiftieth says no more about the next try than the first did, so a count of them would end a run that was about to
    /// succeed.
    /// </summary>
    [Fact]
    public async Task APassingCause_IsRetriedWhileItLasts_ToldEachTime()
    {
        var clock = new TimerClock();
        var told = new ConcurrentQueue<WaitTold>();
        var tries = new ConcurrentQueue<(int Try, TimeSpan At)>();

        var run = Retrying.RunAsync(
            (attempt, _) =>
            {
                tries.Enqueue((attempt, clock.Moved));
                return Task.FromResult<RetryTry<string>>(
                    attempt <= 50 ? new RetryTry<string>.Passing(Busy, TimeSpan.FromSeconds(30)) : new RetryTry<string>.Done("green"));
            },
            new RetryWatch(Checks, told.Enqueue, TimeSpan.FromSeconds(2), null, clock),
            Token);

        var end = await ClockDrive.UntilEndedAsync(clock, run, TimeSpan.FromSeconds(30), 100, Token);

        Assert.Equal(new RetryEnd<string>(RetryEndKind.Done, "green", 51, Busy), end);
        Assert.Equal(Enumerable.Range(1, 51).Select(attempt => (Try: attempt, At: TimeSpan.FromSeconds(30 * (attempt - 1)))), tries);
        Assert.Equal(
            Enumerable.Range(0, 50).Select(waited => new WaitTold(Checks, TimeSpan.FromSeconds(30 * waited), null, "the forge is busy; tries again in 30s")),
            told);
    }

    /// <summary>
    /// A failure is tried again while its digest is new, and the run ends <see cref="RetryEndKind.Repeated"/> on a digest
    /// it met before - not only the last one: the same failure on the same state comes again however often it is tried.
    /// Each failure's wait is the doubling wait, from the first.
    /// </summary>
    [Fact]
    public async Task AFailedDigestSeenTwice_EndsRepeated()
    {
        var clock = new TimerClock();
        var told = new ConcurrentQueue<WaitTold>();
        var tries = new ConcurrentQueue<(int Try, TimeSpan At)>();
        (string Failure, string Digest)[] failures = [("lint failed", "lint@4f2c"), ("build failed", "build@4f2c"), ("lint failed", "lint@4f2c")];

        var run = Retrying.RunAsync(
            (attempt, _) =>
            {
                tries.Enqueue((attempt, clock.Moved));
                return Task.FromResult<RetryTry<string>>(
                    attempt <= failures.Length
                        ? new RetryTry<string>.Failed(failures[attempt - 1].Failure, failures[attempt - 1].Digest)
                        : new RetryTry<string>.Done("past the repeat"));
            },
            new RetryWatch(Checks, told.Enqueue, TimeSpan.FromSeconds(2), null, clock),
            Token);

        var end = await ClockDrive.UntilEndedAsync(clock, run, TimeSpan.FromSeconds(1), 100, Token);

        Assert.Equal(new RetryEnd<string>(RetryEndKind.Repeated, null, 3, "lint failed"), end);
        Assert.Equal([(1, TimeSpan.Zero), (2, TimeSpan.FromSeconds(2)), (3, TimeSpan.FromSeconds(6))], tries);
        Assert.Equal(
            [
                new WaitTold(Checks, TimeSpan.Zero, null, "lint failed; tries again in 2s"),
                new WaitTold(Checks, TimeSpan.FromSeconds(2), null, "build failed; tries again in 4s"),
            ],
            told);
    }

    /// <summary>
    /// A cause that says to wait a day is waited a day, exactly as given, and the next try made then: a wait cut at a cap
    /// of the code's own tries again against a cause that said it had not passed. The day is told as it begins and every
    /// five minutes while it lasts, each line saying how long is left of it.
    /// </summary>
    [Fact]
    public async Task ARetryAfterOfADay_IsWaitedAsGiven()
    {
        const string Spent = "the forge's rate limit is spent";
        var day = TimeSpan.FromDays(1);
        var clock = new TimerClock();
        var told = new ConcurrentQueue<WaitTold>();
        var tries = new ConcurrentQueue<(int Try, TimeSpan At)>();

        var run = Retrying.RunAsync(
            (attempt, _) =>
            {
                tries.Enqueue((attempt, clock.Moved));
                return Task.FromResult<RetryTry<string>>(attempt == 1 ? new RetryTry<string>.Passing(Spent, day) : new RetryTry<string>.Done("green"));
            },
            new RetryWatch(Checks, told.Enqueue, TimeSpan.FromSeconds(2), null, clock),
            Token);

        var end = await ClockDrive.UntilEndedAsync(clock, run, Waits.SaidEvery, 300, Token);

        List<WaitTold> expected = [new(Checks, TimeSpan.Zero, null, $"{Spent}; tries again in 24h00m")];

        for (var waited = Waits.SaidEvery; waited < day; waited += Waits.SaidEvery)
        {
            expected.Add(new(Checks, waited, null, $"{Spent}; tries again in {LedgerReport.FormatDuration(day - waited)}"));
        }

        Assert.Equal(new RetryEnd<string>(RetryEndKind.Done, "green", 2, Spent), end);
        Assert.Equal([(1, TimeSpan.Zero), (2, day)], tries);
        Assert.Equal(288, expected.Count);
        Assert.Equal(expected, told);
    }

    /// <summary>
    /// A failure no retry changes ends the run at once, after its one try, with nothing waited and nothing told: trying a
    /// refused token again only meets the refusal again.
    /// </summary>
    [Fact]
    public async Task AFinalFailure_EndsAtOnce()
    {
        const string Refused = "the forge refused the token: 401";
        var clock = new TimerClock();
        var told = new ConcurrentQueue<WaitTold>();
        var tries = new ConcurrentQueue<int>();

        var run = Retrying.RunAsync(
            (attempt, _) =>
            {
                tries.Enqueue(attempt);
                return Task.FromResult<RetryTry<string>>(attempt == 1 ? new RetryTry<string>.Final(Refused) : new RetryTry<string>.Done("past the refusal"));
            },
            new RetryWatch(Checks, told.Enqueue, TimeSpan.FromSeconds(2), null, clock),
            Token);

        var end = await ClockDrive.UntilEndedAsync(clock, run, TimeSpan.FromSeconds(1), 10, Token);

        Assert.Equal(new RetryEnd<string>(RetryEndKind.Final, null, 1, Refused), end);
        Assert.Equal([1], tries);
        Assert.Empty(told);
        Assert.Equal(TimeSpan.Zero, clock.Moved);
        Assert.Equal(0, clock.Waiting);
    }

    /// <summary>
    /// A wait no cause names the length of starts at the first wait, doubles up to five minutes - the cadence a wait is
    /// told at - and then stays there, try after try: the pace slows to what a person is told at, and the tries go on.
    /// </summary>
    [Fact]
    public async Task TheDoublingWait_StartsAtTheFirstWait_DoublesUpToFiveMinutes_ThenStays()
    {
        const string Answered = "the forge answered 503";
        var clock = new TimerClock();
        var told = new ConcurrentQueue<WaitTold>();
        var tries = new ConcurrentQueue<(int Try, TimeSpan At)>();

        var run = Retrying.RunAsync(
            (attempt, _) =>
            {
                tries.Enqueue((attempt, clock.Moved));
                return Task.FromResult<RetryTry<string>>(attempt <= 11 ? new RetryTry<string>.Passing(Answered, null) : new RetryTry<string>.Done("green"));
            },
            new RetryWatch(Checks, told.Enqueue, TimeSpan.FromSeconds(2), null, clock),
            Token);

        var end = await ClockDrive.UntilEndedAsync(clock, run, TimeSpan.FromSeconds(2), 800, Token);

        int[] at = [0, 2, 6, 14, 30, 62, 126, 254, 510, 810, 1110, 1410];
        string[] again = ["2s", "4s", "8s", "16s", "32s", "1m04s", "2m08s", "4m16s", "5m00s", "5m00s", "5m00s"];

        Assert.Equal(new RetryEnd<string>(RetryEndKind.Done, "green", 12, Answered), end);
        Assert.Equal(at.Select((seconds, index) => (Try: index + 1, At: TimeSpan.FromSeconds(seconds))), tries);
        Assert.Equal(
            again.Select((said, index) => new WaitTold(Checks, TimeSpan.FromSeconds(at[index]), null, $"{Answered}; tries again in {said}")),
            told);
    }

    /// <summary>
    /// What is held on this machine is looked at every second at the latest, however long it is held, so one let go is taken up
    /// within a second; and its waits are not each told, but the first, then after five seconds, naming who holds it where that
    /// can be said, then every five minutes. Red with the doubling every other wait keeps, whose looks grow to five minutes apart.
    /// </summary>
    [Fact]
    public async Task WhatIsHeldHere_IsLookedAtEverySecond_AndToldSeldom()
    {
        const string Held = "another program holds it";
        var (clock, told, tries) = (new TimerClock(), new ConcurrentQueue<WaitTold>(), new ConcurrentQueue<TimeSpan>());

        var run = Retrying.RunAsync(
            (_, _) =>
            {
                tries.Enqueue(clock.Moved);
                return Task.FromResult<RetryTry<string>>(clock.Moved < TimeSpan.FromSeconds(400) ? new RetryTry<string>.Passing(Held, null) : new RetryTry<string>.Done("free"));
            },
            new RetryWatch(Checks, told.Enqueue, TimeSpan.FromMilliseconds(250), null, clock) { Held = true, Holder = () => "pid 4242 (scanner)" },
            Token);

        var end = await ClockDrive.UntilEndedAsync(clock, run, TimeSpan.FromMilliseconds(250), 2_000, Token);

        Assert.Equal(("free", TimeSpan.FromMilliseconds(400_750)), (end.Value, clock.Moved));
        Assert.Equal([0, 250, 750, 1750, 2750], tries.Take(5).Select(at => at.TotalMilliseconds));
        Assert.Equal(
            [
                new WaitTold(Checks, TimeSpan.Zero, null, $"{Held}; tries again now"),
                new WaitTold(Checks, Waits.SaidSoon, "pid 4242 (scanner)", $"{Held}; tries again in 1s"),
                new WaitTold(Checks, Waits.SaidSoon + Waits.SaidEvery, "pid 4242 (scanner)", $"{Held}; tries again in 1s"),
            ],
            told);
    }

    /// <summary>
    /// The doubling's one rule, for a run of tries and for a wait kept between runs: the first wait where there was none,
    /// the last doubled up to five minutes and then kept, and a first wait already past five minutes kept as given.
    /// </summary>
    [Fact]
    public void Doubled_StartsAtTheFirst_DoublesUpToFiveMinutes_ThenStays()
    {
        Assert.Equal(TimeSpan.FromSeconds(2), Retrying.Doubled(null, TimeSpan.FromSeconds(2)));
        Assert.Equal(TimeSpan.FromSeconds(8), Retrying.Doubled(TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(2)));
        Assert.Equal(Waits.SaidEvery, Retrying.Doubled(TimeSpan.FromSeconds(256), TimeSpan.FromSeconds(2)));
        Assert.Equal(Waits.SaidEvery, Retrying.Doubled(Waits.SaidEvery, TimeSpan.FromSeconds(2)));
        Assert.Equal(TimeSpan.FromHours(1), Retrying.Doubled(TimeSpan.FromHours(1), TimeSpan.FromSeconds(2)));
        Assert.Equal(TimeSpan.FromMinutes(30), Retrying.Doubled(null, TimeSpan.FromMinutes(30)));
        Assert.Throws<ArgumentOutOfRangeException>(() => Retrying.Doubled(null, TimeSpan.Zero));
    }

    /// <summary>
    /// A wait longer than what is left of the user's bound ends at the bound, and the run with it, saying so - told as
    /// before until then, and with no further try: the person's bound ends an unattended run, a cause's long wait
    /// included.
    /// </summary>
    [Fact]
    public async Task ABoundEndsARetryWait_AtTheBound()
    {
        var clock = new TimerClock();
        var told = new ConcurrentQueue<WaitTold>();
        var tries = new ConcurrentQueue<(int Try, TimeSpan At)>();

        var run = Retrying.RunAsync(
            (attempt, _) =>
            {
                tries.Enqueue((attempt, clock.Moved));
                return Task.FromResult<RetryTry<string>>(attempt == 1 ? new RetryTry<string>.Passing(Busy, TimeSpan.FromHours(1)) : new RetryTry<string>.Done("past the bound"));
            },
            new RetryWatch(Checks, told.Enqueue, TimeSpan.FromSeconds(2), TimeSpan.FromMinutes(12), clock),
            Token);

        var end = await ClockDrive.UntilEndedAsync(clock, run, TimeSpan.FromMinutes(1), 120, Token);

        Assert.Equal(new RetryEnd<string>(RetryEndKind.Bound, null, 1, Busy), end);
        Assert.Equal([(1, TimeSpan.Zero)], tries);
        Assert.Equal(TimeSpan.FromMinutes(12), clock.Moved);
        Assert.Equal(
            [
                new WaitTold(Checks, TimeSpan.Zero, null, "the forge is busy; tries again in 1h00m"),
                new WaitTold(Checks, TimeSpan.FromMinutes(5), null, "the forge is busy; tries again in 55m00s"),
                new WaitTold(Checks, TimeSpan.FromMinutes(10), null, "the forge is busy; tries again in 50m00s"),
            ],
            told);
    }

    /// <summary>
    /// A run held to a schedule waits its waits in order, 5 s, 10 s, 30 s, for a cause that names none, and a try that
    /// fails once the last was waited ends the run spent: the schedule is the bound, never a doubling that goes on.
    /// </summary>
    [Fact]
    public async Task AScheduledRun_WaitsItsWaitsInOrder_ThenEndsSpent()
    {
        const string Lost = "the connection ended";
        var clock = new TimerClock();
        var told = new ConcurrentQueue<WaitTold>();
        var tries = new ConcurrentQueue<(int Try, TimeSpan At)>();

        var run = Retrying.RunAsync(
            (attempt, _) =>
            {
                tries.Enqueue((attempt, clock.Moved));
                return Task.FromResult<RetryTry<string>>(attempt <= 10 ? new RetryTry<string>.Passing(Lost, null) : new RetryTry<string>.Done("past the schedule"));
            },
            new RetryWatch(Checks, told.Enqueue, TimeSpan.FromSeconds(5), null, clock, [TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30)]),
            Token);

        var end = await ClockDrive.UntilEndedAsync(clock, run, TimeSpan.FromSeconds(1), 100, Token);

        Assert.Equal(new RetryEnd<string>(RetryEndKind.Spent, null, 4, Lost), end);
        Assert.Equal([(1, TimeSpan.Zero), (2, TimeSpan.FromSeconds(5)), (3, TimeSpan.FromSeconds(15)), (4, TimeSpan.FromSeconds(45))], tries);
        Assert.Equal(
            [
                new WaitTold(Checks, TimeSpan.Zero, null, $"{Lost}; tries again in 5s"),
                new WaitTold(Checks, TimeSpan.FromSeconds(5), null, $"{Lost}; tries again in 10s"),
                new WaitTold(Checks, TimeSpan.FromSeconds(15), null, $"{Lost}; tries again in 30s"),
            ],
            told);
    }

    /// <summary>
    /// A try that moved the work on before it met a new cause starts the schedule over - 5 s again, not the 10 s the run
    /// had come to - while a failure and a cause that names its own wait take their places as before: a cause met after
    /// the work went on is a new one, and a run that follows long work through many of them is bounded by the work.
    /// </summary>
    [Fact]
    public async Task AMovedTry_StartsTheScheduleOver()
    {
        const string Lost = "the connection ended";
        const string Again = "the connection ended again";
        var clock = new TimerClock();
        var told = new ConcurrentQueue<WaitTold>();
        var tries = new ConcurrentQueue<(int Try, TimeSpan At)>();
        RetryTry<string>[] came =
        [
            new RetryTry<string>.Passing(Lost, null),
            new RetryTry<string>.Moved(Again),
            new RetryTry<string>.Passing(Lost, null),
            new RetryTry<string>.Passing(Lost, TimeSpan.FromSeconds(2)),
            new RetryTry<string>.Passing(Lost, null),
            new RetryTry<string>.Done("green"),
        ];

        var run = Retrying.RunAsync(
            (attempt, _) =>
            {
                tries.Enqueue((attempt, clock.Moved));
                return Task.FromResult(came[attempt - 1]);
            },
            new RetryWatch(Checks, told.Enqueue, TimeSpan.FromSeconds(5), null, clock, [TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30)]),
            Token);

        var end = await ClockDrive.UntilEndedAsync(clock, run, TimeSpan.FromSeconds(1), 100, Token);

        Assert.Equal(new RetryEnd<string>(RetryEndKind.Done, "green", 6, Lost), end);
        Assert.Equal(
            [(1, TimeSpan.Zero), (2, TimeSpan.FromSeconds(5)), (3, TimeSpan.FromSeconds(10)), (4, TimeSpan.FromSeconds(20)), (5, TimeSpan.FromSeconds(22)), (6, TimeSpan.FromSeconds(52))],
            tries);
        Assert.Equal(
            ["tries again in 5s", "tries again in 5s", "tries again in 10s", "tries again in 2s", "tries again in 30s"],
            told.Select(wait => wait.Progress![(wait.Progress!.IndexOf("; ", StringComparison.Ordinal) + 2)..]));
    }

    /// <summary>
    /// A failure is held to the schedule as a passing cause is: each new one waits the schedule's next wait, and one met once
    /// the last was waited ends the run spent - never a doubling that goes on past the schedule.
    /// </summary>
    [Fact]
    public async Task AFailedTryUnderASchedule_WaitsItsWaits_ThenEndsSpent()
    {
        var clock = new TimerClock();
        var told = new ConcurrentQueue<WaitTold>();
        var tries = new ConcurrentQueue<(int Try, TimeSpan At)>();

        var run = Retrying.RunAsync(
            (attempt, _) =>
            {
                tries.Enqueue((attempt, clock.Moved));
                return Task.FromResult<RetryTry<string>>(
                    attempt <= 4 ? new RetryTry<string>.Failed("lint failed", $"lint@{attempt}") : new RetryTry<string>.Done("past the schedule"));
            },
            new RetryWatch(Checks, told.Enqueue, TimeSpan.FromSeconds(5), null, clock, [TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30)]),
            Token);

        var end = await ClockDrive.UntilEndedAsync(clock, run, TimeSpan.FromSeconds(1), 100, Token);

        Assert.Equal(new RetryEnd<string>(RetryEndKind.Spent, null, 4, "lint failed"), end);
        Assert.Equal([(1, TimeSpan.Zero), (2, TimeSpan.FromSeconds(5)), (3, TimeSpan.FromSeconds(15)), (4, TimeSpan.FromSeconds(45))], tries);
        Assert.Equal(
            [
                new WaitTold(Checks, TimeSpan.Zero, null, "lint failed; tries again in 5s"),
                new WaitTold(Checks, TimeSpan.FromSeconds(5), null, "lint failed; tries again in 10s"),
                new WaitTold(Checks, TimeSpan.FromSeconds(15), null, "lint failed; tries again in 30s"),
            ],
            told);
    }

    /// <summary>
    /// A try that moved the work on starts the doubling wait over from the first where no schedule holds the run, as it starts
    /// a schedule over: 2 s, 4 s, then 2 s again after the move, and 4 s - never the 8 s the run had come to.
    /// </summary>
    [Fact]
    public async Task AMovedTryWithNoSchedule_StartsTheDoublingOver()
    {
        const string Lost = "the connection ended";
        const string Again = "the connection ended again";
        var clock = new TimerClock();
        var told = new ConcurrentQueue<WaitTold>();
        var tries = new ConcurrentQueue<(int Try, TimeSpan At)>();
        RetryTry<string>[] came =
        [
            new RetryTry<string>.Passing(Lost, null),
            new RetryTry<string>.Passing(Lost, null),
            new RetryTry<string>.Moved(Again),
            new RetryTry<string>.Passing(Lost, null),
            new RetryTry<string>.Done("green"),
        ];

        var run = Retrying.RunAsync(
            (attempt, _) =>
            {
                tries.Enqueue((attempt, clock.Moved));
                return Task.FromResult(came[attempt - 1]);
            },
            new RetryWatch(Checks, told.Enqueue, TimeSpan.FromSeconds(2), null, clock),
            Token);

        var end = await ClockDrive.UntilEndedAsync(clock, run, TimeSpan.FromSeconds(1), 100, Token);

        Assert.Equal(new RetryEnd<string>(RetryEndKind.Done, "green", 5, Lost), end);
        Assert.Equal([(1, TimeSpan.Zero), (2, TimeSpan.FromSeconds(2)), (3, TimeSpan.FromSeconds(6)), (4, TimeSpan.FromSeconds(8)), (5, TimeSpan.FromSeconds(12))], tries);
        Assert.Equal(
            [
                new WaitTold(Checks, TimeSpan.Zero, null, $"{Lost}; tries again in 2s"),
                new WaitTold(Checks, TimeSpan.FromSeconds(2), null, $"{Lost}; tries again in 4s"),
                new WaitTold(Checks, TimeSpan.FromSeconds(6), null, $"{Again}; tries again in 2s"),
                new WaitTold(Checks, TimeSpan.FromSeconds(8), null, $"{Lost}; tries again in 4s"),
            ],
            told);
    }

    /// <summary>A schedule of no waits, or of a wait of no time, is refused before any try: it would try again without a pause, or never.</summary>
    [Fact]
    public async Task AScheduleOfNoWaitOrNoTime_IsRefused()
    {
        var clock = new TimerClock();
        var tried = 0;

        Func<int, CancellationToken, Task<RetryTry<string>>> attempt = (_, _) =>
        {
            tried++;
            return Task.FromResult<RetryTry<string>>(new RetryTry<string>.Done("never"));
        };

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => Retrying.RunAsync(attempt, new RetryWatch(Checks, _ => { }, TimeSpan.FromSeconds(5), null, clock, []), Token));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => Retrying.RunAsync(attempt, new RetryWatch(Checks, _ => { }, TimeSpan.FromSeconds(5), null, clock, [TimeSpan.FromSeconds(5), TimeSpan.Zero]), Token));
        Assert.Equal(0, tried);
    }

    /// <summary>
    /// The caller's token ends a wait between tries at once, with no further try, leaving nothing on the clock: a wait of
    /// an hour that cannot be stopped holds its command for the hour.
    /// </summary>
    [Fact]
    public async Task ARetryWaitIsCancellable()
    {
        var clock = new TimerClock();
        var told = new ConcurrentQueue<WaitTold>();
        var tries = new ConcurrentQueue<int>();
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);

        var run = Retrying.RunAsync(
            (attempt, _) =>
            {
                tries.Enqueue(attempt);
                return Task.FromResult<RetryTry<string>>(attempt == 1 ? new RetryTry<string>.Passing(Busy, TimeSpan.FromHours(1)) : new RetryTry<string>.Done("past the cancellation"));
            },
            new RetryWatch(Checks, told.Enqueue, TimeSpan.FromSeconds(2), null, clock),
            cancel.Token);

        await clock.WaitingAsync().WaitAsync(ClockDrive.Within, Token);
        clock.Advance(Waits.SaidEvery);
        await clock.WaitingAsync().WaitAsync(ClockDrive.Within, Token);
        await cancel.CancelAsync();

        // Cancelled, the run has dropped its wait: one that never heard the token would still wait on the clock.
        Assert.Same(run, await Task.WhenAny(run, clock.WaitingAsync()).WaitAsync(ClockDrive.Within, Token));
        Assert.Equal(new RetryEnd<string>(RetryEndKind.Cancelled, null, 1, Busy), await run);
        Assert.Equal([1], tries);
        Assert.Equal(
            [
                new WaitTold(Checks, TimeSpan.Zero, null, "the forge is busy; tries again in 1h00m"),
                new WaitTold(Checks, Waits.SaidEvery, null, "the forge is busy; tries again in 55m00s"),
            ],
            told);
    }

    /// <summary>
    /// A stop asked before the run is no end of its first try, which is always made - so a write of what already happened
    /// is made whatever stop came before it - and ends only the wait after it: a try that answers ends the run with its
    /// answer; one that would wait ends it there, cancelled, no wait told for a try that would never follow. Red where the
    /// run asks the stop before its first try, or tells a wait it is already stopped for (Retrying.RunAsync).
    /// </summary>
    /// <param name="answers">Whether the try answers, or meets a cause that passes.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AStopAskedBeforeTheRun_TheFirstTryIsMadeStill_TheWaitAfterItNot(bool answers)
    {
        var told = new ConcurrentQueue<WaitTold>();
        var tries = new ConcurrentQueue<int>();

        var end = await Retrying.RunAsync(
            (attempt, _) =>
            {
                tries.Enqueue(attempt);
                return Task.FromResult<RetryTry<string>>(
                    answers && attempt == 1 ? new RetryTry<string>.Done("written") : attempt == 1 ? new RetryTry<string>.Passing(Busy, TimeSpan.FromHours(1)) : new RetryTry<string>.Done("past the stop"));
            },
            new RetryWatch(Checks, told.Enqueue, TimeSpan.FromSeconds(2), null, new TimerClock()),
            new CancellationToken(canceled: true));

        Assert.Equal(
            answers ? new RetryEnd<string>(RetryEndKind.Done, "written", 1, null) : new RetryEnd<string>(RetryEndKind.Cancelled, null, 1, Busy),
            end);
        Assert.Equal([1], tries);
        Assert.Empty(told);
    }

    /// <summary>
    /// A try that the stop ends having left something behind it could not take away - a stop that says so
    /// (<see cref="DssHarness.Core.Results.StoppedLeavingException"/>) - ends the run by raising that stop as it came, what it
    /// left with it: never an end of the run's as cancelled, which carries none of it, and no further try. Red where the
    /// run answers every cancellation a try raised while its stop is asked as its own end (Retrying.RunAsync).
    /// </summary>
    [Fact]
    public async Task ATryStoppedHavingLeftSomething_RaisesThatStop_WhatItLeftWithIt()
    {
        var tries = new ConcurrentQueue<int>();
        var stopped = new CancellationToken(canceled: true);
        var leaving = new DssHarness.Core.Results.StoppedLeavingException("'a.tmp-1', the temporary copy made for 'a', could not be removed: it is held", stopped);

        var raised = await Record.ExceptionAsync(() => Retrying.RunAsync<string>(
            (attempt, _) =>
            {
                tries.Enqueue(attempt);
                throw leaving;
            },
            new RetryWatch(Checks, _ => { }, TimeSpan.FromSeconds(2), null, new TimerClock()),
            stopped));

        Assert.Same(leaving, raised);
        Assert.Equal([1], tries);
    }

    /// <summary>
    /// A stop asked as a wait of no time is told - a cause that says to try again now - ends the run there, with no further
    /// try: the wait ends at once, and the stop with it, never a try made past the stop because the wait had no time to be
    /// stopped in. Red where the end of a wait does not ask the stop (Retrying.RunAsync).
    /// </summary>
    [Fact]
    public async Task AStopAskedAsAWaitOfNoTimeIsTold_EndsTheRun_NoFurtherTry()
    {
        var told = new ConcurrentQueue<WaitTold>();
        var tries = new ConcurrentQueue<int>();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);

        var end = await Retrying.RunAsync(
            (attempt, _) =>
            {
                tries.Enqueue(attempt);
                return Task.FromResult<RetryTry<string>>(attempt == 1 ? new RetryTry<string>.Passing(Busy, TimeSpan.Zero) : new RetryTry<string>.Done("past the stop"));
            },
            new RetryWatch(
                Checks,
                wait =>
                {
                    told.Enqueue(wait);
                    stop.Cancel();
                },
                TimeSpan.FromSeconds(2),
                null,
                new TimerClock()),
            stop.Token);

        Assert.Equal(new RetryEnd<string>(RetryEndKind.Cancelled, null, 1, Busy), end);
        Assert.Equal([1], tries);
        Assert.Equal([new WaitTold(Checks, TimeSpan.Zero, null, "the forge is busy; tries again now")], told);
    }
}
