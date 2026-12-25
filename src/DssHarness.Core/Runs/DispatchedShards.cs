using System.Runtime.ExceptionServices;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Shards;
using DssHarness.Core.Waiting;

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
/// <para>
/// A place the walk could not see past, met holding what an ask asked for - this machine's slot records leading past one -
/// is answered as that place (<see cref="ShardsLet.Untold"/>), which the process raises as its own ask would meet it: never
/// a refusal, nor kept to be thrown here once the leg has ended, in the place of the line the process comes to.
/// </para>
/// <para>
/// What an ask met - a stop, a place, a refusal, a failure - and what giving back what was held for it then met are said
/// together, neither hiding the other, and each is answered and kept by what it is.
/// </para>
/// </remarks>
/// <param name="hold">
/// Waits for what lets one shard run, and takes as much of it as lets the count given run, or as there is.
/// </param>
/// <param name="agentEnded">
/// Waits until the process given, on the machine the leg runs on, has ended, telling each line of the wait through what it is
/// given with it, which raises nothing: one that cannot be told is kept (<see cref="Beside"/>) and the wait goes on.
/// <see langword="null"/> where that machine cannot be asked once its connection is lost, and what is held ends with the
/// dispatch.
/// </param>
/// <param name="cancellationToken">Stops every wait for what lets a shard run.</param>
public sealed class DispatchedShards(
    Func<int, CancellationToken, Task<ShardsHeld>> hold,
    Func<HostProcess, Action<Action>, Task>? agentEnded,
    CancellationToken cancellationToken)
{
    private readonly Func<int, CancellationToken, Task<ShardsHeld>> _hold = hold;
    private readonly Func<HostProcess, Action<Action>, Task>? _agentEnded = agentEnded;
    private readonly CancellationToken _cancellationToken = cancellationToken;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Ask> _asks = new(StringComparer.Ordinal);
    private readonly List<Exception> _failed = [];
    private readonly List<Exception> _unheard = [];
    private bool _over;

    /// <summary>
    /// Whether the process is answered how many of the leg's shards may run at once: its tests are split. False where it asks
    /// only for its heavy programs' slots (<see cref="Programs"/>).
    /// </summary>
    public bool ForShards { get; init; } = true;

    /// <summary>
    /// Takes one of this machine's process slots for the heavy program asked for - of a leg a WSL distribution of this
    /// machine runs: a phase of its build, its tests where they are not split, a runner's step, a set-up's command, a sweep's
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
    /// none of its shards runs, or may. No stop ends the wait for a process that may still run them, nor does a line of it
    /// that cannot be told. Raises nothing: every ask is ended and everything held for each given back whatever the wait, or
    /// the giving back, comes to - kept, and answered with what the asks met (<see cref="Beside"/>,
    /// <see cref="ThrowIfFailed"/>, <see cref="Unheard"/>).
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
            // Each wait deep below it - for a command there to be answered - is told through the same keeper as its own lines.
            var told = Waits.Told;
            using var telling = Waits.TellingTo(each => Saying(() => told(each)));

            await KeptAsync(() => _agentEnded(running.Agent, Saying)).ConfigureAwait(false);
        }

        foreach (var ask in asks)
        {
            ask.End();
        }

        foreach (var ask in asks)
        {
            await KeptAsync(() => ask.Served).ConfigureAwait(false);
        }
    }

    /// <summary>Says a line by <paramref name="say"/>, keeping what that raises (<see cref="Keep"/>).</summary>
    private void Saying(Action say)
    {
        try
        {
            say();
        }
        catch (Exception ex)
        {
            Keep(ex);
        }
    }

    /// <summary>Awaits <paramref name="work"/> to its end, keeping what that raises (<see cref="Keep"/>).</summary>
    private async Task KeptAsync(Func<Task> work)
    {
        try
        {
            await work().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Keep(ex);
        }
    }

    /// <summary>
    /// Keeps <paramref name="met"/> after whatever was met before it, none dropped for another: a place the walk could not see
    /// past among those no process was answered (<see cref="Unheard"/>), any other among the failures (<see cref="Beside"/>) -
    /// and of several raised together (<see cref="KnownCauses.EachKept"/>) the places among the one and the rest among the
    /// other, so places alone never end the leg as a failure does, nor does one take a failure raised beside it from what
    /// ends it. Each is kept as it came, in the order met, and what they come to is made once, when it is read, by the one
    /// maker of several raised together (<see cref="KnownCauses.Together"/>): work linear in how many were met, never each
    /// raised beside those before it with all of them read again.
    /// </summary>
    private void Keep(Exception met)
    {
        var unheard = new List<Exception>();
        var failed = new List<Exception>();

        foreach (var each in KnownCauses.EachKept(met))
        {
            (KnownCauses.PlaceAmong(each) is not null ? unheard : failed).Add(each);
        }

        lock (_gate)
        {
            _unheard.AddRange(unheard);
            _failed.AddRange(failed);
        }
    }

    /// <summary>
    /// Throws what the asks met beside no other end, once the leg came to a line (<see cref="Beside"/>): every failure, where
    /// there was one - what kept an ask from being answered with what may run, the process told and let none run, or a line
    /// of the wait for that process that could not be told - in the order met, and every place after them. A place the walk
    /// could not see past is never thrown here alone: the process was answered it, and raises it
    /// (<see cref="ShardsLet.Untold"/>), or it is <see cref="Unheard"/>, which the leg's line is kept beside. All are raised
    /// together, made once by the one maker of several raised together (<see cref="KnownCauses.Together"/>), which raises
    /// one failure as it came where it is all there is. A failure first, the leg's executor reads the end it began as
    /// (<see cref="KnownCauses.RefusalBegun"/>), never the type they were raised together as: the failure's line is recorded,
    /// and every place then refuses the run after it (<see cref="Execution.LegEntry.WithRefusalMet"/>).
    /// </summary>
    public void ThrowIfFailed()
    {
        var (failed, unheard) = Met;

        if (failed is [_, ..])
        {
            ExceptionDispatchInfo.Throw(KnownCauses.Together([.. failed, .. unheard]));
        }
    }

    /// <summary>
    /// <paramref name="ending"/> - what ended the leg's run there, raised: a lost connection, a stop - with what the asks met
    /// kept beside it (<see cref="KnownCauses.Together"/>), every failure first (<see cref="ThrowIfFailed"/>), then every
    /// place this machine met for an ask whose answer reached nobody (<see cref="Unheard"/>), each in the order met: the end's own words, each said
    /// after them, in the code they mean together (<see cref="KnownCauses.MeaningAmong"/> - a stop's kept, a place among them
    /// refused), none hiding another - as the leg's set-ups keep what letting them go met beside what was ending
    /// the leg. <see langword="null"/> where neither was met, the end raised as it came. The one answer of what the asks met beside an end, so it is read on every way out of the leg's dispatch that
    /// raises; the line it comes to otherwise is answered by <see cref="ThrowIfFailed"/>, and kept beside the place
    /// (<see cref="LegEntry.WithRefusalMet"/>).
    /// </summary>
    /// <param name="ending">What ended the leg's run there.</param>
    public Exception? Beside(Exception ending)
    {
        ArgumentNullException.ThrowIfNull(ending);

        var (failed, unheard) = Met;

        // Gathered first and raised together once (KnownCauses.Together), never one beside the other beside the end.
        return failed.Count + unheard.Count == 0 ? null : KnownCauses.Together([ending, .. failed, .. unheard]);
    }

    /// <summary>
    /// What the asks met, as each was kept by then: every failure, and every place whose answer reached nobody
    /// (<see cref="Unheard"/>), each in the order met.
    /// </summary>
    private (IReadOnlyList<Exception> Failed, IReadOnlyList<Exception> Unheard) Met
    {
        get
        {
            lock (_gate)
            {
                return ([.. _failed], [.. _unheard]);
            }
        }
    }

    /// <summary>
    /// Every place the walk could not see past met holding what an ask asked for - this machine's slot records leading past
    /// one - whose answer reached nobody: its process asked no more, or the dispatch had ended, as it has where one was met
    /// giving back what was held, or telling a line of the wait for that process - raised together in the order met, made
    /// once (<see cref="KnownCauses.Together"/>), one by itself as it came. The leg's line is kept beside it
    /// (<see cref="LegEntry.WithRefusalMet"/>), and it beside whatever else ended the leg (<see cref="Beside"/>), never lost
    /// to either; <see langword="null"/> where none was met so. A place answered is the process's own, which it raises as its
    /// own ask would meet it, its leg's line ending the run refused naming it.
    /// </summary>
    public Exception? Unheard => Met.Unheard is [_, ..] unheard ? KnownCauses.Together(unheard) : null;

    /// <summary>
    /// Holds what lets <paramref name="shards"/> run, or as many of them as it can - or, for the heavy program
    /// <paramref name="note"/> names, one process slot (<see cref="Programs"/>); answers; and gives it back once
    /// <paramref name="ask"/> has ended, whatever ended it. What was met by then and what giving it back meets are taken
    /// together (<see cref="Meets"/>).
    /// </summary>
    private async Task ServeAsync(Ask ask, int shards, ShardsNote note, Action<string> answer)
    {
        ShardsHeld? held = null;
        Exception? met = null;

        try
        {
            using var stopping = CancellationTokenSource.CreateLinkedTokenSource(_cancellationToken);
            var holding = note.Unit is not { } unit ? _hold(shards, stopping.Token)
                : Programs is { } programs ? programs(UnitAdmission.HeavyProgram(unit, waits: note.AtOnce != true, why: note.Why), stopping.Token)
                : throw new InvalidOperationException($"The leg's process asked for a process slot for its program '{unit}', which this machine was never asked to hold.");

            if (await Task.WhenAny(holding, ask.Ended).ConfigureAwait(false) != holding)
            {
                await stopping.CancelAsync().ConfigureAwait(false);
            }

            held = await holding.ConfigureAwait(false);

            if (Answers(ask, held.Refusal is { } refusal ? new ShardsLet(Refused: refusal) : new ShardsLet(held.Count), answer) && ask.Lets)
            {
                await ask.Ended.ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            met = ex;
        }

        met = EachPart.Met(met, () => held?.Dispose());

        if (met is not null)
        {
            Meets(ask, met, answer);
        }
    }

    /// <summary>
    /// Answers <paramref name="ask"/> with what serving it met, and keeps what is to be said here, each of what was raised
    /// together by what it is (<see cref="KnownCauses.EachKept"/>): the stop of an ask nobody waits for as nothing; a place
    /// answered as the place (<see cref="KnownCauses.PlaceAmong"/>), and kept only where that answer reaches nobody; anything else answered
    /// as the refusal it is, and kept (<see cref="Keep"/>). What sending an answer raises is kept beside it. What is kept is
    /// gathered first and kept once, in work linear in how many were met.
    /// </summary>
    private void Meets(Ask ask, Exception met, Action<string> answer)
    {
        var kept = new List<Exception>();

        foreach (var each in KnownCauses.EachKept(met))
        {
            if (KnownCauses.Stop(each) && (ask.Ended.IsCompleted || _cancellationToken.IsCancellationRequested))
            {
                // Nobody waits for it: its process asks no more, or is being stopped with the run.
                continue;
            }

            // Answered as the place, which the leg's process raises as its own ask would meet it, keeping it with its leg's
            // asks; kept here, beside the leg's line, only where that answer reaches nobody.
            var place = KnownCauses.PlaceAmong(each);
            var heard = false;
            var unsent = EachPart.Met(
                null,
                () => heard = Answers(ask, place is null ? new ShardsLet(Refused: each.Message) : new ShardsLet(Untold: UntoldPlace.Of(place)), answer));

            if (place is null || !heard)
            {
                kept.Add(each);
            }

            if (unsent is not null)
            {
                kept.Add(unsent);
            }
        }

        if (kept.Count > 0)
        {
            Keep(KnownCauses.Together(kept));
        }
    }

    /// <summary>
    /// Answers <paramref name="ask"/> with <paramref name="let"/>, and says whether it was answered so - whether its answer
    /// lets any shard run, <see cref="Ask.Lets"/> says: never one that has ended, was answered already, or whose answer could
    /// reach nobody.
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
        return true;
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

    /// <summary>Gives back each slot, then the turns, each whatever giving another back raised.</summary>
    public void Dispose()
    {
        IReadOnlyList<Admission> slots = [.. _slots];

        _slots.Clear();
        EachPart.Done([.. slots.Select(slot => (Action)slot.Dispose), () => Turns?.Dispose()]);
    }
}
