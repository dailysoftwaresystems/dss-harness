using DssHarness.Core.Execution;
using DssHarness.Core.Results;

namespace DssHarness.Core.Waiting;

/// <summary>
/// Waits for the thing itself - a work's end, a holder's death - never for a number of the code's own. Each wait is told
/// every <see cref="SaidEvery"/>, is ended by the caller's token, and ends early only at the bound the user configured:
/// a step's <c>timeoutMinutes</c>, <c>stallSeconds</c>, a budget's minutes. An unattended run is therefore still ended by
/// its own configured bounds, and a slow thing is waited for as long as it takes.
/// </summary>
/// <remarks>
/// Time is read, and every pause is waited, on the watch's own clock, so a test's clock decides when a wait ends. No pause
/// is longer than the time to the next telling, so a bound of any length - a budget of months - is waited in pieces that
/// no timer refuses, and one it asks for is never shorter than a millisecond, the least a delay can be asked for: a
/// delay asked for less is asked for none, which no clock moves past. Telling goes through the watch's callback alone:
/// nothing here writes to the console or to the harness's output, and nothing branches on the operating system.
/// </remarks>
public static class Waits
{
    /// <summary>
    /// The longest a wait goes without saying where it stands: the planned cadence every wait of the harness is told at,
    /// a leg's admission's among them (<see cref="LegAdmission.SaidAgainEvery"/>). A wait that says nothing for long reads
    /// as a hang.
    /// </summary>
    public static readonly TimeSpan SaidEvery = TimeSpan.FromMinutes(5);

    /// <summary>
    /// How often a wait on a holder looks again whether something holds and whether its holder lives. A cadence, never a
    /// bound: the wait looks again, look after look, for as long as the holder lives. A second is soon enough for a person
    /// to see the wait end, and seldom enough that the looks cost nothing beside what is waited for.
    /// </summary>
    public static readonly TimeSpan LooksAgainEvery = TimeSpan.FromSeconds(1);

    /// <summary>
    /// When a wait for what is held on this machine (<see cref="WaitWatch.Held"/>, <see cref="RetryWatch.Held"/>) is told: a few
    /// seconds, past every ordinary hold - a record another process writes, a scanner's look at a file just written - so a short
    /// one fills no output, and a long one is not taken for a hang. From there it is told as every wait is (<see cref="SaidEvery"/>).
    /// </summary>
    public static readonly TimeSpan SaidSoon = TimeSpan.FromSeconds(5);

    /// <summary>What a wait on a holder says, after the holder's name, as it finds the holder ended.</summary>
    private const string HolderEnded = "the holder has ended";

    /// <summary>The running operation's teller, where its session gave one (<see cref="TellingTo"/>).</summary>
    private static readonly AsyncLocal<Action<WaitTold>?> Teller = new();

    /// <summary>
    /// Who a wait that no caller could hand a teller of its own is told to - one deep below every caller that could tell,
    /// a machine-wide file's update, a child's end, a front end's last events: the running operation's teller, where its
    /// session gave one (<see cref="TellingTo"/>), so the wait is said where the operation says everything else; and
    /// nobody outside every operation. A wait whose caller can tell gives its own (<see cref="WaitWatch.Tell"/>).
    /// </summary>
    public static Action<WaitTold> Told => Teller.Value ?? Nobody;

    /// <summary>
    /// Makes <paramref name="tell"/> the running operation's teller (<see cref="Told"/>) until the answer is disposed,
    /// which puts back the one before: what an operation's session gives, as the operation begins.
    /// </summary>
    /// <param name="tell">Told where each such wait stands, in the one form <see cref="WaitTold.Line"/> gives.</param>
    public static IDisposable TellingTo(Action<WaitTold> tell)
    {
        ArgumentNullException.ThrowIfNull(tell);

        var before = Teller.Value;
        Teller.Value = tell;

        return new TellerRestored(before);
    }

    /// <summary>Tells nobody: a wait outside every operation, which has no one to say it to.</summary>
    private static void Nobody(WaitTold told)
    {
    }

    /// <summary>
    /// <paramref name="wanted"/>, or what is <paramref name="left"/> of the time allowed where that is less - never below
    /// nothing, since time passes between the look that found some left and the wait, and a pause it does ask for, never
    /// below the least a delay can be asked for, a millisecond: a delay asked for less is asked for none and ends at
    /// once, before the clock the wait is measured on - which only its delays move, as one a test drives does - could
    /// pass what the wait waits to pass.
    /// </summary>
    /// <param name="wanted">How long it would wait: its poll, or a settle.</param>
    /// <param name="left">What is left of the time it is allowed.</param>
    internal static TimeSpan Shorter(TimeSpan wanted, TimeSpan left)
    {
        if (left <= TimeSpan.Zero)
        {
            return TimeSpan.Zero;
        }

        var pause = wanted < left ? wanted : left;

        return pause > TimeSpan.Zero && pause < LeastPause ? LeastPause : pause;
    }

    /// <summary>The end of a wait whose work ended on <paramref name="stopped"/>, the stop the user's bound or the caller made, with what it left.</summary>
    private static WaitEnd<T> Ended<T>(bool bounded, OperationCanceledException stopped, TimeSpan waited)
    {
        var (left, undone) = StoppedLeavingException.PartsOf(stopped);

        return new(bounded ? WaitEndKind.Bound : WaitEndKind.Cancelled, default, waited) { Left = left, Undone = undone };
    }

    /// <summary>Whether <paramref name="work"/> ended, however it did, within <paramref name="within"/> from now: a pause beside a work that runs, as every other here is.</summary>
    /// <param name="work">The work, which goes on past that.</param>
    /// <param name="within">How long it is waited for.</param>
    /// <param name="clock">Times it.</param>
    /// <param name="cancellationToken">Ends the wait, not the work.</param>
    internal static async Task<bool> EndsWithinAsync(Task work, TimeSpan within, TimeProvider clock, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(work);

        using var over = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _ = await Task.WhenAny(work, clock is IBesideWork beside ? beside.UntilAsync(within, over.Token) : Task.Delay(within, clock, over.Token)).ConfigureAwait(false);
        await over.CancelAsync().ConfigureAwait(false);

        return work.IsCompleted;
    }

    /// <summary>
    /// The pause of a wait beside a work that runs: to its next look, or to the bound where one still <paramref name="bounds"/> the work. Where none does, nothing waits for the time itself: the pause ends as the
    /// work does, or for a telling. A clock that passes a wait as it is asked for is told so (<see cref="IBesideWork"/>), for one that passed such a pause would tell without end for as long as the work takes.
    /// </summary>
    private static Task PauseBesideAsync(TimeSpan pause, WaitWatch watch, bool bounds, CancellationToken cancellationToken)
        => watch.Clock is IBesideWork beside && !(bounds && watch.Bound is not null) ? beside.UntilAsync(pause, cancellationToken) : Task.Delay(pause, watch.Clock, cancellationToken);

    /// <summary>The least a wait asks a delay for: a delay asked for less than a millisecond is asked for none.</summary>
    private static readonly TimeSpan LeastPause = TimeSpan.FromMilliseconds(1);

    /// <summary>
    /// Awaits <paramref name="work"/> to its end, telling how long it has run each time <see cref="SaidEvery"/> has passed
    /// since the wait last said so - the first once the work has run that long, or for what is held on this machine
    /// (<see cref="WaitWatch.Held"/>) after <see cref="SaidSoon"/>, never as it starts.
    /// </summary>
    /// <remarks>
    /// The work is given a token that both the user's bound and <paramref name="cancellationToken"/> cancel. Once either
    /// has, the work's own end is still awaited - told as before - so nothing it started is left running behind the
    /// answer; a work that ends with its answer all the same, past its cancellation, ends <see cref="WaitEndKind.Done"/>.
    /// A failure of the work's own is raised through, a cancellation it raised for a reason of its own included. A tell
    /// that throws ends the wait with its exception, the work cancelled first.
    /// </remarks>
    /// <typeparam name="T">What the work answers.</typeparam>
    /// <param name="work">The work, given the token that cancels it.</param>
    /// <param name="watch">What the wait is told as, the user's bound, and the clock it is measured on.</param>
    /// <param name="cancellationToken">Ends the wait, cancelling the work.</param>
    /// <returns>
    /// <see cref="WaitEndKind.Done"/> with the work's answer; <see cref="WaitEndKind.Bound"/> where the work ended on the
    /// cancellation the user's bound made; <see cref="WaitEndKind.Cancelled"/> where it ended on the caller's, either with
    /// what the work said it left (<see cref="WaitEnd{T}.Left"/>). Each with how long the wait lasted.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="work"/> or <paramref name="watch"/> is null.</exception>
    public static async Task<WaitEnd<T>> ForAsync<T>(Func<CancellationToken, Task<T>> work, WaitWatch watch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(work);
        ArgumentNullException.ThrowIfNull(watch);

        var clock = watch.Clock;
        var started = clock.GetTimestamp();
        var saidAt = started;
        var every = watch.Held ? SaidSoon : SaidEvery;
        var bounded = false;

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var running = work(stop.Token);

        try
        {
            while (!running.IsCompleted)
            {
                var now = clock.GetTimestamp();
                var waited = clock.GetElapsedTime(started, now);

                // The bound weighs only until the work is cancelled: past that, the wait is the work's draining, told as
                // before, and a bound passed again would say nothing new.
                if (!stop.IsCancellationRequested && watch.Bound is { } bound && waited >= bound)
                {
                    bounded = true;
                    stop.Cancel();
                    continue;
                }

                var sinceSaid = clock.GetElapsedTime(saidAt, now);

                if (sinceSaid >= every)
                {
                    watch.Tell(new WaitTold(watch.Subject, waited, null, null));
                    (saidAt, sinceSaid, every) = (now, TimeSpan.Zero, SaidEvery);
                }

                var pause = every - sinceSaid;

                if (!stop.IsCancellationRequested && watch.Bound is { } left)
                {
                    pause = Shorter(pause, left - waited);
                }

                // A pause of its own, never the work's token: a cancelled work that has not yet ended is waited for still,
                // and a pause ended by that token would be waited again at once, without end.
                using var paused = new CancellationTokenSource();
                _ = await Task.WhenAny(running, PauseBesideAsync(pause, watch, bounds: !stop.IsCancellationRequested, paused.Token)).ConfigureAwait(false);
                paused.Cancel();
            }
        }
        catch
        {
            stop.Cancel();
            throw;
        }

        try
        {
            var answer = await running.ConfigureAwait(false);
            return new WaitEnd<T>(WaitEndKind.Done, answer, clock.GetElapsedTime(started));
        }
        catch (OperationCanceledException stopped) when (stop.IsCancellationRequested)
        {
            return Ended<T>(bounded, stopped, clock.GetElapsedTime(started));
        }
    }

    /// <summary>
    /// Waits until the watch's clock says it is past <paramref name="moment"/>: the clock read again after every pause, so a
    /// pause a timer ends early is waited again for what is left, and a clock that steps back meanwhile is waited out as
    /// well - the clock decides, never the pause. Told each time <see cref="SaidEvery"/> has passed since the wait last said
    /// so, never as it begins: what a wait for a moment begins with is the caller's to say, why it waits and how far ahead
    /// the moment is.
    /// </summary>
    /// <param name="moment">What the clock is to pass.</param>
    /// <param name="watch">What the wait is told as, the user's bound, and the clock it is measured on.</param>
    /// <param name="cancellationToken">Ends the wait.</param>
    /// <returns>
    /// <see cref="WaitEndKind.Done"/> once the clock is past the moment, at once where it already was;
    /// <see cref="WaitEndKind.Bound"/> at the user's bound; <see cref="WaitEndKind.Cancelled"/> on the caller's token. Each
    /// with how long the wait lasted, and the value true where it was done.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="watch"/> is null.</exception>
    public static async Task<WaitEnd<bool>> UntilAsync(DateTimeOffset moment, WaitWatch watch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(watch);

        var clock = watch.Clock;
        var started = clock.GetTimestamp();
        var saidAt = started;

        try
        {
            while (true)
            {
                var left = moment - clock.GetUtcNow();
                var now = clock.GetTimestamp();
                var waited = clock.GetElapsedTime(started, now);

                if (left < TimeSpan.Zero)
                {
                    return new WaitEnd<bool>(WaitEndKind.Done, true, waited);
                }

                if (watch.Bound is { } bound && waited >= bound)
                {
                    return new WaitEnd<bool>(WaitEndKind.Bound, false, waited);
                }

                var sinceSaid = clock.GetElapsedTime(saidAt, now);

                if (sinceSaid >= SaidEvery)
                {
                    watch.Tell(new WaitTold(watch.Subject, waited, null, null));
                    (saidAt, sinceSaid) = (now, TimeSpan.Zero);
                }

                // A tick past what is left: the wait ends past the moment, never at it.
                var pause = Shorter(left + TimeSpan.FromTicks(1), SaidEvery - sinceSaid);

                if (watch.Bound is { } rest)
                {
                    pause = Shorter(pause, rest - waited);
                }

                await Task.Delay(pause, clock, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new WaitEnd<bool>(WaitEndKind.Cancelled, false, clock.GetElapsedTime(started));
        }
    }

    /// <summary>
    /// Awaits <paramref name="work"/> to its end for as long as it moves: the user's bound is a silence - the time since
    /// the work last moved, as <paramref name="moved"/> says - never the time the work takes, so a work that goes on moving,
    /// however slowly, is waited for to its end. Told as <see cref="ForAsync"/> tells, each time <see cref="SaidEvery"/> has
    /// passed since the wait last said so, with where the work says it stands.
    /// </summary>
    /// <remarks>
    /// <paramref name="moved"/> is asked at each look: when the work last moved, as a timestamp of the watch's clock - a
    /// byte read, a line written - and what it has to add. A move before the wait began counts as the wait's start. The
    /// work is cancelled once its silence reaches the bound, and its own end is still awaited, as <see cref="ForAsync"/>
    /// awaits it: a work that ends with its answer all the same, past its cancellation, ends <see cref="WaitEndKind.Done"/>.
    /// A failure of the work's own is raised through.
    /// </remarks>
    /// <typeparam name="T">What the work answers.</typeparam>
    /// <param name="work">The work, given the token that cancels it.</param>
    /// <param name="moved">When the work last moved, and where it stands.</param>
    /// <param name="watch">What the wait is told as, the user's bound on a silence, and the clock it is measured on.</param>
    /// <param name="cancellationToken">Ends the wait, cancelling the work.</param>
    /// <returns>
    /// <see cref="WaitEndKind.Done"/> with the work's answer; <see cref="WaitEndKind.Bound"/> where the work ended on the
    /// cancellation its silence at the user's bound made; <see cref="WaitEndKind.Cancelled"/> where it ended on the
    /// caller's, either with what the work said it left (<see cref="WaitEnd{T}.Left"/>). Each with how long the wait lasted.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="work"/>, <paramref name="moved"/> or <paramref name="watch"/> is null.</exception>
    public static async Task<WaitEnd<T>> WhileMovingAsync<T>(Func<CancellationToken, Task<T>> work, Func<WaitMoved> moved, WaitWatch watch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(work);
        ArgumentNullException.ThrowIfNull(moved);
        ArgumentNullException.ThrowIfNull(watch);

        var clock = watch.Clock;
        var started = clock.GetTimestamp();
        var saidAt = started;
        var bounded = false;

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var running = work(stop.Token);

        try
        {
            while (!running.IsCompleted)
            {
                var now = clock.GetTimestamp();
                var waited = clock.GetElapsedTime(started, now);
                var stands = moved();
                var silent = clock.GetElapsedTime(Math.Max(stands.At, started), now);

                if (silent < TimeSpan.Zero)
                {
                    silent = TimeSpan.Zero;
                }

                // As in ForAsync: the bound weighs only until the work is cancelled, past which the wait is its draining.
                if (!stop.IsCancellationRequested && watch.Bound is { } bound && silent >= bound)
                {
                    bounded = true;
                    stop.Cancel();
                    continue;
                }

                var sinceSaid = clock.GetElapsedTime(saidAt, now);

                if (sinceSaid >= SaidEvery)
                {
                    watch.Tell(new WaitTold(watch.Subject, waited, null, stands.Progress));
                    (saidAt, sinceSaid) = (now, TimeSpan.Zero);
                }

                var pause = SaidEvery - sinceSaid;

                if (!stop.IsCancellationRequested && watch.Bound is { } left)
                {
                    pause = Shorter(pause, left - silent);
                }

                using var paused = new CancellationTokenSource();
                _ = await Task.WhenAny(running, PauseBesideAsync(pause, watch, bounds: !stop.IsCancellationRequested, paused.Token)).ConfigureAwait(false);
                paused.Cancel();
            }
        }
        catch
        {
            stop.Cancel();
            throw;
        }

        try
        {
            var answer = await running.ConfigureAwait(false);
            return new WaitEnd<T>(WaitEndKind.Done, answer, clock.GetElapsedTime(started));
        }
        catch (OperationCanceledException stopped) when (stop.IsCancellationRequested)
        {
            return Ended<T>(bounded, stopped, clock.GetElapsedTime(started));
        }
    }

    /// <summary>
    /// Waits while something is held by a holder that lives: asks <paramref name="holder"/> who holds it, and looks again
    /// every <see cref="LooksAgainEvery"/> for as long as the holder it names lives by <paramref name="identity"/>.
    /// </summary>
    /// <remarks>
    /// The wait tells once as it first finds a live holder, naming it, and again each time <see cref="SaidEvery"/> has
    /// passed since it last said so; a live holder of another process than the one told is told as found anew. It tells
    /// once more as it finds a holder ended, naming it, where it had told a live one - a holder found ended at the first
    /// look was never waited for. Nothing is told as the holder lets go: the caller's next act says what it then took. A
    /// holder is told apart from the next by its process id and stamp, never by its name, which may say more each look. One a
    /// look alone tells of (<see cref="WaitHolder.AsLooked"/>) - a program at a file the look reads - is never asked whether it
    /// lives: it holds until a look finds it no more.
    /// A failure of <paramref name="holder"/>'s or <paramref name="identity"/>'s own is raised through.
    /// </remarks>
    /// <param name="holder">Who holds what is waited for, asked at every look; <see langword="null"/> where nothing does.</param>
    /// <param name="identity">Whether a holder's process still runs: its id and stamp, never its id alone.</param>
    /// <param name="watch">What the wait is told as, the user's bound, and the clock it is measured on.</param>
    /// <param name="cancellationToken">Ends the wait.</param>
    /// <returns>
    /// <see cref="WaitEndKind.Done"/> where nothing holds or the holder has ended, its value true where the holder was found
    /// ended - what it held is then the caller's to take back, since no live process holds it - and false where nothing
    /// held at the last look; <see cref="WaitEndKind.Bound"/> at the user's bound, and <see cref="WaitEndKind.Cancelled"/>
    /// on the caller's token, each with the value false. Each with how long the wait lasted.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="holder"/>, <paramref name="identity"/> or <paramref name="watch"/> is null.</exception>
    public static async Task<WaitEnd<bool>> WhileHeldAsync(
        Func<CancellationToken, Task<WaitHolder?>> holder,
        IProcessIdentity identity,
        WaitWatch watch,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(holder);
        ArgumentNullException.ThrowIfNull(identity);
        ArgumentNullException.ThrowIfNull(watch);

        var clock = watch.Clock;
        var started = clock.GetTimestamp();
        var saidAt = started;
        WaitHolder? told = null;

        try
        {
            while (true)
            {
                var holding = await holder(cancellationToken).ConfigureAwait(false);
                var now = clock.GetTimestamp();
                var waited = clock.GetElapsedTime(started, now);

                if (holding is null)
                {
                    return new WaitEnd<bool>(WaitEndKind.Done, false, waited);
                }

                if (!holding.AsLooked && !identity.IsAlive(holding.ProcessId, holding.Stamp))
                {
                    if (told is not null)
                    {
                        watch.Tell(new WaitTold(watch.Subject, waited, holding.Name, HolderEnded));
                    }

                    return new WaitEnd<bool>(WaitEndKind.Done, true, waited);
                }

                if (told is null || told.ProcessId != holding.ProcessId || !string.Equals(told.Stamp, holding.Stamp, StringComparison.Ordinal))
                {
                    watch.Tell(new WaitTold(watch.Subject, waited, holding.Name, null));
                    (told, saidAt) = (holding, now);
                }

                if (watch.Bound is { } bound && waited >= bound)
                {
                    return new WaitEnd<bool>(WaitEndKind.Bound, false, waited);
                }

                var sinceSaid = clock.GetElapsedTime(saidAt, now);

                if (sinceSaid >= SaidEvery)
                {
                    watch.Tell(new WaitTold(watch.Subject, waited, holding.Name, null));
                    (saidAt, sinceSaid) = (now, TimeSpan.Zero);
                }

                var pause = Shorter(LooksAgainEvery, SaidEvery - sinceSaid);

                if (watch.Bound is { } left)
                {
                    pause = Shorter(pause, left - waited);
                }

                await Task.Delay(pause, clock, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new WaitEnd<bool>(WaitEndKind.Cancelled, false, clock.GetElapsedTime(started));
        }
    }

    /// <summary>Puts back the teller kept before, once.</summary>
    private sealed class TellerRestored(Action<WaitTold>? before) : IDisposable
    {
        private int _done;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _done, 1) == 0)
            {
                Teller.Value = before;
            }
        }
    }
}
