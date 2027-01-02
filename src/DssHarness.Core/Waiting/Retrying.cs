using DssHarness.Core.Execution;
using DssHarness.Core.Output;
using DssHarness.Core.Results;

namespace DssHarness.Core.Waiting;

/// <summary>
/// The one owner of trying again: a try is made again while its failure can change, and the run stops where it cannot -
/// the same failure met again on the same state, or a failure no retry changes - never at a count of tries or a cap on a
/// wait of the code's own.
/// </summary>
/// <remarks>
/// A cause that passes by nature is waited out for as long as it lasts, its own word on how long waited exactly as given;
/// any other wait doubles from the caller's first wait up to <see cref="Waits.SaidEvery"/> - up to
/// <see cref="Waits.LooksAgainEvery"/> for what is held on this machine (<see cref="RetryWatch.Held"/>) - or is the next of the schedule
/// the run is held to (<see cref="RetryWatch.Schedule"/>), which ends the run once it is spent. Each wait is told as it begins
/// and every <see cref="Waits.SaidEvery"/> while it lasts - those for what is held here as <see cref="RetryWatch.Held"/> says - waited in pieces no longer than that on the watch's clock, and
/// ended by the caller's token; the run ends early only at the bound the user configured. The first try is always made: a
/// stop ends a run only in a wait between two tries, so a record of what already happened is written whatever stop came
/// before it, and a try whose work must not begin once its caller has stopped asks its own token first.
/// </remarks>
public static class Retrying
{
    /// <summary>
    /// Makes <paramref name="attempt"/>'s tries, numbered from 1, until one gives its answer, fails in a way no retry
    /// changes, fails as an earlier one did on the same state, the user's bound comes before the next try, the schedule it
    /// is held to is spent, or <paramref name="cancellationToken"/> ends the run.
    /// </summary>
    /// <remarks>
    /// The first try is made at once, whatever <paramref name="cancellationToken"/> says: the try is handed the token, and its
    /// own work ends on it as that work does - a program not started, a request not sent, the run ending
    /// <see cref="RetryEndKind.Cancelled"/> - while a write of what already happened is made whole. The stop ends the run in a
    /// wait between two tries alone: asked before the wait, as it is told, while it lasts or as it ends, it ends the run
    /// there, no further try made. Before each later one the run waits: what a passing cause says, exactly as given, or
    /// otherwise the schedule's next wait where the watch has one (<see cref="RetryWatch.Schedule"/>) - the run ending
    /// <see cref="RetryEndKind.Spent"/> where none is left - or the doubling wait (<see cref="RetryWatch.FirstWait"/>). A try
    /// that moved the work on (<see cref="RetryTry{T}.Moved"/>) starts the waits over. The wait is told as it begins - its cause or
    /// failure, and how long until the next try - and every <see cref="Waits.SaidEvery"/> while it lasts, each line saying
    /// how long the whole run has waited. The user's bound ends the whole run: a wait longer than what is left of it ends
    /// at the bound, without a further try, and a try is never cut short by it. A failure of a try's own is raised
    /// through, a cancellation it raised for a reason of its own included, and so is a stop that says what the try left
    /// (<see cref="StoppedLeavingException"/>): an end of <see cref="RetryEndKind.Cancelled"/> would carry none of it.
    /// </remarks>
    /// <typeparam name="T">What a try answers.</typeparam>
    /// <param name="attempt">Makes one try, given its number and the caller's token, and says what it came to.</param>
    /// <param name="watch">What the run is told as, its first doubling wait, the user's bound, and its clock.</param>
    /// <param name="cancellationToken">
    /// Ends the run in a wait between two tries; handed to each try, whose own work ends on it as that work does.
    /// </param>
    /// <returns>How the run ended, what it gave, how many tries it made, and the last failure or cause it met.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="attempt"/> or <paramref name="watch"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The watch's first wait is no time, or less; or its schedule holds no wait, or a wait of no time.
    /// </exception>
    /// <exception cref="InvalidOperationException">A try came to no kind <see cref="RetryTry{T}"/> has.</exception>
    public static async Task<RetryEnd<T>> RunAsync<T>(Func<int, CancellationToken, Task<RetryTry<T>>> attempt, RetryWatch watch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(attempt);
        ArgumentNullException.ThrowIfNull(watch);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(watch.FirstWait, TimeSpan.Zero);

        if (watch.Schedule is { } waits && (waits.Count == 0 || waits.Any(wait => wait <= TimeSpan.Zero)))
        {
            throw new ArgumentOutOfRangeException(nameof(watch), "a schedule of tries holds at least one wait, each more than nothing");
        }

        var clock = watch.Clock;
        var started = clock.GetTimestamp();

        // Every failure's digest the run has met: a digest met again is the same failure on the same state, which another
        // try would only meet a third time.
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var doubled = watch.FirstWait;
        var scheduled = 0;
        var tries = 0;
        string? last = null;
        var said = new Said();

        try
        {
            while (true)
            {
                tries++;

                var tried = await attempt(tries, cancellationToken).ConfigureAwait(false);
                TimeSpan wait;

                switch (tried)
                {
                    case RetryTry<T>.Done done:
                        return new RetryEnd<T>(RetryEndKind.Done, done.Value, tries, last);

                    case RetryTry<T>.Final final:
                        return new RetryEnd<T>(RetryEndKind.Final, default, tries, final.Failure);

                    case RetryTry<T>.Failed failed:
                        last = failed.Failure;

                        if (!seen.Add(failed.Digest))
                        {
                            return new RetryEnd<T>(RetryEndKind.Repeated, default, tries, last);
                        }

                        if (Next() is not { } failedWait)
                        {
                            return new RetryEnd<T>(RetryEndKind.Spent, default, tries, last);
                        }

                        wait = failedWait;
                        break;

                    case RetryTry<T>.Passing passing:
                        last = passing.Cause;

                        if (passing.After is { } after)
                        {
                            wait = after > TimeSpan.Zero ? after : TimeSpan.Zero;
                        }
                        else if (Next() is { } passingWait)
                        {
                            wait = passingWait;
                        }
                        else
                        {
                            return new RetryEnd<T>(RetryEndKind.Spent, default, tries, last);
                        }

                        break;

                    case RetryTry<T>.Moved moved:
                        last = moved.Cause;

                        // A new cause after the work moved on: the waits start over, from the schedule's first - which
                        // holds one, as the run's start made sure - or the first doubling wait.
                        (doubled, scheduled) = (watch.FirstWait, 0);
                        wait = Next()!.Value;
                        break;

                    default:
                        throw new InvalidOperationException(
                            $"a try came to '{tried?.GetType().Name ?? "nothing"}', which is no try of a retry's: a try is done, passing, moved, failed or final");
                }

                if (!await WaitAsync(watch, started, said, last, wait, cancellationToken).ConfigureAwait(false))
                {
                    return new RetryEnd<T>(RetryEndKind.Bound, default, tries, last);
                }
            }
        }
        catch (OperationCanceledException stopped) when (cancellationToken.IsCancellationRequested && stopped is not StoppedLeavingException)
        {
            return new RetryEnd<T>(RetryEndKind.Cancelled, default, tries, last);
        }

        // The wait due now: the schedule's next where the watch has one - none once it is spent - or the doubling wait,
        // and the next one, by the one rule of it (Doubled).
        TimeSpan? Next()
        {
            if (watch.Schedule is { } schedule)
            {
                return scheduled < schedule.Count ? schedule[scheduled++] : null;
            }

            var due = doubled;
            doubled = Doubled(doubled, watch.FirstWait, watch.Held ? Waits.LooksAgainEvery : Waits.SaidEvery);
            return due;
        }
    }

    /// <summary>
    /// The wait that follows <paramref name="last"/> where no cause names its length: <paramref name="first"/> where there
    /// was none, else the last doubled until it reaches the cadence a wait is told at (<see cref="Waits.SaidEvery"/>), then
    /// kept there - a cadence, never a bound, since the tries go on - and a first wait already past it kept as given. The
    /// one rule of the doubling, for a run of tries here and for a wait kept between runs: a source that asks to be left
    /// alone and says not for how long, left the next time for twice as long.
    /// </summary>
    /// <param name="last">The wait before; <see langword="null"/> where there was none.</param>
    /// <param name="first">The first wait: the caller's own pace, or a planned value; more than nothing.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="first"/> is no time, or less.</exception>
    public static TimeSpan Doubled(TimeSpan? last, TimeSpan first) => Doubled(last, first, Waits.SaidEvery);

    /// <summary><see cref="Doubled(TimeSpan?, TimeSpan)"/>, kept at <paramref name="most"/> once it is reached.</summary>
    private static TimeSpan Doubled(TimeSpan? last, TimeSpan first, TimeSpan most)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(first, TimeSpan.Zero);

        if (last is not { } before || before <= TimeSpan.Zero)
        {
            return first;
        }

        if (before >= most)
        {
            return before;
        }

        return before + before < most ? before + before : most;
    }

    /// <summary>When a run of tries last said where it stands, and when it says so again.</summary>
    private sealed class Said
    {
        /// <summary>When it last did, as a timestamp of the watch's clock; null before its first line.</summary>
        public long? At { get; private set; }

        /// <summary>How long after that line the next is due.</summary>
        public TimeSpan Every { get; private set; }

        /// <summary>Notes a line said at <paramref name="now"/>.</summary>
        /// <param name="now">The moment, as a timestamp of the watch's clock.</param>
        /// <param name="held">Whether the run waits for what is held on this machine (<see cref="RetryWatch.Held"/>).</param>
        public void Note(long now, bool held) => (Every, At) = (held && At is null ? Waits.SaidSoon : Waits.SaidEvery, now);
    }

    /// <summary>
    /// Waits <paramref name="wait"/> before the next try, told as it begins and every <see cref="Waits.SaidEvery"/> while it
    /// lasts, or as <see cref="RetryWatch.Held"/> says; false where the user's bound came first, which ends the wait at the bound. The one place a stop ends a run of
    /// tries: asked before the wait begins, while it lasts or as it ends, it ends the wait, and no try follows it.
    /// </summary>
    /// <param name="watch">What the run is told as, the user's bound, and its clock.</param>
    /// <param name="started">When the run began, as a timestamp of the watch's clock: each line says how long it has waited.</param>
    /// <param name="said">When the run last said where it stands.</param>
    /// <param name="reason">The cause or failure the wait is for, as a line says it.</param>
    /// <param name="wait">How long to wait.</param>
    /// <param name="cancellationToken">Ends the wait, by throwing.</param>
    private static async Task<bool> WaitAsync(RetryWatch watch, long started, Said said, string reason, TimeSpan wait, CancellationToken cancellationToken)
    {
        var clock = watch.Clock;
        var begun = clock.GetTimestamp();
        var waited = clock.GetElapsedTime(started, begun);

        if (watch.Bound is { } reached && waited >= reached)
        {
            return false;
        }

        // A stop asked while the try ran ends the run here, before a wait is told that no try would follow.
        cancellationToken.ThrowIfCancellationRequested();

        if (!watch.Held || said.At is not { } before || clock.GetElapsedTime(before, begun) >= said.Every)
        {
            Tell(begun, wait);
        }

        while (true)
        {
            var now = clock.GetTimestamp();
            var lasted = clock.GetElapsedTime(begun, now);
            waited = clock.GetElapsedTime(started, now);

            if (watch.Bound is { } bound && waited >= bound)
            {
                return false;
            }

            if (lasted >= wait)
            {
                // A stop asked as the wait ended - as it was told, or in a wait of no time - ends it all the same.
                cancellationToken.ThrowIfCancellationRequested();
                return true;
            }

            var sinceSaid = clock.GetElapsedTime(said.At!.Value, now);

            if (sinceSaid >= said.Every)
            {
                Tell(now, wait - lasted);
                sinceSaid = TimeSpan.Zero;
            }

            var pause = Waits.Shorter(wait - lasted, said.Every - sinceSaid);

            if (watch.Bound is { } left)
            {
                pause = Waits.Shorter(pause, left - waited);
            }

            await Task.Delay(pause, clock, cancellationToken).ConfigureAwait(false);
        }

        void Tell(long now, TimeSpan left)
        {
            watch.Tell(new WaitTold(watch.Subject, clock.GetElapsedTime(started, now), watch.Held && said.At is not null ? watch.Holder?.Invoke() : null, Again(reason, left)));
            said.Note(now, watch.Held);
        }
    }

    /// <summary>
    /// A wait's progress as a line says it: <c>it answered 503; tries again in 4s</c>, the time as the ledger's table says
    /// it, and <c>tries again now</c> where what is left would be said as no time.
    /// </summary>
    private static string Again(string reason, TimeSpan left)
        => LedgerReport.FormatDuration(left) is { Length: > 0 } said and not "0s"
            ? $"{ReportText.Clause(reason)}; tries again in {said}"
            : $"{ReportText.Clause(reason)}; tries again now";
}
