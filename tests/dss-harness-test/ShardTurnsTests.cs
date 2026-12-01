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

    /// <summary>Whether any of <paramref name="turns"/> is free, which none waits for.</summary>
    internal static bool AnyLeft(ShardTurns turns)
    {
        using var asking = new CancellationTokenSource();
        var asked = turns.TakeAsync(1, null, asking.Token);

        if (asked.IsCompletedSuccessfully)
        {
            asked.Result.Dispose();
            return true;
        }

        asking.Cancel();
        return false;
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
        await second.WaitAsync(token);

        Assert.False(turns.TakeAsync(1, null, CancellationToken.None).IsCompleted);
        Assert.Throws<ArgumentOutOfRangeException>(() => new ShardTurns(0));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => turns.TakeAsync(0, null, token));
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
        Assert.False(turns.TakeAsync(1, null, CancellationToken.None).IsCompleted);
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
