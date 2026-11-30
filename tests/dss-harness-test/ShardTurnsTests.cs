using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>How many shards of its legs a run lets run at once, and how they are shared out between those legs.</summary>
public sealed class ShardTurnsTests
{
    /// <summary>
    /// What a run lets run is shared out whole: an equal share to each leg elsewhere, and the rest to the legs here between
    /// them. Every leg has at least one, so where there are more legs than that each runs one at once.
    /// </summary>
    [Theory]
    [InlineData(8, 1, 0, 8, 8)]
    [InlineData(8, 2, 0, 4, 8)]
    [InlineData(8, 1, 1, 4, 4)]
    [InlineData(8, 1, 2, 2, 4)]
    [InlineData(8, 0, 3, 2, 2)]
    [InlineData(1, 1, 0, 1, 1)]
    [InlineData(1, 3, 0, 1, 3)]
    [InlineData(2, 2, 3, 1, 2)]
    public void WhatARunLetsRun_IsSharedOut_WithAtLeastOneForEachLeg(int atOnce, int here, int elsewhere, int each, int turns)
    {
        var shares = ShardShares.Of(atOnce, here, elsewhere);

        Assert.Equal((each, turns), (shares.EachElsewhere, shares.Here.Most));
        Assert.Throws<ArgumentOutOfRangeException>(() => ShardShares.Of(0, here, elsewhere));
    }

    /// <summary>
    /// No more turns are out at once than there are, each given back once however often it is disposed, and a wait that is
    /// stopped takes none.
    /// </summary>
    [Fact]
    public async Task ATurn_IsWaitedFor_AndGivenBackOnce()
    {
        var token = TestContext.Current.CancellationToken;
        var turns = new ShardTurns(1);
        var first = await turns.TakeAsync(token);
        using var stopped = CancellationTokenSource.CreateLinkedTokenSource(token);
        var never = turns.TakeAsync(stopped.Token);
        var second = turns.TakeAsync(token);

        Assert.False(never.IsCompleted);
        await stopped.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => never);
        Assert.False(second.IsCompleted);

        first.Dispose();
        first.Dispose();
        await second.WaitAsync(token);

        Assert.False(turns.TakeAsync(CancellationToken.None).IsCompleted);
        Assert.Throws<ArgumentOutOfRangeException>(() => new ShardTurns(0));
    }
}
