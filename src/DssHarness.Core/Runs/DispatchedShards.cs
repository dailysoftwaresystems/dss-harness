using System.Runtime.ExceptionServices;
using DssHarness.Core.Execution;
using DssHarness.Core.Hosts;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Core.Runs;

/// <summary>
/// What the process that runs one leg on another machine is answered each time it asks how many of the leg's shards may run
/// at once (<see cref="ShardsNote"/>) - or, of a leg a WSL distribution of this machine runs, for one of this machine's
/// process slots for a heavy program it is about to run (<see cref="Programs"/>) - and what is held here by which they may.
/// </summary>
/// <remarks>
/// <para>
/// An ask is answered once what lets its shards run is held, and never before. That is held until the process says that
/// none of them runs any more, or its command has finished. Where neither was heard - the connection was lost, the run was
/// stopped - it is held until the process that serves the command is known to have ended, and with it all that the command
/// started; and where its machine cannot be asked that, until the dispatch ends, when that process stops all it started.
/// </para>
/// <para>
/// An ask told again is the same one: it is taken once, and answered again as it was answered. One whose process waits for
/// its answer no more, or whose leg has ended, waits for nothing here any more, and holds nothing.
/// </para>
/// </remarks>
/// <param name="hold">
/// Waits for what lets one shard run, and takes as much of it as lets the count given run, or as there is.
/// </param>
/// <param name="agentEnded">
/// Waits until the process given, on the machine the leg runs on, has ended; <see langword="null"/> where that machine
/// cannot be asked once its connection is lost, and what is held ends with the dispatch.
/// </param>
/// <param name="cancellationToken">Stops every wait for what lets a shard run.</param>
public sealed class DispatchedShards(
    Func<int, CancellationToken, Task<ShardsHeld>> hold,
    Func<HostProcess, Task>? agentEnded,
    CancellationToken cancellationToken)
{
    private readonly Func<int, CancellationToken, Task<ShardsHeld>> _hold = hold;
    private readonly Func<HostProcess, Task>? _agentEnded = agentEnded;
    private readonly CancellationToken _cancellationToken = cancellationToken;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Ask> _asks = new(StringComparer.Ordinal);
    private ExceptionDispatchInfo? _failed;
    private bool _over;

    /// <summary>
    /// Whether the process is answered how many of the leg's shards may run at once: its tests are split. False where it asks
    /// only for its heavy programs' slots (<see cref="Programs"/>).
    /// </summary>
    public bool ForShards { get; init; } = true;

    /// <summary>
    /// Takes one of this machine's process slots for the heavy program asked for - of a leg a WSL distribution of this
    /// machine runs: a phase of its build, its tests where they are not split, a runner's step, a set-up's line, a sweep's
    /// build or run (<see cref="UnitAdmission.HeavyProgram"/>) - waited for, or free at once or none where the program does
    /// not wait (<see cref="ShardsNote.AtOnce"/>); held until the process says the program has ended, as what lets shards
    /// run is. <see langword="null"/> where the process asks for none: its leg runs on an ssh host, whose own process asks
    /// for each.
    /// </summary>
    public Func<UnitAdmission, CancellationToken, Task<ShardsHeld>>? Programs { get; init; }

    /// <summary>
    /// Takes one note of the process's (<see cref="ShardsNote.Kind"/>), and waits for nothing: what it asks is answered as
    /// soon as it can be. A note that is none of them says nothing.
    /// </summary>
    /// <param name="text">The note's text.</param>
    /// <param name="answer">Answers the process: what its ask is told from any other by, and the answer's text.</param>
    public void Told(string text, Action<string, string> answer)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(answer);

        if (ShardsNote.Read(text) is not { } note)
        {
            return;
        }

        string? answered = null;

        lock (_gate)
        {
            if (_asks.TryGetValue(note.Ask, out var ask))
            {
                if (note.Shards is null)
                {
                    ask.End();
                }

                answered = ask.Answer;
            }
            else if (note is { Shards: { } shards, Agent: { } agent } && !_over)
            {
                ask = new Ask(agent);
                _asks.Add(note.Ask, ask);

                // Never here, where the lines the process writes are read, which none of what this waits for may hold up.
                ask.Served = Task.Run(() => ServeAsync(ask, shards, note, said => answer(note.Ask, said)), CancellationToken.None);
            }
        }

        if (note.Shards is not null && answered is not null)
        {
            answer(note.Ask, answered);
        }
    }

    /// <summary>The command the process served has finished, and everything it started: none of the shards it was let run runs any more.</summary>
    public void CommandFinished()
    {
        lock (_gate)
        {
            foreach (var ask in _asks.Values)
            {
                ask.End();
            }
        }
    }

    /// <summary>
    /// Waits until everything held for the leg is given back, once its dispatch has ended, however that ended: at once where
    /// none of its shards runs, or may. No stop ends the wait for a process that may still run them.
    /// </summary>
    public async Task EndedAsync()
    {
        IReadOnlyList<Ask> asks;

        lock (_gate)
        {
            _over = true;
            asks = [.. _asks.Values];
        }

        // Nothing reaches the process any more, so what was not let run yet never is.
        foreach (var ask in asks.Where(ask => ask.Answer is null))
        {
            ask.End();
        }

        if (_agentEnded is not null && asks.FirstOrDefault(ask => ask is { Lets: true, Ended.IsCompleted: false }) is { } running)
        {
            await _agentEnded(running.Agent).ConfigureAwait(false);
        }

        foreach (var ask in asks)
        {
            ask.End();
        }

        await Task.WhenAll(asks.Select(ask => ask.Served)).ConfigureAwait(false);
    }

    /// <summary>Throws what kept an ask from being answered with what may run, where something did; the process was told, and let none run.</summary>
    public void ThrowIfFailed() => _failed?.Throw();

    /// <summary>
    /// Holds what lets <paramref name="shards"/> run, or as many of them as it can - or, for the heavy program
    /// <paramref name="note"/> names, one process slot (<see cref="Programs"/>); answers; and gives it back once
    /// <paramref name="ask"/> has ended.
    /// </summary>
    private async Task ServeAsync(Ask ask, int shards, ShardsNote note, Action<string> answer)
    {
        try
        {
            using var stopping = CancellationTokenSource.CreateLinkedTokenSource(_cancellationToken);
            var holding = note.Unit is not { } unit ? _hold(shards, stopping.Token)
                : Programs is { } programs ? programs(UnitAdmission.HeavyProgram(unit, waits: note.AtOnce != true), stopping.Token)
                : throw new InvalidOperationException($"The leg's process asked for a process slot for its program '{unit}', which this machine was never asked to hold.");

            if (await Task.WhenAny(holding, ask.Ended).ConfigureAwait(false) != holding)
            {
                await stopping.CancelAsync().ConfigureAwait(false);
            }

            using var held = await holding.ConfigureAwait(false);

            if (Answers(ask, held.Refusal is { } refusal ? new ShardsLet(Refused: refusal) : new ShardsLet(held.Count), answer))
            {
                await ask.Ended.ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ask.Ended.IsCompleted || _cancellationToken.IsCancellationRequested)
        {
            // Nobody waits for it: its process asks no more, or is being stopped with the run.
        }
        catch (Exception ex)
        {
            lock (_gate)
            {
                _failed ??= ExceptionDispatchInfo.Capture(ex);
            }

            Answers(ask, new ShardsLet(Refused: ex.Message), answer);
        }
    }

    /// <summary>
    /// Answers <paramref name="ask"/> with <paramref name="let"/>, and says whether that lets any shard run: never one that
    /// has ended, or whose answer could reach nobody.
    /// </summary>
    private bool Answers(Ask ask, ShardsLet let, Action<string> answer)
    {
        lock (_gate)
        {
            if (_over || ask.Answer is not null || ask.Ended.IsCompleted)
            {
                return false;
            }

            ask.Answer = let.Write();
            ask.Lets = let.Shards is not null;
        }

        answer(ask.Answer);
        return ask.Lets;
    }

    /// <summary>One ask, of the process that serves the leg's command.</summary>
    private sealed class Ask(HostProcess agent)
    {
        private readonly TaskCompletionSource _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public HostProcess Agent { get; } = agent;

        /// <summary>Completes once nothing it was let run runs any more, or may.</summary>
        public Task Ended => _ended.Task;

        /// <summary>What it was answered; <see langword="null"/> until it is.</summary>
        public string? Answer { get; set; }

        /// <summary>Whether its answer lets any shard run.</summary>
        public bool Lets { get; set; }

        /// <summary>Completes once everything held for it is given back.</summary>
        public Task Served { get; set; } = Task.CompletedTask;

        public void End() => _ended.TrySetResult();
    }
}

/// <summary>
/// What lets a dispatched leg's shards run, held on the machine that dispatched it until disposed: turns of the run's, and
/// slots of that machine's process class where the leg runs on it too.
/// </summary>
/// <param name="asked">How many of them were to run, at least one.</param>
public sealed class ShardsHeld(int asked) : IDisposable
{
    private readonly int _asked = asked;
    private readonly List<Admission> _slots = [];

    /// <summary>The turns, where the run says how many shards may run at once.</summary>
    public TurnsTaken? Turns { get; set; }

    /// <summary>How many of them may run at once: one for each slot, or where none is asked for, for each turn.</summary>
    public int Count => _slots.Count > 0 ? _slots.Count : Turns?.Count ?? _asked;

    /// <summary>Why not even one slot was taken; <see langword="null"/> where one was, or none was asked for.</summary>
    public string? Refusal { get; private set; }

    /// <summary>Keeps <paramref name="slot"/> where it was taken; whether another may be asked for.</summary>
    /// <param name="slot">What asking for one came to; <see langword="null"/> where none is asked for.</param>
    public bool Took(Admission? slot)
    {
        if (slot is { Refusal: null })
        {
            _slots.Add(slot);
            return true;
        }

        Refusal = _slots.Count == 0 ? slot?.Refusal : null;
        return false;
    }

    /// <summary>
    /// Gives back each turn no slot is held for. Where none was asked for, its turns alone are what lets its shards run.
    /// </summary>
    public void GiveBackSpareTurns()
    {
        if (_slots.Count > 0)
        {
            Turns?.KeepOnly(_slots.Count);
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        foreach (var slot in _slots)
        {
            slot.Dispose();
        }

        _slots.Clear();
        Turns?.Dispose();
    }
}
