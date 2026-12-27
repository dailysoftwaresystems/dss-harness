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
    // Counted here and by no semaphore of the runtime's, which hands a wait its one turn before it says what else is free: what is free and who waits are one under this lock.
    private readonly Lock _turning = new();
    private readonly LinkedList<Waiting> _waiting = new();
    private int _free = most > 0 ? most : throw new ArgumentOutOfRangeException(nameof(most), most, "At least one shard always may run.");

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

        lock (_turning)
        {
            var taken = Math.Min(upTo, _free);

            _free -= taken;

            return taken > 0 ? new TurnsTaken(this, taken) : null;
        }
    }

    /// <summary>
    /// Takes the turns that are free now, up to <paramref name="upTo"/> of them together (<see cref="TryTake"/>); where none
    /// is, waits for one, which those that wait are given in the order they came, and has with it each other that is free once
    /// each of them has one: held until the answer is disposed.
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

        var waiting = new Waiting(upTo);
        TurnsTaken? taken;

        // One may have come back since the look.
        lock (_turning)
        {
            taken = TryTake(upTo);

            if (taken is null)
            {
                _waiting.AddLast(waiting.Place);
            }
        }

        if (taken is not null)
        {
            return taken;
        }

        await using (cancellationToken.Register(() => Stop(waiting, cancellationToken)).ConfigureAwait(false))
        {
            return await waiting.Taken.Task.ConfigureAwait(false);
        }
    }

    /// <summary>Gives <paramref name="count"/> turns back: one to each that waits, in order, while there are any; then what is left to those served, in order, up to what each asked.</summary>
    internal void GiveBack(int count)
    {
        var served = new List<Waiting>();

        lock (_turning)
        {
            _free += count;

            while (_free > 0 && _waiting.First is { } first)
            {
                Work.Step();
                _waiting.RemoveFirst();
                _free--;
                served.Add(first.Value);
            }

            foreach (var waiting in served)
            {
                var more = Math.Min(waiting.UpTo - 1, _free);

                _free -= more;
                waiting.Given = 1 + more;
            }
        }

        foreach (var waiting in served)
        {
            waiting.Taken.SetResult(new TurnsTaken(this, waiting.Given));
        }
    }

    /// <summary>Ends a wait with no turn, unless one has reached it.</summary>
    private void Stop(Waiting waiting, CancellationToken cancellationToken)
    {
        lock (_turning)
        {
            if (waiting.Place.List is null)
            {
                return;
            }

            _waiting.Remove(waiting.Place);
        }

        waiting.Taken.SetCanceled(cancellationToken);
    }

    /// <summary>One that waits for a turn.</summary>
    private sealed class Waiting
    {
        public Waiting(int upTo)
        {
            UpTo = upTo;
            Place = new(this);
        }

        /// <summary>The most it takes.</summary>
        public int UpTo { get; }

        /// <summary>Where it stands among those that wait; in no list once it is served or stopped.</summary>
        public LinkedListNode<Waiting> Place { get; }

        /// <summary>How many it was given.</summary>
        public int Given { get; set; }

        /// <summary>What it is answered: what goes on from it runs by itself, never in the give-back.</summary>
        public TaskCompletionSource<TurnsTaken> Taken { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}

/// <summary>Turns taken together, each given back once.</summary>
public sealed class TurnsTaken : IDisposable
{
    private readonly ShardTurns _turns;
    private readonly Lock _giving = new();

    internal TurnsTaken(ShardTurns turns, int count)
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
                _turns.GiveBack(Count - count);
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
