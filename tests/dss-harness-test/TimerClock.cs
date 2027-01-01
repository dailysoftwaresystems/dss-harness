using DssHarness.Core.Orchestration.Flow;

namespace DssHarness.Tests;

/// <summary>
/// A clock that moves only when told, whose timers fire when it is moved past their time and never on their own: so a
/// test of something that waits - a retry's turn, a handoff's bound, a stop's drain, a budget's tick - decides when the
/// wait ends, and a wait the test never moves past never ends. Given the waits it <paramref name="holds"/>, it holds those
/// alone - a bound the test passes - and every other wait runs on the system's own timer, as on the system's clock: so
/// what polls goes on polling, and what looks again goes on looking, while the bound stands until the test passes it.
/// </summary>
/// <remarks>
/// Moved under a lock, since the code under test creates its timers on other threads, and each timer's callback is
/// posted to the thread pool rather than run where the clock was moved, as a real timer's is. A timer is held or the
/// system's by the wait it is made with, whatever it is changed to after. Where one thread moves the clock and does all
/// else of a run (<see cref="OnItsMover"/>), each callback runs there instead, so what the run does is one order.
/// </remarks>
/// <param name="holds">The waits the clock holds, by their length; null where it holds every one.</param>
internal sealed class TimerClock(IReadOnlyCollection<TimeSpan>? holds = null) : ManualClock, IHoldsTimers
{
    private readonly Lock _gate = new();
    private readonly List<Pending> _timers = [];
    private readonly List<(int Count, TimeSpan? Of, TaskCompletionSource Armed)> _watchers = [];

    /// <summary>The waits the clock holds, by their length; null where it holds every one.</summary>
    private readonly HashSet<TimeSpan>? _holds = holds is null ? null : [.. holds];

    /// <summary>What is told of each timer armed (<see cref="TellsEachArmed"/>).</summary>
    private Action? _told;

    /// <summary>
    /// Whether each timer's callback runs on the thread that moves the clock, the first due first, before the move returns:
    /// for a run drawn from a seed, whose every order is to be the seed's and none the machine's.
    /// </summary>
    public bool OnItsMover { get; init; }

    /// <summary>Told each wait asked of the clock and held by it, by its length, before it stands: what a row does just before a wait is armed.</summary>
    public Action<TimeSpan>? BeforeArmed { get; set; }

    /// <inheritdoc/>
    public bool Holds(IReadOnlyList<FlowClockWait> waits)
    {
        lock (_gate)
        {
            var standing = _timers.Where(timer => timer.Due is not null).OrderBy(timer => timer.Due).ToLookup(timer => IHoldsTimers.ArmedFor(timer.Length), timer => timer.Due!.Value);
            return waits.GroupBy(wait => IHoldsTimers.ArmedFor(wait.Bound)).All(alike => EachStands([.. alike.Select(wait => wait.At - (wait.Bound - alike.Key)).Order()], [.. standing[alike.Key]]));
        }
    }

    /// <summary>Whether each of <paramref name="due"/> has a timer of its own in <paramref name="standing"/>, due no sooner; both the first due first.</summary>
    private static bool EachStands(DateTimeOffset[] due, DateTimeOffset[] standing)
    {
        // The last due is given the last to stand, and so on back: no other giving serves where this does not.
        var spare = standing.Length - due.Length;
        return spare >= 0 && due.Index().All(each => standing[spare + each.Index] >= each.Item);
    }

    /// <inheritdoc/>
    public void TellsEachArmed(Action told)
    {
        lock (_gate)
        {
            _told += told;
        }
    }

    /// <summary>How many timers wait on the clock now: held by it, armed, and not yet fired or disposed.</summary>
    public int Waiting
    {
        get
        {
            lock (_gate)
            {
                return ArmedLocked();
            }
        }
    }

    /// <summary>
    /// Completes once at least <paramref name="count"/> timers wait on the clock at once: the signal that the code under
    /// test has begun its wait, so a test moves the clock past a wait that stands, never one not yet begun.
    /// </summary>
    public Task WaitingAsync(int count = 1) => WaitingAsync(of: null, count);

    /// <summary>
    /// Completes once at least <paramref name="count"/> timers made to wait <paramref name="of"/> wait on the clock at once:
    /// the signal that one bound among others has begun, told from the others by its length.
    /// </summary>
    /// <param name="of">How long each was made to wait; null for any.</param>
    /// <param name="count">How many.</param>
    public Task WaitingAsync(TimeSpan? of, int count = 1)
    {
        lock (_gate)
        {
            if (ArmedLocked(of) >= count)
            {
                return Task.CompletedTask;
            }

            var armed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _watchers.Add((count, of, armed));
            return armed.Task;
        }
    }

    /// <summary>How many timers are armed, of those made to wait <paramref name="of"/> where it is given, counted under the lock the caller holds.</summary>
    private int ArmedLocked(TimeSpan? of = null)
        => _timers.Count(timer => timer.Due is not null && (of is null || timer.Length == of));

    /// <summary>Completes every watcher whose count the armed timers now reach, under the lock the caller holds.</summary>
    private void SignalLocked()
    {
        foreach (var watcher in _watchers.Where(watcher => watcher.Count <= ArmedLocked(watcher.Of)).ToList())
        {
            _ = _watchers.Remove(watcher);
            watcher.Armed.TrySetResult();
        }
    }

    public override DateTimeOffset GetUtcNow()
    {
        lock (_gate)
        {
            return base.GetUtcNow();
        }
    }

    public override long GetTimestamp()
    {
        lock (_gate)
        {
            return base.GetTimestamp();
        }
    }

    public override void Advance(TimeSpan by) => _ = Move(by);

    /// <summary>
    /// Moves the clock as <see cref="Advance"/> does, completing once the callback of every timer the move fired has run:
    /// so what those timers cancel is cancelled before the test goes on.
    /// </summary>
    public override Task AdvanceAsync(TimeSpan by) => Move(by);

    /// <summary>Moves the clock by <paramref name="by"/>, firing each timer it passes; completes once each one's callback has run.</summary>
    private Task Move(TimeSpan by)
    {
        List<Pending> due;

        lock (_gate)
        {
            base.Advance(by);
            var now = base.GetUtcNow();
            due = [.. _timers.Where(timer => timer.Due <= now).OrderBy(timer => timer.Due)];

            foreach (var timer in due)
            {
                timer.Due = timer.Period > TimeSpan.Zero ? now + timer.Period : null;
            }
        }

        if (OnItsMover)
        {
            due.ForEach(timer => timer.Callback(timer.State));
            return Task.CompletedTask;
        }

        var ran = new List<Task>(due.Count);

        foreach (var timer in due)
        {
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            ran.Add(done.Task);

            // A callback that throws still ends the wait for it, and throws where a timer's would: on the pool.
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    timer.Callback(timer.State);
                }
                finally
                {
                    done.SetResult();
                }
            });
        }

        return Task.WhenAll(ran);
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        ArgumentNullException.ThrowIfNull(callback);

        // A wait the clock does not hold runs on the system's own timer, as it would on the system's clock.
        if (_holds is not null && !_holds.Contains(dueTime))
        {
            return TimeProvider.System.CreateTimer(callback, state, dueTime, period);
        }

        BeforeArmed?.Invoke(dueTime);
        var timer = new Pending(this, callback, state, dueTime);

        lock (_gate)
        {
            _timers.Add(timer);
        }

        _ = timer.Change(dueTime, period);
        return timer;
    }

    /// <summary>One timer of the clock: when it fires next, if armed.</summary>
    private sealed class Pending(TimerClock clock, TimerCallback callback, object? state, TimeSpan length) : ITimer
    {
        /// <summary>How long it was made to wait.</summary>
        public TimeSpan Length { get; } = length;

        public TimerCallback Callback { get; } = callback;

        public object? State { get; } = state;

        /// <summary>When it fires next; null while disarmed.</summary>
        public DateTimeOffset? Due { get; set; }

        public TimeSpan Period { get; private set; }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            var fireNow = false;
            Action? told;

            lock (clock._gate)
            {
                told = clock._told;
                Period = period == Timeout.InfiniteTimeSpan ? TimeSpan.Zero : period;
                Due = dueTime == Timeout.InfiniteTimeSpan ? null : clock.GetUtcNowLocked() + dueTime;

                if (dueTime == TimeSpan.Zero)
                {
                    Due = Period > TimeSpan.Zero ? clock.GetUtcNowLocked() + Period : null;
                    fireNow = true;
                }

                clock.SignalLocked();
            }

            if (fireNow)
            {
                ThreadPool.QueueUserWorkItem(_ => Callback(State));
            }

            told?.Invoke();
            return true;
        }

        public void Dispose()
        {
            lock (clock._gate)
            {
                Due = null;
                _ = clock._timers.Remove(this);
            }
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>The time now, read under the lock the caller already holds.</summary>
    private DateTimeOffset GetUtcNowLocked() => base.GetUtcNow();
}
