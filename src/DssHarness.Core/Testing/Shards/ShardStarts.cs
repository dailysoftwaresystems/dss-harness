using DssHarness.Core.Execution;
using DssHarness.Core.Platform;
using DssHarness.Core.Runs;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// Lets one leg's shards start on its machine. Each first waits until the memory in use is below the machine's limit, where
/// it would run beside another of its leg's (<see cref="UnitMemory"/>); then takes its turn within the run
/// (<see cref="ShardTurns"/>); then a slot of the machine's process class (<see cref="DispatchClassName.Process"/>). It
/// holds the two until its processes have ended, and asks for nothing more while it does.
/// </summary>
/// <remarks>
/// <para>
/// A shard holds neither while it waits for the memory: where the memory rose as it waited for them, it gives both back
/// before it waits again. So nothing that another shard or another command waits for is ever held by what waits for the
/// memory, which any of those may be filling.
/// </para>
/// <para>
/// And the leg itself always gets on. While any of its shards is to run, one of them is past the memory - the first to ask,
/// and once every one past it has ended, the next - and waits for a turn and a slot alone, which are given back as what
/// holds them ends. That one starts whatever the memory, where none of its leg's runs beside it.
/// </para>
/// </remarks>
/// <param name="turns">
/// The turns the run's shards take, or those the machine that dispatched the leg let run (<see cref="ShardGrant"/>);
/// <see langword="null"/> where any number may run at once.
/// </param>
/// <param name="admit">Asks the machine to take one shard (<see cref="LegWork.AdmitUnit"/>).</param>
/// <param name="memory">How the machine's memory holds back a shard beside another; <see langword="null"/> where it holds none back.</param>
/// <param name="progress">Says what the leg is doing now.</param>
internal sealed class ShardStarts(
    ShardTurns? turns,
    Func<UnitAdmission, CancellationToken, Task<Admission?>> admit,
    UnitMemory? memory,
    Action<string> progress)
{
    private readonly ShardTurns? _turns = turns;
    private readonly Func<UnitAdmission, CancellationToken, Task<Admission?>> _admit = admit;

    // One turn lets no shard run beside another, so nothing is held back by the memory.
    private readonly UnitMemory? _memory = turns?.Most == 1 ? null : memory;
    private readonly Action<string> _progress = progress;
    private readonly Lock _counting = new();

    // The leg's shards past the memory - each waiting for its turn or its slot, or running - and those of them that run.
    private int _past;
    private int _running;

    // Ends once none is past it, and is made anew as the next one is.
    private TaskCompletionSource _none = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Waits until <paramref name="shard"/> may start, or until its machine does not take it.</summary>
    /// <param name="shard">The shard, as the machine's queue names it after its leg.</param>
    /// <param name="cancellationToken">
    /// Stops the wait, with nothing held - unless its turn reached it before the stop did (<see cref="ShardTurns.TakeAsync"/>)
    /// and the machine took it then: it starts, as any other, holding both until it is disposed.
    /// </param>
    public async Task<ShardStart> StartAsync(string shard, CancellationToken cancellationToken)
    {
        MemoryReading? risen = null;

        while (true)
        {
            if (_memory is null)
            {
                _ = GoesOn(below: true);
            }
            else
            {
                await _memory.WaitAsync(shard, risen, GoesOn, cancellationToken).ConfigureAwait(false);
            }

            TurnsTaken? turn = null;
            Admission? slot = null;
            var started = false;

            try
            {
                turn = _turns is null ? null : await _turns.TakeAsync(1, SaysItWaits, cancellationToken).ConfigureAwait(false);
                slot = await _admit(new UnitAdmission(shard) { Class = DispatchClassName.Process }, cancellationToken).ConfigureAwait(false);

                if (slot is { Refusal: { } refusal })
                {
                    return new ShardStart(refusal, null, null);
                }

                if (Runs(out risen))
                {
                    started = true;
                    return new ShardStart(null, slot?.Fact.Record, () => Ended(turn, slot));
                }
            }
            finally
            {
                if (!started)
                {
                    slot?.GiveBackUnused();
                    turn?.Dispose();
                    Left(running: false);
                }
            }
        }
    }

    /// <summary>Says that the leg waits for a turn, where the one that does is all there is of it to wait for.</summary>
    private void SaysItWaits()
    {
        lock (_counting)
        {
            if (_past > 1)
            {
                return;
            }
        }

        _progress(_turns!.Waits);
    }

    /// <summary>
    /// Counts a shard among those past the memory, and answers <see langword="null"/>, where the memory was just read
    /// <paramref name="below"/> its limit or none is past it; and else answers what ends once none is.
    /// </summary>
    private Task? GoesOn(bool below)
    {
        lock (_counting)
        {
            if (!below && _past > 0)
            {
                return _none.Task;
            }

            if (_past++ == 0)
            {
                _none = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            }

            return null;
        }
    }

    /// <summary>
    /// Counts a shard that holds its turn and its slot as running, but where another of its leg's runs and the memory is
    /// high: <paramref name="risen"/> is that reading.
    /// </summary>
    private bool Runs(out MemoryReading? risen)
    {
        lock (_counting)
        {
            risen = _running > 0 ? _memory?.High() : null;

            if (risen is not null)
            {
                return false;
            }

            _running++;
            return true;
        }
    }

    private void Ended(TurnsTaken? turn, Admission? slot)
    {
        slot?.Dispose();
        turn?.Dispose();
        Left(running: true);
    }

    /// <summary>Counts a shard as past the memory no longer, nor as running where it ran.</summary>
    private void Left(bool running)
    {
        lock (_counting)
        {
            _running -= running ? 1 : 0;

            if (--_past == 0)
            {
                _none.SetResult();
            }
        }
    }
}

/// <summary>One shard let start, until it is disposed, or why its machine did not take it.</summary>
internal sealed class ShardStart : IDisposable
{
    private Action? _ended;

    /// <summary>A shard that was let start, or was not.</summary>
    /// <param name="refusal">See <see cref="Refusal"/>.</param>
    /// <param name="record">See <see cref="Record"/>.</param>
    /// <param name="ended">Gives back what it holds.</param>
    public ShardStart(string? refusal, string? record, Action? ended)
    {
        Refusal = refusal;
        Record = record;
        _ended = ended;
    }

    /// <summary>Why its machine did not take it, holding nothing; <see langword="null"/> where it may start.</summary>
    public string? Refusal { get; }

    /// <summary>The record its process slot is in (<see cref="LegAdmission.ProcessSlotVariable"/>); <see langword="null"/> where it holds none.</summary>
    public string? Record { get; }

    /// <summary>Gives back its slot, then its turn, once its processes have ended. Calling it twice is not an error; the second call does nothing.</summary>
    public void Dispose() => Interlocked.Exchange(ref _ended, null)?.Invoke();
}
