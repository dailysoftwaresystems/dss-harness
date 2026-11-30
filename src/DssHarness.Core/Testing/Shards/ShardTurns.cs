namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// The turns the shards of a run's legs take on one machine: no more of them run at once than it was given. Each shard
/// takes its turn once its leg holds its heavy slot and before it asks its machine for a process slot
/// (<see cref="ShardedTests"/>), and gives it back with that slot: so nothing that holds a slot of either class, but the
/// leg that waits for its own shards, ever waits for a turn.
/// </summary>
/// <param name="most">How many shards may run at once, at least one.</param>
public sealed class ShardTurns(int most)
{
    // Never disposed: a turn given back after its run was abandoned finds it, and it holds nothing of the system's.
    private readonly SemaphoreSlim _turns = new(most > 0 ? most : throw new ArgumentOutOfRangeException(nameof(most), most, "At least one shard always may run."));

    /// <summary>How many shards may run at once.</summary>
    public int Most { get; } = most;

    /// <summary>Waits for a turn, held until the answer is disposed.</summary>
    /// <param name="cancellationToken">Stops the wait, with no turn taken.</param>
    public async Task<IDisposable> TakeAsync(CancellationToken cancellationToken)
    {
        await _turns.WaitAsync(cancellationToken).ConfigureAwait(false);

        return new Turn(_turns);
    }

    private sealed class Turn(SemaphoreSlim turns) : IDisposable
    {
        private SemaphoreSlim? _turns = turns;

        public void Dispose() => Interlocked.Exchange(ref _turns, null)?.Release();
    }
}

/// <summary>
/// How many shards of its legs a run lets run at once, shared out between them as they are placed: a share for each leg
/// another machine runs, which it is given whole, and the rest for the legs this machine runs, which take turns of it
/// between them. No leg's share is taken back or added to as the legs run, so none waits here for one that runs elsewhere -
/// whose own wait for its machine could be behind it. Each leg has at least one, for a leg with none would run no test:
/// where there are more legs than the run lets shards run, each runs one at once, as it does where its tests are not split.
/// </summary>
/// <param name="EachElsewhere">How many shards at once each leg another machine runs is given.</param>
/// <param name="Here">The turns the legs this machine runs take.</param>
public sealed record ShardShares(int EachElsewhere, ShardTurns Here)
{
    /// <summary><paramref name="atOnce"/> shared out between <paramref name="here"/> legs this machine runs and <paramref name="elsewhere"/> others run.</summary>
    /// <param name="atOnce">How many shards the run lets run at once, at least one.</param>
    /// <param name="here">How many legs this machine runs.</param>
    /// <param name="elsewhere">How many legs other machines run.</param>
    public static ShardShares Of(int atOnce, int here, int elsewhere)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(atOnce, 1);

        var each = Math.Max(1, atOnce / Math.Max(1, here + elsewhere));

        return new ShardShares(each, new ShardTurns(Math.Max(Math.Max(1, here), atOnce - (elsewhere * each))));
    }
}
