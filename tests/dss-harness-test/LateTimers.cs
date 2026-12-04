namespace DssHarness.Tests;

/// <summary>
/// A clock that moves only when told, whose timers never fire: a busy machine's timer callbacks, as late as they come.
/// What holds a time to such a clock must read the clock itself to know the time is spent; the test moves it past the
/// time where it asserts, and no time passes otherwise.
/// </summary>
internal sealed class LateTimers : ManualClock
{
    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) => new Dormant();

    private sealed class Dormant : ITimer
    {
        public bool Change(TimeSpan dueTime, TimeSpan period) => true;

        public void Dispose()
        {
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
