namespace DssHarness.Tests;

/// <summary>The one way a test runs work on a thread of its own (<see cref="TestThread"/>).</summary>
public sealed class TestThreadTests
{
    /// <summary>
    /// What a test's work throws on a thread of its own is thrown again, as it was thrown, on the thread that waits for it -
    /// waited for at once, waited for later, or waited for with a bound - and once: left on its own thread, it ended the whole
    /// test process, and every row it was running failed with the one whose work threw.
    /// </summary>
    [Fact]
    public void WhatAThreadsWorkThrows_IsThrownOnTheThreadThatJoinsIt_Once()
    {
        var run = Assert.Throws<InvalidOperationException>(() => TestThread.Run<int>(() => throw new InvalidOperationException("the run's work failed"), 256 * 1024));
        var joined = TestThread.Start(() => throw new InvalidOperationException("the joined work failed"));
        var waited = TestThread.Start(() => throw new InvalidOperationException("the waited work failed"));

        Assert.Equal("the run's work failed", run.Message);
        Assert.Equal("the joined work failed", Assert.Throws<InvalidOperationException>(() => joined.Join()).Message);
        Assert.Equal("the waited work failed", Assert.Throws<InvalidOperationException>(() => waited.Join(Timeout.InfiniteTimeSpan)).Message);

        // Thrown once: a second wait sees the thread ended, and nothing more.
        joined.Join();
        Assert.True(waited.Join(Timeout.InfiniteTimeSpan));
        Assert.Equal(7, TestThread.Run(() => 7));
    }
}
