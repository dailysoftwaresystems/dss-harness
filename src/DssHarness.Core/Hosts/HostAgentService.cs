using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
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
/// What a run request starts never outlives the machine that asked for it. That machine has gone when the input it holds
/// open ends, when that input cannot be read, or when it stops writing the beat its request said it would write - the
/// one sign that needs nothing of whatever carries the input in between. What the request started is then cancelled and
/// waited for while anything it started still runs, however long that takes to stop; once nothing does and it still has
/// not answered - it reads what something its child left behind holds open, or writes a line nobody reads - the agent
/// ends its processes and itself, as it does where the agent is itself stopped meanwhile. A command past its point of no
/// return is waited for to its end. A hold is no run request: the process that holds a host awake between commands is
/// started to outlast the request that asked for it, and ends on its own seconds.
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
    HostAgentPatience? patience = null) : DssHarness.Core.Application.IUseCase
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

        // The protocol is read on its own first, so a request from a build that shapes requests differently is
        // refused as exactly that, rather than as whichever of its fields this build happens not to know.
        if (!TryReadProtocol(line, out var protocol, out var problem))
        {
            return await RefuseAsync(error, HarnessExit.UsageError, $"the request is not valid: {problem}").ConfigureAwait(false);
        }

        if (protocol != HostAgentProtocol.Version)
        {
            return await RefuseAsync(
                error,
                HarnessExit.UsageError,
                $"the request speaks protocol {protocol}, and {ToolPackage.Id} {_identity.Current.Version} on this host speaks {HostAgentProtocol.Version}").ConfigureAwait(false);
        }

        HostAgentRequest? request;

        try
        {
            request = JsonSerializer.Deserialize<HostAgentRequest>(line, HostAgentProtocol.JsonOptions);
        }
        catch (JsonException ex)
        {
            return await RefuseAsync(error, HarnessExit.UsageError, $"the request is not valid: {ex.Message}").ConfigureAwait(false);
        }

        if (request is null)
        {
            return await RefuseAsync(error, HarnessExit.UsageError, "the request is empty").ConfigureAwait(false);
        }

        // A beat no machine writes, every so many seconds below none: refused, where watched for it would be a silence that
        // has passed before it began, and the run cancelled at once. Any count of seconds from one up is a beat a host
        // watches for, however long: the silence it lets pass is a span of time that holds any count of them, waited in
        // looks that each fit a timer (WatchBeatAsync).
        if (request.BeatSeconds < 0)
        {
            return await RefuseAsync(
                error,
                HarnessExit.UsageError,
                $"the request says its asker writes a beat every {request.BeatSeconds.ToString(CultureInfo.InvariantCulture)} s, and a host counts "
                + "one of 0, for none, or of a second or more").ConfigureAwait(false);
        }

        // The machine that asked holds its end open while the request is served, so the end of the input means
        // it has gone: its ssh or wsl.exe was stopped, or the connection dropped. What the request started is
        // then cancelled, rather than left running where nobody waits for it. An input that never ends says
        // nothing, so a run request is cancelled as well once the beat it said it would write has stopped.
        using var abandoned = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using var served = new CancellationTokenSource();
        var gone = new Gone(abandoned, request.Kind == HostAgentRequestKind.Run ? error : null);
        var heard = new StrongBox<long>(_patience.Clock.GetTimestamp());
        var answers = new HostAnswers();

        _ = WatchInputAsync(input, new AnswerLines(request.Nonce, answers), heard, gone, _patience.Clock);

        if (request is { Kind: HostAgentRequestKind.Run, BeatSeconds: > 0 })
        {
            _ = WatchBeatAsync(_patience.BeatUnit * ((long)request.BeatSeconds * HostAgentProtocol.BeatsMissed), heard, gone, _patience, served.Token);
        }

        try
        {
            return await ServeAsync(request, answers, output, error, run, gone, abandoned.Token, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            // Nothing is said, or cancelled, for a request already answered.
            gone.Served();
            await served.CancelAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Serves <paramref name="request"/>, once it is read and its input is watched.</summary>
    private async Task<int> ServeAsync(
        HostAgentRequest request,
        HostAnswers answers,
        TextWriter output,
        TextWriter error,
        Func<string, string[], Dispatch, CancellationToken, Task<int>> run,
        Gone gone,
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

        return await WithinTheUnwindAsync(RunAsync(request, answers, output, error, run, gone, abandoned), request, error, gone, abandoned, cancellationToken)
            .ConfigureAwait(false);
    }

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
        // after this says it to nobody.
        gone.EndByLastResort();

        try
        {
            // What was ended is said once it has been tried, never before: said as any other end is, and best read by
            // nobody - the machine that asked has gone, or this agent was stopped.
            var ended = await _lastResort.EndStartedAsync().ConfigureAwait(false);
            var still = waited.Kind == WaitEndKind.Done
                ? "and waits, with nothing it started still running, on what will never end - the output of something its "
                    + "child left behind, or a line nobody reads"
                : "and this agent was stopped before it had stopped";

            var saying = Gone.SayingAsync(
                error,
                [
                    FailureLine.For(
                        HostAgentProtocol.CommandName,
                        _home.Shown(
                            $"what the request started here was cancelled{(gone.Why is { } why ? $" - {why}" : string.Empty)} - {still}: "
                            + $"{ended}, and this process ends")),
                    .. request.Nonce is { Length: > 0 } nonce ? [HostAgentProtocol.CompletionLine(nonce, HarnessExit.Cancelled)] : Array.Empty<string>(),
                ]);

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
            _lastResort.End(HarnessExit.Cancelled);
        }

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
            try
            {
                _holds.End();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return await RefuseAsync(error, HarnessExit.HostUnavailable, $"the hold here could not be ended: {ex.Message.TrimEnd('.')}").ConfigureAwait(false);
            }

            return HarnessExit.Success;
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
                new Dictionary<string, string>(request.KeepAwakeEnvironment, StringComparer.OrdinalIgnoreCase),
                [.. request.KeepAwakeDirectories]));

            _launcher.StartSelf([HoldAwakeService.CommandName, generation]);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ProgramStartException)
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
        var (space, unmeasured) = room.SpaceAt is { Length: > 0 } spaceAt ? DiskSpace.Measure(_fileSystem, ResolveDirectory(spaceAt)) : (null, null);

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
            SpaceUnmeasured = unmeasured,
            Builds = [.. room.Builds.Distinct(StringComparer.Ordinal).Select(BuildRoom)],

            // Read here, by the machine whose file it is, as it reads it to admit its legs: another machine's look at it
            // would be a second reading of a file only this one keeps.
            MachineSettings = MachineSettings(),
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
        Space = Told(info.Space),
        SpaceUnmeasured = Told(info.SpaceUnmeasured),
        Builds = [.. info.Builds.Select(build => build with { Disk = Told(build.Disk), Unmeasured = Told(build.Unmeasured) })],
        MachineSettings = info.MachineSettings is { } settings ? settings with { Path = Told(settings.Path), Problem = Told(settings.Problem) } : null,
    };

    private string? Told(string? text) => text is null ? null : _home.Shown(text);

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
    /// it, and the room where it is: a record that cannot be read records nothing.
    /// </summary>
    private BuildDirectoryRoom BuildRoom(string asked)
    {
        var directory = ResolveDirectory(asked);
        var (space, unmeasured) = DiskSpace.Measure(_fileSystem, directory);

        return new BuildDirectoryRoom(asked, _fileSystem.DirectoryExists(directory), Build.BuildRecord.BytesIn(_fileSystem, directory), space, unmeasured);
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
    private async Task<int> RunAsync(
        HostAgentRequest request,
        HostAnswers answers,
        TextWriter output,
        TextWriter error,
        Func<string, string[], Dispatch, CancellationToken, Task<int>> run,
        Gone gone,
        CancellationToken cancellationToken)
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

        var exitCode = await ServeRunAsync(request, answers, error, run, cancellationToken).ConfigureAwait(false);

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

        await error.WriteLineAsync(HostAgentProtocol.CompletionLine(request.Nonce, exitCode)).ConfigureAwait(false);
        await error.FlushAsync(CancellationToken.None).ConfigureAwait(false);

        return exitCode;
    }

    private async Task<int> ServeRunAsync(
        HostAgentRequest request,
        HostAnswers answers,
        TextWriter error,
        Func<string, string[], Dispatch, CancellationToken, Task<int>> run,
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
        catch (HarnessException ex)
        {
            return await RefuseAsync(error, ex.ExitCode, ex.Message).ConfigureAwait(false);
        }

        var directory = ResolveDirectory(request.Directory);

        if (!_fileSystem.DirectoryExists(directory))
        {
            return await RefuseAsync(
                error,
                HarnessExit.HostUnavailable,
                $"this host has no copy of the repository at '{directory}'").ConfigureAwait(false);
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
            await using var awake = _keepAwake.Hold(
                HostAgentProtocol.CommandName,
                request.Arguments[0].Text,
                new LocalHostConfig { KeepAwake = [.. request.KeepAwake], Env = new(request.KeepAwakeEnvironment, StringComparer.OrdinalIgnoreCase) },
                [.. request.KeepAwakeDirectories],
                cancellationToken);

            return await run(directory, [.. request.Arguments.Select(argument => argument.Text)], dispatch, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            // A command reports its own failures as exit codes, so what escapes here is entering the copy: a
            // directory this user may not enter exists all the same.
            return await RefuseAsync(
                error,
                HarnessExit.HostUnavailable,
                $"this host's copy of the repository at '{directory}' could not be entered: {ex.Message}").ConfigureAwait(false);
        }
        catch (HarnessException ex)
        {
            // What the request itself asked for could not be done - a keepAwake command naming a placeholder
            // this build cannot fill, above all. Said as the refusal it is, under this host's name.
            return await RefuseAsync(error, ex.ExitCode, ex.Message).ConfigureAwait(false);
        }
    }

    /// <summary>Expands a leading <c>~</c> to this user's home directory, the way host configuration writes a path.</summary>
    private string ResolveDirectory(string directory)
    {
        if (directory == "~")
        {
            return _platform.HomeDirectory;
        }

        return Platform.PlatformPaths.IsHomeRelative(directory)
            ? Path.GetFullPath(Path.Combine(_platform.HomeDirectory, directory[2..]))
            : directory;
    }

    /// <summary>Reads the protocol a request speaks, and nothing else of it. A request that names none speaks this build's.</summary>
    private static bool TryReadProtocol(string line, out int protocol, out string problem)
    {
        protocol = HostAgentProtocol.Version;
        problem = string.Empty;

        try
        {
            using var document = JsonDocument.Parse(line, JsonDepth.Document);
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
    /// whatever follows the request is a beat, and each of its <paramref name="lines"/> may be an answer too - and says the
    /// machine that asked has gone once the input ends, or cannot be read.
    /// </summary>
    private static async Task WatchInputAsync(TextReader input, AnswerLines lines, StrongBox<long> heard, Gone gone, TimeProvider clock)
    {
        var buffer = new char[256];
        var failed = false;
        string why;

        try
        {
            while (await input.ReadAsync(buffer.AsMemory(), CancellationToken.None).ConfigureAwait(false) is > 0 and var read)
            {
                Volatile.Write(ref heard.Value, clock.GetTimestamp());
                lines.Read(buffer.AsSpan(0, read));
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
        await gone.BecauseAsync(why, say: failed).ConfigureAwait(false);
    }

    /// <summary>
    /// Says the machine that asked has gone once nothing has been read on its input for <paramref name="silence"/>:
    /// looked at <see cref="HostAgentProtocol.SilenceLooks"/> times in that long, by <paramref name="patience"/>'s clock,
    /// until <paramref name="served"/> - and at least every <see cref="Waits.SaidEvery"/>, so the silence of a beat of any
    /// length is waited in looks that each fit a timer.
    /// </summary>
    private static async Task WatchBeatAsync(TimeSpan silence, StrongBox<long> heard, Gone gone, HostAgentPatience patience, CancellationToken served)
    {
        var look = Waits.Shorter(silence / HostAgentProtocol.SilenceLooks, Waits.SaidEvery);

        try
        {
            while (patience.Clock.GetElapsedTime(Volatile.Read(ref heard.Value)) < silence)
            {
                await patience.Pause(look, served).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
        {
            return;
        }

        // Said, because this is the one sign that may be wrong: a machine still there, whose beats were held up, reads why
        // its run was stopped.
        await gone.BecauseAsync(
            $"it wrote nothing on the input it holds open here for {Math.Ceiling(silence.TotalSeconds).ToString(CultureInfo.InvariantCulture)} s, where it "
            + "writes a beat while it is there",
            say: true).ConfigureAwait(false);
    }

    /// <summary>
    /// Gathers what follows a request on its input into lines, however they are cut as they are read, and gives
    /// <paramref name="answers"/> each whole one that answers a question of the request's command.
    /// </summary>
    /// <param name="nonce">The request's nonce; a request with none runs no command, and nothing answers it.</param>
    /// <param name="answers">What waits for the answers.</param>
    private sealed class AnswerLines(string? nonce, HostAnswers answers)
    {
        private readonly StringBuilder _line = new();

        /// <summary>Takes the next characters read.</summary>
        public void Read(ReadOnlySpan<char> read)
        {
            for (var end = read.IndexOf('\n'); end >= 0; end = read.IndexOf('\n'))
            {
                _line.Append(read[..end]);

                if (!string.IsNullOrWhiteSpace(nonce) && HostAgentProtocol.TryReadAnswerLine(_line.ToString(), nonce, out var question, out var text))
                {
                    answers.Take(question, text);
                }

                _line.Clear();
                read = read[(end + 1)..];
            }

            _line.Append(read);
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
        public async Task BecauseAsync(string why, bool say)        {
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
                catch (Exception ex) when (ex is IOException or ObjectDisposedException)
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
