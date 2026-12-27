using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>How many shards of its legs a run lets run at once, and how they are shared out between those legs.</summary>
public sealed class ShardTurnsTests
{
    /// <summary>
    /// A run has as many turns as it lets shards run, however many legs take them. A leg that takes its turns together takes
    /// no more than an equal share of them, and always one, which it waits for where the others hold them all.
    /// </summary>
    [Theory]
    [InlineData(8, 1, 8)]
    [InlineData(8, 2, 4)]
    [InlineData(8, 3, 2)]
    [InlineData(2, 5, 1)]
    [InlineData(1, 1, 1)]
    [InlineData(1, 3, 1)]
    public void ARunHasAsManyTurnsAsItLetsShardsRun_AndOneLegTakesAnEqualShareTogetherAtMost(int atOnce, int legs, int each)
    {
        var shares = ShardShares.Of(atOnce, legs);

        Assert.Equal((each, atOnce), (shares.Each, shares.Turns.Most));
        Assert.Throws<ArgumentOutOfRangeException>(() => ShardShares.Of(0, legs));
    }

    /// <summary>Whether any of <paramref name="turns"/> is free: it waits for none, and leaves nothing waiting.</summary>
    internal static bool AnyLeft(ShardTurns turns)
    {
        using var free = turns.TryTake(1);

        return free is not null;
    }

    /// <summary>
    /// No more turns are out at once than there are, each given back once however often it is disposed. A wait stopped
    /// before a turn reaches it takes none, and one asked once it was stopped takes none, though one is free.
    /// </summary>
    [Fact]
    public async Task ATurn_IsWaitedFor_AndGivenBackOnce()
    {
        var token = TestContext.Current.CancellationToken;
        var turns = new ShardTurns(1);
        var first = await turns.TakeAsync(1, null, token);
        using var stopped = CancellationTokenSource.CreateLinkedTokenSource(token);
        var never = turns.TakeAsync(1, null, stopped.Token);
        var second = turns.TakeAsync(1, null, token);

        Assert.False(never.IsCompleted);
        await stopped.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => never);
        Assert.False(second.IsCompleted);

        first.Dispose();
        first.Dispose();
        var taken = await second.WaitAsync(token);

        Assert.Null(turns.TryTake(1));

        taken.Dispose();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => turns.TakeAsync(1, null, stopped.Token));

        using var free = turns.TryTake(1);

        Assert.Equal(1, free?.Count);
        Assert.Throws<ArgumentOutOfRangeException>(() => new ShardTurns(0));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => turns.TakeAsync(0, null, token));
        Assert.Throws<ArgumentOutOfRangeException>(() => turns.TryTake(0));
    }

    /// <summary>
    /// A turn that reached a wait before its stop did is the wait's, held until it is disposed as any other: a stop heard
    /// too late gives nothing back. So a look for a free one never waits, and leaves nothing waiting that a turn given back
    /// could reach.
    /// </summary>
    [Fact]
    public async Task ATurnThatReachedAWaitBeforeItsStop_IsTaken_AndALookForOneNeverWaits()
    {
        var token = TestContext.Current.CancellationToken;
        var turns = new ShardTurns(2);
        var both = await turns.TakeAsync(2, null, token);
        using var stopping = new CancellationTokenSource();
        var waits = turns.TakeAsync(1, null, stopping.Token);

        // The look leaves nothing waiting: the wait above stays the only one a turn given back can reach.
        Assert.False(AnyLeft(turns));

        // Given back as the stop begins, before the wait hears of it: a token runs its callbacks newest first, once it is
        // stopped, and the wait's own was registered as the wait began. So both come back to a wait still waiting, already
        // stopped: it is handed one, and the other stays free.
        using var giving = stopping.Token.Register(both.Dispose);
        await stopping.CancelAsync();

        using var reached = await waits.WaitAsync(token);
        using var free = turns.TryTake(2);

        Assert.Equal((1, (int?)1), (reached.Count, free?.Count));
    }

    /// <summary>
    /// Turns given back together reach a wait for several whole: the one it waited for, and with it each other given back,
    /// which the wait finds free however soon it wakes.
    /// </summary>
    [Fact]
    public async Task TurnsGivenBackTogether_ReachAWaitForSeveral_Whole()
    {
        var token = TestContext.Current.CancellationToken;
        var turns = new ShardTurns(3);
        var all = await turns.TakeAsync(3, null, token);
        var waiting = turns.TakeAsync(3, null, token);

        Assert.False(waiting.IsCompleted);

        all.Dispose();
        using var taken = await waiting.WaitAsync(token);

        Assert.Equal(3, taken.Count);
        Assert.Null(turns.TryTake(1));
    }

    /// <summary>
    /// What a give-back hands a wait is the wait's as the give-back ends, before the wait goes on: no look between the two takes any of it. Those that wait are served in the order they came, one each before any has
    /// more, and one that was stopped is passed over.
    /// </summary>
    [Fact]
    public async Task TurnsGivenBack_AreTheWaitsAtOnce_InTheOrderTheyCame_OneEachFirst()
    {
        var token = TestContext.Current.CancellationToken;
        var turns = new ShardTurns(4);
        var all = await turns.TakeAsync(4, null, token);
        using var stopping = new CancellationTokenSource();
        var first = turns.TakeAsync(2, null, token);
        var stopped = turns.TakeAsync(4, null, stopping.Token);
        var second = turns.TakeAsync(4, null, token);
        var third = turns.TakeAsync(4, null, token);

        await stopping.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => stopped);

        all.KeepOnly(3);
        Assert.Null(turns.TryTake(1));
        Assert.Equal(1, (await first).Count);

        all.Dispose();
        Assert.Null(turns.TryTake(1));

        // Three came back to two that wait: one each, and the third to the one that came first.
        Assert.Equal((2, 1), ((await second).Count, (await third).Count));

        (await first).Dispose();
        (await second).Dispose();
        (await third).Dispose();

        using var free = turns.TryTake(9);

        Assert.Equal(4, free?.Count);
    }

    /// <summary>However many wait, serving them is a step for each.</summary>
    [Fact]
    public async Task ServingThoseThatWait_IsAStepForEach()
    {
        var token = TestContext.Current.CancellationToken;
        var turns = new ShardTurns(2_000);
        var held = await turns.TakeAsync(2_000, null, token);
        var waits = Enumerable.Range(0, 2_000).Select(_ => turns.TakeAsync(2_000, null, token)).ToList();

        Assert.Equal(waits.Count, Core.Work.Counted(held.Dispose));
        Assert.All(await Task.WhenAll(waits), taken => Assert.Equal(1, taken.Count));
    }

    /// <summary>
    /// Asked for several, it waits for one alone and takes the others that are free then: what holds some and waits for the
    /// rest could wait for what holds those.
    /// </summary>
    [Fact]
    public async Task OfSeveral_OneIsWaitedFor_AndTheFreeOnesAreTakenWithIt()
    {
        var token = TestContext.Current.CancellationToken;
        var turns = new ShardTurns(3);

        var two = await turns.TakeAsync(2, null, token);
        var last = await turns.TakeAsync(4, null, token);

        Assert.Equal((2, 1), (two.Count, last.Count));

        var waiting = turns.TakeAsync(4, null, token);

        Assert.False(waiting.IsCompleted);

        last.Dispose();
        using var taken = await waiting.WaitAsync(token);

        Assert.Equal((2, 1), (two.Count, taken.Count));
    }

    /// <summary>Those it keeps stay taken, and each it does not is free for another at once.</summary>
    [Fact]
    public async Task TurnsNotKept_AreGivenBack_OnceEach()
    {
        var token = TestContext.Current.CancellationToken;
        var turns = new ShardTurns(4);
        var four = await turns.TakeAsync(4, null, token);

        four.KeepOnly(1);
        four.KeepOnly(3);

        Assert.Equal(1, four.Count);

        var three = await turns.TakeAsync(4, null, token);

        Assert.Equal(3, three.Count);
        Assert.Null(turns.TryTake(1));
        Assert.Throws<ArgumentOutOfRangeException>(() => four.KeepOnly(-1));
    }

    /// <summary>A wait is told once, as it begins, and a turn that is free is taken without a word.</summary>
    [Fact]
    public async Task AWaitForATurn_IsTold_AndNoTurnThatIsFreeIs()
    {
        var token = TestContext.Current.CancellationToken;
        var turns = new ShardTurns(1);
        var told = 0;

        var first = await turns.TakeAsync(1, () => told++, token);

        Assert.Equal(0, told);

        var second = turns.TakeAsync(1, () => told++, token);

        Assert.Equal(1, told);

        first.Dispose();
        using var taken = await second.WaitAsync(token);

        Assert.Equal(1, told);
    }
}
