using System.Diagnostics;
using DssHarness.Core.Output;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Waiting;

namespace DssHarness.Core.Hosts;

/// <summary>
/// The machine that asks a held run of an ssh host's agent (<see cref="HostAgentRequest.HoldSeconds"/>): the run asked once,
/// and taken up again over a new connection each time one is lost, by <see cref="HostOutages"/>' one rule - the schedule's
/// waits, a try that took the same run up and handed on lines of it starting them over, and the run started again from
/// its start no more times in the stage than the schedule waits (<see cref="HostOutageTries.TryStartAgain"/>) - until its end
/// has been read, the schedule is spent, the run is found gone once more after its last start again, or it is stopped here.
/// </summary>
/// <remarks>
/// <para>
/// Every line of the run is handed to its reader once, in order, across every connection: each stream counted in the whole
/// lines the relaying agent framed (<see cref="HostAgentProtocol.Framed"/>) after the line it says how it found the run with
/// (<see cref="HostAgentProtocol.ResumedLine"/>) - ssh's own words, which travel on standard error beside the run's lines,
/// never counted, the cause of the host lost quoting them - and a request to take the run up again names those counts, so
/// it is relayed from
/// there. A last line a lost connection cut short, or had ssh's words glued onto, unframes as no line, and is relayed whole
/// again (<see cref="HostCommand.DropsUnendedLastLine"/>). A run found going on, or ended meanwhile, keeps its reader; one
/// found gone - nothing of it running - is started again from its start with a fresh one, its build directory cleared first
/// where the host restarted under it (<see cref="HostOutages.ClearsTheBuild"/>), unless it was stopped here meanwhile.
/// </para>
/// <para>
/// A run is stopped as a run that is not held is, at once: a stop here writes the run's stop line on the input its
/// connection holds open and then ends that input, so the run is stopped there, and the agent relaying it ends as it reads
/// the input's end - no wait here hangs on the host's answering. The connection is never cut first, which would leave the
/// run held for its hold span; and a stop ends the tries, none made after it. Otherwise its end is acknowledged - the host
/// then forgets it - only once both its streams have been read to the end (<see cref="HostAgentProtocol.RelayedLine"/>),
/// once, by the mark that brings that end in (<see cref="HeldRunEnding"/>).
/// The answers given to its questions are written again to each connection that takes it up, as one lost with a connection
/// would never come again; a host takes the first answer to a question and passes over the rest (<see cref="HostAnswers.Take"/>).
/// </para>
/// </remarks>
/// <param name="hostCommands">Runs the host's agent.</param>
/// <param name="clock">Times the waits between tries and measures them.</param>
/// <param name="wakeWindow">Keeps a try reaching a host that sleeps for its wake window; <see langword="null"/> where none is kept.</param>
public sealed class HostAgentCall(IHostCommandRunner hostCommands, TimeProvider clock, SshWakeWindow? wakeWindow = null)
{
    private readonly IHostCommandRunner _hostCommands = hostCommands;
    private readonly TimeProvider _clock = clock;
    private readonly SshWakeWindow? _wakeWindow = wakeWindow;

    /// <summary>
    /// Asks the held run <paramref name="begin"/> makes the reader of, and takes it up again on each connection lost, until
    /// its end has been read or no connection reached a result.
    /// </summary>
    /// <param name="plan">The host, the agent's program and arguments, and what the run is told as.</param>
    /// <param name="begin">
    /// Makes the reader of a run started now: the run asked first, and each started again once it was found gone. Owned by
    /// this call until it returns, and by the caller from then on.
    /// </param>
    /// <param name="cancellationToken">Stops the run on the host, as well as the trying here.</param>
    /// <typeparam name="TReader">
    /// The caller's reader, handed back as the caller made it - never as the interface, to be cast back - and a class, so every
    /// line and the run's end reach the one reader the caller made, never a copy.
    /// </typeparam>
    /// <returns>The reader of the run whose result was reached - or, where none was, of the last - the last connection's result, and every try made.</returns>
    /// <exception cref="HarnessException">
    /// The host was lost on every try the schedule gives, or the run was found gone once more after as many restarts as the
    /// schedule waits: unavailable, each try said.
    /// </exception>
    /// <exception cref="OperationCanceledException">The run was stopped here.</exception>
    public async Task<HeldRunEnd<TReader>> RunAsync<TReader>(HeldRunPlan plan, Func<HeldRunStart, TReader> begin, CancellationToken cancellationToken = default)
        where TReader : class, IHeldRunReader
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(begin);

        var hold = HostOutages.HoldSeconds(plan.Connection);
        var tries = HostOutageTries.Of(plan, _clock);
        var reading = Begin(clearBuildDirectory: false);
        var handedOn = false;
        ProcessResult? last = null;

        try
        {
            var ended = await HostOutages.TryAsync<bool>(
                    plan.Subject,
                    async (tried, token) =>
                    {
                        var waited = tries.Begin();
                        var session = await ReachAsync(plan, reading, token).ConfigureAwait(false);
                        var found = session.Found;

                        if (found is HostRunState.Gone or HostRunState.GoneAfterRestart)
                        {
                            // Nothing of it runs, the host made sure: started again from its start, by a reader of its own - but
                            // where it was stopped here meanwhile, which starts nothing, its build directory cleared least of all;
                            // and never once the stage has started it again as many times as the schedule waits, whatever the
                            // waits did meanwhile: the leg is unavailable.
                            reading.Reader.Left(stopped: true);
                            token.ThrowIfCancellationRequested();

                            if (!tries.TryStartAgain())
                            {
                                throw tries.GoneAgain(tried, waited);
                            }

                            reading.Reader.Dispose();
                            reading = Begin(HostOutages.ClearsTheBuild(plan.Stage, found.Value));
                            session = await SessionAsync(plan, reading, token).ConfigureAwait(false);
                        }

                        if (session.Found == HostRunState.Crashed || session.Crash is not null)
                        {
                            // Its DssHarness failed as a defect, which the relaying agent said - as it found the run, or as its
                            // keeper ended: the run's end, never started again.
                            reading.Ending.Crashed();
                            reading.Reader.Crashed(session.Crash ?? "its keeper failed as a defect and said nothing more");
                        }

                        last = session.Result;

                        var end = HostOutages.Classify(session.Result, session.Start, reading.Ending.AllIn, plan.Connection);

                        // A later try that reached the host says what it came to; the first one, which only asked, says nothing
                        // more than the run does - but where it lost the host.
                        var came = found is { } reached && tried > 1 ? HostOutages.Came(reached) : null;

                        switch (end)
                        {
                            case HostCallEnd.Reported:
                                if (came is { } reachedCame)
                                {
                                    tries.Came(tried, waited, reachedCame);
                                }

                                return new RetryTry<bool>.Done(true);

                            case HostCallEnd.Lost lost:
                                // Stopped here: the stop, written to the run, ends the tries as any stop does - none after it.
                                token.ThrowIfCancellationRequested();
                                tries.Lost(tried, waited, lost.Cause, came);

                                // A try that took the same run up where it was - found going on, or ended - and handed on lines
                                // of it, or its end, brought it on: the waits start over, for as long as the run brings itself on,
                                // which its own end bounds. One that handed on nothing, whatever it found, brought it no further,
                                // and one that started it again began it over: the next waits as the schedule says - so a host that
                                // cannot relay the run spends the schedule, never tries for ever. How many times it is started
                                // again is bounded apart from the waits, for the whole stage (HostOutageTries.TryStartAgain).
                                return found is HostRunState.Attached or HostRunState.Ended && session.Progressed
                                    ? new RetryTry<bool>.Moved(lost.Cause)
                                    : new RetryTry<bool>.Passing(lost.Cause, null);

                            case HostCallEnd.Ended final:
                                // Neither a result nor a host lost: as it always was, for the caller to say. A later try that met
                                // it is the stage's last, recorded with what ended it - never counted as a host lost.
                                if (tried > 1)
                                {
                                    tries.Final(tried, waited, final.Cause);
                                }

                                return new RetryTry<bool>.Done(true);

                            default:
                                throw new UnreachableException($"a connection came to '{end.GetType().Name}', which no request to a host's agent comes to");
                        }
                    },
                    told => plan.Warn(told.Line()),
                    _clock,
                    cancellationToken)
                .ConfigureAwait(false);

            if (ended.Kind == RetryEndKind.Done)
            {
                handedOn = true;
                return new HeldRunEnd<TReader>(reading.Reader, last!, tries.Made);
            }

            // Spent: what the run said and was held back is shown, for nothing more of it is read here.
            if (ended.Kind == RetryEndKind.Spent)
            {
                reading.Reader.Left(stopped: false);
            }

            // Spent or stopped, as the stages end too; a stop in a wait meets no connection to tell the run, which the host holds
            // as it holds one whose machine has gone.
            throw tries.Unanswered(ended, cancellationToken);
        }
        finally
        {
            if (!handedOn)
            {
                reading.Reader.Dispose();
            }
        }

        Reading<TReader> Begin(bool clearBuildDirectory)
        {
            var input = new HeldRunInput();
            return new Reading<TReader>(begin(new HeldRunStart(hold, clearBuildDirectory, input)), input);
        }
    }

    /// <summary>
    /// One connection, kept for the host's wake window where it never reached a host that may be asleep
    /// (<see cref="HostConnection.WakeWaitSeconds"/>): the window's probes are the connection made again, inside this try.
    /// </summary>
    private async Task<Session<TReader>> ReachAsync<TReader>(HeldRunPlan plan, Reading<TReader> reading, CancellationToken cancellationToken)
        where TReader : class, IHeldRunReader
    {
        if (_wakeWindow is null)
        {
            return await SessionAsync(plan, reading, cancellationToken).ConfigureAwait(false);
        }

        Session<TReader>? session = null;

        await _wakeWindow
            .ReachingAsync(
                plan.Connection,
                async token => (session = await SessionAsync(plan, reading, token).ConfigureAwait(false)).Result,
                () => session!.Reached,
                cancellationToken)
            .ConfigureAwait(false);

        return session!;
    }

    /// <summary>
    /// One connection relaying the run: the run asked, where no connection may have reached the host with it yet, and taken
    /// up again from the lines read otherwise. Ends with the connection, never cut: a stop is the stop line, written on its
    /// input, and the input's end after it.
    /// </summary>
    private async Task<Session<TReader>> SessionAsync<TReader>(HeldRunPlan plan, Reading<TReader> reading, CancellationToken cancellationToken)
        where TReader : class, IHeldRunReader
    {
        var request = reading.Asked
            ? new HostAgentRequest
            {
                Kind = HostAgentRequestKind.Resume,
                ResumeOf = reading.Nonce,
                OutputLinesRead = reading.OutputRead,
                ErrorLinesRead = reading.ErrorRead,
            }
            : reading.Reader.Request;

        var session = new Session<TReader>(reading, plan);

        // A connection that takes the run up again is given every answer again first: one lost with the last never comes again.
        if (reading.Asked)
        {
            reading.Input.Again();
        }

        // The stop, then the input's end: the run is stopped there at once, and the agent relaying it reads the end and ends,
        // so this connection ends whether or not anything more of the run comes back over it.
        using var stopping = cancellationToken.Register(reading.Ending.Stop);

        var ended = await _hostCommands.RunAsync(
                plan.Connection,
                new HostCommand
                {
                    Program = plan.Program,
                    Arguments = plan.Arguments,
                    StandardInput = HostAgentProtocol.Input(request),
                    HoldStandardInputOpen = true,
                    StandardInputBeat = HostAgentProtocol.BeatOf(request),
                    StandardInputLines = reading.Input.Lines,

                    // As a run that is not held is bound (RemoteLegRunner): what reaches the host ends with this process on
                    // Windows, and a killed engine leaves nothing unrecorded.
                    Bound = true,
                    ErrorKept = StreamKept.Tail,
                    DropsUnendedLastLine = true,
                    OnOutputLine = session.Output,
                    OnErrorLine = session.Error,
                },
                CancellationToken.None)
            .SayingUnreached(plan.Owner.Name, plan.Say)
            .ConfigureAwait(false);

        // Said with what the connection carried that is no line of the run's - the run's own lines its reader has, and a
        // cause or an end that quoted them would quote them framed.
        session.Result = ended with { StandardError = HostAgentProtocol.Unrelayed(ended.StandardError, StreamTail.MayBeCut(ended.StandardError, ProcessRunner.TailLength)) };

        // A connection that reached the host may have left the run with it, even with nothing heard: taken up from then on,
        // never asked twice. One that never reached it asked nothing.
        if (session.Reached || HostProbes.Unreached(session.Result, plan.Connection) is null)
        {
            reading.Ask();
        }

        return session;
    }

    /// <summary>One run, through every connection that relays it.</summary>
    /// <typeparam name="TReader">The caller's reader of it.</typeparam>
    private sealed class Reading<TReader>
        where TReader : class, IHeldRunReader
    {
        private long _outputRead;
        private long _errorRead;
        private volatile bool _asked;

        public Reading(TReader reader, HeldRunInput input)
        {
            Reader = reader;
            Input = input;
            Nonce = reader.Request.Nonce
                ?? throw new ArgumentException("a held run is asked with its nonce, which its reader's request carries none of", nameof(reader));
            Ending = new HeldRunEnding(input, Nonce);
        }

        public TReader Reader { get; }

        public HeldRunInput Input { get; }

        public string Nonce { get; }

        /// <summary>
        /// The run's end as read here, through every connection: each stream's part of it, whether it is in, its
        /// acknowledgement, and its stop - every taker through the one atomic state.
        /// </summary>
        public HeldRunEnding Ending { get; }

        /// <summary>Whether a connection may have reached the host with the run: it is taken up from then on, never asked again.</summary>
        public bool Asked => _asked;

        /// <summary>How many whole lines of the run's standard output have been handed on.</summary>
        public long OutputRead => Interlocked.Read(ref _outputRead);

        /// <summary>How many whole lines of the run's standard error have been handed on.</summary>
        public long ErrorRead => Interlocked.Read(ref _errorRead);

        /// <summary>A connection may have reached the host with the run: from now on it is taken up, never asked again.</summary>
        public void Ask() => _asked = true;

        /// <summary>A line of the run's standard output was handed on.</summary>
        public void ReadOutput() => Interlocked.Increment(ref _outputRead);

        /// <summary>A line of the run's standard error was handed on.</summary>
        public void ReadError() => Interlocked.Increment(ref _errorRead);
    }

    /// <summary>
    /// One connection's two streams: nothing before the resumed line is the run's - the login shell's, the runtime's - but
    /// the agent's own words on standard error, read as every asker reads them (<see cref="HostRelayOpening"/>), and each
    /// framed line after it is the run's next; ssh's own words after it are no line of the run's. How the run was found
    /// is said as either stream first says it (<see cref="HostOutages.Found"/>), so it stands before every line of the
    /// run's that follows it, on both streams.
    /// </summary>
    /// <typeparam name="TReader">The caller's reader of the run.</typeparam>
    private sealed class Session<TReader>(Reading<TReader> reading, HeldRunPlan plan)
        where TReader : class, IHeldRunReader
    {
        private readonly HostRelayOpening _opening = new(reading.Nonce);

        /// <summary>Holds each stream's reading of the opening against the other's, so how the run was found is said once, first.</summary>
        private readonly Lock _gate = new();

        private bool _told;
        private volatile bool _progressed;

        /// <inheritdoc cref="HostRelayOpening.Found"/>
        public HostRunState? Found => _opening.Found;

        /// <inheritdoc cref="HostRelayOpening.Reached"/>
        public bool Reached => _opening.Reached;

        /// <inheritdoc cref="HostRelayOpening.Start"/>
        public HostAgentStart Start => _opening.Start;

        /// <inheritdoc cref="HostRelayOpening.Crash"/>
        public string? Crash => _opening.Crash;

        /// <summary>What the connection came to, its standard error what it carried but the run's lines (<see cref="HostAgentProtocol.Unrelayed"/>).</summary>
        public ProcessResult Result { get; set; } = null!;

        /// <summary>Whether this connection handed on a line of the run, or its end: it brought the run on.</summary>
        public bool Progressed => _progressed;

        public void Output(string line)
        {
            HostRelayOutput read;

            lock (_gate)
            {
                read = _opening.Output(line);
                Tell();
            }

            switch (read)
            {
                case HostRelayOutput.Relayed:
                    _progressed = true;
                    _ = reading.Ending.Relayed();
                    return;

                case HostRelayOutput.Run run:
                    reading.ReadOutput();
                    _progressed = true;
                    reading.Reader.Output(run.Line);
                    return;

                case HostRelayOutput.Taken:
                    return;
            }
        }

        public void Error(string line)
        {
            HostRelayError read;

            lock (_gate)
            {
                read = _opening.Error(line);
                Tell();
            }

            switch (read)
            {
                case HostRelayError.Taken:
                    return;

                case HostRelayError.Agents:
                    // The agent's own words - what it waits for, an earlier run it stops, why it refused the request: for the
                    // reader, all it has to go on, and never a line of the run's.
                    reading.Reader.Error(line);
                    return;

                case HostRelayError.Run run:
                    reading.ReadError();
                    _progressed = true;
                    reading.Reader.Error(run.Line);

                    // The run's completion line, among its lines: its end's part this stream reads.
                    if (reading.Reader.Finished is not null)
                    {
                        _ = reading.Ending.Completed();
                    }

                    return;
            }
        }

        /// <summary>
        /// Says how the run was found, once, as soon as either stream has said it: a run this connection started says nothing
        /// more than the run does. Held under <see cref="_gate"/>, so the other stream hands on no line of the run's before it.
        /// </summary>
        private void Tell()
        {
            if (_told || _opening.Found is not { } found)
            {
                return;
            }

            _told = true;

            if (HostOutages.Found(found, plan.Subject, plan.Stage) is { } said)
            {
                plan.Warn(said);
            }
        }
    }
}

/// <summary>
/// What reads one held run's two streams for the machine that asked it (<see cref="HostAgentCall"/>): each line handed on
/// once, in order, whichever connection relayed it.
/// </summary>
public interface IHeldRunReader : IDisposable
{
    /// <summary>The request that asks the run: a run request with its nonce and its hold.</summary>
    HostAgentRequest Request { get; }

    /// <summary>The exit code the run's completion line carried, once it has come.</summary>
    int? Finished { get; }

    /// <summary>Takes the run's next line of standard output.</summary>
    /// <param name="line">The line.</param>
    void Output(string line);

    /// <summary>Takes the run's next line of standard error, or a line the relaying agent wrote of its own before the run's.</summary>
    /// <param name="line">The line.</param>
    void Error(string line);

    /// <summary>Takes the run's end as its keeper's defect, which the relaying agent said: <paramref name="failure"/>.</summary>
    /// <param name="failure">What the agent said of it.</param>
    void Crashed(string failure);

    /// <summary>
    /// The run was left - found gone, or never reached again - so what is held of it is shown, as its end would show it.
    /// </summary>
    /// <remarks>
    /// A run left unreached lets go of nothing it was let run: its shards may still run on the host through its hold, so
    /// what the leg holds there is given back as the leg's dispatch ends, whatever ended it - never here.
    /// </remarks>
    /// <param name="stopped">Whether nothing of it runs any more, the host having made sure: found gone, never just unreached.</param>
    void Left(bool stopped);
}

/// <summary>What a held run's reader is begun with (<see cref="HostAgentCall.RunAsync{TReader}"/>).</summary>
/// <param name="HoldSeconds">The run's hold, for its request (<see cref="HostOutages.HoldSeconds"/>).</param>
/// <param name="ClearBuildDirectory">Whether its request asks for the leg's build directory cleared first (<see cref="HostOutages.ClearsTheBuild"/>).</param>
/// <param name="Input">Where its answers are written, for every connection that relays it.</param>
public sealed record HeldRunStart(int HoldSeconds, bool ClearBuildDirectory, HeldRunInput Input);

/// <summary>What a held run asked of a host came to.</summary>
/// <typeparam name="TReader">The caller's reader, as the caller made it.</typeparam>
/// <param name="Reader">The reader of the run whose result was reached, or of the last: the caller's to dispose.</param>
/// <param name="Result">What the last connection came to.</param>
/// <param name="Outages">Every try made of a host lost, in order.</param>
public sealed record HeldRunEnd<TReader>(TReader Reader, ProcessResult Result, IReadOnlyList<HostOutage> Outages)
    where TReader : class, IHeldRunReader;

/// <summary>A held run as the machine that asks it has it asked.</summary>
/// <param name="Connection">The ssh host.</param>
/// <param name="Program">The host's DssHarness.</param>
/// <param name="Arguments">Its arguments: the agent's, as typed after the program.</param>
/// <param name="Owner">Whose run it is, as each line said of its tries begins: the leg, <c>mac-debug</c>.</param>
/// <param name="Subject">The run as a wait names it after <c>waits for</c>: <c>its run on ssh mac</c>.</param>
/// <param name="Say">Says a line as a warning of the command's.</param>
/// <param name="Outage">Records each try made of a host lost, as it is made.</param>
/// <param name="Stage">The stage of the leg's work the run is, as its tries are recorded: its run, or its check before this machine's slot.</param>
public sealed record HeldRunPlan(
    HostConnection Connection,
    string Program,
    IReadOnlyList<string> Arguments,
    HostWorkOwner Owner,
    HostWork Subject,
    Action<string> Say,
    Action<HostOutage> Outage,
    HostOutageStage Stage)
{
    /// <summary>Says a line of the run's tries as a warning of the command's, begun by whose work it is (<see cref="Owner"/>).</summary>
    /// <param name="line">The line.</param>
    internal void Warn(string line) => Say($"{Owner.Name}: {line}");
}

/// <summary>
/// The input a held run's machine holds open for it, across every connection that relays it: its answers, kept to be
/// written again to each connection that takes the run up, and its stop and acknowledgement.
/// </summary>
public sealed class HeldRunInput
{
    private readonly Lock _gate = new();
    private readonly List<string> _answers = [];

    /// <summary>What the connection relaying the run now writes, after every line before it.</summary>
    internal ChildLines Lines { get; } = new();

    /// <summary>Writes an answer line, and keeps it for each connection that takes the run up after this one.</summary>
    /// <param name="line">The answer line (<see cref="HostAgentProtocol.AnswerLine"/>).</param>
    public void Answer(string line)
    {
        ArgumentNullException.ThrowIfNull(line);

        lock (_gate)
        {
            _answers.Add(line);
            Lines.Write(line);
        }
    }

    /// <summary>
    /// Writes a line once: a stop, an acknowledgement, as the run's ending decides (<see cref="HeldRunEnding"/>) - to nobody
    /// once the input has ended (<see cref="End"/>).
    /// </summary>
    internal void Write(string line) => Lines.Write(line);

    /// <summary>Ends the input, once every line before is written: a stop's, after its stop line, which nothing follows.</summary>
    internal void End() => Lines.End();

    /// <summary>Writes every answer given again, in order, for a connection that takes the run up.</summary>
    internal void Again()
    {
        lock (_gate)
        {
            foreach (var answer in _answers)
            {
                Lines.Write(answer);
            }
        }
    }
}
