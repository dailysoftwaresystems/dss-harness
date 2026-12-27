using DssHarness.Core.Waiting;

namespace DssHarness.Tests;

/// <summary>The time a run was held (<see cref="HeldTime"/>), and a limit that stands still meanwhile.</summary>
public sealed class HeldTimeTests
{
    /// <summary>Two that hold at once count once, and a hold given back twice is given back once.</summary>
    [Fact]
    public void TwoHoldsAtOnce_CountOnce()
    {
        var clock = new ManualClock();
        var held = new HeldTime(clock);
        var one = held.Begin();
        clock.Advance(TimeSpan.FromSeconds(10));
        var other = held.Begin();
        clock.Advance(TimeSpan.FromSeconds(10));
        one.Dispose();
        one.Dispose();
        Assert.True(held.Now);
        clock.Advance(TimeSpan.FromSeconds(10));
        other.Dispose();
        clock.Advance(TimeSpan.FromSeconds(10));

        Assert.False(held.Now);
        Assert.Equal(TimeSpan.FromSeconds(30), held.SoFar);
    }

    /// <summary>A limit stands still while its run is held, and goes on after with what was left of it.</summary>
    [Fact]
    public async Task ALimit_StandsStillWhileItsRunIsHeld_AndGoesOnWithWhatIsLeft()
    {
        var clock = new TimerClock();
        var held = new HeldTime(clock);
        var began = clock.GetTimestamp();
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60), clock);
        using var stands = held.Holds(limit, () => TimeSpan.FromSeconds(60) - (clock.GetElapsedTime(began) - held.SoFar));

        await clock.AdvanceAsync(TimeSpan.FromSeconds(50));

        using (held.Begin())
        {
            await clock.AdvanceAsync(TimeSpan.FromHours(2));
            Assert.False(limit.IsCancellationRequested);
        }

        await clock.AdvanceAsync(TimeSpan.FromSeconds(9));
        Assert.False(limit.IsCancellationRequested);
        await clock.AdvanceAsync(TimeSpan.FromSeconds(1));
        Assert.True(limit.IsCancellationRequested);
    }
}
