namespace DssHarness.Tests;

/// <summary>A clock that moves only when told, and fires each timer whose time has come as it moves.</summary>
internal sealed class TimedClock : TimeProvider
{
    private readonly List<Timer> _timers = [];
    private TimeSpan _now;

    public void Advance(TimeSpan by)
    {
        var until = _now + by;

        while (_timers.Where(timer => timer.Due <= until).MinBy(timer => timer.Due) is { } due)
        {
            _now = due.Due;
            due.Fire();
        }

        _now = until;
    }

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override long GetTimestamp() => _now.Ticks;

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new Timer(this, _now + dueTime, period, () => callback(state));
        _timers.Add(timer);

        return timer;
    }

    private sealed class Timer(TimedClock clock, TimeSpan due, TimeSpan period, Action fire) : ITimer
    {
        public TimeSpan Due { get; private set; } = due;

        public void Fire()
        {
            if (period == Timeout.InfiniteTimeSpan)
            {
                Dispose();
            }
            else
            {
                Due += period;
            }

            fire();
        }

        public bool Change(TimeSpan dueTime, TimeSpan period) => throw new NotSupportedException();

        public void Dispose() => clock._timers.Remove(this);

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
