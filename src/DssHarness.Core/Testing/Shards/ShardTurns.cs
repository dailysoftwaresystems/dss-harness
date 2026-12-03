using DssHarness.Core.Output;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// The turns the shards of a run's legs take, wherever they run: no more of them run at once than it was given. Each is
/// taken once its leg holds its heavy slot and before a machine is asked for a process slot, and given back with that slot:
/// by each shard of a leg this process runs (<see cref="ShardStarts"/>); and for the shards of a leg that another machine's
/// process runs, together, as that process asks (<see cref="Runs.DispatchedShards"/>). Nothing that holds a turn waits for
/// another, nor for a heavy slot, so each one taken is given back.
/// </summary>
/// <param name="most">How many shards may run at once, at least one.</param>
public sealed class ShardTurns(int most)
{
    // Never disposed: a turn given back after its run was abandoned finds it, and it holds nothing of the system's.
    private readonly SemaphoreSlim _turns = new(most > 0 ? most : throw new ArgumentOutOfRangeException(nameof(most), most, "At least one shard always may run."));

    /// <summary>How many shards may run at once.</summary>
    public int Most { get; } = most;

    /// <summary>What a leg says as it waits for one that its run's other legs hold.</summary>
    public string Waits => $"waits for its turn: the run's other legs run all {ReportText.Counted(Most, "shard")} it lets run at once";

    /// <summary>
    /// Takes each turn that is free now, up to <paramref name="upTo"/> of them together, and waits for none: nothing of it
    /// is left waiting, so no turn given back later can reach it.
    /// </summary>
    /// <param name="upTo">The most it takes, at least one.</param>
    /// <returns>The turns taken, held until disposed; <see langword="null"/> where none is free.</returns>
    public TurnsTaken? TryTake(int upTo)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(upTo, 1);

        return TakesOneFree() ? new TurnsTaken(_turns, 1 + FreeOnes(upTo - 1)) : null;
    }

    /// <summary>
    /// Takes the turns that are free now, up to <paramref name="upTo"/> of them together (<see cref="TryTake"/>); where none
    /// is, waits for one, then takes each other that is free with it: held until the answer is disposed.
    /// </summary>
    /// <param name="upTo">The most it takes, at least one.</param>
    /// <param name="waits">Told once, where none is free and it waits.</param>
    /// <param name="cancellationToken">
    /// Stops the wait, with no turn taken - unless a turn reached the wait before the stop did: it is taken then, as any
    /// other, and given back once the answer is disposed. One already stopped takes none, free or not.
    /// </param>
    public async Task<TurnsTaken> TakeAsync(int upTo, Action? waits, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(upTo, 1);
        cancellationToken.ThrowIfCancellationRequested();

        if (TryTake(upTo) is { } free)
        {
            return free;
        }

        waits?.Invoke();
        await _turns.WaitAsync(cancellationToken).ConfigureAwait(false);

        return new TurnsTaken(_turns, 1 + FreeOnes(upTo - 1));
    }

    /// <summary>Takes each of up to <paramref name="most"/> turns that is free now; how many it took.</summary>
    private int FreeOnes(int most)
    {
        var taken = 0;

        while (taken < most && TakesOneFree())
        {
            taken++;
        }

        return taken;
    }

    /// <summary>
    /// Whether a turn was free now, and is taken. Asked under the semaphore's own lock, which a zero-timeout
    /// <see cref="SemaphoreSlim.WaitAsync(int, CancellationToken)"/> takes and answers at once, never leaving a waiter: a
    /// zero-timeout <see cref="SemaphoreSlim.Wait(int, CancellationToken)"/> reads the count outside it, and a give-back
    /// hands its waiters their turns before it counts the rest, so a wait it woke could find the rest not yet free.
    /// </summary>
    private bool TakesOneFree() => _turns.WaitAsync(0, CancellationToken.None).GetAwaiter().GetResult();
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
/// How many shards of its legs a run lets run at once: the turns that all of them take, and the most of those that one leg
/// takes together. A leg this process runs takes one for each shard that runs, and gives it back as that shard ends. One
/// that another machine's process runs holds what it took until the last of its shards has ended, so it takes no more than
/// an equal share of them.
/// </summary>
/// <param name="Each">The most turns a leg that another machine's process runs takes together, at least one.</param>
/// <param name="Turns">The turns of the run.</param>
public sealed record ShardShares(int Each, ShardTurns Turns)
{
    /// <summary><paramref name="atOnce"/> turns for <paramref name="legs"/> legs.</summary>
    /// <param name="atOnce">How many shards the run lets run at once, at least one.</param>
    /// <param name="legs">How many legs the run has.</param>
    public static ShardShares Of(int atOnce, int legs)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(atOnce, 1);

        return new ShardShares(Math.Max(1, atOnce / Math.Max(1, legs)), new ShardTurns(atOnce));
    }
}
