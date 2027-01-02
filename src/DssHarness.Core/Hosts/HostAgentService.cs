using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Waiting;

namespace DssHarness.Core.Hosts;

/// <summary>
/// Serves what another DssHarness asks of this machine: which build this is and what the machine
/// is, or to run one of this build's own commands in a directory here. Reached only through
/// <see cref="HostAgentProtocol.CommandName"/>, with the request on standard input.
/// </summary>
/// <remarks>
/// What a run request starts never outlives the machine that asked for it, but for a run asked with a hold of its own, which
/// outlives it by that hold alone (below). That machine has gone when the input it holds
/// open ends, when that input cannot be read, or when it stops writing the beat its request said it would write - the
/// one sign that needs nothing of whatever carries the input in between. What the request started is then cancelled and
/// waited for while anything it started still runs, however long that takes to stop; once nothing does and it still has
/// not answered - it reads what something its child left behind holds open, or writes a line nobody reads - the agent
/// ends its processes and itself, as it does where the agent is itself stopped meanwhile. A command past its point of no
/// return is waited for to its end. A hold is no run request: the process that holds a host awake between commands is
/// started to outlast the request that asked for it, and ends on its own seconds. A run asked for with a hold of its own
/// (<see cref="HostAgentRequest.HoldSeconds"/>) is served by a keeper apart from the connection (<see cref="KeepAsync"/>,
/// <see cref="HostHeldRuns"/>): it outlives a connection that ends by that hold alone, so the machine that asked can take
/// it up again, and is stopped as any other once that machine has not come back within it.
/// </remarks>
public sealed class HostAgentService(
    IHostPlatform platform,
    IToolIdentityProvider identity,
    EmulatorProbe emulatorProbe,
    DeveloperEnvironmentProbe developerEnvironmentProbe,
    DeveloperEnvironmentProvider developerEnvironments,
    IFileSystem fileSystem,
    ProgramFloors programFloors,
    KeepAwake keepAwake,
    HoldAwakeStore holds,
    IDetachedProcessLauncher launcher,
    HomeShorthand home,
    IHostAgentLastResort lastResort,
    Configuration.MachineSettingsFile machineSettings,
    HostAgentPatience? patience = null,
    HostHeldRuns? held = null,
    MachineDispatchQueue? queue = null) : DssHarness.Core.Application.IUseCase
{
    private readonly IHostPlatform _platform = platform;
    private readonly IToolIdentityProvider _identity = identity;
    private readonly EmulatorProbe _emulatorProbe = emulatorProbe;
    private readonly DeveloperEnvironmentProbe _developerEnvironmentProbe = developerEnvironmentProbe;
    private readonly DeveloperEnvironmentProvider _developerEnvironments = developerEnvironments;
    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly ProgramFloors _programFloors = programFloors;
    private readonly KeepAwake _keepAwake = keepAwake;
    private readonly HoldAwakeStore _holds = holds;
    private readonly IDetachedProcessLauncher _launcher = launcher;
    private readonly HomeShorthand _home = home;
    private readonly IHostAgentLastResort _lastResort = lastResort;
    private readonly Configuration.MachineSettingsFile _machineSettings = machineSettings;
    private readonly HostAgentPatience _patience = patience ?? new HostAgentPatience();
    private readonly HostPlaces _places = new(fileSystem, platform);

    /// <summary>The held runs this host keeps, and relays; <see langword="null"/> where it keeps none, and refuses a request for one.</summary>
    private readonly HostHeldRuns? _held = held;

    /// <summary>This machine's dispatch queue, whose heavy legs it answers; <see langword="null"/> where it answers none.</summary>
    private readonly MachineDispatchQueue? _queue = queue;

    /// <summary>The heavy legs that stand on this machine, as this machine answers them to itself; <see langword="null"/> where it keeps none.</summary>
    public HeavyLine? HeavyLine() => _queue?.HeavyLine();

    /// <summary>
    /// What this machine's settings file says, as this machine answers it to itself: its path as it is, never with its home
    /// as <c>~</c> - which <see cref="Told(HostAgentInfo)"/> writes it as for another machine.
    /// </summary>
    public Configuration.MachineSettingsAnswer MachineSettings() => _machineSettings.Answer(path => path);

    /// <summary>Reads one request from <paramref name="input"/> and serves it.</summary>
    /// <param name="input">
    /// Where the request is read from: one line, after which the input stays open while the request is
    /// served. What the command asks the machine that asked is answered there. Its end means that machine has gone, and
    /// cancels what the request started; so does a run request's beat falling silent on it.
    /// </param>
    /// <param name="output">Where an info answer is written.</param>
    /// <param name="error">Where a refused request is explained, and where a run request's completion line is written.</param>
    /// <param name="run">
    /// Runs a DssHarness command line with the given directory as the current one, with what the machine that asked
    /// says of it beside the line, until it finishes or the token is cancelled, and returns its exit code. Supplied by
    /// the program, which is the only place that holds the command line parser.
    /// </param>
    /// <param name="cancellationToken">Stops serving.</param>
    /// <returns>The exit code this process reports.</returns>
    public async Task<int> ServeAsync(
        TextReader input,
        TextWriter output,
        TextWriter error,
        Func<string, string[], Dispatch, CancellationToken, Task<int>> run,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(run);

        var line = await input.ReadLineAsync(cancellationToken).ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(line))
        {
            return await RefuseAsync(error, HarnessExit.UsageError, "the request is empty").ConfigureAwait(false);
        }

        var (request, refused) = Read(line);

        if (request is null)
        {
            return await RefuseAsync(error, HarnessExit.UsageError, refused).ConfigureAwait(false);
        }

        // A held run, and a request to take one up again, are relayed from the run's journal: the run's keeper serves it
        // apart from this connection, so it goes on when the connection ends, and what is heard here is appended there.
        if (request.Kind == HostAgentRequestKind.Resume || request is { Kind: HostAgentRequestKind.Run, HoldSeconds: > 0 })
        {
            if (_held is null)
            {
                return await RefuseAsync(error, HarnessExit.UsageError, "this host keeps no held runs").ConfigureAwait(false);
            }

            return await _held.RelayAsync(request, input, output, error, cancellationToken).ConfigureAwait(false);
        }

        // The machine that asked holds its end open while the request is served, so the end of the input means
        // it has gone: its ssh or wsl.exe was stopped, or the connection dropped. What the request started is
        // then cancelled, rather than left running where nobody waits for it. An input that never ends says
        // nothing, so a run request is cancelled as well once the beat it said it would write has stopped.
        using var abandoned = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using var served = new CancellationTokenSource();
        var heard = new StrongBox<long>(_patience.Clock.GetTimestamp());
        var answers = new HostAnswers();
        var asker = new Asker(request.Nonce, new Gone(abandoned, request.Kind == HostAgentRequestKind.Run ? error : null), answers, request.Further);

        _ = WatchInputAsync(input, asker, heard, _patience.Clock);

        if (request.Kind == HostAgentRequestKind.Run && _patience.SilenceOf(request) is { } silence)
        {
            _ = WatchBeatAsync(silence, heard, asker, _patience, served.Token);
        }

        try
        {
            await using var connection = new Connection();

            while (true)
            {
                var exitCode = await ServeAsync(request, answers, output, error, run, asker.Serving, connection, abandoned.Token, cancellationToken).ConfigureAwait(false);

                // Its machine asks nothing more on this input, or has gone since: this one's end is this process's.
                if (!request.Further || asker.Serving.Ending || await asker.NextAsync(cancellationToken).ConfigureAwait(false) is not { } further)
                {
                    return exitCode;
                }

                (request, refused) = Read(further);

                // One that cannot be read says no nonce its refusal could be marked with, so its machine would wait for its end
                // for ever: the connection ends with it, which that machine hears.
                if (request is null)
                {
                    return await RefuseAsync(error, HarnessExit.UsageError, refused).ConfigureAwait(false);
                }

                // Each is served by services of its own, made for its command, as the first is. What a process keeps beside them
                // was looked through for the operations of a sync alone, so nothing else is served after another.
                if (request is not { Kind: HostAgentRequestKind.Run, HoldSeconds: 0, Arguments: [{ Text: Sync.SyncServe.CommandName }, ..] })
                {
                    return await RefuseAsync(error, HarnessExit.UsageError, $"a further request on a connection is one of a sync's operations ('{Sync.SyncServe.CommandName}'), which this is not").ConfigureAwait(false);
                }

                if (!asker.Asks(request.Nonce, new Gone(abandoned, error)))
                {
                    return exitCode;
                }
            }
        }
        finally
        {
            // Nothing is said, or cancelled, for a request already answered.
            asker.Serving.Served();
            await served.CancelAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// The request <paramref name="line"/> holds, read by the one reading of a request - the first on an input and each further
    /// one alike (<see cref="HostAgentRequest.Further"/>) - or why it is refused.
    /// </summary>
    /// <param name="line">The line, never empty.</param>
    private (HostAgentRequest? Request, string Refused) Read(string line)
    {
        // The protocol is read on its own first, so a request from a build that shapes requests differently is
        // refused as exactly that, rather than as whichever of its fields this build happens not to know.
        if (!TryReadProtocol(line, out var protocol, out var problem))
        {
            return (null, $"the request is not valid: {problem}");
        }

        if (protocol != HostAgentProtocol.Version)
        {
            return (null, $"the request speaks protocol {protocol}, and {ToolPackage.Id} {_identity.Current.Version} on this host speaks {HostAgentProtocol.Version}");
        }

        HostAgentRequest? request;

        try
        {
            request = JsonSerializer.Deserialize<HostAgentRequest>(line, HostAgentProtocol.JsonOptions);
        }
        catch (JsonException ex)
        {
            return (null, $"the request is not valid: {JsonRefusal.Said(ex).TrimEnd().TrimEnd('.')}");
        }

        if (request is null)
        {
            return (null, "the request is empty");
        }

        // A beat no machine writes, every so many seconds below none: refused, where watched for it would be a silence that
        // has passed before it began, and the run cancelled at once. Any count of seconds from one up is a beat a host
        // watches for, however long: the silence it lets pass is a span of time that holds any count of them, waited in
        // looks that each fit a timer (WatchBeatAsync).
        if (request.BeatSeconds < 0)
        {
            return (null, $"the request says its asker writes a beat every {request.BeatSeconds.ToString(CultureInfo.InvariantCulture)} s, and a host counts "
                + "one of 0, for none, or of a second or more");
        }

        // A hold below none is refused as a beat below none is: held for it, a run would be stopped before its connection
        // ended. Any count of seconds from one up is a hold a keeper keeps, watched in looks of its own (WatchHeldAsync).
        if (request.HoldSeconds < 0)
        {
            return (null, $"the request asks for its run to be held {request.HoldSeconds.ToString(CultureInfo.InvariantCulture)} s once its connection ends, and a "
                + "host holds one 0 s, for not held, or a second or more");
        }

        // What is no request's of its kind is refused, never ignored: served without it, the request would be one its machine
        // did not mean (HostAgentRequest.Problem).
        if (request.Problem() is { } stray)
        {
            return (null, stray);
        }

        return (request, string.Empty);
    }

    /// <summary>Serves <paramref name="request"/>, once it is read and its input is watched.</summary>
    private async Task<int> ServeAsync(
        HostAgentRequest request,
        HostAnswers answers,
        TextWriter output,
        TextWriter error,
        Func<string, string[], Dispatch, CancellationToken, Task<int>> run,
        Gone gone,
        Connection connection,
        CancellationToken abandoned,
        CancellationToken cancellationToken)
    {
        if (request.Kind == HostAgentRequestKind.Info)
        {
            // Marked as a run request's output is, and for the same reason: an inspection that fails quotes
            // what the host said into that host's reason, which reaches the reader, --json and every leg
            // reported unavailable. Without the marker that quotation is whatever reached the streams ahead
            // of the agent (see HostAgentProtocol.StartedLine). A request from a build that sends no nonce is answered all the same, unmarked.
            if (!string.IsNullOrWhiteSpace(request.Nonce))
            {
                await WriteStartedAsync(output, error, request.Nonce).ConfigureAwait(false);
            }

            var info = await DescribeAsync(
                    request.Emulators,
                    request.DeveloperEnvironments,
                    request.Programs,
                    request.ToolSearchDirectories,
                    request.Floors,
                    new RoomQuestions(request.SpaceAt, request.Builds),
                    request.InDeveloperEnvironments,
                    abandoned)
                .ConfigureAwait(false);
            await output.WriteLineAsync(JsonSerializer.Serialize(Told(info), HostAgentProtocol.JsonOptions)).ConfigureAwait(false);
            await output.FlushAsync(cancellationToken).ConfigureAwait(false);
            return HarnessExit.Success;
        }

        if (request.Kind == HostAgentRequestKind.Hold)
        {
            return await HoldAsync(request, output, error).ConfigureAwait(false);
        }

        // A run that is not held is recorded while it is served, so a machine that lost the connection to it and asks to
        // take it up is answered gone only once this agent has ended - and, with it, what the run started. Once it is
        // recorded and said served, the journals nothing serves any longer are swept, as a held run's relay sweeps them
        // (HostHeldRuns.SweepAsync): what an agent killed outright left goes with the next run served here. The first request
        // of a connection is recorded for all of them, until the last is served: their machine asks after that one.
        Func<Task>? swept = null;

        if (_held is not null && !connection.Recorded && HostRunJournal.IsNonce(request.Nonce))
        {
            try
            {
                connection.Record(_held.Serving(request.Nonce, cancellationToken));
                swept = _held.SweepAsync;
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                return await RefuseAsync(error, HarnessExit.HostUnavailable, $"this host could not record the run it serves: {ex.Message.TrimEnd('.')}").ConfigureAwait(false);
            }
        }

        return await WithinTheUnwindAsync(
                RunAsync(request, answers, output, error, run, gone, abandoned, swept: swept, connection: connection),
                request,
                error,
                gone,
                abandoned,
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Serves the held run <paramref name="nonce"/> names as its keeper (<see cref="HostAgentProtocol.KeeperCommandName"/>),
    /// started detached by the agent its request reached: the run's streams written to its journal, line by line, for each
    /// agent that relays it, and its input read from there - the beat, the answers and the stop of the machine that asked,
    /// and each relay's away and back.
    /// </summary>
    /// <remarks>
    /// The run is stopped, as a run whose machine has gone is stopped, only once that machine has been away for the run's
    /// hold (<see cref="HostAgentRequest.HoldSeconds"/>): from the away its relay wrote as its connection ended, or, where
    /// no relay could write one, from the end of the silence its beat lets pass. A stop it writes stops the run at once. A
    /// run stopped once nobody came back for it, or by a signal of this host's, is recorded abandoned, and one whose keeper's
    /// end means a defect's code (70) recorded crashed - by the one rule of which failures are
    /// (<see cref="HostRunRecorder.RecordsAsItsDefect"/>): a defect as it is met - a failure of the keeper's own raised in
    /// that code among them (<see cref="KnownCauses.Meaning"/>) - its serving's before its way out runs - so the next agent
    /// asked for it answers it as it is. Any other failure of its serving records nothing - its journal unable to take
    /// the keeper up, its streams failing - so the run is found gone and started again, but where its way out then meets a
    /// defect, recorded crashed as below where its journal can still take it: the run is then that defect, never started
    /// again; where it cannot - removed, or refusing that record too - nothing is recorded, and the run is found gone and
    /// started again (<see cref="HostRunRecorder.Crash(string)"/>). Where the journal cannot take
    /// the record of the stop, or a defect is met making it, the stop is no result of the run's - the run stopped all the
    /// same: the keeper's defect is recorded crashed in its place, where the journal can take that, the record's failure said
    /// on the run's error stream (<see cref="HostAgentProtocol.UnrecordedStopLine"/>) and raised, a defect as the defect it
    /// is. As it ends, the console is put back and the run's streams
    /// let go of, each whatever the other met, and what either met is said beside what ended the keeper or what the run
    /// answered, never in its place (<see cref="EachPart.AfterAsync"/>); a defect met so is recorded crashed however the serving
    /// ended - its run answered, which the machine that asked says beside what the run came to, stopped, or its journal failing
    /// - where its journal can still take it, else nothing is recorded: a run that answered and recorded no stop is read by its
    /// completion line; a stopped one, and any other, is found gone and started again - but where a defect is recorded already,
    /// which stands, and raised as it is, for no answer hides one.
    /// A place the walk cannot see past, or a defect, met as a defect is recorded, is raised beside the defect, never in its place
    /// (<see cref="HostRunRecorder.Crash(Exception)"/>).
    /// Any other failure met so is recorded nowhere: the run's end is its completion line, or what ended its serving. The
    /// keeper's end whole is recorded where it means a defect's code and no defect stands recorded - a defect's record its
    /// journal refused as it was met among it - once the way out is done, in the words the keeper ends in.
    /// </remarks>
    /// <param name="nonce">The held run's nonce.</param>
    /// <param name="console">
    /// Points the process's console at the writers given: the run's streams while it is served, so what the command a run
    /// request names writes reaches the journal; nothing once it is over.
    /// </param>
    /// <param name="run">Runs a DssHarness command line, as <see cref="ServeAsync(TextReader, TextWriter, TextWriter, Func{string, string[], Dispatch, CancellationToken, Task{int}}, CancellationToken)"/> runs it.</param>
    /// <param name="cancellationToken">This host's own stop of the keeper.</param>
    /// <returns>The exit code of the run's command.</returns>
    /// <exception cref="HarnessException">
    /// The console could not be put back, or the run's streams be let go of: what was met said after the run's own end, in that
    /// end's code where the run did not succeed, else in the code of what was met. Or no such run is kept on this
    /// host, or its request cannot be read; or, the host unavailable, its journal cannot take the keeper's record or open its
    /// streams - the host's file failure, never recorded as the keeper's defect, so the run is found gone and started again,
    /// but where its way out then meets a defect, recorded crashed where its journal can still take it (see the remarks). Or
    /// the run's journal could not take the record of its stop, nor the defect in its place past a place the walk cannot see
    /// past: the record's failure with the place beside it, refused (13) (<see cref="HostRunRecorder.Abandon"/>).
    /// </exception>
    /// <exception cref="IOException">
    /// The run's journal could not take the record of its stop; or a stream of the run failed as it was served - the keeper's
    /// own file failure, never recorded as its defect, so the run is found gone and started again.
    /// </exception>
    /// <exception cref="UnauthorizedAccessException">
    /// The run's journal could not take the record of its stop; or a stream of the run failed as it was served, as above.
    /// </exception>
    /// <exception cref="Exception">
    /// A defect the keeper met serving the run, or on its way out, or making the record of its stop - recorded as its defect
    /// where its journal can take it, and raised as it came.
    /// </exception>
    /// <exception cref="AggregateException">
    /// A defect met making the record of the run's stop whose own record failed, or the defect recorded in that record's place
    /// that met a defect: the two raised together, read as the defect they are (<see cref="HostRunRecorder.Abandon"/>).
    /// </exception>
    public async Task<int> KeepAsync(
        string nonce,
        Action<TextWriter, TextWriter> console,
        Func<string, string[], Dispatch, CancellationToken, Task<int>> run,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(console);
        ArgumentNullException.ThrowIfNull(run);

        var held = _held ?? throw new HarnessException(HarnessExit.UsageError, "this host keeps no held runs");
        HostRunKept? kept = null;

        // The one recorder of how the run ended, by what this keeper knows of it (HostRunRecorder): a defect it records stands.
        var recorder = held.Recorder(nonce);

        // A defect on any thread of this process's - which ends it, past every catch here - recorded whole first, where the
        // next agent asked for the run reads it: the run is then its keeper's defect, never a machine's to start again, where
        // its journal can still take it; else nothing is recorded: a run that answered and recorded no stop is read by its
        // completion line; a stopped one, and any other, is found gone and started again.
        using var defects = held.RecordsDefects(recorder);

        try
        {
            return await EachPart.AfterAsync(ServedAsync, AnsweredBeside, WayOut).ConfigureAwait(false);
        }
        catch (Exception end) when (HostRunRecorder.RecordsAsItsDefect(end))
        {
            // The keeper's end whole, recorded as its defect where it ends the keeper in a defect's code - a defect whose record
            // its journal refused as it was met, above all - but where a defect stands recorded already, which stands.
            recorder.Crash(end);
            throw;
        }

        // The console put back and the run's streams let go of, each whatever the other met (EachPart.Met): a defect either
        // met recorded crashed, as one the serving met is, however the serving ended - its run answered, stopped, or its
        // journal failing, none of which records anything a later agent reads as the keeper's end - where its journal can still
        // take it, else nothing is recorded - a run that answered and recorded no stop read by its completion line, a stopped
        // one and any other found gone and started again; a defect recorded before standing (HostRunRecorder.Crash); the
        // keeper's own error stream is read by nobody once its run is over.
        void WayOut()
        {
            if (EachPart.Met(null, () => console(TextWriter.Null, TextWriter.Null), () => kept?.Dispose()) is not { } met)
            {
                return;
            }

            if (HostRunRecorder.RecordsAsItsDefect(met))
            {
                recorder.Crash(met);
            }

            ExceptionDispatchInfo.Throw(met);
        }

        // What the way out met once the run answered: raised as it came where no answer takes it - a defect, recorded already
        // (WayOut), above all; said after the run's own end otherwise, in that end's code where the run did not succeed, else in
        // what was met's own.
        int AnsweredBeside(int code, Exception met)
        {
            if (!KnownCauses.UnplacedOrPlace(met))
            {
                ExceptionDispatchInfo.Throw(met);
            }

            var ended = KnownCauses.MetOnTheWayOut(new CommandOutcome(code, $"The held run '{nonce}' ended with {code.ToString(CultureInfo.InvariantCulture)}."), met);
            throw new HarnessException(ended.ExitCode, ended.Message, met);
        }

        async Task<int> ServedAsync()
        {
            try
            {
                // A journal the keeper cannot take up - its request unreadable, raised in a defect's code - is its defect too.
                var keeping = held.Keep(nonce);
                kept = keeping;

                // Written from the run and from each thread that says why it stopped: one line at a time, each whole.
                var output = TextWriter.Synchronized(keeping.Output);
                var error = TextWriter.Synchronized(keeping.Error);
                console(output, error);

                using var scope = ProcessScope.Enter(keeping.Scope);
                using var abandoned = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                using var served = new CancellationTokenSource();
                var gone = new Gone(abandoned, error);
                var answers = new HostAnswers();

                // This host stopped the keeper: what the run reports then answers nobody, and the next agent asked for it says so.
                using var signalled = cancellationToken.Register(() => _ = gone.BecauseAsync("this host stopped the run's keeper", say: false, settling: recorder.Abandon));

                // The run's input is watched once the line that marks where the run's own lines begin is written: what the watch
                // says - a stop the machine wrote before the keeper started, above all - stands after it, where a relay's reader
                // reads it, and not before it, where that reader drops whatever it finds.
                var serving = RunAsync(
                    keeping.Request,
                    answers,
                    output,
                    error,
                    run,
                    gone,
                    abandoned.Token,
                    watched: () => _ = WatchHeldAsync(keeping.Input, keeping.Request, nonce, answers, gone, recorder, served.Token),
                    reported: recorder.Reported);

                try
                {
                    return await WithinTheUnwindAsync(serving, keeping.Request, error, gone, abandoned.Token, cancellationToken).ConfigureAwait(false);
                }
                finally
                {
                    gone.Served();
                    await served.CancelAsync().ConfigureAwait(false);
                }
            }
            catch (HostHeldRuns.JournalFailedException ex)
            {
                // The host's file failure, never the keeper's defect: nothing recorded of it, so the next agent asked for the run
                // finds its keeper ended with no end, and the run gone, to start again - but where the way out then meets a
                // defect, recorded crashed (WayOut) where the journal can still take it.
                throw new HarnessException(HarnessExit.HostUnavailable, ex.Message, ex);
            }
            catch (Exception ex) when (HostRunRecorder.RecordsAsItsDefect(ex))
            {
                // A defect - a request it cannot read among them, raised in a defect's code - recorded whole where the next agent
                // asked for the run reads it, before the way out runs, and said by the program as any other is. Any other failure
                // ends the keeper in its own code and records nothing: the run is found gone, to start again.
                recorder.Crash(ex);
                throw;
            }
        }
    }

    /// <summary>
    /// Reads a held run's input, kept in its journal, every <see cref="Waits.LooksAgainEvery"/> until <paramref name="served"/>:
    /// each answer handed to <paramref name="answers"/>, a stop said and the run stopped at once, and the run stopped, and
    /// recorded abandoned, once the machine that asked has been away for the run's hold (<see cref="HeldFor"/>).
    /// </summary>
    private async Task WatchHeldAsync(HostRunLines input, HostAgentRequest request, string nonce, HostAnswers answers, Gone gone, HostRunRecorder recorder, CancellationToken served)
    {
        var clock = _patience.Clock;
        var heard = clock.GetTimestamp();
        long? away = null;
        var silence = _patience.SilenceOf(request);
        var hold = TimeSpan.FromSeconds(request.HoldSeconds);

        try
        {
            while (true)
            {
                IReadOnlyList<string> lines;

                try
                {
                    lines = input.Next();
                }
                catch (Exception ex) when (KnownCauses.FileFailureOrUntoldPlace(ex))
                {
                    // Input that can no longer be read has ended as surely as a connection that ended, and is this host's own
                    // fault as likely as the other machine's going: said.
                    await gone.BecauseAsync($"the input kept here for its run could not be read: {ex.Message.TrimEnd('.')}", say: true).ConfigureAwait(false);
                    return;
                }

                foreach (var line in lines)
                {
                    if (HostAgentProtocol.TryReadControlLine(line, nonce, out var word))
                    {
                        if (word == HostRunControl.Stop)
                        {
                            await gone.BecauseAsync("it asked for this run to stop", say: true).ConfigureAwait(false);
                            return;
                        }

                        if (word == HostRunControl.Away)
                        {
                            away ??= clock.GetTimestamp();
                            continue;
                        }
                    }
                    else if (HostAgentProtocol.TryReadAnswerLine(line, nonce, out var question, out var text))
                    {
                        answers.Take(question, text);
                    }

                    heard = clock.GetTimestamp();
                    away = null;
                }

                var sinceAway = away is { } awayAt ? clock.GetElapsedTime(awayAt) : (TimeSpan?)null;

                if (HeldFor(clock.GetElapsedTime(heard), sinceAway, silence) >= hold)
                {
                    var seconds = Math.Ceiling(hold.TotalSeconds).ToString(CultureInfo.InvariantCulture);
                    var why = sinceAway is null && silence is { } beat
                        ? $"it wrote nothing on the input it holds open for {Math.Ceiling(beat.TotalSeconds).ToString(CultureInfo.InvariantCulture)} s, "
                            + $"where it writes a beat while it is there, nor came back for the run within the run's hold of {seconds} s after"
                        : $"its connection to the run ended, and it did not come back for the run within the run's hold of {seconds} s";

                    await gone.BecauseAsync(why, say: true, settling: recorder.Abandon).ConfigureAwait(false);
                    return;
                }

                await _patience.Pause(Waits.LooksAgainEvery, served).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (KnownCauses.Stop(ex) || ex is ObjectDisposedException)
        {
            // The run was answered.
        }
        finally
        {
            _patience.Unwatched?.Invoke();
        }
    }

    /// <summary>
    /// How long the machine that asked a held run has been away from it, counted toward the run's hold: from the away a relay
    /// wrote as its connection ended, where one was written since anything else was heard; otherwise, once the silence the
    /// run's beat lets pass has passed with nothing heard, from the end of that silence; and nothing before.
    /// </summary>
    /// <param name="sinceHeard">How long ago anything but an away was last heard on the run's input.</param>
    /// <param name="sinceAway">How long ago the first away since then was read; <see langword="null"/> where none was.</param>
    /// <param name="silence">The silence the run's beat lets pass; <see langword="null"/> where its request writes no beat.</param>
    internal static TimeSpan HeldFor(TimeSpan sinceHeard, TimeSpan? sinceAway, TimeSpan? silence)
        => sinceAway is { } away ? away
            : silence is { } beat && sinceHeard >= beat ? sinceHeard - beat
            : TimeSpan.Zero;

    /// <summary>
    /// What <paramref name="serving"/> answers, where it answers before it is cancelled, or once cancelled while anything
    /// it started still runs - to its end, for a command past its point of no return; and otherwise the end of everything
    /// it started, and of this process, by <see cref="IHostAgentLastResort"/>.
    /// </summary>
    /// <param name="serving">The run being served.</param>
    /// <param name="request">The request it serves.</param>
    /// <param name="error">Where the machine that asked reads.</param>
    /// <param name="gone">Why the machine that asked was taken to have gone, where it was.</param>
    /// <param name="abandoned">Cancels the run: the machine that asked has gone, or this agent was stopped.</param>
    /// <param name="stopped">This agent's own stop, which ends the wait on a run that has not stopped.</param>
    private async Task<int> WithinTheUnwindAsync(Task<int> serving, HostAgentRequest request, TextWriter error, Gone gone, CancellationToken abandoned, CancellationToken stopped)
    {
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        await using (abandoned.Register(() => cancelled.TrySetResult()).ConfigureAwait(false))
        {
            if (await Task.WhenAny(serving, cancelled.Task).ConfigureAwait(false) == serving)
            {
                return await serving.ConfigureAwait(false);
            }
        }

        // A deletion, a fold, a hand-over goes on once cancelled, to finish what it began or to say what is left, by the
        // grace it is given where it is typed and interrupted: waited for to its end, never ended part way with nothing said.
        // Any other command is waited for while anything it started still runs - a build tool stopping, its output read to
        // the end - however long that takes; each wait told every few minutes where the machine that asked would read it.
        var finishing = PointOfNoReturn.Holds([.. request.Arguments.Select(argument => argument.Text)]);
        var waited = await Waits
            .ForAsync(
                token => finishing ? AnsweredAsync(serving, token) : WhileStartedRunsAsync(serving, token),
                new WaitWatch("what the request started here to stop", gone.Told, Bound: null, _patience.Clock),
                finishing ? CancellationToken.None : stopped)
            .ConfigureAwait(false);

        if (waited is { Kind: WaitEndKind.Done, Value: { } answered })
        {
            return answered;
        }

        // From here the agent ends by its last resort: how the request finished is said there, once, and a run that answers
        // after this says it to nobody. Whether the stop was recorded is read once: the sign that cancelled the run settled
        // before it did.
        gone.EndByLastResort();
        var unrecorded = gone.Unrecorded;

        try
        {
            // What was ended is said once it has been tried, never before: said as any other end is, and best read by
            // nobody - the machine that asked has gone, or this agent was stopped.
            var ended = await _lastResort.EndStartedAsync().ConfigureAwait(false);
            var still = waited.Kind == WaitEndKind.Done
                ? "and waits, with nothing it started still running, on what will never end - the output of something its "
                    + "child left behind, or a line nobody reads"
                : "and this agent was stopped before it had stopped";

            List<string> lines =
            [
                FailureLine.For(
                    HostAgentProtocol.CommandName,
                    _home.Shown(
                        $"what the request started here was cancelled{(gone.Why is { } why ? $" - {why}" : string.Empty)} - {still}: "
                        + $"{ended}, and this process ends")),
            ];

            // A stop whose record the run's journal could not take is no result of the run's: its failure is said in place of
            // the completion line a later agent would read as the run's end, and the process ends as a defect.
            if (unrecorded is not null)
            {
                lines.Add(_home.Shown(Gone.LineOf(unrecorded)));
            }
            else if (request.Nonce is { Length: > 0 } nonce)
            {
                lines.Add(HostAgentProtocol.CompletionLine(nonce, HarnessExit.Cancelled));
            }

            var saying = Gone.SayingAsync(error, lines);

            // The end stands behind the saying only where the stream can still take it, and no time of the code's own says
            // so: this agent was stopped meanwhile, so the lines are awaited - taken before this process ends, be the machine
            // slow to take it, where ending as soon as the writing began let a busy machine end it between the lines - unless
            // a line said before is still unwritten (ReadsNothing). Where the run waits on what will never end, among its
            // causes a line nobody reads, the saying is begun alone and the process ends now: a host held by a run nobody
            // reads is what this is here to end. A stream whose reader has gone takes the write at once, as if written.
            if (waited.Kind == WaitEndKind.Cancelled && !gone.ReadsNothing)
            {
                await saying.Written.ConfigureAwait(false);
            }
        }
        finally
        {
            // Whatever the saying of it came to: a host held by a run nobody reads is what this is here to end.
            _lastResort.End(unrecorded is null ? HarnessExit.Cancelled : HarnessExit.InternalError);
        }

        unrecorded?.Throw();
        return HarnessExit.Cancelled;
    }

    /// <summary>What <paramref name="serving"/> answers, or the cancellation <paramref name="cancellationToken"/> makes.</summary>
    private static async Task<int?> AnsweredAsync(Task<int> serving, CancellationToken cancellationToken)
        => await serving.WaitAsync(cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// What <paramref name="serving"/>, cancelled, answers, looked for every <see cref="Waits.LooksAgainEvery"/> while
    /// anything this agent started still runs; <see langword="null"/> once nothing does and it has still not answered.
    /// </summary>
    private async Task<int?> WhileStartedRunsAsync(Task<int> serving, CancellationToken cancellationToken)
    {
        while (true)
        {
            using var paused = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var looked = await Task.WhenAny(serving, _patience.Pause(Waits.LooksAgainEvery, paused.Token)).ConfigureAwait(false);
            await paused.CancelAsync().ConfigureAwait(false);

            if (looked == serving)
            {
                return await serving.ConfigureAwait(false);
            }

            cancellationToken.ThrowIfCancellationRequested();

            if (!await _lastResort.AnyStartedRunsAsync(cancellationToken).ConfigureAwait(false))
            {
                return serving.IsCompleted ? await serving.ConfigureAwait(false) : null;
            }
        }
    }

    /// <summary>
    /// Serves a hold request: makes it the hold that stands on this machine, replacing any before it, starts the
    /// process that holds the machine awake - detached, so it goes on once this request's connection has ended -
    /// and answers at once, with the completion line last, as a run request answers.
    /// </summary>
    private async Task<int> HoldAsync(HostAgentRequest request, TextWriter output, TextWriter error)
    {
        if (string.IsNullOrWhiteSpace(request.Nonce))
        {
            return await RefuseAsync(error, HarnessExit.UsageError, "the hold request carries no nonce to mark its answer with").ConfigureAwait(false);
        }

        await WriteStartedAsync(output, error, request.Nonce).ConfigureAwait(false);

        var exitCode = await ServeHoldAsync(request, error).ConfigureAwait(false);

        await error.WriteLineAsync(HostAgentProtocol.CompletionLine(request.Nonce, exitCode)).ConfigureAwait(false);
        await error.FlushAsync(CancellationToken.None).ConfigureAwait(false);

        return exitCode;
    }

    private async Task<int> ServeHoldAsync(HostAgentRequest request, TextWriter error)
    {
        // Asked of a host whose DssHarness is to be updated: a hold is a DssHarness running there too, and one
        // that stands would keep the update off until its seconds ran out. It stops as it sees its state gone.
        if (request.HoldAwakeSeconds == 0)
        {
            return _holds.End() is { } why
                ? await RefuseAsync(error, HarnessExit.HostUnavailable, $"the hold here could not be ended: {why}").ConfigureAwait(false)
                : HarnessExit.Success;
        }

        if (request.KeepAwake.Count == 0 || request.HoldAwakeSeconds < 1)
        {
            return await RefuseAsync(error, HarnessExit.UsageError, "the hold request names no keepAwake command to hold this host with, or no seconds to hold it for").ConfigureAwait(false);
        }

        var generation = HostAgentProtocol.NewNonce();

        try
        {
            _holds.Write(new HoldAwakeState(
                generation,
                DateTimeOffset.UtcNow.AddSeconds(request.HoldAwakeSeconds),
                [.. request.KeepAwake],
                new EnvironmentVariables(request.KeepAwakeEnvironment),
                [.. request.KeepAwakeDirectories]));

            // Nothing of the hold is read here: it runs on its own, let go of at once.
            _launcher.StartSelf([HoldAwakeService.CommandName, generation]).Dispose();
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is ProgramStartException)
        {
            // Nothing holds the host: a state written for a process that never started is ended with it.
            _holds.End();

            return await RefuseAsync(error, HarnessExit.HostUnavailable, $"this host could not be held awake: {ex.Message.TrimEnd('.')}").ConfigureAwait(false);
        }

        return HarnessExit.Success;
    }

    /// <summary>
    /// Which build this is, what this machine is, which of <paramref name="emulators"/> work here, and
    /// which of <paramref name="developerEnvironments"/> can be set up here.
    /// </summary>
    /// <param name="emulators">The emulators to check, by name.</param>
    /// <param name="developerEnvironments">The developer environments to look for, by name.</param>
    /// <param name="programs">The programs to find, the way a leg here will start them.</param>
    /// <param name="searchDirectories">The repository's <c>toolSearchDirectories</c>, of which this machine takes its own platform's.</param>
    /// <param name="floors">The declared tools' minimum versions, of which this machine holds the copies it finds to its own platform's.</param>
    /// <param name="room">Where to measure the room here, and which build directories to measure and read the record of.</param>
    /// <param name="looks">
    /// The developer environments to set up here, each among <paramref name="developerEnvironments"/>, and the programs to
    /// find on the PATH each sets up, each among <paramref name="programs"/>.
    /// </param>
    /// <param name="cancellationToken">Stops the checks.</param>
    public async Task<HostAgentInfo> DescribeAsync(
        IReadOnlyDictionary<string, EmulatorConfig> emulators,
        IReadOnlyDictionary<string, DeveloperEnvironmentConfig> developerEnvironments,
        IReadOnlyList<string> programs,
        IReadOnlyDictionary<string, List<string>> searchDirectories,
        IReadOnlyList<Tools.ToolFloor> floors,
        RoomQuestions room,
        IReadOnlyList<DeveloperEnvironmentLook> looks,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(emulators);
        ArgumentNullException.ThrowIfNull(developerEnvironments);
        ArgumentNullException.ThrowIfNull(programs);
        ArgumentNullException.ThrowIfNull(searchDirectories);
        ArgumentNullException.ThrowIfNull(floors);
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(looks);

        // By the function the leg's own run uses, on the machine that will run it. Answered from
        // anywhere else this would be a second opinion about this machine's PATH, and a second
        // opinion is how a survey came to call a leg runnable whose build tool could not be found.
        // The emulators' own programs are found by the same search, in the same pass, so a launcher
        // installed off the PATH is found - and handed on - exactly as a build tool would be.
        var found = await _programFloors.ResolveAsync(
            programs.Concat(emulators.Values.SelectMany(EmulatorProbe.ProgramsOf)),
            ToolSearchDirectories.For(searchDirectories, _platform.PlatformKey),
            floors,
            cancellationToken).ConfigureAwait(false);

        var checks = new Dictionary<string, EmulatorCheck>(StringComparer.OrdinalIgnoreCase);

        foreach (var (name, emulator) in emulators)
        {
            checks[name] = await _emulatorProbe.CheckAsync(emulator, found, cancellationToken).ConfigureAwait(false);
        }

        // Looked for, and set up only for a look that asks what a leg in it would start: the survey has to be
        // cheap, and setting one up is the run's work, on the machine that runs the leg.
        var environments = new Dictionary<string, DeveloperEnvironmentCheck>(StringComparer.OrdinalIgnoreCase);

        foreach (var (name, environment) in developerEnvironments)
        {
            environments[name] = await _developerEnvironmentProbe.CheckAsync(environment, cancellationToken).ConfigureAwait(false);
        }

        var looked = new List<DeveloperEnvironmentPrograms>();

        foreach (var look in looks)
        {
            looked.Add(await LookAsync(look, environments, found, floors, cancellationToken).ConfigureAwait(false));
        }

        var current = _identity.Current;

        // Measured here, where the builds will write, and cheaply: the room is the filesystem's own count,
        // and what a build directory holds is what the build that last finished there recorded, never a walk.
        var space = room.SpaceAt is { Length: > 0 } spaceAt ? Carried(() => DiskSpace.Measure(_fileSystem, _places.Of(spaceAt))) : null;

        return new HostAgentInfo
        {
            Version = current.Version,
            AssemblySha256 = current.AssemblySha256,
            Os = _platform.PlatformKey,
            Processor = _platform.Processor,
            Emulators = checks,
            DeveloperEnvironments = environments,
            Programs = [.. found.Found.Values],
            AppendedDirectories = [.. found.Directories.Appended],
            RaisedDirectories = [.. found.Directories.Raised],
            InDeveloperEnvironments = looked,
            Space = space,
            Builds = [.. room.Builds.Distinct(StringComparer.Ordinal).Select(BuildRoom)],

            // Each held run still kept for the machine that asked it, which that machine reads its own left runs out of.
            Held = _held is null ? [] : [.. _held.Asked()],

            // Read here, by the machine whose file it is, as it reads it to admit its legs: another machine's look at it
            // would be a second reading of a file only this one keeps.
            MachineSettings = MachineSettings(),
            HeavyLine = HeavyLine(),
            MemoryUnread = Processes.ChildrenTake.Unread(),
        };
    }

    /// <summary>
    /// <paramref name="info"/> as the machine that asked is told it: every reason, and every place the answer
    /// only describes - where each program is, where a filesystem is mounted, the instance a developer
    /// environment would be set up from - with this host's home as <c>~</c>.
    /// </summary>
    /// <remarks>
    /// Told so, except for what the machine that asked uses as it is. The directories the programs were found
    /// in are written in full, because it hands them back for a hold here to look for its command in; and each
    /// build directory as it was asked about, because it matches the answer to its question by that text. What
    /// an emulator's witness printed where it worked is the witness's own words, and stays as printed; a reason
    /// quoting a witness that failed is this host's own line, told like every other.
    /// <see cref="DescribeAsync"/> itself answers as it found, because this machine sets its own developer
    /// environments up from what it answers there.
    /// </remarks>
    private HostAgentInfo Told(HostAgentInfo info) => info with
    {
        Emulators = info.Emulators.ToDictionary(
            pair => pair.Key,
            pair => pair.Value with { Reason = Told(pair.Value.Reason) },
            StringComparer.OrdinalIgnoreCase),
        DeveloperEnvironments = info.DeveloperEnvironments.ToDictionary(
            pair => pair.Key,
            pair => pair.Value with { Reason = Told(pair.Value.Reason), InstallationPath = Told(pair.Value.InstallationPath) },
            StringComparer.OrdinalIgnoreCase),
        Programs = [.. info.Programs.Select(Told)],
        InDeveloperEnvironments = [.. info.InDeveloperEnvironments.Select(look => look with
        {
            Programs = [.. look.Programs.Select(Told)],
            Unestablished = Told(look.Unestablished),
        })],
        Space = info.Space is { } space ? Told(space) : null,
        Builds = [.. info.Builds.Select(build => build with { Room = Told(build.Room) })],
        MachineSettings = info.MachineSettings is { } settings ? settings with { Path = Told(settings.Path), Problem = Told(settings.Problem) } : null,
        HeavyLine = info.HeavyLine is { } line ? line with { Unread = Told(line.Unread) } : null,
    };

    private string? Told(string? text) => text is null ? null : _home.Shown(text);

    private RoomReading Told(RoomReading room) => room switch
    {
        RoomReading.Measured { Disk: var disk } => new RoomReading.Measured(Told(disk)!),
        RoomReading.Unmeasured { Why: var why } => new RoomReading.Unmeasured(Told(why)!),
        RoomReading.Untold { Place: var place } => new RoomReading.Untold(Told(place)!),
        _ => room,
    };

    private UntoldPlace? Told(UntoldPlace? untold) => untold is null ? null : untold with { Path = _home.Shown(untold.Path), Place = _home.Shown(untold.Place) };

    private ProgramLocation Told(ProgramLocation program) => program with
    {
        Path = Told(program.Path),
        Reason = Told(program.Reason),
        Judged = Told(program.Judged),
        PassedOver = Told(program.PassedOver),
    };

    private Tools.FloorCopy? Told(Tools.FloorCopy? copy) => copy is null ? null : copy with { Copy = Told(copy.Copy)!, Problem = Told(copy.Problem) };

    /// <summary>
    /// What a leg in the developer environment <paramref name="look"/> names would start of its programs here: the
    /// environment set up afresh, as a leg's run sets it up, and each program found on the PATH it sets up and held to
    /// its minimum version there, as the run holds it (see <see cref="ProgramFloors.HoldOnAsync"/>).
    /// </summary>
    /// <remarks>
    /// Set up afresh rather than from what an earlier look set up: what is asked is what it sets up now, after an install
    /// that may have added to it. A host with no instance of it has only its own PATH, on which <paramref name="found"/>
    /// holds the programs as the survey found them; one whose instance could not be looked at, or set up, has nothing to
    /// say about that PATH, and says why.
    /// </remarks>
    /// <exception cref="ArgumentException">
    /// The environment was not among those looked for, or a program it names was not among those found: a request this
    /// build never sends.
    /// </exception>
    private async Task<DeveloperEnvironmentPrograms> LookAsync(
        DeveloperEnvironmentLook look,
        IReadOnlyDictionary<string, DeveloperEnvironmentCheck> environments,
        ProgramSearch found,
        IReadOnlyList<Tools.ToolFloor> floors,
        CancellationToken cancellationToken)
    {
        if (!environments.TryGetValue(look.Name, out var check))
        {
            throw new ArgumentException($"Developer environment '{look.Name}' was not among the ones looked for.", nameof(look));
        }

        var answer = new DeveloperEnvironmentPrograms { Name = look.Name, Processor = look.Processor };

        if (check.Found == DeveloperEnvironmentFound.Nowhere)
        {
            return answer with
            {
                Programs = [.. look.Programs.Distinct(StringComparer.Ordinal).Select(program => found.Found.TryGetValue(program, out var location)
                    ? location
                    : throw new ArgumentException($"'{program}' was not among the programs searched for.", nameof(look)))],
            };
        }

        if (!check.CanSetUp)
        {
            return answer with { Unestablished = $"could not be looked at: {check.Reason}" };
        }

        _developerEnvironments.Forget(look.Name);

        var setUp = await _developerEnvironments.SetUpAsync(look.Name, check, look.Processor, look.Environment, cancellationToken).ConfigureAwait(false);

        if (setUp.HasFailed)
        {
            return answer with { Unestablished = $"could not be set up: {setUp.Failure}" };
        }

        var held = await _programFloors
            .HoldOnAsync(PathSearch.For(PhaseEnvironment.Layered(look.Environment, setUp.Environment), found.Directories), look.Programs, floors, cancellationToken)
            .ConfigureAwait(false);

        return answer with { Programs = [.. look.Programs.Distinct(StringComparer.Ordinal).Select(program => held[program])] };
    }

    private DiskSpace? Told(DiskSpace? space) => space is null ? null : space with { Filesystem = _home.Shown(space.Filesystem) };

    /// <summary>
    /// What the build directory <paramref name="asked"/> holds, as the build that last finished there recorded
    /// it, and the room where it is: a record that cannot be read records nothing. One reading, so a place any look of it
    /// could not see past - whether the directory is there, what it holds, its room - is the whole answer of it
    /// (<see cref="Carried"/>), said neither there nor to hold anything.
    /// </summary>
    private BuildDirectoryRoom BuildRoom(string asked)
    {
        var directory = _places.Of(asked);
        var (exists, recorded) = (false, default(long?));

        var room = Carried(() =>
        {
            var measured = DiskSpace.Measure(_fileSystem, directory);
            (exists, recorded) = (_fileSystem.IsDirectoryOrUnlooked(directory), Build.BuildRecord.BytesIn(_fileSystem, directory));

            return measured;
        });

        return new BuildDirectoryRoom(asked, exists, recorded, room);
    }

    /// <summary>
    /// What <paramref name="read"/> tells of a place here - its room, or why it could not be measured - or the place its walk
    /// could not see past, carried in the answer for the machine that asked to raise (<see cref="UntoldPlace"/>): raised
    /// here, it would reach that machine as no answer at all. Every look an answer about a room makes is made in it.
    /// </summary>
    private static RoomReading Carried(Func<RoomReading> read)
    {
        try
        {
            return read();
        }
        catch (UntoldPathException untold)
        {
            return new RoomReading.Untold(UntoldPlace.Of(untold));
        }
    }

    /// <summary>Marks where this request's own output begins, on each stream that carries any of it.</summary>
    /// <param name="output">Where a command's own standard output is forwarded.</param>
    /// <param name="error">Where a command's own standard error, and the completion line, are forwarded.</param>
    /// <param name="nonce">The request's nonce, which the marker carries so no other output is taken for it.</param>
    /// <remarks>
    /// Written whatever has been cancelled since, as the completion line is: the machine that asked relays
    /// nothing until it has seen this, so a marker withheld because the input had already ended would lose
    /// the whole of what the request then says about itself.
    /// </remarks>
    private static async Task WriteStartedAsync(TextWriter output, TextWriter error, string nonce)
    {
        var started = HostAgentProtocol.StartedLine(nonce);

        await output.WriteLineAsync(started).ConfigureAwait(false);
        await output.FlushAsync(CancellationToken.None).ConfigureAwait(false);
        await error.WriteLineAsync(started).ConfigureAwait(false);
        await error.FlushAsync(CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>
    /// Serves a run request, then writes its completion line last. The machine that asked reads the command's
    /// exit code from that line, and a line that never arrives tells it the connection failed first.
    /// </summary>
    /// <remarks>
    /// <paramref name="watched"/> begins watching the run's input once the line that marks where the request's own lines
    /// begin is written: a held run's keeper's (<see cref="KeepAsync"/>), whose watch says why it stops the run where the
    /// run's lines are read. It is <see langword="null"/> where the input is watched from before the request was read.
    /// <paramref name="swept"/> sweeps the journals nothing serves any longer once that line is written, for a run not held
    /// recorded as served (<see cref="HostHeldRuns.Serving"/>), so what the sweep says stands where the machine that asked
    /// reads, as a relay's does; <see langword="null"/> where no such record was made. <paramref name="reported"/> is told
    /// once the completion line is written and flushed, the run's report standing in its journal: a held run's keeper's
    /// recorder (<see cref="HostRunRecorder.Reported"/>), so a defect it records after that leaves the report the run's result.
    /// </remarks>
    private async Task<int> RunAsync(
        HostAgentRequest request,
        HostAnswers answers,
        TextWriter output,
        TextWriter error,
        Func<string, string[], Dispatch, CancellationToken, Task<int>> run,
        Gone gone,
        CancellationToken cancellationToken,
        Action? watched = null,
        Func<Task>? swept = null,
        Action? reported = null,
        Connection? connection = null)
    {
        if (string.IsNullOrWhiteSpace(request.Nonce))
        {
            return await RefuseAsync(
                error,
                HarnessExit.UsageError,
                "the run request carries no nonce, so how its command finished could not be reported").ConfigureAwait(false);
        }

        // Written on both streams before anything this request says, so the machine that asked can drop
        // whatever the host's login shell wrote to either of them before the agent ever ran. A profile is the
        // host's business and not this run's output: one consumer's printed the account's home layout on
        // every session, and a relayed line published it.
        await WriteStartedAsync(output, error, request.Nonce).ConfigureAwait(false);
        watched?.Invoke();

        if (swept is not null)
        {
            await swept().ConfigureAwait(false);
        }

        var exitCode = await ServeRunAsync(request, answers, error, run, connection, cancellationToken).ConfigureAwait(false);

        // The run has answered: nothing is said or cancelled for it after this, and each sign that settled before it is
        // held with what it said. Everything the run said where the machine that asked reads - why it was stopped, if it
        // was - then stands before the line that says it finished, whatever thread each was said on: the machine reads
        // its exit code from that line, so it is the last thing written here. A say that never finishes being written,
        // for a reader that is gone, keeps this line unwritten too - a line that never arrives tells it the connection
        // failed first.
        gone.Served();
        await gone.SaidAsync().ConfigureAwait(false);

        // A run that answers once the agent has taken its last resort writes no completion line of its own: how the request
        // finished is said there, once, with the code the agent ends by - said here again, a reader taking the last line
        // read the run's code.
        if (gone.Ending)
        {
            return exitCode;
        }

        // A stop whose record the run's journal could not take, or whose making met a defect, is no result of the run's: the
        // request ends in that failure's own code - a defect's as the defect it is - the keeper's defect recorded in the
        // stop's place (HostRunRecorder.Abandon), told with the record's failure
        // where the machine that asked reads - a relay attached hands it on, and an agent that later
        // finds the run gone names it - and never writes the completion line a later agent would read as the run's end. A
        // stream that refuses the line too leaves the defect to say it, recorded where the journal can take that.
        if (gone.UnrecordedLine is { } unrecorded)
        {
            try
            {
                await error.WriteLineAsync(_home.Shown(unrecorded)).ConfigureAwait(false);
                await error.FlushAsync(CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                // The record's failure is what ends the request, thrown below; this one only kept it from being said here.
            }

            gone.Unrecorded!.Throw();
        }

        // On a connection that goes on, no stream ends with the request, and the two reach the machine that asked each in its own
        // time: said on this one too, after all the request wrote on it, so that machine knows it has read all of the answer.
        if (request.Further)
        {
            await output.WriteLineAsync(HostAgentProtocol.CompletionLine(request.Nonce, exitCode)).ConfigureAwait(false);
            await output.FlushAsync(CancellationToken.None).ConfigureAwait(false);
        }

        await error.WriteLineAsync(HostAgentProtocol.CompletionLine(request.Nonce, exitCode)).ConfigureAwait(false);
        await error.FlushAsync(CancellationToken.None).ConfigureAwait(false);
        reported?.Invoke();

        return exitCode;
    }

    private async Task<int> ServeRunAsync(
        HostAgentRequest request,
        HostAnswers answers,
        TextWriter error,
        Func<string, string[], Dispatch, CancellationToken, Task<int>> run,
        Connection? connection,
        CancellationToken cancellationToken)
    {
        if (request.Arguments.Count == 0)
        {
            return await RefuseAsync(error, HarnessExit.UsageError, "the request names no command to run").ConfigureAwait(false);
        }

        if (HostAgentProtocol.IsNotForwardable(request.Arguments[0].Text))
        {
            return await RefuseAsync(
                error,
                HarnessExit.UsageError,
                $"'{request.Arguments[0]}' cannot be run on a host; run it on the machine that reaches the hosts").ConfigureAwait(false);
        }

        if (string.IsNullOrWhiteSpace(request.Directory))
        {
            return await RefuseAsync(error, HarnessExit.UsageError, "the request names no directory to run in").ConfigureAwait(false);
        }

        // A run a leg here records its heavy-leg slot under, and a drive it holds its build to the floor on.
        Dispatch dispatch;

        try
        {
            dispatch = Dispatch.Of(request, answers);
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            return await RefuseAsync(error, ex.ExitCode, ex.Message).ConfigureAwait(false);
        }

        var directory = _places.Of(request.Directory);
        bool there;
        Exception? unlooked;

        try
        {
            there = _fileSystem.IsDirectory(directory, out unlooked);
        }
        catch (UntoldPathException untold)
        {
            // A copy whose place a link here leads past one this host may not look in is refused as every such place is, and
            // answered: raised, it would end the request with no line saying how it finished, read as a host that fell silent.
            var meaning = KnownCauses.Meaning(untold);

            return await RefuseAsync(error, meaning.ExitCode, meaning.Message).ConfigureAwait(false);
        }

        if (!there)
        {
            return !LookedFiles.MayBeThere(unlooked)
                ? await RefuseAsync(
                    error,
                    HarnessExit.HostUnavailable,
                    $"this host has no copy of the repository at '{directory}'").ConfigureAwait(false)
                : await RefuseAsync(
                    error,
                    KnownCauses.UnplacedCode(unlooked),
                    $"this host's copy of the repository at '{directory}' could not be looked at: {unlooked.Message.TrimEnd('.')}").ConfigureAwait(false);
        }

        try
        {
            // Held for as long as this request is served, by the command the machine that asked carries for
            // this host, under the environment and the program directories it carries with it: a host's copy
            // has no configuration to read until a first sync has put one there, and a keepAwake program
            // found only through the host's own env or a searched directory would not start without them.
            // A sync is many requests, and its first to a fresh copy is the longest work a host does with no
            // leg of its own running there - which is the only thing that used to hold it awake. The command
            // names this process, so it ends with the request however the connection ends.
            //
            // Inside the try, because filling the command's placeholders refuses a request that names one
            // this build cannot fill, and a refusal raised outside it would be reported as a request that
            // never said how it finished rather than as the configuration error it is.
            //
            // On a connection that goes on it is held until the last request of it is served, its first alone carrying the
            // command: begun and ended with each, the host would be let sleep between two.
            var awake = _keepAwake.Hold(
                HostAgentProtocol.CommandName,
                request.Arguments[0].Text,
                new LocalHostConfig { KeepAwake = [.. request.KeepAwake], Env = new(request.KeepAwakeEnvironment) },
                [.. request.KeepAwakeDirectories],
                cancellationToken);

            await using var ended = request.Further && connection is not null ? connection.Awake(awake) : awake;

            return await run(directory, [.. request.Arguments.Select(argument => argument.Text)], dispatch, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // A command reports its own failures as exit codes, so what escapes here is entering the copy: a
            // directory this user may not enter exists all the same.
            return await RefuseAsync(
                error,
                HarnessExit.HostUnavailable,
                $"this host's copy of the repository at '{directory}' could not be entered: {ex.Message.TrimEnd().TrimEnd('.')}").ConfigureAwait(false);
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            // What the request itself asked for could not be done - a keepAwake command naming a placeholder
            // this build cannot fill, above all. Said as the refusal it is, under this host's name.
            return await RefuseAsync(error, ex.ExitCode, ex.Message).ConfigureAwait(false);
        }
    }

    /// <summary>Reads the protocol a request speaks, and nothing else of it. A request that names none speaks this build's.</summary>
    private static bool TryReadProtocol(string line, out int protocol, out string problem)
    {
        protocol = HostAgentProtocol.Version;
        problem = string.Empty;

        try
        {
            var document = JsonDepth.ParseDocument(line);
            var root = document.RootElement;

            if (root.ValueKind != JsonValueKind.Object)
            {
                problem = "it is not a JSON object";
                return false;
            }

            if (root.TryGetProperty("protocol", out var value)
                && (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out protocol)))
            {
                problem = "its protocol is not a whole number";
                return false;
            }

            return true;
        }
        catch (JsonException ex)
        {
            problem = ex.Message;
            return false;
        }
    }

    /// <summary>
    /// Reads <paramref name="input"/> to its end, noting in <paramref name="heard"/> when anything was last read on it -
    /// whatever follows the request is a beat, and each of its lines may be an answer or a further request too
    /// (<see cref="Asker"/>) - and says the machine that asked has gone once the input ends, or cannot be read.
    /// </summary>
    private static async Task WatchInputAsync(TextReader input, Asker asker, StrongBox<long> heard, TimeProvider clock)
    {
        var buffer = new char[InputRead];
        var failed = false;
        string why;

        try
        {
            while (await input.ReadAsync(buffer.AsMemory(), CancellationToken.None).ConfigureAwait(false) is > 0 and var read)
            {
                Volatile.Write(ref heard.Value, clock.GetTimestamp());
                asker.Read(buffer.AsSpan(0, read));
            }

            why = "the input it holds open here ended";
        }
        catch (Exception ex)
        {
            failed = true;

            // Whatever the failure: input that can no longer be read has ended as surely as input that was closed, and one
            // nobody caught would leave what the request started running with nothing left to end it.
            why = $"the input it holds open here could not be read: {ex.Message.TrimEnd('.')}";
        }

        // An input that ended is said to nobody: a machine whose end of it is gone reads nothing this one writes. One
        // that could not be read is said, since that is this host's own fault as likely as the other machine's going,
        // and a machine still reading is owed why its run stopped.
        await asker.LeftAsync(why, say: failed).ConfigureAwait(false);
    }

    /// <summary>
    /// Says the machine that asked has gone once nothing has been read on its input for <paramref name="silence"/>
    /// (<see cref="HostAgentPatience.SilentAsync"/>), until <paramref name="served"/>.
    /// </summary>
    private static async Task WatchBeatAsync(TimeSpan silence, StrongBox<long> heard, Asker asker, HostAgentPatience patience, CancellationToken served)
    {
        if (!await patience.SilentAsync(silence, () => Volatile.Read(ref heard.Value), served).ConfigureAwait(false))
        {
            return;
        }

        // Said, because this is the one sign that may be wrong: a machine still there, whose beats were held up, reads why
        // its run was stopped.
        await asker.LeftAsync(
            $"it wrote nothing on the input it holds open here for {Math.Ceiling(silence.TotalSeconds).ToString(CultureInfo.InvariantCulture)} s, where it "
            + "writes a beat while it is there",
            say: true).ConfigureAwait(false);
    }

    /// <summary>How many characters of the input are read at a time: a further request is as long as the piece of a file it carries.</summary>
    private const int InputRead = 16 * 1024;

    /// <summary>
    /// The machine that asked, as this agent hears it on the input: gathers what follows a request there into lines, however
    /// they are cut as they are read - an answer to a question of the request being served goes to what waits for it, and a
    /// further request (<see cref="HostAgentRequest.Further"/>) is kept until the one before it is served - and says it has gone
    /// to the request being served as it went.
    /// </summary>
    /// <remarks>
    /// Its machine asks the next only once the last is answered, so what is kept here is one request at the most, and this
    /// agent holds no more of what is carried than its machine sends at once.
    /// </remarks>
    /// <param name="nonce">The first request's nonce; a request with none runs no command, and nothing answers it.</param>
    /// <param name="serving">What says to the first request that its machine has gone.</param>
    /// <param name="answers">What waits for the answers.</param>
    /// <param name="further">Whether further requests may follow the first on the input.</param>
    private sealed class Asker(string? nonce, Gone serving, HostAnswers answers, bool further)
    {
        private readonly StringBuilder _line = new();
        private readonly Channel<string> _asked = Channel.CreateUnbounded<string>();
        private readonly Lock _gate = new();
        private string? _nonce = nonce;
        private Gone _serving = serving;
        private bool _left;

        /// <summary>What says to the request being served, the last asked, that its machine has gone.</summary>
        public Gone Serving
        {
            get
            {
                lock (_gate)
                {
                    return _serving;
                }
            }
        }

        /// <summary>Takes the next characters read.</summary>
        public void Read(ReadOnlySpan<char> read)
        {
            for (var end = read.IndexOf('\n'); end >= 0; end = read.IndexOf('\n'))
            {
                _line.Append(read[..end]);
                Take(_line.ToString());
                _line.Clear();
                read = read[(end + 1)..];
            }

            _line.Append(read);
        }

        private void Take(string line)
        {
            string? nonce;

            lock (_gate)
            {
                nonce = _nonce;
            }

            if (!string.IsNullOrWhiteSpace(nonce) && HostAgentProtocol.TryReadAnswerLine(line, nonce, out var question, out var text))
            {
                answers.Take(question, text);
            }
            else if (further && HostAgentProtocol.IsRequestLine(line))
            {
                _asked.Writer.TryWrite(line);
            }
        }

        /// <summary>The next request asked, once there is one; <see langword="null"/> once its machine has gone, whatever it had asked.</summary>
        public async Task<string?> NextAsync(CancellationToken cancellationToken)
        {
            while (await _asked.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
            {
                lock (_gate)
                {
                    if (_left)
                    {
                        return null;
                    }
                }

                if (_asked.Reader.TryRead(out var line))
                {
                    return line;
                }
            }

            return null;
        }

        /// <summary>
        /// The request <paramref name="nonce"/> names is served from now on, <paramref name="gone"/> saying to it that its machine
        /// has gone; false, with nothing changed, where that machine has gone already.
        /// </summary>
        public bool Asks(string? nonce, Gone gone)
        {
            lock (_gate)
            {
                if (_left)
                {
                    return false;
                }

                (_nonce, _serving) = (nonce, gone);
                return true;
            }
        }

        /// <summary>The machine that asked has gone, as <see cref="Gone.BecauseAsync"/> says it to the request being served; no further one is served.</summary>
        public async Task LeftAsync(string why, bool say)
        {
            Gone serving;

            lock (_gate)
            {
                _left = true;
                serving = _serving;
            }

            _asked.Writer.TryComplete();
            await serving.BecauseAsync(why, say).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// What is kept for every request of one connection, from the first that asked for it until the last is served: the record
    /// that this agent serves them (<see cref="HostHeldRuns.Serving"/>), and what holds the host awake.
    /// </summary>
    private sealed class Connection : IAsyncDisposable
    {
        private IDisposable? _record;
        private IAsyncDisposable? _awake;

        /// <summary>Whether this agent is recorded as serving the connection.</summary>
        public bool Recorded => _record is not null;

        /// <summary>Keeps <paramref name="record"/>, that this agent serves the connection.</summary>
        public void Record(IDisposable record) => _record = record;

        /// <summary>Keeps <paramref name="awake"/>, the first given, and ends nothing of it as the request that gave it is served; hands back any later one, which carries nothing, to end with its own.</summary>
        public IAsyncDisposable? Awake(IAsyncDisposable awake)
        {
            if (_awake is not null)
            {
                return awake;
            }

            _awake = awake;
            return null;
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                if (_awake is not null)
                {
                    await _awake.DisposeAsync().ConfigureAwait(false);
                }
            }
            finally
            {
                _record?.Dispose();
            }
        }
    }

    /// <summary>
    /// That the machine that asked has gone, said once, by whichever sign of it comes first: what the request started is
    /// cancelled, and why is written where that machine would read it were it still there.
    /// </summary>
    /// <param name="abandoned">Cancels what the request started.</param>
    /// <param name="error">Where why is written; <see langword="null"/> to say nothing, as for a request that starts no command.</param>
    private sealed class Gone(CancellationTokenSource abandoned, TextWriter? error)
    {
        /// <summary>Settles one answer, under <see cref="_said"/>: whichever of a sign and the run's own ending reaches it first is the one that is said.</summary>
        private bool _settled;

        /// <summary>Whether the agent is ending by its last resort (<see cref="EndByLastResort"/>), read by the run's own completion on another thread.</summary>
        private volatile bool _ending;

        /// <summary>Why the machine that asked was taken to have gone; <see langword="null"/> where it was not.</summary>
        public string? Why { get; private set; }

        /// <summary>
        /// Whether the agent is ending by its last resort (<see cref="EndByLastResort"/>): how the request finished is said
        /// there, once. Read by the run's own completion, which then writes no line of its own.
        /// </summary>
        public bool Ending => _ending;

        /// <summary>
        /// The agent is ending by its last resort. Set once what the request started has been waited for and it has not
        /// answered, before anything is ended: a run that answers after this was set answers to nobody, and its completion
        /// line - the run's own code, beside the one that says how the request finished - is not written.
        /// </summary>
        public void EndByLastResort() => _ending = true;

        /// <summary>Holds settling a sign against what every settled sign said, so the two are one.</summary>
        private readonly object _said = new();

        private readonly List<Task> _saidWrites = [];

        /// <summary>Under <see cref="_said"/>: what recording the sign that settled raised, where it raised anything.</summary>
        private ExceptionDispatchInfo? _unrecorded;

        /// <summary>
        /// What recording the sign that settled raised (<see cref="BecauseAsync"/>'s settling) - a held run's abandonment its
        /// journal could not take, a place its path cannot be told past (<see cref="UntoldPathException"/>), that failure
        /// with a place the defect recorded in its place met beside it, or a defect met making the record
        /// (<see cref="HostRunRecorder.Abandon"/>) - where it raised anything: the stop is then no result of the run's, and the
        /// request ends in what was raised, told with it - a defect as the defect it is, any other as a defect (70) only by
        /// the agent's last resort - never with the completion line a later agent would read as the run's end.
        /// </summary>
        public ExceptionDispatchInfo? Unrecorded
        {
            get
            {
                lock (_said)
                {
                    return _unrecorded;
                }
            }
        }

        /// <summary>
        /// The line the request ends with where <see cref="Unrecorded"/> is set, said by each path it ends by - the run's own
        /// answer and the last resort alike (<see cref="HostAgentProtocol.UnrecordedStopLine"/>), each writing it with the host's
        /// home as <c>~</c> (<see cref="HomeShorthand"/>), as every line the agent tells another machine is; <see langword="null"/>
        /// where it is not.
        /// </summary>
        public string? UnrecordedLine => Unrecorded is { } unrecorded ? LineOf(unrecorded) : null;

        /// <summary>
        /// The line a request ends with where recording its stop raised <paramref name="unrecorded"/> (<see cref="UnrecordedLine"/>):
        /// what was raised in the words the one reader of an end gives it (<see cref="KnownCauses.Words"/>) - a file failure in
        /// its own, a place in its refusal's, a defect as the session says one, and several raised together each in its own,
        /// the first first - never the words of the type they were raised together as, so the line says what the request's
        /// end says.
        /// </summary>
        /// <param name="unrecorded">What recording the stop raised.</param>
        public static string LineOf(ExceptionDispatchInfo unrecorded)
            => HostAgentProtocol.UnrecordedStopLine(KnownCauses.Words(unrecorded.SourceException).TrimEnd('.'));

        /// <summary>
        /// The request was answered - its run about to say how it finished, or its serving left: no sign that comes
        /// after it says or cancels anything, and each sign that came before it is held for what it said.
        /// </summary>
        public void Served()
        {
            lock (_said)
            {
                _settled = true;
            }
        }

        /// <summary>
        /// The writing of everything this one has said, together: what anything said after it - the line that says a run
        /// finished - waits on, so each stands behind what was said before it whatever thread each was said on. Taken
        /// once the request is answered (<see cref="Served"/>), so a sign that settled is in it and one that did not
        /// never will be. A say that never finishes being written keeps what waits on it unwritten.
        /// </summary>
        public Task SaidAsync()
        {
            Task[] said;

            lock (_said)
            {
                said = [.. _saidWrites];
            }

            return Task.WhenAll(said);
        }

        /// <summary>
        /// Whether nothing this one writes now is read: a line said to it is still unwritten, where one whose reader had
        /// stopped reading never returns - as the console's own writer does not where the pipe it writes to is full. Read
        /// as the agent is about to end, once what the request started has been ended, so a line said before has had the
        /// whole unwinding of the request to be taken in, and a stream that takes lines takes one in far less; never a time
        /// of the code's own.
        /// </summary>
        public bool ReadsNothing
        {
            get
            {
                lock (_said)
                {
                    return _saidWrites.Any(said => !said.IsCompleted);
                }
            }
        }

        /// <summary>
        /// Begins writing what a wait told while the request unwinds, as <see cref="BecauseAsync"/> says a sign, and holds
        /// the writing among what this one has said: each tell is a say of this one's, told on the thread the wait runs
        /// on, so the line that says a run finished stands behind it. Nothing where this one says nothing.
        /// </summary>
        /// <param name="told">What the wait told.</param>
        public void Told(WaitTold told)
        {
            if (error is null)
            {
                return;
            }

            var (_, written) = SayingAsync(error, [told.Line()]);

            lock (_said)
            {
                _saidWrites.Add(written);
            }
        }

        /// <summary>
        /// Whether the machine that asked has gone, <paramref name="why"/> saying how that was told, and <paramref name="say"/>
        /// whether it is written where that machine would read it.
        /// </summary>
        /// <param name="why">How it was told.</param>
        /// <param name="say">Whether it is written where that machine would read it.</param>
        /// <param name="settling">
        /// What is recorded with the settling, inside it: done only where this sign is the one that settles, so nothing it
        /// records stands beside a run that answered first.
        /// </param>
        public async Task BecauseAsync(string why, bool say, Action? settling = null)
        {
            Task? begun = null;

            // Settling and the say it makes are one: a run that answers as this is told either holds this say's writing
            // in what it waits on, or is answered already and this says nothing at all.
            lock (_said)
            {
                if (_settled)
                {
                    return;
                }

                _settled = true;
                Why = why;

                try
                {
                    settling?.Invoke();
                }
                catch (Exception ex)
                {
                    // The sign still stops the run; its record's failure ends the request in place of the run's result - a
                    // place the journal's path cannot be told past as well, the record's failure with a place its defect's
                    // record met beside it, and a defect met making the record (HostRunRecorder.Abandon), each read by the
                    // one reader of an end, kept and raised as it came, never lost with a watch nobody awaits while the run
                    // goes on.
                    _unrecorded = ExceptionDispatchInfo.Capture(ex);
                }

                // Said before anything is cancelled, so that it stands before whatever the command says as it stops,
                // and its completion line.
                if (say && error is not null)
                {
                    var (b, written) = SayingAsync(
                        error,
                        [FailureLine.For(HostAgentProtocol.CommandName, $"the machine that asked has gone - {why} - so what it started here is stopped")]);
                    _saidWrites.Add(written);
                    begun = b;
                }
            }

            if (begun is not null)
            {
                await begun.ConfigureAwait(false);
            }

            // A request served as this was told has let go of its token already.
            await abandoned.TryCancelAsync().ConfigureAwait(false);
        }

        /// <summary>
        /// Begins writing <paramref name="lines"/> where the machine that asked reads, from another thread, and answers
        /// the writing begun and the writing itself: the begun, so nothing waits on a line nobody reads - the console's
        /// own writer writes where it is called and hands back nothing to stop waiting on, and one whose reader had
        /// stopped reading held the cancellation it came before, for as long as the connection stood; the writing, so
        /// what is said after it can stand behind it, and so a process about to end can stand behind the last thing said.
        /// The lines are handed to the writer as one write - each ended as the writer ends a line, the last included - and
        /// flushed once, so nothing the run says is written between them; that the last of them is written before the
        /// process ends is the awaiting of the writing - the Written this answers - not the one call.
        /// </summary>
        public static (Task Begun, Task Written) SayingAsync(TextWriter error, IReadOnlyList<string> lines)
        {
            var begun = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var said = string.Concat(lines.Select(line => line + error.NewLine));

            var written = Task.Run(async () =>
            {
                begun.TrySetResult();

                try
                {
                    await error.WriteAsync(said).ConfigureAwait(false);
                    await error.FlushAsync(CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is ObjectDisposedException)
                {
                    // Nobody is reading.
                }
            });

            return (begun.Task, written);
        }
    }

    /// <summary>Refuses the request, saying why as the machine that asked is told it.</summary>
    private async Task<int> RefuseAsync(TextWriter error, int exitCode, string message)
    {
        await error.WriteLineAsync(FailureLine.For(HostAgentProtocol.CommandName, _home.Shown(message))).ConfigureAwait(false);
        return exitCode;
    }
}
