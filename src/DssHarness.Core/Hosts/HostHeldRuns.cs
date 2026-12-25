using System.Diagnostics;
using System.Globalization;
using System.Threading.Channels;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Waiting;
using EndRecord = DssHarness.Core.Hosts.HostRunRecord<DssHarness.Core.Hosts.HostRunEnd>;
using HoldRecord = DssHarness.Core.Hosts.HostRunRecord<DssHarness.Core.Hosts.HostRunHold>;
using KeeperRecord = DssHarness.Core.Hosts.HostRunRecord<DssHarness.Core.Hosts.HostRunProcess>;
using RequestRecord = DssHarness.Core.Hosts.HostRunRecord<DssHarness.Core.Hosts.HostAgentRequest>;
using RequestedRecord = DssHarness.Core.Hosts.HostRunRecord<DssHarness.Core.Hosts.HostRunRequested>;
using ServedRecord = DssHarness.Core.Hosts.HostRunRecord<DssHarness.Core.Hosts.HostRunServed>;
using StartRecord = DssHarness.Core.Hosts.HostRunRecord<DssHarness.Core.Hosts.HostRunKeeperStart>;

namespace DssHarness.Core.Hosts;

/// <summary>
/// A host's side of a held run (<see cref="HostAgentRequest.HoldSeconds"/>): the keeper that serves it apart from the
/// connection it was asked over, and the agent of each connection that relays it - started, taken up again, or answered
/// gone once nothing of it runs - and the record a run that is not held leaves while it is served.
/// </summary>
/// <remarks>
/// <para>
/// A run asked for with a hold is served by a keeper this host starts detached (<see cref="HostAgentProtocol.KeeperCommandName"/>),
/// its streams and its input kept in its journal (<see cref="HostRunJournal"/>), so the run goes on when the connection
/// ends: the agent that relays it writes away, and the keeper holds the run for the hold's seconds - stopping it as any run
/// whose machine has gone is stopped only once none came back. Each agent that relays it says first, on both streams, that
/// it serves it (<see cref="HostAgentProtocol.StartedLine"/>), then how it found the run (<see cref="HostAgentProtocol.ResumedLine"/>),
/// then relays the journal from where the machine that asked had read it.
/// </para>
/// <para>
/// The agent reads what the machine that asked writes from the moment it has read the request, so a stop, or that machine
/// leaving - its input ended, or its beat fallen silent - ends any wait of the agent's at once: nothing is started or taken up
/// for a machine that has stopped or gone. A held run's journal is begun before any wait, with the agent preparing it
/// recorded, so a request to take it up that comes meanwhile waits for that agent and never finds the run gone while it may
/// yet start. Each file of a journal has one writer: the keeper alone records itself (<see cref="Keep"/>), and the agent
/// that began the journal its own record, kept for as long as the journal is - with the keeper it starts: that it starts
/// one, before the keeper's process is started, and the keeper's process once it is (<see cref="HostRunJournal.RecordStart"/>).
/// The keeper of a run is read the one way, by every reader (<see cref="KeeperOf"/>): its own record, else what that agent
/// recorded of it. A keeper recorded as starting, and not by itself yet, is untold: no new run is started beside it, nor is
/// it answered gone - never a wait on the agent that started it - until it has recorded itself, or that agent has ended and
/// nobody has written to the journal for its hold (<see cref="SweepAsync"/>). Nothing makes a removed journal again: a keeper
/// whose journal went before it took its run up runs nothing (<see cref="Keep"/>).
/// </para>
/// <para>
/// How a run whose keeper no longer runs ended is read the one way, for an agent asked to take it up and one relaying it as
/// its keeper ends (<see cref="SettledAsync"/>): ended, where its completion line was written and its keeper recorded neither an
/// abandonment nor a defect - on whichever boot; ended too, its report relayed as any ended run's is and its keeper's defect said
/// after it, where that defect was recorded once the report stood (<see cref="HostRunEnd.AfterItsReport"/>); its keeper's defect,
/// never started again; and otherwise gone, the machine's - abandoned for want of an asker or stopped by this host, or ended with
/// no report - and started again. A relay never hands on the completion line of a run abandoned, nor of one whose defect came
/// before its report, and a relay whose keeper ended with no report the machine may read as the run's
/// result ends its connection there and then, so the machine's next try finds how the run stands. The run's own streams are
/// read the one way too, relayed or read for its report as it is settled (<see cref="NextOf"/>): one that cannot be read
/// answers nothing of the run, so the connection ends and the next try takes it up again, never starting it a second time.
/// </para>
/// <para>
/// A run found gone is answered so only once nothing of it runs: a keeper still stopping is waited for, and on the same
/// boot every session or group its children were recorded under is ended (<see cref="ChildSessions"/>) - on another boot
/// nothing from before runs, and an id recorded then names some other process now. A machine that started a new run of a
/// leg while an earlier run of that leg is held in the same copy is the one that left it: the earlier run is stopped at
/// once, and said so. So is a run of another leg, or in another copy, still held in the room the new run is asked into
/// (<see cref="HostPlaces.RoomOf"/>), which the machine asking found left by a process of its own that has ended
/// (<see cref="HostAgentRequest.Left"/>, out of <see cref="Asked"/>) - a dispatcher killed outright - and asked the run
/// itself: nobody is left to come back for it, and what it fills of the room is the new run's. An earlier run is judged by
/// what every build reads of its journal, each field alone (<see cref="HostRunJournal.Requested"/>,
/// <see cref="HostRunJournal.Keeper"/>, <see cref="HostRunJournal.Served"/>), so one another build began is judged as any
/// other; one whose keeper may be starting is told none of a new run's only where its request tells so; where whether it must stop turns
/// on a field that cannot be read even so, it is never taken for one that is not there: a new run it may concern is not started
/// beside it - one that what can be read tells is none of its is - its connection ending saying which run and why, and
/// where its journal is, which may be removed once nothing of that run runs; and the machine's next try asks again.
/// </para>
/// </remarks>
/// <param name="journal">Where held runs are kept.</param>
/// <param name="launcher">Starts the keeper.</param>
/// <param name="identity">Tells whether a keeper, or an agent serving a run that is not held, still runs.</param>
/// <param name="boot">Which boot this host is on.</param>
/// <param name="children">Ends the sessions or groups a gone keeper's children were recorded under.</param>
/// <param name="places">Tells the room a run's build is in.</param>
/// <param name="output">
/// How this agent's own lines are shown to the machine that asked, the host's home written as <c>~</c>; and where the host's
/// upkeep is told - a journal the sweep cannot judge, kept.
/// </param>
/// <param name="patience">The clock the relay and the sweep look by, how their pauses pass, and how a beat is counted.</param>
/// <param name="unhandled">Tells a keeper of a failure no catch of its process's took (<see cref="RecordsDefects"/>); this process's where none is given.</param>
public sealed class HostHeldRuns(
    HostRunJournal journal,
    IDetachedProcessLauncher launcher,
    IProcessIdentity identity,
    IMachineBoot boot,
    ChildSessions children,
    HostPlaces places,
    IHarnessOutput output,
    HostAgentPatience? patience = null,
    IUnhandledFailures? unhandled = null)
{
    private readonly HostRunJournal _journal = journal ?? throw new ArgumentNullException(nameof(journal));
    private readonly IDetachedProcessLauncher _launcher = launcher ?? throw new ArgumentNullException(nameof(launcher));
    private readonly IProcessIdentity _identity = identity ?? throw new ArgumentNullException(nameof(identity));
    private readonly IMachineBoot _boot = boot ?? throw new ArgumentNullException(nameof(boot));
    private readonly ChildSessions _children = children ?? throw new ArgumentNullException(nameof(children));
    private readonly HostPlaces _places = places ?? throw new ArgumentNullException(nameof(places));
    private readonly IHarnessOutput _output = output ?? throw new ArgumentNullException(nameof(output));
    private readonly HostAgentPatience _patience = patience ?? new HostAgentPatience();
    private readonly IUnhandledFailures _unhandled = unhandled ?? UnhandledFailures.Process;

    /// <summary>The journal held runs are kept in.</summary>
    public HostRunJournal Journal => _journal;

    /// <summary>
    /// Each held run kept here whose keeper still runs on this boot - or may be starting: recorded as started or starting by
    /// the agent that began the run, and not by itself yet, or prepared still by that agent (<see cref="KeeperOf"/>) - with
    /// the process of the machine that asked it, read alone from its request (<see cref="HostRunJournal.Requested"/>), so a
    /// run another build began is named as any other: what that machine reads its own left runs out of
    /// (<see cref="HostAgentRequest.Left"/>). A run whose request names no such process - asked by a build that did not say -
    /// is not among them. Nor is one whose asker or keeper cannot be read even so: who asked it, or whether its keeper runs,
    /// cannot be told, so no machine is told of it as its own to stop, and it is left to its hold - its keeper stops it once
    /// nobody has come back for it.
    /// </summary>
    public IReadOnlyList<HostHeldRunAsked> Asked()
    {
        var asked = new List<HostHeldRunAsked>();

        foreach (var nonce in _journal.Nonces())
        {
            if (_journal.Requested(nonce) is RequestedRecord.Read { Value.Asker: HostRunRecord<HostRunAsker>.Read { Value: var asker } }
                && KeeperOf(nonce) switch
                {
                    RunKeeper.Known { Process: var keeper } => SameBoot(keeper) && Runs(keeper),
                    RunKeeper.Starting or RunKeeper.Agent { Lives: true } => true,
                    _ => false,
                })
            {
                asked.Add(new HostHeldRunAsked(nonce, asker));
            }
        }

        return asked;
    }

    /// <summary>
    /// Records that this agent serves <paramref name="nonce"/>'s run, which is not held, until the handle is disposed: a
    /// later request to take it up, its machine having lost the connection, waits for this agent to end (<see cref="RelayAsync(HostAgentRequest, TextReader, TextWriter, TextWriter, CancellationToken)"/>).
    /// The agent sweeps once it has said it serves the run (<see cref="SweepAsync"/>), as a relay does once its run's journal
    /// is begun: so what an agent killed outright left - the record of the run it served, which no handle removed - goes with
    /// the next run served here, held or not.
    /// </summary>
    /// <param name="nonce">The run's nonce.</param>
    /// <param name="cancellationToken">Ends each wait for a holder as the record is made - of its put in place and its move into place (<see cref="HostRunJournal.BeginServed"/>).</param>
    /// <exception cref="IOException">The record could not be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The record could not be written.</exception>
    /// <exception cref="OperationCanceledException">
    /// <paramref name="cancellationToken"/> ended it: what was begun of the record is removed, or, where it cannot be, kept
    /// and said, for the sweep (<see cref="Begin"/>).
    /// </exception>
    public IDisposable Serving(string nonce, CancellationToken cancellationToken)
    {
        Begin(nonce, () => _journal.BeginServed(nonce, Me(), cancellationToken));
        return new Removed(this, nonce);
    }

    /// <summary>
    /// The keeper's hold of <paramref name="nonce"/>'s run: the run's request, the writers of its streams, the reader of its
    /// input, and the scope its children are started under - each recorded in the run's journal, so a run whose keeper has
    /// gone is ended whole before it is started again. The keeper records itself first - the one writer of its record
    /// (<see cref="HostRunJournal.RecordKeeper"/>), the agent that started it recording what it knows of it in its own
    /// (<see cref="HostRunJournal.RecordStart"/>) - so every agent asked for the run judges it by that record from then on.
    /// Each is written into the journal as it stands, never making it again: a journal removed before the keeper takes it up
    /// - the run forgotten meanwhile - stays removed, and the keeper runs nothing.
    /// </summary>
    /// <param name="nonce">The run's nonce.</param>
    /// <exception cref="HarnessException">
    /// No such run is kept on this host; or its request cannot be read, which is the keeper's defect, said with why.
    /// </exception>
    /// <exception cref="JournalFailedException">
    /// The journal cannot take the keeper's record, or its streams cannot be opened - or it was removed before they were: the
    /// host's file failure, never the keeper's defect - nothing of the run runs, and an agent asked for it finds it gone, to
    /// start again, but where the keeper's way out then meets a defect, recorded crashed where the journal can still take it
    /// (<see cref="HostAgentService.KeepAsync"/>).
    /// </exception>
    public HostRunKept Keep(string nonce)
    {
        var request = !HostRunJournal.IsNonce(nonce) ? null : _journal.Request(nonce) switch
        {
            RequestRecord.Read { Value: var read } => read,
            RequestRecord.Unreadable { Why: var why } => throw new HarnessException(
                HarnessExit.InternalError,
                $"the request of the held run '{nonce}' kept on this host cannot be read: {ReportText.Sentence(why)}"),
            _ => null,
        };

        if (request is null)
        {
            throw new HarnessException(HarnessExit.UsageError, $"no held run '{nonce}' is kept on this host");
        }

        var directory = _journal.DirectoryOf(nonce);
        TextWriter? output = null;

        try
        {
            _journal.RecordKeeper(nonce, new HostRunProcess(_identity.CurrentId, _identity.Current, _boot.Current));
            output = _journal.Writer(nonce, HostRunJournal.OutputFile);

            return new HostRunKept(
                request,
                output,
                _journal.Writer(nonce, HostRunJournal.ErrorFile),
                _journal.Lines(nonce, HostRunJournal.InputFile, 0),
                new ProcessScope(() => _children.For(directory)));
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            output?.Dispose();
            throw JournalFailedException.OfItsTakingUp(nonce, ex.Message.TrimEnd('.'));
        }
    }

    /// <summary>
    /// The one recorder of how <paramref name="nonce"/>'s run ended, for its keeper (<see cref="HostAgentService.KeepAsync"/>):
    /// its abandonment, or its keeper's defect, judged by what the keeper knows of its run, never read back from its journal.
    /// </summary>
    /// <param name="nonce">The run's nonce, which its keeper takes up.</param>
    public HostRunRecorder Recorder(string nonce) => new(_journal, nonce);

    /// <summary>
    /// Until it is disposed, records through <paramref name="recorder"/> as the keeper's defect (<see cref="HostRunRecorder.Crash(string)"/>)
    /// each failure no catch of this process's took, on any thread (<see cref="IUnhandledFailures"/>): the process ends with
    /// it, past every catch, and the next agent asked for the run reads the defect, never a run gone to start again, where its
    /// journal can still take it; else nothing is recorded: a run that answered and recorded no stop is read by its completion
    /// line; a stopped one, and any other, is found gone and started again.
    /// </summary>
    /// <param name="recorder">The recorder of the run the keeper keeps.</param>
    /// <returns>The watch.</returns>
    public IDisposable RecordsDefects(HostRunRecorder recorder)
    {
        ArgumentNullException.ThrowIfNull(recorder);

        return _unhandled.Watch(recorder.Crash);
    }

    /// <summary>
    /// Serves a held run request, or a request to take one up again: starts the run's keeper, or finds how the run stands,
    /// says it on both streams, then relays the run's journal from where the machine that asked had read it - and appends
    /// what that machine writes to the run's input - until the run has ended and its end was read, the run's keeper ended
    /// with no report to read, or the connection ends.
    /// </summary>
    /// <param name="request">The run request with its hold, or the resume request.</param>
    /// <param name="input">The input the machine that asked holds open: its beat, its answers, its stop, its ack.</param>
    /// <param name="output">Where the run's standard output is relayed.</param>
    /// <param name="error">Where the run's standard error is relayed, and this agent's own lines written.</param>
    /// <param name="cancellationToken">Stops the relaying: never the run, which its keeper serves.</param>
    /// <returns>The exit code this agent reports: the run's own is in its completion line.</returns>
    public async Task<int> RelayAsync(HostAgentRequest request, TextReader input, TextWriter output, TextWriter error, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);

        var resume = request.Kind == HostAgentRequestKind.Resume;
        var asked = resume ? request.ResumeOf : request.Nonce;

        if (!HostRunJournal.IsNonce(asked))
        {
            await SayAsync(
                    error,
                    FailureLine.For(
                        HostAgentProtocol.CommandName,
                        resume
                            ? "the request to take up a held run names no run by its nonce"
                            : "the held run request carries no nonce of letters, digits, '-' and '_', so it could not be kept"))
                .ConfigureAwait(false);
            return HarnessExit.UsageError;
        }

        // Said first, on each stream, as an agent serving any run says it (HostAgentProtocol.StartedLine): the connection
        // reached this agent, so one that ends before the run's state is said - while an earlier run stops, or the agent of a
        // request lost before ends - lost the host, and is tried again, never read as a host that ran nothing.
        var started = HostAgentProtocol.StartedLine(asked);
        await SayAsync(output, started).ConfigureAwait(false);
        await SayAsync(error, started).ConfigureAwait(false);

        // Read from now on: a stop the machine writes, or its leaving, ends every wait below at once.
        using var heard = new RelayInput(input, asked, _patience.SilenceOf(request), _patience);
        using var waits = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, heard.Left);

        // The keeper this agent starts, where it starts one: how it ended read for as long as this agent relays it.
        using var keeperStarted = new StartedKeeper();

        if (!resume)
        {
            if (_journal.Holds(asked))
            {
                return await KeptAlreadyAsync(asked, error).ConfigureAwait(false);
            }

            // Begun before any wait - the sweep's the first - whole, with this agent recorded as the one preparing it: a request
            // to take the run up that comes meanwhile - this connection lost as it waits - waits for this agent, and never finds
            // the run gone while it may yet start here. One that cannot be begun is the host's file failure, tried again; one
            // begun meanwhile by another agent, a run kept already. Its move into place waits for a holder only until the
            // machine that asked stops the run or leaves, as every wait below does.
            try
            {
                Begin(asked, () => _journal.Begin(asked, request, Me(), waits.Token));
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                return _journal.Holds(asked)
                    ? await KeptAlreadyAsync(asked, error).ConfigureAwait(false)
                    : await JournalFailedAsync(error, JournalFailedException.OfItsBeginning(ex.Message.TrimEnd('.'))).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (heard.Left.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                // What was begun is removed (Begin): nothing of the run is under its name, so nothing of it is left to forget -
                // a journal there is another agent's.
                return await LeftBeforeAsync(error, heard, resume).ConfigureAwait(false);
            }
        }

        await SweepAsync().ConfigureAwait(false);

        HostRunState state;
        var (outputFrom, errorFrom) = (0L, 0L);

        try
        {
            if (resume)
            {
                state = await FoundAsync(asked, error, waits.Token).ConfigureAwait(false);

                if (state is HostRunState.Attached or HostRunState.Ended)
                {
                    (outputFrom, errorFrom) = (request.OutputLinesRead, request.ErrorLinesRead);
                }

                if (state == HostRunState.Attached)
                {
                    try
                    {
                        await _journal.AppendAsync(asked, HostRunJournal.InputFile, HostAgentProtocol.ControlLine(asked, HostRunControl.Back), _patience.Pause, waits.Token).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (KnownCauses.FileFailure(ex))
                    {
                        // Never relayed as taken up while its keeper may count its machine away.
                        throw JournalFailedException.OfItsInput(ex.Message.TrimEnd('.'));
                    }
                }
            }
            else
            {
                await StopLeftAsync(request, error, waits.Token).ConfigureAwait(false);

                // Nothing is started for a machine that has stopped the run, or left, meanwhile.
                waits.Token.ThrowIfCancellationRequested();

                HostRunProcess keeper;

                try
                {
                    keeper = Start(asked, keeperStarted);
                }
                catch (ProgramStartException ex)
                {
                    await SayAsync(error, FailureLine.For(HostAgentProtocol.CommandName, $"the run's keeper could not be started here: {ex.Message.TrimEnd('.')}")).ConfigureAwait(false);
                    RemoveJournal(asked);
                    return HarnessExit.HostUnavailable;
                }

                try
                {
                    _journal.RecordStart(asked, Me(), keeper);
                }
                catch (Exception ex) when (KnownCauses.FileFailure(ex))
                {
                    // The keeper runs, and records itself as it takes the run up: its journal is kept, and the run untold
                    // until it has - never forgotten, nor started again, while its keeper may run it.
                    return await JournalFailedAsync(error, JournalFailedException.OfItsStartedKeeper(keeper.ProcessId, ex.Message.TrimEnd('.'))).ConfigureAwait(false);
                }

                state = HostRunState.Started;
            }
        }
        catch (OperationCanceledException) when (heard.Left.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            // The machine that asked stopped the run, or left, while this agent waited: nothing of it is started or taken up
            // here, and a run begun here is forgotten, nothing of it having run. What it wrote reaches a run kept here all the
            // same - its stop above all, which the run's keeper, started meanwhile by the agent that prepared it, reads.
            if (!resume)
            {
                RemoveJournal(asked);
            }
            else if (_journal.Holds(asked))
            {
                heard.Close();
                await CopyInputAsync(asked, heard, cancellationToken).ConfigureAwait(false);
            }

            return await LeftBeforeAsync(error, heard, resume).ConfigureAwait(false);
        }
        catch (JournalFailedException ex)
        {
            // How the run stands cannot be told here, or whether an earlier run must stop before it starts, or that run's stop
            // cannot be written: nothing is answered of it, and the next try asks again - a run begun here forgotten, nothing of
            // it having run.
            if (!resume)
            {
                RemoveJournal(asked);
            }

            return await JournalFailedAsync(error, ex).ConfigureAwait(false);
        }

        var resumed = HostAgentProtocol.ResumedLine(asked, state);
        await SayAsync(output, resumed).ConfigureAwait(false);
        await SayAsync(error, resumed).ConfigureAwait(false);

        if (state is not (HostRunState.Started or HostRunState.Attached or HostRunState.Ended))
        {
            return HarnessExit.Success;
        }

        return await RelayedAsync(asked, heard, keeperStarted.Process, output, error, outputFrom, errorFrom, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Starts the keeper of <paramref name="nonce"/>'s run, whose journal is begun, this agent recording first, in its own
    /// record, that it starts one (<see cref="HostRunJournal.RecordStart"/>) - so no reader takes the run for one whose keeper
    /// cannot come to run while its process is started (<see cref="KeeperOf"/>) - and returning the keeper started, as this
    /// agent knows it: its process, stamp and boot, which the caller records next. The keeper alone records itself
    /// (<see cref="Keep"/>), so each file of the journal has one writer. The process started is held in
    /// <paramref name="started"/>, for how it ended to be read.
    /// </summary>
    /// <exception cref="JournalFailedException">This agent's record could not take that it starts a keeper: none is started.</exception>
    /// <exception cref="ProgramStartException">The keeper could not be started.</exception>
    private HostRunProcess Start(string nonce, StartedKeeper started)
    {
        try
        {
            _journal.RecordStart(nonce, Me(), keeper: null);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw JournalFailedException.OfItsKeepersStart(ex.Message.TrimEnd('.'));
        }

        var keeper = started.Process = _launcher.StartSelf([HostAgentProtocol.KeeperCommandName, nonce]);

        return new HostRunProcess(keeper.ProcessId, _identity.StampOf(keeper.ProcessId), _boot.Current);
    }

    /// <summary>This agent, as a record of one serving or preparing a run names it.</summary>
    private HostRunProcess Me() => new(_identity.CurrentId, _identity.Current, _boot.Current);

    /// <summary>
    /// How <paramref name="started"/>, a keeper this agent started, ended, as a line that says the keeper ended goes on after
    /// <c>ended</c>: its exit code, and the last line it said - where it could not take its run up, its session's report of
    /// why - read off its own standard error (<see cref="DetachedProcess"/>).
    /// </summary>
    private static async Task<string> EndedAsync(DetachedProcess started, CancellationToken cancellationToken)
    {
        var end = await started.EndedAsync(cancellationToken).ConfigureAwait(false);

        return end.LastErrorLine is { } said
            ? string.Create(CultureInfo.InvariantCulture, $" (exit {end.ExitCode}), having said last '{said}',")
            : string.Create(CultureInfo.InvariantCulture, $" (exit {end.ExitCode}), having said nothing,");
    }

    /// <summary>
    /// Ends a relay whose machine stopped the run, or left, before the run was started or taken up here - while its journal
    /// was begun, or a wait after it lasted: says so, to nobody where that machine has gone, nothing of the run having run.
    /// </summary>
    /// <param name="error">Where this agent's own lines are written.</param>
    /// <param name="heard">What the machine that asked wrote: whether it stopped the run, or left.</param>
    /// <param name="resume">Whether the run was to be taken up, rather than started.</param>
    private async Task<int> LeftBeforeAsync(TextWriter error, RelayInput heard, bool resume)
    {
        await SaidAsync(
                error,
                $"{HostAgentProtocol.CommandName}: the machine that asked {(heard.Stopped ? "stopped the run" : "left")} before it was {(resume ? "taken up" : "started")} here, so nothing of it was")
            .ConfigureAwait(false);
        return HarnessExit.Cancelled;
    }

    /// <summary>Refuses a held run whose journal is kept here already: a run is started once.</summary>
    private async Task<int> KeptAlreadyAsync(string nonce, TextWriter error)
    {
        await SayAsync(error, FailureLine.For(HostAgentProtocol.CommandName, $"a held run '{nonce}' is kept here already, and a run is started once")).ConfigureAwait(false);
        return HarnessExit.UsageError;
    }

    /// <summary>
    /// Begins <paramref name="nonce"/>'s journal by <paramref name="begin"/>, whole or not at all (<see cref="HostRunJournal.Begin"/>,
    /// <see cref="HostRunJournal.BeginServed"/>): where it cannot be, or a stop ends a wait for a holder as it is made, what this
    /// agent made of it is removed (<see cref="RemoveBegun"/>) and the failure or the stop raised - nothing of it under the
    /// run's name, nor under the name it was begun under, unless that cannot be removed, which is said.
    /// </summary>
    /// <exception cref="IOException">It could not be begun, or a journal of the run is kept already.</exception>
    /// <exception cref="UnauthorizedAccessException">It could not be begun.</exception>
    /// <exception cref="UntoldPathException">Where the journal leads cannot be told past a place, which is named.</exception>
    /// <exception cref="OperationCanceledException">It was stopped.</exception>
    private void Begin(string nonce, Action begin)
    {
        try
        {
            begin();
        }
        catch (Exception ex) when (KnownCauses.FileFailureOrUntoldPlace(ex) || KnownCauses.Stop(ex))
        {
            RemoveBegun(_journal.BegunBy(nonce, Me()));
            throw;
        }
    }

    /// <summary>
    /// How <paramref name="nonce"/>'s run stands, once nothing of it runs where it is gone, by its keeper as every reader
    /// reads it (<see cref="KeeperOf"/>): an agent still serving it, or preparing it and starting no keeper yet, waited for -
    /// until it ends, or records the keeper it starts; a keeper still stopping waited for; and what a gone keeper's children
    /// were recorded under ended on the same boot. A keeper recorded as starting, and not by itself yet, answers nothing
    /// (<see cref="JournalFailedException"/>) - never gone, nor a wait on the agent that started it - until it has recorded
    /// itself, or the sweep has removed its journal (<see cref="SweepAsync"/>). A held run whose agent ended before it started
    /// any keeper, and one whose keeper ended, are settled as any whose keeper no longer runs (<see cref="SettledAsync"/>): its
    /// defect read, where its keeper recorded one as it ended (<see cref="HostKeeperStart"/>). The journal of a run answered
    /// gone is removed; that of a run its keeper's defect ended is kept for the sweep, with what the defect said. A record that
    /// decides whether the run runs, or may be started, and cannot be read answers nothing too: the run is never answered gone
    /// - started a second time - while it may run.
    /// </summary>
    /// <exception cref="JournalFailedException">
    /// The run's keeper may be starting; or the record of the run's keeper, or of the agent serving it, cannot be read; or the
    /// run's error stream, read for its report as it is settled (<see cref="SettledAsync"/>).
    /// </exception>
    private async Task<HostRunState> FoundAsync(string nonce, TextWriter error, CancellationToken cancellationToken)
    {
        HostRunProcess keeper;

        while (true)
        {
            if (!_journal.Holds(nonce))
            {
                return HostRunState.Gone;
            }

            switch (KeeperOf(nonce))
            {
                case RunKeeper.Known { Process: var known }:
                    keeper = known;
                    break;

                case RunKeeper.Starting:
                    throw JournalFailedException.OfAKeeperStarting();

                case RunKeeper.Agent { Lives: true, Process: var agent }:
                    // A run that is not held, or a held one whose agent prepares it: that agent waited for while it runs - one
                    // whose machine has gone ends as it hears the input end or the beat stop - or, preparing a held run, until
                    // it records the keeper it starts; then the run is read again.
                    var preparing = _journal.Request(nonce) is not RequestRecord.Absent;

                    await WhileRunsAsync(
                            agent.ProcessId,
                            agent.Stamp,
                            preparing ? "the agent preparing the run to start its keeper" : "the agent of the earlier request to end",
                            error,
                            cancellationToken,
                            over: () => KeeperOf(nonce) is not RunKeeper.Agent)
                        .ConfigureAwait(false);
                    continue;

                case RunKeeper.Untold { Why: var why }:
                    // Whether its keeper runs, or an agent serves it or prepares it, cannot be told: never gone beside one that
                    // may yet run it.
                    throw JournalFailedException.OfTheRun(why);

                default:
                    // Its agent ended before it started any keeper, or nothing of one is recorded: none runs, and how it ended is
                    // read as any run's.
                    return (await SettledAsync(nonce, sameBoot: true, error).ConfigureAwait(false)).State;
            }

            break;
        }

        var sameBoot = SameBoot(keeper);

        if (sameBoot && Runs(keeper))
        {
            var ending = _journal.End(nonce) switch
            {
                EndRecord.Read { Value.Abandoned: true } => "the earlier run, which nobody came back for, to stop",
                EndRecord.Read => "the earlier run's keeper, which failed as a defect, to end",
                EndRecord.Unreadable => "the earlier run's keeper, whose recorded end cannot be read, to end",
                _ => null,
            };

            if (ending is null)
            {
                return HostRunState.Attached;
            }

            await WhileRunsAsync(keeper.ProcessId, keeper.Stamp, ending, error, cancellationToken).ConfigureAwait(false);
        }

        return (await SettledAsync(nonce, sameBoot, error).ConfigureAwait(false)).State;
    }

    /// <summary>
    /// The keeper of <paramref name="nonce"/>'s run - the one owner of it, which every reader asks (<see cref="Asked"/>,
    /// <see cref="Stoppable"/>, <see cref="FoundAsync"/>, <see cref="RelayedAsync"/>, <see cref="SweepAsync"/>): the keeper's
    /// own record (<see cref="HostRunJournal.Keeper"/>), else what the agent that began the journal recorded of it in its own
    /// (<see cref="HostRunJournal.Served"/>) - the keeper it started, that it starts one, or none yet - with whether that
    /// agent lives, judged before what it recorded of the keeper is read, so what an agent found ended recorded is all it
    /// ever will: each record read field by field, a field that cannot be read never taken for one that is not there.
    /// </summary>
    private RunKeeper KeeperOf(string nonce)
    {
        switch (_journal.Keeper(nonce))
        {
            case KeeperRecord.Read { Value: var keeper }:
                return new RunKeeper.Known(keeper);

            case KeeperRecord.Unreadable { Why: var why }:
                return new RunKeeper.Untold("whether its keeper runs", "its keeper's record", why, OfTheKeeper: true);
        }

        var served = _journal.Served(nonce);
        var lives = served is ServedRecord.Read { Value.Agent: var maker } && Lives(maker);

        // Read again where its agent was found ended: what it recorded of the keeper before it ended, all it ever will.
        if (served is ServedRecord.Read && !lives)
        {
            served = _journal.Served(nonce);
        }

        return served switch
        {
            ServedRecord.Read { Value.Keeper: StartRecord.Read { Value.Process: { } started } } => new RunKeeper.Known(started),
            ServedRecord.Read { Value.Keeper: StartRecord.Read } => new RunKeeper.Starting(lives),
            ServedRecord.Read { Value.Keeper: StartRecord.Unreadable { Why: var why } } => new RunKeeper.Untold("whether its keeper runs", "its agent's record", why, OfTheKeeper: true),
            ServedRecord.Read { Value.Agent: var agent } => new RunKeeper.Agent(agent, lives),
            ServedRecord.Unreadable { Why: var why } => new RunKeeper.Untold("whether the agent serving or preparing it runs", "its agent's record", why, OfTheKeeper: false),
            _ => new RunKeeper.None(),
        };
    }

    /// <summary>The keeper an agent started, where it started one: let go of as the agent's relay ends (<see cref="DetachedProcess"/>).</summary>
    private sealed class StartedKeeper : IDisposable
    {
        /// <summary>The keeper's process, once it is started.</summary>
        public DetachedProcess? Process { get; set; }

        public void Dispose() => Process?.Dispose();
    }

    /// <summary>The keeper of a run, as its one owner reads it (<see cref="KeeperOf"/>).</summary>
    private abstract record RunKeeper
    {
        private RunKeeper()
        {
        }

        /// <summary>The keeper, as it recorded itself or, until it has, as the agent that started it recorded it.</summary>
        /// <param name="Process">Its process, stamp and boot.</param>
        public sealed record Known(HostRunProcess Process) : RunKeeper;

        /// <summary>
        /// A keeper being started, recorded so by the agent that began the run and not yet by itself: it may come to run, so
        /// what turns on it is untold until it records itself, or the sweep removes its journal.
        /// </summary>
        /// <param name="AgentLives">Whether the agent starting it still runs.</param>
        public sealed record Starting(bool AgentLives) : RunKeeper;

        /// <summary>
        /// No keeper started: the agent that began the journal prepares a held run still, or serves a run that is not held.
        /// </summary>
        /// <param name="Process">The agent, as it recorded itself.</param>
        /// <param name="Lives">Whether it still runs: once it does not, no keeper of the run ever will.</param>
        public sealed record Agent(HostRunProcess Process, bool Lives) : RunKeeper;

        /// <summary>Nothing of a keeper, nor of an agent, is recorded: none runs.</summary>
        public sealed record None : RunKeeper;

        /// <summary>A record that tells the keeper cannot be read, even field by field.</summary>
        /// <param name="What">What cannot be told, as a clause says it.</param>
        /// <param name="Record">Which record, as a clause names it.</param>
        /// <param name="Why">Why it cannot be read, as a clause says it.</param>
        /// <param name="OfTheKeeper">Whether it tells the keeper - not the agent: a journal is kept for its hold whatever its keeper.</param>
        public sealed record Untold(string What, string Record, string Why, bool OfTheKeeper) : RunKeeper;
    }

    /// <summary>
    /// Settles <paramref name="nonce"/>'s held run, whose keeper no longer runs, as it ended, read from the end its keeper
    /// recorded - the one reading of it, for an agent asked to take the run up and one relaying it as its keeper ends alike:
    /// <see cref="HostRunState.Ended"/> where its completion line was written and its keeper recorded neither an abandonment
    /// nor a defect - on whichever boot, a result read and never run again - its journal kept to be read;
    /// <see cref="HostRunState.Ended"/> too where its keeper recorded a defect once the run had reported
    /// (<see cref="HostRunEnd.AfterItsReport"/>), the defect left to be said after the report is relayed
    /// (<see cref="Settled.DefectAfterItsReport"/>);
    /// <see cref="HostRunState.Crashed"/> where its keeper recorded a defect before that, ended whole and said with what the defect said,
    /// its journal kept until the sweep, so asked again it is the same defect - as is an end recorded that cannot be read, said
    /// with why: never no end, an abandoned run's report then read as its result, nor gone, started again into the same
    /// journal; and otherwise gone - abandoned, stopped by this host, or ended with no report: the machine's, so started
    /// again - on the keeper's boot or, where the host restarted, after it, ended whole and its journal removed.
    /// </summary>
    /// <exception cref="JournalFailedException">
    /// The run's error stream, read for its report where its keeper recorded no end, cannot be read: whether it reported
    /// cannot be told, so nothing of it is ended, said or forgotten.
    /// </exception>
    private async Task<Settled> SettledAsync(string nonce, bool sameBoot, TextWriter error)
    {
        var end = _journal.End(nonce);
        var defect = end switch
        {
            EndRecord.Read { Value.Crash: { } crash } => $"the run's keeper failed as a defect: {FirstLine(crash).TrimEnd('.')}",
            EndRecord.Unreadable { Why: var why } => $"the run's end, as its keeper recorded it, could not be read: {why}",
            _ => null,
        };

        if (end is EndRecord.Read { Value.AfterItsReport: true })
        {
            // Its report stood before its keeper's defect: the run's result, relayed as an ended run's is, the defect said
            // after it by whoever relays it (CrashedAsync) - never before, nor in its place.
            return new Settled(HostRunState.Ended, defect);
        }

        if (defect is not null)
        {
            await CrashedAsync(nonce, sameBoot, error, defect).ConfigureAwait(false);
            return new Settled(HostRunState.Crashed);
        }

        // What the run and its keeper said on its error stream, read once, whole, where its keeper recorded no end.
        IReadOnlyList<string> said = end is EndRecord.Absent ? NextOf(_journal.Lines(nonce, HostRunJournal.ErrorFile, 0)) : [];

        if (Reported(nonce, said))
        {
            return new Settled(HostRunState.Ended);
        }

        // A run its keeper stopped, whose stop the journal could not record, is gone too, to start again - never with nothing
        // said of why: what the keeper said of it on the run's error stream, where that could take it, is said here, on this
        // connection's own.
        if (UnrecordedStop(said) is { } unrecorded)
        {
            _ = await SaidAsync(error, $"{HostAgentProtocol.CommandName}: the run's keeper stopped it, and its stop could not be recorded, so it is gone: {unrecorded}").ConfigureAwait(false);
        }

        await ForgetAsync(nonce, sameBoot).ConfigureAwait(false);
        return new Settled(sameBoot ? HostRunState.Gone : HostRunState.GoneAfterRestart);
    }

    /// <summary>
    /// Ends a run its keeper's defect ended, whole - each session or group its children were recorded under (<see cref="EndChildrenAsync"/>)
    /// - and says <paramref name="defect"/> on <paramref name="error"/>, as the line of the run's keeper: the one way a run is said
    /// crashed, found so or relayed to its end, its journal kept until the sweep.
    /// </summary>
    private async Task CrashedAsync(string nonce, bool sameBoot, TextWriter error, string defect)
    {
        await EndChildrenAsync(nonce, sameBoot).ConfigureAwait(false);
        _ = await SaidAsync(error, FailureLine.For(HostAgentProtocol.KeeperCommandName, defect)).ConfigureAwait(false);
    }

    /// <summary>How a run whose keeper no longer runs ended, as its one reading settles it (<see cref="SettledAsync"/>).</summary>
    /// <param name="State">How it stands.</param>
    /// <param name="DefectAfterItsReport">
    /// The keeper's defect, as its line says it, where it was recorded once the run had reported: the run then
    /// <see cref="HostRunState.Ended"/>, its report relayed first and this said after it, by whoever relays it
    /// (<see cref="CrashedAsync"/>); <see langword="null"/> otherwise.
    /// </param>
    private sealed record Settled(HostRunState State, string? DefectAfterItsReport = null);

    /// <summary>
    /// Stops, at once, every earlier held run left by the machine starting this one that still runs (<see cref="Stoppable"/>):
    /// its stop written into its input, then said, each, before this run's first line, then waited for and ended whole. Each
    /// is decided before any is stopped, so a run refused for one that cannot be told has stopped nothing; and one whose
    /// journal has gone by its turn has ended meanwhile - removed by the agent that saw it end, or the sweep - and is passed
    /// over, nothing of it left to stop or say.
    /// </summary>
    /// <exception cref="JournalFailedException">
    /// Whether an earlier run must stop first cannot be told - its record cannot be read - or its stop cannot be written for
    /// anything but its journal having gone.
    /// </exception>
    private async Task StopLeftAsync(HostAgentRequest request, TextWriter error, CancellationToken cancellationToken)
    {
        // Measured once, and only where some run is named left: the room this run's build fills.
        var room = new Lazy<string?>(() => _places.RoomOf(request.Room));
        var stops = new List<(string Earlier, HostRunProcess Keeper, EarlierStop.Stops Stop)>();

        foreach (var earlier in _journal.Nonces())
        {
            if (!string.Equals(earlier, request.Nonce, StringComparison.Ordinal) && Stoppable(request, earlier, room) is { } stoppable)
            {
                stops.Add((earlier, stoppable.Keeper, stoppable.Stop));
            }
        }

        foreach (var (earlier, keeper, stop) in stops)
        {
            // Nothing is stopped for a machine that has stopped this run, or left: its stop, written first, is never the
            // earlier run's to read.
            cancellationToken.ThrowIfCancellationRequested();

            if (!await StoppedAsync(earlier, cancellationToken).ConfigureAwait(false))
            {
                continue;
            }

            await SayAsync(
                    error,
                    string.Create(CultureInfo.InvariantCulture, $"{HostAgentProtocol.CommandName}: stops {stop.Run} (pid {keeper.ProcessId}), {stop.Why}"))
                .ConfigureAwait(false);
            await WhileRunsAsync(keeper.ProcessId, keeper.Stamp, stop.Subject, error, cancellationToken).ConfigureAwait(false);
            await ForgetAsync(earlier, sameBoot: true).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Writes the stop into <paramref name="earlier"/>'s input, as decided: <see langword="false"/> where its journal has gone
    /// since - the run ended, and the agent that saw it end, or the sweep, removed it - so nothing of it is left to stop.
    /// </summary>
    /// <exception cref="JournalFailedException">The stop cannot be written for anything else: the host's file failure.</exception>
    private async Task<bool> StoppedAsync(string earlier, CancellationToken cancellationToken)
    {
        try
        {
            await _journal.AppendAsync(earlier, HostRunJournal.InputFile, HostAgentProtocol.ControlLine(earlier, HostRunControl.Stop), _patience.Pause, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is DirectoryNotFoundException or FileNotFoundException)
        {
            return false;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw JournalFailedException.OfAStop(earlier, ex.Message.TrimEnd('.'));
        }
    }

    /// <summary>
    /// The earlier held run <paramref name="earlier"/> names, where <paramref name="request"/> stops it - its keeper runs on
    /// this boot, and it is of the same leg in the same copy, since a machine runs a leg in a copy once at a time; or the
    /// request names it left by a process of its machine's that has ended (<see cref="HostAgentRequest.Left"/>) and it was
    /// asked into the same room - with its keeper and what is said of stopping it; <see langword="null"/> for every other run.
    /// Its keeper is read as every reader reads it (<see cref="KeeperOf"/>), and its request for the fields every build reads,
    /// each alone (<see cref="HostRunJournal.Requested"/>); a field that cannot be read is never taken for one that is not
    /// there, nor a keeper that may be starting for none: where the answer turns on it, nothing is answered - and only there,
    /// so either refuses only the runs it may concern: a request whose copy reads as another is none of a run in this one,
    /// whatever its leg.
    /// </summary>
    /// <exception cref="JournalFailedException">
    /// The earlier run's keeper may be starting, or its keeper's or agent's record, or a field of its request, cannot be read,
    /// and nothing read tells it is not a run to stop.
    /// </exception>
    private (HostRunProcess Keeper, EarlierStop.Stops Stop)? Stoppable(HostAgentRequest request, string earlier, Lazy<string?> room)
    {
        // A run this request names no leg in a copy for, nor names left, is stopped by neither rule: told with nothing read.
        if ((LegOf(request) is null || request.Directory is null) && !request.Left.Contains(earlier, StringComparer.Ordinal))
        {
            return null;
        }

        var keeper = KeeperOf(earlier);

        // Nothing of it runs here, nor can come to - its keeper ended or began on another boot, the agent that began it ended
        // before it started any keeper, or nothing of a keeper is recorded: a definite no, whatever its request. A keeper that
        // runs, one that may be starting - recorded as starting, whether or not the agent starting it has ended since, or
        // about to be by the agent preparing it - and one that cannot be told are each judged by its request.
        if (keeper switch
            {
                RunKeeper.Known { Process: var kept } => !(SameBoot(kept) && Runs(kept)),
                RunKeeper.Starting or RunKeeper.Agent { Lives: true } or RunKeeper.Untold => false,
                _ => true,
            })
        {
            return null;
        }

        EarlierStop? stop = _journal.Requested(earlier) switch
        {
            RequestedRecord.Read { Value: var asked } => StopOf(request, asked, earlier, room),
            RequestedRecord.Unreadable { Why: var why } => new EarlierStop.Untold(why),
            _ => null,
        };

        // Its request tells it is of neither rule, or it has none: a definite no, whatever its keeper's record.
        if (stop is null)
        {
            return null;
        }

        return (keeper, stop) switch
        {
            (RunKeeper.Untold { Record: var record, Why: var why }, _) => throw JournalFailedException.OfAnEarlierRun(_journal.DirectoryOf(earlier), earlier, $"{record} could not be read: {why}"),
            (_, EarlierStop.Untold { Why: var why }) => throw JournalFailedException.OfAnEarlierRun(_journal.DirectoryOf(earlier), earlier, $"its request could not be read: {why}"),
            (RunKeeper.Known { Process: var runs }, EarlierStop.Stops found) => (runs, found),
            (_, EarlierStop.Stops) => throw JournalFailedException.OfAnEarlierRun(_journal.DirectoryOf(earlier), earlier, "its keeper may be starting, and has not recorded itself yet"),
            _ => throw new UnreachableException("an earlier run's records were read as neither a definite answer nor unreadable"),
        };
    }

    /// <summary>
    /// What stops the run <paramref name="earlier"/> for <paramref name="request"/>, by what its request names
    /// (<paramref name="asked"/>), its keeper running here: of the same leg in the same copy, or named left and asked into the
    /// same room by a process of the same machine - each field read alone, so either rule is told no where a field it reads
    /// says another, whatever the other fields; untold where neither rule holds and one turns on a field that cannot be read;
    /// <see langword="null"/> where neither holds.
    /// </summary>
    private EarlierStop? StopOf(HostAgentRequest request, HostRunRequested asked, string earlier, Lazy<string?> room)
    {
        var sameLeg = Told.No;

        if (LegOf(request) is { } leg && request.Directory is { } directory)
        {
            sameLeg = Told.Of(asked.Directory, its => string.Equals(its, directory, StringComparison.Ordinal))
                .And(() => Told.Of(asked.Leg, its => string.Equals(its, leg, StringComparison.Ordinal)));

            if (sameLeg.Holds == true)
            {
                return new EarlierStop.Stops(
                    $"the earlier run of leg '{leg}' in this copy",
                    "held for the machine that asked it, which now begins the leg again",
                    "the earlier run of the leg to stop");
            }
        }

        var left = Told.No;

        // Named left by the machine that asks this run, and asked by a process of that machine's - never another's - into the
        // room this run is asked into.
        if (request.Left.Contains(earlier, StringComparer.Ordinal) && request.Asker is { } now)
        {
            left = Told.Of(asked.Asker, then => then is not null && ProcessHolders.SameSystem(then, now))
                .And(() => Told.Of(asked.Room, its => _places.RoomOf(its) is { } at && string.Equals(at, room.Value, StringComparison.Ordinal)));

            if (left.Holds == true)
            {
                return new EarlierStop.Stops(
                    $"the earlier run{Named(asked)} in the same room",
                    "left by a process of the machine that asked it which has ended, as that machine now asks a run into that room",
                    "the earlier run in the room to stop");
            }
        }

        return sameLeg.Untold ?? left.Untold;
    }

    /// <summary>
    /// What is decided of stopping an earlier run before a new one starts: it stops, with what is said of it; or whether it
    /// stops is untold, a field it turns on unreadable. <see langword="null"/> where it does not stop.
    /// </summary>
    private abstract record EarlierStop
    {
        private EarlierStop()
        {
        }

        /// <summary>It stops: <c>stops {Run} (pid N), {Why}</c> said, and what its wait is told as.</summary>
        /// <param name="Run">The run stopped, as the line names it.</param>
        /// <param name="Why">Why it is stopped.</param>
        /// <param name="Subject">What the wait for it to stop is told as.</param>
        public sealed record Stops(string Run, string Why, string Subject) : EarlierStop;

        /// <summary>Whether it stops turns on a field of its request that cannot be read.</summary>
        /// <param name="Why">Why, naming the file and the field, as a clause says it.</param>
        public sealed record Untold(string Why) : EarlierStop;
    }

    /// <summary>
    /// Whether something holds of an earlier run, by a field of its request read alone: yes, no, or untold - the field
    /// unreadable - with why.
    /// </summary>
    /// <param name="Holds">Yes or no; <see langword="null"/> where it is untold.</param>
    /// <param name="Untold">Why it is untold; <see langword="null"/> where it is told.</param>
    private readonly record struct Told(bool? Holds, EarlierStop.Untold? Untold)
    {
        /// <summary>It does not hold.</summary>
        public static Told No => new(false, null);

        /// <summary>
        /// What <paramref name="holds"/> says of <paramref name="field"/>'s value - of none, where it is not written - or untold,
        /// where it cannot be read.
        /// </summary>
        public static Told Of<T>(HostRunRecord<T> field, Func<T?, bool> holds)
            where T : class
            => field switch
            {
                HostRunRecord<T>.Read { Value: var value } => new(holds(value), null),
                HostRunRecord<T>.Unreadable { Why: var why } => new(null, new EarlierStop.Untold(why)),
                _ => new(holds(null), null),
            };

        /// <summary>
        /// This and <paramref name="then"/> - asked only where this is no no: no where either is no, whatever the other; yes
        /// where both are yes; untold otherwise.
        /// </summary>
        public Told And(Func<Told> then)
        {
            if (Holds == false)
            {
                return this;
            }

            var next = then();

            return next.Holds == false || Holds == true ? next : this;
        }
    }

    /// <summary>The leg an earlier run's request runs, as a line names it after the run: <c> of leg 'arm'</c>; nothing where it names none, or none can be read.</summary>
    private static string Named(HostRunRequested asked) => asked.Leg is HostRunRecord<string>.Read { Value: var leg } ? $" of leg '{leg}'" : string.Empty;

    /// <summary>The leg a run request runs (<see cref="HostRunRequested.LegOf"/>), where it names one.</summary>
    private static string? LegOf(HostAgentRequest request) => HostRunRequested.LegOf([.. request.Arguments.Select(argument => argument.Text)]);

    /// <summary>
    /// Relays <paramref name="nonce"/>'s journal from the lines given, appending what the machine that asked writes to the
    /// run's input, until the keeper has ended and all it wrote was relayed - then, where its end is a result
    /// (<see cref="SettledAsync"/>), says so and waits for the end to be read, removing the journal once it is, and otherwise ends
    /// the connection at once - or the machine that asked has left, when the run is told it is away. A record of the run's, or
    /// a stream, that cannot be read ends the connection with nothing answered of the run (<see cref="JournalFailedAsync"/>).
    /// The keeper is read as every reader reads it (<see cref="KeeperOf"/>): recorded by itself, or, where it has not recorded
    /// itself yet, by the agent that started it. A keeper this agent started, <paramref name="started"/>, that ends with no
    /// report is said with how it ended (<see cref="EndedAsync"/>).
    /// </summary>
    private async Task<int> RelayedAsync(string nonce, RelayInput heard, DetachedProcess? started, TextWriter output, TextWriter error, long outputFrom, long errorFrom, CancellationToken cancellationToken)
    {
        var outputLines = _journal.Lines(nonce, HostRunJournal.OutputFile, outputFrom);
        var errorLines = _journal.Lines(nonce, HostRunJournal.ErrorFile, errorFrom);
        HostRunProcess? keeper;

        switch (KeeperOf(nonce))
        {
            case RunKeeper.Known { Process: var known }:
                keeper = known;
                break;

            case RunKeeper.Untold { Why: var why }:
                // Whether its keeper runs cannot be told: never read as ended, the run then answered gone and started again.
                return await JournalFailedAsync(error, JournalFailedException.OfTheRun(why)).ConfigureAwait(false);

            case RunKeeper.Starting or RunKeeper.Agent { Lives: true }:
                // A keeper that may be starting: never read as ended either, until it has recorded itself.
                return await JournalFailedAsync(error, JournalFailedException.OfAKeeperStarting()).ConfigureAwait(false);

            default:
                // No keeper of it was ever started, and none can be: it is settled as any whose keeper no longer runs.
                keeper = null;
                break;
        }

        var sameBoot = keeper is null || SameBoot(keeper);
        var copying = CopyInputAsync(nonce, heard, cancellationToken);

        try
        {
            while (!heard.Ended)
            {
                // Whether the keeper runs is looked at before its streams are read, so a keeper found ended has written all it
                // ever will by the reading after. A keeper of another boot runs no longer, whatever its id names now.
                var running = keeper is not null && sameBoot && Runs(keeper);
                var outputRelayed = await RelayAsync(NextOf(outputLines), output).ConfigureAwait(false);
                var errorRelayed = await RelayAsync(Reportable(nonce, NextOf(errorLines)), error).ConfigureAwait(false);

                if (outputRelayed is not { } relayedOutput || errorRelayed is not { } relayedError)
                {
                    // The machine that asked reads nothing any longer: its connection ended as the run's lines were relayed.
                    break;
                }

                if (!running)
                {
                    var settled = await SettledAsync(nonce, sameBoot, error).ConfigureAwait(false);

                    if (settled.DefectAfterItsReport is { } defect)
                    {
                        // Its report, written before its keeper's defect, is relayed above, all of it: the defect said after
                        // it, as the run's end, never started again.
                        await CrashedAsync(nonce, sameBoot, error, defect).ConfigureAwait(false);
                        return HarnessExit.InternalError;
                    }

                    switch (settled.State)
                    {
                        case HostRunState.Crashed:
                            // Said, as an agent asked to take the run up says it: the run's end, never started again.
                            return HarnessExit.InternalError;

                        case HostRunState.Ended:
                            break;

                        default:
                            // Ended with no report to read as the run's result - killed, stopped by this host, abandoned, or
                            // unable to take its run up: ended whole, and this connection ends now, rather than wait for an end
                            // nobody can acknowledge. The machine's next try finds the run gone, and starts it again - this try's
                            // cause what is said here, with how the keeper ended where this agent started it.
                            var ended = keeper is not null && started?.ProcessId == keeper.ProcessId
                                ? await EndedAsync(started, cancellationToken).ConfigureAwait(false)
                                : string.Empty;

                            _ = await SaidAsync(
                                    error,
                                    string.Create(
                                        CultureInfo.InvariantCulture,
                                        $"{HostAgentProtocol.CommandName}: the run's keeper (pid {keeper?.ProcessId}) ended{ended} with no report to read as the run's result, so this connection ends, and the next finds the run gone"))
                                .ConfigureAwait(false);
                            return HarnessExit.HostUnavailable;
                    }

                    // All the keeper wrote is relayed, and said so: the machine that asked acknowledges the end once it has
                    // read both streams to here. Its end is read once it is acknowledged - the journal then removed - or the
                    // machine leaves, the journal left for the next agent, or the sweep.
                    if (!await SaidAsync(output, HostAgentProtocol.RelayedLine(nonce)).ConfigureAwait(false))
                    {
                        break;
                    }

                    await heard.EndedOrAckedAsync(cancellationToken).ConfigureAwait(false);

                    if (heard.Acked)
                    {
                        RemoveJournal(nonce);
                    }

                    break;
                }

                if (!relayedOutput && !relayedError)
                {
                    await _patience.Pause(Waits.LooksAgainEvery, cancellationToken).ConfigureAwait(false);
                }
            }

            return HarnessExit.Success;
        }
        catch (JournalFailedException ex)
        {
            // A stream of the run's that cannot be read, relayed or read for its report as it is settled: never read as no
            // report, the run then answered gone and started again - the connection ends, and the next try takes it up.
            return await JournalFailedAsync(error, ex).ConfigureAwait(false);
        }
        finally
        {
            // Nothing more is read; what was is appended to the run's input before this agent ends.
            heard.Close();
            await copying.ConfigureAwait(false);
        }
    }

    /// <summary>
    /// <paramref name="lines"/> of the run's standard error as they may be relayed: all of them, but the completion line of a
    /// run its keeper recorded abandoned, or failed as a defect before it reported - recorded before the line is written, so
    /// read here before it is relayed - which reports to nobody, and is never read as the run's result. A defect recorded once
    /// the line stood (<see cref="HostRunEnd.AfterItsReport"/>) leaves it the run's result, whenever the relay reads it.
    /// </summary>
    private IReadOnlyList<string> Reportable(string nonce, IReadOnlyList<string> lines)
        => lines.Any(line => HostAgentProtocol.TryReadCompletionLine(line, nonce, out _))
            && _journal.End(nonce) is not (EndRecord.Absent or EndRecord.Read { Value.AfterItsReport: true })
            ? [.. lines.Where(line => !HostAgentProtocol.TryReadCompletionLine(line, nonce, out _))]
            : lines;

    /// <summary>
    /// Writes lines of the run's journal, each framed (<see cref="HostAgentProtocol.Framed"/>) - so the machine that asked
    /// counts only the lines it reads whole, never one the loss cut short, nor ssh's own words, which travel on standard
    /// error beside the run's - flushed: whether there were any, or
    /// <see langword="null"/> where they could not be written, the machine that asked having gone.
    /// </summary>
    private static async Task<bool?> RelayAsync(IReadOnlyList<string> next, TextWriter to)
    {
        try
        {
            foreach (var line in next)
            {
                await to.WriteLineAsync(HostAgentProtocol.Framed(line)).ConfigureAwait(false);
            }

            if (next.Count > 0)
            {
                await to.FlushAsync(CancellationToken.None).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (AskerGone(ex))
        {
            return null;
        }

        return next.Count > 0;
    }

    /// <summary>
    /// Writes a line of this agent's own, never the run's, flushed (<see cref="SayAsync"/>): whether it was written - not where
    /// the machine that asked has gone.
    /// </summary>
    private async Task<bool> SaidAsync(TextWriter to, string line)
    {
        try
        {
            await SayAsync(to, line).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (AskerGone(ex))
        {
            return false;
        }
    }

    /// <summary>
    /// Whether a write to the machine that asked failed because it has gone - its stream closed, or let go: the one reading
    /// of it, for the run's lines relayed and this agent's own, awaited or said from a wait. A place the harness cannot
    /// look into is no asker gone: it is raised, naming the place (<see cref="KnownCauses.FileFailure"/>).
    /// </summary>
    private static bool AskerGone(Exception exception) => KnownCauses.FileFailure(exception) || exception is ObjectDisposedException;

    /// <summary>
    /// Appends each line the machine that asked writes on its input to the run's input - but its ack, which this agent
    /// takes - in order, those read before the relaying began first; and, once nothing more is read, the run's away, unless
    /// its end was acknowledged.
    /// </summary>
    private async Task CopyInputAsync(string nonce, RelayInput heard, CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var line in heard.Lines.ReadAllAsync(CancellationToken.None).ConfigureAwait(false))
            {
                await _journal.AppendAsync(nonce, HostRunJournal.InputFile, line, _patience.Pause, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || KnownCauses.Stop(ex))
        {
            // The journal went - the run's end read, or the run stopped for a new one - or this agent was stopped.
        }

        if (heard.Acked)
        {
            return;
        }

        try
        {
            if (_journal.Holds(nonce))
            {
                await _journal.AppendAsync(nonce, HostRunJournal.InputFile, HostAgentProtocol.ControlLine(nonce, HostRunControl.Away), _patience.Pause, CancellationToken.None).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // The journal went as the input ended - the run stopped for a new one: nobody is away from it.
        }
    }

    /// <summary>Whether the run's keeper still runs: its process, told apart from any later one by its stamp.</summary>
    private bool Runs(HostRunProcess keeper)
        => keeper.Stamp is { } stamp ? _identity.IsSame(keeper.ProcessId, stamp) : _identity.IsAlive(keeper.ProcessId, null);

    /// <summary>
    /// Whether an agent a journal names - serving a run, or making or beginning one - still runs: on the boot it began on
    /// (<see cref="SameBoot"/>), its process told from a later one given its id by its stamp, standing aside where that
    /// cannot be read (<see cref="IProcessIdentity.IsAlive"/>) - the one judging of an agent the sweep removes a journal by.
    /// </summary>
    private bool Lives(HostRunProcess agent) => SameBoot(agent) && _identity.IsAlive(agent.ProcessId, agent.Stamp);

    /// <summary>
    /// Whether this host is on the boot the process began on (<see cref="IMachineBoot"/>): so too where the host gave the
    /// boot no id then, or gives none now, since a restart there cannot be told.
    /// </summary>
    private bool SameBoot(HostRunProcess keeper)
        => keeper.Boot is not { } then || _boot.Current is not { } now || string.Equals(then, now, StringComparison.Ordinal);

    /// <summary>Whether <paramref name="said"/>, of <paramref name="nonce"/>'s standard error, carries its completion line.</summary>
    private static bool Reported(string nonce, IReadOnlyList<string> said)
        => said.Any(line => HostAgentProtocol.TryReadCompletionLine(line, nonce, out _));

    /// <summary>
    /// Why the run's keeper could not record the stop it made, as it said in <paramref name="said"/>, of the run's error
    /// stream (<see cref="HostAgentProtocol.UnrecordedStopLine"/>); <see langword="null"/> where it said nothing of it.
    /// </summary>
    private static string? UnrecordedStop(IReadOnlyList<string> said)
    {
        foreach (var line in said)
        {
            if (HostAgentProtocol.TryReadUnrecordedStopLine(line, out var why))
            {
                return why;
            }
        }

        return null;
    }

    /// <summary>
    /// The whole lines <paramref name="lines"/> reads next (<see cref="HostRunLines.Next"/>): the one reading of the run's own
    /// streams here, relayed or read for its report as it is settled. One that is there and cannot be read - held by another
    /// process, or going as another agent forgets the journal - answers nothing of the run, as a record of its journal that
    /// cannot be read does: never no report, the run then answered gone and started a second time.
    /// </summary>
    /// <exception cref="JournalFailedException">The stream cannot be read.</exception>
    private static IReadOnlyList<string> NextOf(HostRunLines lines)
    {
        try
        {
            return lines.Next();
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw JournalFailedException.OfTheRun(ex.Message.TrimEnd('.'));
        }
    }

    /// <summary>
    /// The first line of <paramref name="text"/>, as the keeper recorded it, cut by the one rule for what a program wrote
    /// (<see cref="LineSplitter.LinesOf"/>): what a line says of a defect recorded whole.
    /// </summary>
    private static string FirstLine(string text) => LineSplitter.LinesOf(text) is [var first, ..] ? first : string.Empty;

    /// <summary>
    /// Ends each session or group a run's children were recorded under, on the boot its keeper began on alone - the one gate
    /// of the sweep of a held run's children, for a run settled crashed and one forgotten alike - by the sweep made over what
    /// goes with the run (<see cref="ChildSessions.SweepRemovingAsync"/>): a record that cannot be removed is said to go with
    /// the run's journal when this agent removes it - right after, as a run is forgotten, or, of a crashed run's journal kept
    /// to be read, by the sweep that forgets it later - never left for a next command over the run.
    /// </summary>
    private async Task EndChildrenAsync(string nonce, bool sameBoot)
    {
        if (sameBoot)
        {
            _ = await _children.SweepRemovingAsync(_journal.DirectoryOf(nonce), $"the journal of the held run '{nonce}'", HostAgentProtocol.CommandName).ConfigureAwait(false);
        }
    }

    /// <summary>Ends a run whole (<see cref="EndChildrenAsync"/>), then removes its journal.</summary>
    private async Task ForgetAsync(string nonce, bool sameBoot)
    {
        await EndChildrenAsync(nonce, sameBoot).ConfigureAwait(false);
        RemoveJournal(nonce);
    }

    /// <summary>
    /// Waits while the process <paramref name="processId"/> runs - and, where <paramref name="over"/> is given, until it
    /// holds - told on the error stream as a wait of this agent's.
    /// </summary>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> ended the wait.</exception>
    private async Task WhileRunsAsync(int processId, string? stamp, string subject, TextWriter error, CancellationToken cancellationToken, Func<bool>? over = null)
    {
        var holder = new WaitHolder(processId, stamp, string.Create(CultureInfo.InvariantCulture, $"pid {processId}"));
        var waited = await Waits.WhileHeldAsync(
                _ => Task.FromResult(over?.Invoke() == true ? null : holder),
                _identity,
                new WaitWatch(subject, told => Say(error, $"{HostAgentProtocol.CommandName}: {told.Line()}"), Bound: null, _patience.Clock),
                cancellationToken)
            .ConfigureAwait(false);

        if (waited.Kind == WaitEndKind.Cancelled)
        {
            cancellationToken.ThrowIfCancellationRequested();
        }
    }

    /// <summary>
    /// Removes the journal of every run nothing serves any longer, so none is kept past the time its machine could come
    /// back for it, each run's keeper read as every reader reads it (<see cref="KeeperOf"/>): a keeper that ended - recorded
    /// by itself, or by the agent that started it - and whose journal nobody has written to for its hold - its end read by
    /// nobody - ended whole first; a held run's journal whose agent recorded it was starting a keeper, and none recorded since,
    /// once that agent has ended and nobody has written to it for its hold - the keeper may be starting within it, and finds
    /// it gone if it does, running nothing; at once, the journal of an agent that ended before it started any keeper -
    /// preparing a held run, or serving one not held, without removing it; at once, a journal that names no run
    /// (<see cref="HostRunJournal.NamesNoRun"/>) - removed only in part, or as its end was recorded - which no run is kept by;
    /// and a journal begun whose agent ended before it was in place (<see cref="HostRunJournal.Begun"/>), which no run was
    /// ever kept by: its keeper is started only once it is. Each record is read for the fields every build reads, each alone
    /// - a run's hold from its request (<see cref="HostRunJournal.Hold"/>), its keeper's process, stamp and boot, its agent's
    /// process and stamp and the keeper it starts - so a journal another build began is judged as any other; one kept because
    /// a record that decides it cannot be read even so - its hold, its agent's record, or, once its hold has passed, what tells
    /// its keeper - is said with why and where it is (<see cref="Unjudged"/>). One that cannot be removed is kept and said, as
    /// every removal of a journal is (<see cref="RemoveJournal"/>), and the next sweep removes it. Journals that cannot be
    /// listed are said, none removed, and the next sweep looks again: the sweep is the host's upkeep, never a failure of the
    /// run its agent serves - but for a journal, or the place they are kept, whose way leads past a place the walk could not
    /// see past, which is never taken for one that cannot be read, listed or removed: it is raised, naming the place
    /// (<see cref="UntoldPathException"/>). Every agent that serves a run sweeps once it has said it serves it and that run's record is in
    /// place - a relay once its journal is begun, or as it takes one up (<see cref="RelayAsync(HostAgentRequest, TextReader, TextWriter, TextWriter, CancellationToken)"/>),
    /// and an agent serving a run that is not held once it has recorded that it serves it (<see cref="Serving"/>) - so what
    /// an agent killed outright left goes with the next run served here, however long ago, and however many it left; what
    /// the sweep says then stands where the machine that asked reads, after the line that says the run is served.
    /// </summary>
    /// <exception cref="UntoldPathException">The way to the journals, or to one of them, leads past a place the walk could not see past.</exception>
    public async Task SweepAsync()
    {
        var now = _patience.Clock.GetUtcNow().UtcDateTime;

        if (Listed(_journal.Begun) is not { } begunNow)
        {
            return;
        }

        foreach (var begun in begunNow)
        {
            // Its agent, as its name names it whole: a later process given that id, or one of another boot, keeps nothing.
            if (!Lives(begun.Maker))
            {
                RemoveBegun(begun);
            }
        }

        if (Listed(_journal.Nonces) is not { } nonces)
        {
            return;
        }

        foreach (var nonce in nonces)
        {
            try
            {
                // Removed on a definite answer alone, its keeper read as every reader reads it: a record that cannot be read
                // - a keeper's, an agent's - leaves the journal to a later sweep, never taken for one that is not there, and
                // is said.
                switch (KeeperOf(nonce))
                {
                    case RunKeeper.Known { Process: var kept }:
                        var sameBoot = SameBoot(kept);

                        if ((!sameBoot || !Runs(kept)) && Untouched(nonce, now, unrequested: 0))
                        {
                            await ForgetAsync(nonce, sameBoot).ConfigureAwait(false);
                        }

                        break;

                    case RunKeeper.Starting { AgentLives: false }:
                        // Kept for its hold past the agent that was starting its keeper: that keeper may be starting within
                        // it still, and, once the journal is removed, finds it gone and runs nothing (Keep).
                        if (Untouched(nonce, now, unrequested: 0))
                        {
                            RemoveJournal(nonce);
                        }

                        break;

                    case RunKeeper.Agent { Lives: false }:
                        // Its agent ended before it started any keeper - preparing a held run, or serving one not held:
                        // nothing of the run runs, nor ever will.
                        RemoveJournal(nonce);
                        break;

                    case RunKeeper.Untold untold:
                        // Within its hold it is kept whatever its keeper: only past it is it kept for its keeper alone.
                        if (!untold.OfTheKeeper || Untouched(nonce, now, unrequested: 0))
                        {
                            Unjudged(nonce, untold.What, untold.Record, untold.Why);
                        }

                        break;

                    case RunKeeper.None:
                        if (Untouched(nonce, now, unrequested: null) || _journal.NamesNoRun(nonce))
                        {
                            RemoveJournal(nonce);
                        }

                        break;
                }
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                // Another agent removes it as this one reads it: the next sweep looks again. A removal that fails is said
                // where it is made (RemoveJournal).
            }
        }
    }

    /// <summary>
    /// What <paramref name="list"/> lists of the journals kept here, for the sweep; <see langword="null"/> where they cannot be
    /// listed, which is said where the host's upkeep is told, with why: none is removed, and the next sweep looks again.
    /// </summary>
    /// <exception cref="UntoldPathException">The way to them leads past a place the walk could not see past: never taken for journals that cannot be listed.</exception>
    private IReadOnlyList<T>? Listed<T>(Func<IReadOnlyList<T>> list)
    {
        try
        {
            return list();
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            _output.Warn(
                HostAgentProtocol.CommandName,
                $"the journals of the runs kept here could not be listed, so none was removed: {ex.Message.TrimEnd('.')}; the next sweep looks again");
            return null;
        }
    }

    /// <summary>
    /// Whether nobody has written to <paramref name="nonce"/>'s journal for the hold its request names, read alone
    /// (<see cref="HostRunJournal.Hold"/>); where it has no request, for <paramref name="unrequested"/> - never, where none is
    /// given. Never where its hold cannot be read: that is said, and the journal kept - a hold taken for none would remove an
    /// ended run's result inside its hold, and the run would be started again.
    /// </summary>
    /// <param name="nonce">The run's nonce.</param>
    /// <param name="now">The sweep's time.</param>
    /// <param name="unrequested">The hold, in seconds, of a journal that holds no request; <see langword="null"/> for none ever passing.</param>
    private bool Untouched(string nonce, DateTime now, int? unrequested)
    {
        var hold = _journal.Hold(nonce);

        if (hold is HoldRecord.Unreadable { Why: var why })
        {
            Unjudged(nonce, "how long its machine may come back for it", "its request's hold", why);
            return false;
        }

        var seconds = hold is HoldRecord.Read { Value.Seconds: var read } ? read : unrequested;

        return seconds is { } held && now - _journal.LastWrittenUtc(nonce) >= TimeSpan.FromSeconds(held);
    }

    /// <summary>
    /// Says, where the host's upkeep is told, that <paramref name="nonce"/>'s journal is kept since what decides it -
    /// <paramref name="untold"/> - cannot be told, <paramref name="record"/> unreadable for <paramref name="why"/>: the one
    /// saying of a journal the sweep cannot judge, naming where it is, which may be removed once nothing of its run runs, so a
    /// record no build will ever read again is never kept with no word.
    /// </summary>
    private void Unjudged(string nonce, string untold, string record, string why)
        => _output.Warn(
            HostAgentProtocol.CommandName,
            $"the journal of the run '{nonce}', '{_journal.DirectoryOf(nonce)}', is kept: {untold} cannot be told - {record} could not be read: {ReportText.Clause(why)}; it may be removed once nothing of that run runs");

    /// <summary>
    /// Removes <paramref name="nonce"/>'s journal - the one removal of a journal here, whoever asks it: a run forgotten, one
    /// refused or left before it started, one not held once served, the sweep's. One that cannot be removed whole - a file of
    /// it held elsewhere, or refused for anything else - is kept, what was removed before staying removed, and said, where
    /// the host's upkeep is told, with where it is and why: never a defect of what this agent was doing, which goes on as it
    /// would have. The sweep removes it later, once nothing of that run runs (<see cref="SweepAsync"/>).
    /// </summary>
    private void RemoveJournal(string nonce)
        => Removing(nonce, _journal.DirectoryOf(nonce), () => _journal.Remove(nonce), "once nothing of that run runs");

    /// <summary>
    /// Removes a journal being begun (<see cref="HostRunJournal.RemoveBegun"/>) as every journal is removed
    /// (<see cref="Removing"/>): one that cannot be removed is kept, said, and removed by the sweep once its agent has ended.
    /// </summary>
    private void RemoveBegun(HostRunBegun begun)
        => Removing(begun.Nonce, begun.Directory, () => _journal.RemoveBegun(begun), "once the agent that began it has ended");

    /// <summary>
    /// The one removal of a journal (<see cref="RemoveJournal"/>, <see cref="RemoveBegun"/>): <paramref name="remove"/>, and
    /// where it cannot remove the journal whole, the journal kept and said - where it is, why, and that the sweep removes it
    /// <paramref name="once"/> - never raised, but where its way leads past a place the walk could not see past.
    /// </summary>
    /// <exception cref="UntoldPathException">The way to the journal leads past a place the walk could not see past: never taken for one that could not be removed.</exception>
    private void Removing(string nonce, string directory, Action remove, string once)
    {
        try
        {
            remove();
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            _output.Warn(
                HostAgentProtocol.CommandName,
                $"the journal of the run '{nonce}', '{directory}', is kept: it could not be removed: {ex.Message.TrimEnd('.')}; the host's sweep removes it {once}");
        }
    }

    /// <summary>
    /// Ends this connection where a journal kept here fails it - a record or stream that cannot be read, a stop that cannot
    /// be written - saying what of it and why: with no report, the host unavailable, so the next try finds how the run
    /// stands - or, the journal failing it too, the machine's tries are spent.
    /// </summary>
    private async Task<int> JournalFailedAsync(TextWriter error, JournalFailedException failed)
    {
        _ = await SaidAsync(error, $"{HostAgentProtocol.CommandName}: {failed.Message}").ConfigureAwait(false);
        return HarnessExit.HostUnavailable;
    }

    /// <summary>
    /// The host's journal failing what decides whether a run runs, or may be started: a record there and unreadable - the
    /// run's own, a stream of its (<see cref="NextOf"/>), or an earlier run's record this one may have to stop first - the
    /// stop of an earlier run that cannot be written, the run's own journal that cannot be begun, its input that cannot take
    /// the machine's back, or the record of the keeper this agent starts that cannot be written - or a keeper, the run's or an
    /// earlier run's, that may be starting, recorded so and not by itself yet (<see cref="KeeperOf"/>). No answer is given
    /// from it - neither gone nor running, nor started beside a run that may
    /// still run in its copy - and the connection asking ends (<see cref="JournalFailedAsync"/>), saying the message: the
    /// host's file failure, which the machine tries again as it does a lost connection, never a defect. So too a keeper's
    /// own, as it takes its run up (<see cref="Keep"/>): it ends as the host's file failure (<see cref="HostAgentService.KeepAsync"/>),
    /// nothing of the run run, never its defect - so the run is found gone, and started again, but where its way out then
    /// meets a defect, recorded crashed where the journal can still take it (<see cref="HostAgentService.KeepAsync"/>).
    /// </summary>
    /// <param name="message">What failed, and why, as the agent's line says it.</param>
    internal sealed class JournalFailedException(string message) : Exception(message)
    {
        /// <summary>
        /// The stop of <paramref name="earlier"/>, decided before the run asked starts, that cannot be written into its input
        /// for anything but its journal having gone: the run asked is not started beside it.
        /// </summary>
        /// <param name="earlier">The earlier run's nonce.</param>
        /// <param name="why">Why it cannot be written, as a clause says it.</param>
        public static JournalFailedException OfAStop(string earlier, string why)
            => new($"the earlier run '{earlier}' held here could not be told to stop - its input could not be written: {why} - so this run is not started beside it, and the next try asks again");

        /// <summary>The run's own journal, which could not be begun: nothing of the run is started, and the next try asks again.</summary>
        /// <param name="why">Why it could not be begun, as a clause says it.</param>
        public static JournalFailedException OfItsBeginning(string why)
            => new($"the run's journal could not be begun here - {why} - so the run is not started, and the next try asks again");

        /// <summary>A record, or a stream, of the run's own journal.</summary>
        /// <param name="why">Why it cannot be read, as a clause says it.</param>
        public static JournalFailedException OfTheRun(string why)
            => new($"the run's journal could not be read here - {why} - so this connection ends, and the next finds how the run stands");

        /// <summary>The run's input, which could not take the machine's back as the run was taken up.</summary>
        /// <param name="why">Why it could not be written, as a clause says it.</param>
        public static JournalFailedException OfItsInput(string why)
            => new($"the run's input could not be written here - {why} - so this connection ends, and the next finds how the run stands");

        /// <summary>
        /// The record of the agent that began the run's journal, which could not take that it starts the run's keeper: none is
        /// started, and the next try asks again.
        /// </summary>
        /// <param name="why">Why it could not be written, as a clause says it.</param>
        public static JournalFailedException OfItsKeepersStart(string why)
            => new($"the run's keeper could not be recorded as starting here - {why} - so it is not started, and the next try asks again");

        /// <summary>
        /// The record of the agent that began the run's journal, which could not take the keeper it started: the keeper runs,
        /// and records itself as it takes the run up, so the run is untold until it has.
        /// </summary>
        /// <param name="keeper">The keeper's process.</param>
        /// <param name="why">Why it could not be written, as a clause says it.</param>
        public static JournalFailedException OfItsStartedKeeper(int keeper, string why)
            => new(string.Create(CultureInfo.InvariantCulture, $"the run's keeper (pid {keeper}) was started here, and could not be recorded as such - {why} - so this connection ends, and the next finds how the run stands"));

        /// <summary>
        /// The run's keeper, recorded as starting by the agent that began its journal and not by itself yet: whether it runs
        /// cannot be told until it has - never gone, nor waited for.
        /// </summary>
        public static JournalFailedException OfAKeeperStarting()
            => new("the run's keeper may be starting here, and has not recorded itself yet, so how the run stands cannot be told - this connection ends, and the next finds how the run stands");

        /// <summary>
        /// The journal of <paramref name="nonce"/>'s run, which could not take its keeper's record, or open its streams, as
        /// the keeper took the run up: nothing of the run is run, and the next try finds it gone.
        /// </summary>
        /// <param name="nonce">The run's nonce.</param>
        /// <param name="why">Why, as a clause says it.</param>
        public static JournalFailedException OfItsTakingUp(string nonce, string why)
            => new($"the held run '{nonce}' could not be taken up here - its journal could not take its keeper: {why} - so it is not run, and the next try finds it gone");

        /// <summary>
        /// What of <paramref name="earlier"/>'s journal cannot be told, where whether the run asked stops it first
        /// (<see cref="Stoppable"/>) turns on it - a record that cannot be read, or a keeper that may be starting: the run asked
        /// is not started beside it - said with where the journal is, which may be removed once nothing of that run runs, so a
        /// record no build will ever read again is never a refusal with no end.
        /// </summary>
        /// <param name="journal">The earlier run's journal: its directory.</param>
        /// <param name="earlier">The earlier run's nonce.</param>
        /// <param name="untold">What cannot be told of it, and why, as a clause says it.</param>
        public static JournalFailedException OfAnEarlierRun(string journal, string earlier, string untold)
            => new($"whether the earlier run '{earlier}' held here must stop before this one starts cannot be told - {untold} - so this run is not started beside it, and the next try asks again; its journal, '{journal}', may be removed once nothing of that run runs");
    }

    /// <summary>
    /// Writes <paramref name="line"/>, a line of this agent's own, as the machine that asked is told it - the host's home
    /// written as <c>~</c> (<see cref="IHarnessOutput.Shown"/>), as every line a host tells another machine is - and flushes
    /// it.
    /// </summary>
    private async Task SayAsync(TextWriter to, string line)
    {
        await to.WriteLineAsync(_output.Shown(line)).ConfigureAwait(false);
        await to.FlushAsync(CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>
    /// Writes <paramref name="line"/>, as <see cref="SayAsync"/> does, where a wait tells it: to nobody, where the machine that
    /// asked has gone.
    /// </summary>
    private void Say(TextWriter to, string line)
    {
        try
        {
            to.WriteLine(_output.Shown(line));
            to.Flush();
        }
        catch (Exception ex) when (AskerGone(ex))
        {
            // Nobody reads it: the wait goes on, and ends as its machine's leaving ends it.
        }
    }

    /// <summary>Removes a run's record once its agent has served it, as every journal is removed (<see cref="RemoveJournal"/>).</summary>
    private sealed class Removed(HostHeldRuns runs, string nonce) : IDisposable
    {
        public void Dispose() => runs.RemoveJournal(nonce);
    }
}

/// <summary>
/// A keeper's hold of the held run it serves (<see cref="HostHeldRuns.Keep"/>): the run's request, the writers of its streams
/// - written whole lines at a time, each line's end the last of it written - the reader of its input, and the scope the
/// run's children are recorded under. Disposed as the keeper ends, which ends any line left unended, and closes each stream's
/// file whatever the other's met.
/// </summary>
/// <param name="request">The run's request.</param>
/// <param name="output">The writer of the run's standard output.</param>
/// <param name="error">The writer of the run's standard error.</param>
/// <param name="input">The reader of the run's input.</param>
/// <param name="scope">What the run's children are started under.</param>
public sealed class HostRunKept(HostAgentRequest request, TextWriter output, TextWriter error, HostRunLines input, ProcessScope scope) : IDisposable
{
    /// <summary>The run's request.</summary>
    public HostAgentRequest Request => request;

    /// <summary>The writer of the run's standard output.</summary>
    public TextWriter Output => output;

    /// <summary>The writer of the run's standard error.</summary>
    public TextWriter Error => error;

    /// <summary>The reader of the run's input: each whole line the relays appended, in turn.</summary>
    public HostRunLines Input => input;

    /// <summary>What the run's children are started under.</summary>
    public ProcessScope Scope => scope;

    /// <inheritdoc/>
    public void Dispose() => EachPart.Done(output.Dispose, error.Dispose);
}

/// <summary>
/// What an agent relaying a held run reads on the input of the machine that asked, from the moment it read the request: every
/// line but the run's acknowledgement, in order, for the run's input; and whether that machine stopped the run, acknowledged
/// its end, or left - its input ended or could no longer be read, or its beat fell silent, by the one rule an agent serving
/// any request reads a beat by (<see cref="HostAgentPatience.SilentAsync"/>). A stop or a leaving cancels <see cref="Left"/>,
/// which ends every wait of the agent's at once.
/// </summary>
internal sealed class RelayInput : IDisposable
{
    private readonly Channel<string> _lines = Channel.CreateUnbounded<string>();
    private readonly CancellationTokenSource _left = new();
    private readonly CancellationTokenSource _reading = new();
    private readonly TaskCompletionSource _over = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TimeProvider _clock;
    private long _heard;
    private volatile bool _ended;
    private volatile bool _acked;
    private volatile bool _stopped;

    /// <summary>Begins reading <paramref name="input"/>, and watching its beat where it writes one.</summary>
    /// <param name="input">The input of the machine that asked, past its request.</param>
    /// <param name="nonce">The run's nonce, which its stop and its acknowledgement carry.</param>
    /// <param name="silence">The silence its beat lets pass (<see cref="HostAgentPatience.SilenceOf"/>); <see langword="null"/> where it writes none.</param>
    /// <param name="patience">The clock the beat is counted by, and how the looks at it pass.</param>
    public RelayInput(TextReader input, string nonce, TimeSpan? silence, HostAgentPatience patience)
    {
        _clock = patience.Clock;
        _heard = _clock.GetTimestamp();
        _ = ReadAsync(input, nonce);

        if (silence is { } beat)
        {
            _ = WatchAsync(beat, patience);
        }
    }

    /// <summary>
    /// Every line read before the acknowledgement, in order: the run's input, a stop among it. Ends once nothing more is
    /// read - the acknowledgement read, after which nothing is the run's.
    /// </summary>
    public ChannelReader<string> Lines => _lines.Reader;

    /// <summary>Cancelled once the machine that asked stopped the run, or left.</summary>
    public CancellationToken Left => _left.Token;

    /// <summary>Whether the machine that asked wrote the run's stop.</summary>
    public bool Stopped => _stopped;

    /// <summary>Whether the machine that asked left - its input ended, or its beat fell silent - or the relaying is over.</summary>
    public bool Ended => _ended;

    /// <summary>Whether the machine that asked acknowledged the run's end.</summary>
    public bool Acked => _acked;

    /// <summary>Once nothing more is read, or the run's end was acknowledged.</summary>
    /// <param name="cancellationToken">Ends the wait.</param>
    public Task EndedOrAckedAsync(CancellationToken cancellationToken) => _over.Task.WaitAsync(cancellationToken);

    /// <inheritdoc/>
    public void Dispose()
    {
        Close();
        _reading.Cancel();
        _reading.Dispose();
        _left.Dispose();
    }

    private async Task ReadAsync(TextReader input, string nonce)
    {
        try
        {
            while (await input.ReadLineAsync(_reading.Token).ConfigureAwait(false) is { } line)
            {
                Volatile.Write(ref _heard, _clock.GetTimestamp());

                var control = HostAgentProtocol.TryReadControlLine(line, nonce, out var word);

                if (control && word == HostRunControl.Ack)
                {
                    // The run's end was read: nothing after it is the run's, and the relaying ends as it is taken.
                    _acked = true;
                    _lines.Writer.TryComplete();
                    _over.TrySetResult();
                    return;
                }

                _lines.Writer.TryWrite(line);

                if (control && word == HostRunControl.Stop)
                {
                    _stopped = true;
                    Leave();
                }
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || KnownCauses.Stop(ex) || ex is ObjectDisposedException)
        {
            // Input that can no longer be read has ended as surely as input that was closed; and the relaying may be over.
        }

        Close();
    }

    private async Task WatchAsync(TimeSpan silence, HostAgentPatience patience)
    {
        if (await patience.SilentAsync(silence, () => Volatile.Read(ref _heard), _reading.Token).ConfigureAwait(false))
        {
            Close();
        }
    }

    /// <summary>
    /// The relaying is over - the machine that asked left, or this agent let it go: what was read is kept for the run's input,
    /// and nothing more is read.
    /// </summary>
    public void Close()
    {
        _ended = true;
        _lines.Writer.TryComplete();
        _over.TrySetResult();
        Leave();
    }

    private void Leave()
    {
        try
        {
            _left.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Read once the relaying was over.
        }
    }
}
