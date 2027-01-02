using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Waiting;

namespace DssHarness.Core.Agents.Runtime;

/// <summary>
/// The calls whose program goes on past their answer: a call that builds, tests or runs a program is answered after
/// <see cref="AnswersWithin"/> at the latest, by then with how far it is, and <c>wait_call</c> answers it as it ends. A
/// provider keeps what a conversation sent it for five minutes: an answer that comes later has the whole conversation written
/// to its cache again, at many times what one more turn costs. What the program does is the same either way: it stands alone
/// until it ends, so no file is written and no other program runs beside it, and the end of the run it is of ends it.
/// </summary>
public sealed partial class AgentToolRuntime : IAsyncDisposable
{
    /// <summary>The longest a call that runs a program is waited for before it is answered: under a provider's five minutes, by what a request takes to be sent.</summary>
    internal static readonly TimeSpan AnswersWithin = TimeSpan.FromMinutes(4);

    /// <summary>The member of <c>wait_call</c>'s input that asks for the program's end.</summary>
    internal const string EndMember = "end";

    /// <summary>Each call whose program runs, or ended and whose answer was not asked for yet, by its id.</summary>
    private readonly ConcurrentDictionary<string, CallGoingOn> _goingOn = new(StringComparer.Ordinal);

    /// <summary>One call whose program runs.</summary>
    /// <param name="call">The call.</param>
    /// <param name="began">When it began, by the runtime's clock.</param>
    private sealed class CallGoingOn(AgentToolCallRequest call, long began) : IDisposable
    {
        private readonly Lock _gate = new();
        private long _wrote = -1;
        private bool _taken;
        private bool _letGo;

        public AgentToolCallRequest Call { get; } = call;

        public long Began { get; } = began;

        /// <summary>Ends the program.</summary>
        public CancellationTokenSource Stop { get; } = new();

        /// <summary>Asks for the program's end, the call then answered with what it wrote until then.</summary>
        public CancellationTokenSource EndAsked { get; } = new();

        /// <summary>What the program and all it started take, as the agent is told whether it works or waits.</summary>
        public ChildrenTake Takes { get; } = new();

        /// <summary>The processors' time it had used as it was told of last, and when that was.</summary>
        public (TimeSpan Worked, long At) Told
        {
            get { lock (_gate) { return _told; } }
            set { lock (_gate) { _told = value; } }
        }

        private (TimeSpan Worked, long At) _told = (TimeSpan.Zero, began);

        /// <summary>One program of the call starts, at <paramref name="at"/>: what is told of its words and its work is of it alone, never of one before it in a list.</summary>
        public void Starts(long at)
        {
            lock (_gate)
            {
                _before = _letGo ? TimeSpan.Zero : Takes.Worked() ?? TimeSpan.Zero;
                _used = null;
                _told = (TimeSpan.Zero, at);
            }

            Wrote = null;
        }

        private TimeSpan _before;

        /// <summary>When the program last wrote a line, by the runtime's clock; null where it wrote none yet.</summary>
        public long? Wrote
        {
            get => Interlocked.Read(ref _wrote) is >= 0 and var at ? at : null;
            set => Interlocked.Exchange(ref _wrote, value ?? -1);
        }

        /// <summary>The call's answer, kept as any is, once its program ended.</summary>
        public Task<AgentToolCallResult> Ending { get; set; } = null!;

        /// <summary>How far the program is, as it last said; null where it said nothing.</summary>
        public volatile ToolCallProgressed? Newest;

        /// <summary>
        /// Takes the call's answer for the one <c>wait_call</c> that gives it, its program having ended: false where another took it,
        /// for calls of one turn may ask for the same one side by side.
        /// </summary>
        public bool Take()
        {
            lock (_gate)
            {
                return !_taken && (_taken = true);
            }
        }

        /// <summary>The processors' time the program used as far as is known: what is read now, or last, for some systems say it of a program that runs alone.</summary>
        public TimeSpan? Used()
        {
            lock (_gate)
            {
                return _used = (_letGo ? null : Takes.Worked() - _before) is { } now && (_used is not { } before || now > before) ? now : _used;
            }
        }

        private TimeSpan? _used;

        /// <summary>Asks for the program's end (<see cref="EndAsked"/>), and stops the call where <paramref name="stops"/>; nothing where the call was let go of already.</summary>
        public Task EndAsync(bool stops)
        {
            lock (_gate)
            {
                return _letGo ? Task.CompletedTask : Task.WhenAll(EndAsked.CancelAsync(), stops ? Stop.CancelAsync() : Task.CompletedTask);
            }
        }

        public void Dispose()
        {
            lock (_gate)
            {
                _letGo = true;
            }

            Stop.Dispose();
            EndAsked.Dispose();
            Takes.Dispose();
        }
    }

    /// <summary>
    /// Runs one call, decided first and kept (<see cref="KeptCallAsync"/>): one that runs a program answered within
    /// <see cref="AnswersWithin"/>, its program going on past that; <c>wait_call</c> by the answer of the call it names, waited
    /// for as long; and one that stands alone (<see cref="Alone"/>) while such a program goes on not run, and told so at once.
    /// </summary>
    /// <param name="call">The call.</param>
    /// <param name="cancellationToken">The call's stop.</param>
    private async Task<AgentToolCallResult> CallAsync(AgentToolCallRequest call, CancellationToken cancellationToken)
    {
        if (!_tools.ContainsKey(AgentTools.WaitCall))
        {
            return await KeptCallAsync(call, cancellationToken).ConfigureAwait(false);
        }

        if (call.Name == AgentTools.WaitCall)
        {
            Tally.Called();

            return await WaitedAsync(call, cancellationToken).ConfigureAwait(false);
        }

        if (Alone(call) && _goingOn.Values.FirstOrDefault(each => !each.Ending.IsCompleted) is { } runs)
        {
            Tally.Called();

            return await KeptAsync(call, Answer.NotRun($"not run: {StillRuns(runs)}. Nothing else runs or writes until it ends: {AsksFor(runs)}, then make this call again")).ConfigureAwait(false);
        }

        if (!AgentTools.RunsAProgram(call.Name))
        {
            return await KeptCallAsync(call, cancellationToken).ConfigureAwait(false);
        }

        var going = new CallGoingOn(call, _host.Clock.GetTimestamp());
        _goingOn[call.Id] = going;

        // The call's own stop ends its program from its first moment and for as long as the call is waited for, and the run's end after that.
        using (cancellationToken.Register(static stop => ((CancellationTokenSource)stop!).Cancel(), going.Stop))
        {
            using (ChildrenTake.Enter(going.Takes))
            {
                going.Ending = KeptCallAsync(call, going.Stop.Token);
            }

            if (await EndedWithinAsync(going, CancellationToken.None).ConfigureAwait(false) || cancellationToken.IsCancellationRequested)
            {
                return await TakenAsync(going).ConfigureAwait(false);
            }
        }

        return await KeptAsync(call, Answer.Done($"{StillRuns(going)}. {AsksFor(going)} for its answer: it comes as the program ends, or in {LedgerReport.FormatDuration(AnswersWithin)} with how far it is; with end: true it is ended, and what it wrote until then is its answer. Until it ends you may read - a file it writes may change as you do -, and write nothing and run nothing else; if you end your work, it is stopped.")).ConfigureAwait(false) with { GoesOn = true };
    }

    /// <summary>
    /// <c>wait_call</c>: the answer of the call it names, as its program ends - whole, as that call would have had it - or,
    /// once <see cref="AnswersWithin"/> has passed, how far it is, its tool having run nothing.
    /// </summary>
    private async Task<AgentToolCallResult> WaitedAsync(AgentToolCallRequest call, CancellationToken cancellationToken)
    {
        if (IdAsked(call.Input) is not { } id)
        {
            return await KeptAsync(call, Answer.NotRun($"{call.Name}'s input does not hold an id; {Usage(_tools[call.Name])}")).ConfigureAwait(false);
        }

        if (!_goingOn.TryGetValue(id, out var going))
        {
            return await KeptAsync(call, Answer.NotRun($"no call '{ReportText.Printable(id)}' goes on: {(_goingOn.IsEmpty ? "none does, for each was answered" : $"those that do are {string.Join(", ", _goingOn.Keys.Order(StringComparer.Ordinal))}")}")).ConfigureAwait(false);
        }

        if (InputOf(call.Input)?[EndMember] is JsonValue end && end.TryGetValue<bool>(out var ends) && ends)
        {
            // Read before it ends, for what it used is asked of it while it runs. Its answer says how it ended: a program's with what it wrote, any other call's as one that was stopped.
            _ = going.Used();
            await going.EndAsync(stops: !AgentProgramCalls.IsOne(going.Call.Name)).ConfigureAwait(false);
        }

        if (!await EndedWithinAsync(going, cancellationToken).ConfigureAwait(false))
        {
            cancellationToken.ThrowIfCancellationRequested();

            return await KeptAsync(call, Answer.NotRun($"{StillRuns(going)}. {AsksFor(going)} again")).ConfigureAwait(false) with { Ok = true };
        }

        if (!going.Take())
        {
            return await KeptAsync(call, Answer.NotRun($"call '{going.Call.Id}' was answered already, by another {call.Name} beside this one")).ConfigureAwait(false);
        }

        AgentToolCallResult taken;

        try
        {
            taken = await TakenAsync(going).ConfigureAwait(false);
        }
        catch (OperationCanceledException stopped) when (going.EndAsked.IsCancellationRequested && KnownCauses.Stop(stopped))
        {
            KeepLeft(going.Call.Id, stopped);
            taken = await KeptAsync(call, Answer.Failed($"{going.Call.Name} was ended as you asked, {LedgerReport.FormatDuration(_host.Clock.GetElapsedTime(going.Began))} in, before it came to an answer")).ConfigureAwait(false);
        }

        return taken with
        {
            Id = call.Id,
            AnswerOf = new CallAnswered(going.Call.Id, going.Call.Name, StoredStream.MaskedJson(going.Call.Input, _run.Mask)),
        };
    }

    /// <summary>Whether <paramref name="going"/>'s program ended within <see cref="AnswersWithin"/> from now, however it ended.</summary>
    private Task<bool> EndedWithinAsync(CallGoingOn going, CancellationToken cancellationToken)
        => Waits.EndsWithinAsync(going.Ending, AnswersWithin, _host.Clock, cancellationToken);

    /// <summary>The answer of <paramref name="going"/>, or what its call raised, and the call let go of.</summary>
    private async Task<AgentToolCallResult> TakenAsync(CallGoingOn going)
    {
        try
        {
            return await going.Ending.ConfigureAwait(false);
        }
        finally
        {
            if (_goingOn.TryRemove(KeyValuePair.Create(going.Call.Id, going)))
            {
                going.Dispose();
            }
        }
    }

    /// <summary>
    /// How far a program that goes on is, as its agent is told: what is counted of it, and of one that counts nothing itself
    /// what shows whether it works or waits - the processors' time it used since it was told of last, and its last line.
    /// </summary>
    private string StillRuns(CallGoingOn going)
    {
        var now = _host.Clock.GetTimestamp();
        var said = $"{going.Call.Name} still runs, {LedgerReport.FormatDuration(_host.Clock.GetElapsedTime(going.Began, now))} in{(going.Newest is { } newest ? $": {newest.Said()}" : string.Empty)}";

        if (!AgentProgramCalls.IsOne(going.Call.Name))
        {
            // A leg says what it came to itself; what it used shows whether it works, where anything of it runs on this machine: on another, nothing here tells.
            return UsedSinceTold(going, now) is { } legs && legs.Used.TotalSeconds >= 0.05 ? $"{said}; what runs of it on this machine used {SecondsOf(legs.Used)} s of the processor in the last {LedgerReport.FormatDuration(legs.Within)}" : said;
        }

        var wrote = going.Wrote is { } at ? $"it wrote its last line {LedgerReport.FormatDuration(_host.Clock.GetElapsedTime(at, now))} ago" : "it wrote nothing yet";

        return UsedSinceTold(going, now) is { } since
            ? $"{said}; {wrote}, and it used {SecondsOf(since.Used)} s of the processor in the last {LedgerReport.FormatDuration(since.Within)}{(since.Used.TotalSeconds < 0.05 ? ": it waits for something" : TriesOn(going, since.Used, since.Within))}"
            : $"{said}; {wrote}";
    }

    /// <summary>The processors' time <paramref name="going"/> used since it was told of last, and how long ago that was; told of now. Null where it cannot be read.</summary>
    private (TimeSpan Used, TimeSpan Within)? UsedSinceTold(CallGoingOn going, long now)
    {
        if (going.Used() is not { } worked)
        {
            return null;
        }

        var (before, since) = going.Told;
        going.Told = (worked, now);

        return (worked > before ? worked - before : TimeSpan.Zero, _host.Clock.GetElapsedTime(since, now));
    }

    private static string SecondsOf(TimeSpan time) => time.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture);

    /// <summary>
    /// What may keep a program at work that wrote nothing yet and used a processor for most of <paramref name="elapsed"/>, where it only reads the tree: a place it may not write, tried again and again.
    /// A computation that is silent looks the same, so it is said as what may be.
    /// </summary>
    private string TriesOn(CallGoingOn going, TimeSpan used, TimeSpan elapsed)
        => going.Wrote is null && elapsed > TimeSpan.Zero && used >= elapsed / 2 && _run.Legs?.Programs is { WritesTree: false }
            ? $": it works without a word, as a long computation does, or as one that tries again what it may not do: {AgentProgramCalls.MayWrite(writesTree: false).TrimEnd('.')}"
            : string.Empty;

    /// <summary>What is known of a program that did not end by itself, as its answer says it: how long it ran, unless <paramref name="ended"/> says so, and the processors' time it used, with what may have kept it (<see cref="TriesOn"/>).</summary>
    private string NotByItself(CallGoingOn? going, string ended, TimeSpan ran, bool saysHowLong)
    {
        var said = saysHowLong ? ended : $"{ended}, {LedgerReport.FormatDuration(ran)} in";

        return going?.Used() is { } used ? $"{said}, having used {SecondsOf(used)} s of the processor{TriesOn(going, used, ran)}" : said;
    }

    /// <summary>What an agent asks to have the answer of a program that goes on.</summary>
    private static string AsksFor(CallGoingOn going) => $"ask {AgentTools.WaitCall} with id '{going.Call.Id}'";

    /// <summary>
    /// Ends the program of each call that goes on still, once the run is over, and returns as the last has ended: what a stop
    /// left is kept for the client to say (<see cref="TakeStopLeft"/>). Nothing where none does.
    /// </summary>
    /// <exception cref="UntoldPathException">A call met a place that could not be seen past, which is named.</exception>
    public async Task EndGoingOnAsync()
    {
        foreach (var going in Work.Each(_goingOn.Values))
        {
            await going.Stop.CancelAsync().ConfigureAwait(false);
        }

        foreach (var going in Work.Each(_goingOn.Values))
        {
            try
            {
                _ = await TakenAsync(going).ConfigureAwait(false);
            }
            catch (OperationCanceledException stopped) when (KnownCauses.Stop(stopped))
            {
                KeepLeft(going.Call.Id, stopped);
            }
        }
    }

    /// <summary>Ends what goes on still, says what that left, and closes the run's records.</summary>
    public async ValueTask DisposeAsync()
    {
        try
        {
            await EndGoingOnAsync().ConfigureAwait(false);

            if (TakeStopLeft() is { } left)
            {
                await _events.EmitAsync(new Notice(_run.Mask.Redact($"a program that still ran as the work ended was stopped, and {left}")) { SaysLeft = true }).ConfigureAwait(false);
            }
        }
        finally
        {
            Dispose();
        }
    }
}
