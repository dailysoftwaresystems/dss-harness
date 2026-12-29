using DssHarness.Core.Waiting;

namespace DssHarness.Tests;

/// <summary>
/// A clock that moves only when told, whose every wait passes at once and moves it on by what was waited: so a test of
/// something that waits for the clock to pass a time takes none of its own, and the clock is past that time when the
/// wait ends, as a real one would be. A pause beside a work that runs is no such wait: the work's end ends it, however long
/// the work takes, so it passes no time and is none of <see cref="Waits"/> - else a real work is told of without end.
/// </summary>
/// <remarks>
/// Moved under a lock, since workers of a sweep wait on it together, and each wait's end is posted to the thread pool
/// rather than run where the wait began, as a timer's is.
/// </remarks>
internal sealed class JumpingClock : ManualClock, IBesideWork
{
    private readonly Lock _gate = new();
    private readonly List<TimeSpan> _waits = [];

    /// <summary>A clock started at the fixed time a <see cref="ManualClock"/> starts at.</summary>
    public JumpingClock()
    {
    }

    /// <summary>A clock started at <paramref name="start"/>.</summary>
    /// <param name="start">The time it starts at.</param>
    public JumpingClock(DateTimeOffset start)
        : base(start)
    {
    }

    /// <summary>The waits that pass at once, by their length, where only some do: every other runs on the system's own timer. Every one, where null.</summary>
    public IReadOnlyCollection<TimeSpan>? Only { get; init; }

    /// <summary>
    /// Whether a pause beside a work passes at once too, as every wait does: for a row whose work ends by what is told of it - its answer comes with
    /// the second telling, say. Such a work is the row's own, never a real one, which would be told of without end.
    /// </summary>
    public bool PassesBesideWork { get; init; }

    /// <summary>Every wait it passed, in order.</summary>
    public IReadOnlyList<TimeSpan> Waits
    {
        get
        {
            lock (_gate)
            {
                return [.. _waits];
            }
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

    public override void Advance(TimeSpan by)
    {
        lock (_gate)
        {
            base.Advance(by);
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Not <see cref="PassesBesideWork"/>, and the work still runs once <see cref="TestBound.Hang"/> of real time is over: the pause passes then, and the row's output says so. A work that waits to be told
    /// of goes on by that, late, where it would hold the test process without a word.
    /// </remarks>
    public async Task UntilAsync(TimeSpan pause, CancellationToken cancellationToken)
    {
        if (!PassesBesideWork)
        {
            await Task.Delay(TestBound.Hang.Span, cancellationToken).ConfigureAwait(false);
            TestContext.Current.TestOutputHelper?.WriteLine($"a work still runs after {TestBound.Hang.Span} beside a clock that passes no pause beside one: this pause of {pause} passes now. A row whose work ends by what is told of it sets {nameof(PassesBesideWork)}.");
        }

        await Task.Delay(pause, this, cancellationToken).ConfigureAwait(false);
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        ArgumentNullException.ThrowIfNull(callback);

        if (Only is not null && !Only.Contains(dueTime))
        {
            return base.CreateTimer(callback, state, dueTime, period);
        }

        if (dueTime != Timeout.InfiniteTimeSpan)
        {
            lock (_gate)
            {
                _waits.Add(dueTime);
                base.Advance(dueTime);
            }

            ThreadPool.QueueUserWorkItem(_ => callback(state));
        }

        return new Passed();
    }

    /// <summary>A timer whose one wait has passed already, which nothing can change.</summary>
    private sealed class Passed : ITimer
    {
        public bool Change(TimeSpan dueTime, TimeSpan period) => false;

        public void Dispose()
        {
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
