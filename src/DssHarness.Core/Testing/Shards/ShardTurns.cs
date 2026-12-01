namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// The turns the shards of a run's legs take on one machine: no more of them run at once than it was given. Each is taken
/// once its leg holds its heavy slot and before its machine is asked for a process slot, and given back with that slot: by
/// each shard of a leg this process runs (<see cref="ShardStarts"/>), and, for the shards of a leg in a WSL distribution,
/// as many as may run at once together. Nothing that holds a turn waits for another, nor for a heavy slot, so each one
/// taken is given back.
/// </summary>
/// <param name="most">How many shards may run at once, at least one.</param>
public sealed class ShardTurns(int most)
{
    // Never disposed: a turn given back after its run was abandoned finds it, and it holds nothing of the system's.
    private readonly SemaphoreSlim _turns = new(most > 0 ? most : throw new ArgumentOutOfRangeException(nameof(most), most, "At least one shard always may run."));

    /// <summary>How many shards may run at once.</summary>
    public int Most { get; } = most;

    /// <summary>
    /// Waits for a turn, then takes each other that is free, up to <paramref name="upTo"/> of them together: held until the
    /// answer is disposed.
    /// </summary>
    /// <param name="upTo">The most it takes, at least one.</param>
    /// <param name="waits">Told once, where none is free and it waits.</param>
    /// <param name="cancellationToken">Stops the wait, with no turn taken.</param>
    public async Task<TurnsTaken> TakeAsync(int upTo, Action? waits, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(upTo, 1);

        if (!_turns.Wait(0, cancellationToken))
        {
            waits?.Invoke();
            await _turns.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        var taken = 1;

        while (taken < upTo && _turns.Wait(0, CancellationToken.None))
        {
            taken++;
        }

        return new TurnsTaken(_turns, taken);
    }
}

/// <summary>Turns taken together, each given back once.</summary>
public sealed class TurnsTaken : IDisposable
{
    private readonly SemaphoreSlim _turns;
    private readonly Lock _giving = new();

    internal TurnsTaken(SemaphoreSlim turns, int count)
    {
        _turns = turns;
        Count = count;
    }

    /// <summary>How many are held.</summary>
    public int Count { get; private set; }

    /// <summary>Gives back all but <paramref name="count"/> of them; nothing where no more are held.</summary>
    /// <param name="count">How many are kept.</param>
    public void KeepOnly(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);

        lock (_giving)
        {
            if (Count > count)
            {
                _turns.Release(Count - count);
                Count = count;
            }
        }
    }

    /// <inheritdoc/>
    public void Dispose() => KeepOnly(0);
}

/// <summary>
/// How many shards of its legs a run lets run at once, shared out between them as they are placed: an equal share for each
/// leg on an ssh host, which it is given whole, and the rest for the legs on this machine - its WSL distributions' among
/// them - which take turns of it between them. So never more of those run at once than the rest, whatever legs run, and
/// none waits for a leg on a host, whose own wait for that host could be behind it. Each leg on a host has at least one,
/// and so have the legs here together, for with none no test would run: only where the run lets fewer run than that do
/// more.
/// </summary>
/// <param name="Each">
/// How many shards at once each leg on an ssh host is given, and the most turns a leg in a WSL distribution takes.
/// </param>
/// <param name="Here">The turns the legs on this machine take.</param>
public sealed record ShardShares(int Each, ShardTurns Here)
{
    /// <summary><paramref name="atOnce"/> shared out between <paramref name="here"/> legs on this machine and <paramref name="elsewhere"/> on ssh hosts.</summary>
    /// <param name="atOnce">How many shards the run lets run at once, at least one.</param>
    /// <param name="here">How many legs are on this machine.</param>
    /// <param name="elsewhere">How many legs are on ssh hosts.</param>
    public static ShardShares Of(int atOnce, int here, int elsewhere)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(atOnce, 1);

        var each = Math.Max(1, atOnce / Math.Max(1, here + elsewhere));

        return new ShardShares(each, new ShardTurns(Math.Max(1, atOnce - (elsewhere * each))));
    }
}
