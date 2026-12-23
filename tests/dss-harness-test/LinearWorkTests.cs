using DssHarness.Core;
using Xunit.Sdk;

namespace DssHarness.Tests;

/// <summary>What the rows that count their work lean on: a count that leaves the line of its size fails, wherever it leaves it (<see cref="LinearWork.HoldsAtAnySize"/>).</summary>
public sealed class LinearWorkTests
{
    /// <summary>Linear work holds, asked at 10, 1,000 and each twice and three times, then at 100,000 alone.</summary>
    [Fact]
    public void LinearWork_Holds_CountedOnceAtTheLast()
    {
        var asked = new List<int>();

        LinearWork.HoldsAtAnySize(
            size =>
            {
                asked.Add(size);
                return () => Take(7 + (3L * size));
            },
            "a line");

        Assert.Equal([10, 20, 30, 1_000, 2_000, 3_000, 100_000], asked);
    }

    /// <summary>
    /// Work that is linear up to 3,000 and grows as the square past it fails at 100,000, at its first step past the line: the
    /// ten thousand million it would take are never taken. Red where the last count is not held to the line of those before it.
    /// </summary>
    [Fact]
    public void ASquareThatBeginsPastTheLine_FailsAtItsFirstStepPastIt()
    {
        var taken = 0L;
        var thrown = Assert.Throws<TrueException>(() => LinearWork.HoldsAtAnySize(
            size => () =>
            {
                taken = 0;
                Take(size <= 3_000 ? size : (long)size * size, () => taken++);
            },
            "a late square"));

        Assert.Equal("a late square: what is measured at size 100000 takes more than the 100000 the counts at 1000, 2000 and 3000 lead to: 1000, 2000, 3000", thrown.Message);
        Assert.Equal(100_000, taken);
    }

    /// <summary>Work that takes one step fewer than the line at 100,000 fails too: the last count is held to it exactly.</summary>
    [Fact]
    public void AStepFewerThanTheLine_Fails()
    {
        var thrown = Assert.Throws<TrueException>(() => LinearWork.HoldsAtAnySize(size => () => Take(size <= 3_000 ? size : size - 1)));

        Assert.Equal("what is measured at size 100000 takes fewer than the 100000 the counts at 1000, 2000 and 3000 lead to: 1000, 2000, 3000", thrown.Message);
    }

    /// <summary>Takes <paramref name="count"/> steps, <paramref name="after"/> each.</summary>
    private static void Take(long count, Action? after = null)
    {
        for (var at = 0L; at < count; at++)
        {
            Work.Step();
            after?.Invoke();
        }
    }
}
