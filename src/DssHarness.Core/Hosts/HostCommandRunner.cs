using System.Collections.Frozen;
using System.Globalization;
using DssHarness.Core.Output;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Core.Hosts;

/// <summary>Everything needed to start a program on one host.</summary>
public sealed record HostConnection
{
    /// <summary>Nothing has been resolved on a connection yet.</summary>
    private static readonly FrozenDictionary<string, ProgramLocation> NoPrograms =
        new Dictionary<string, ProgramLocation>(StringComparer.Ordinal).ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>The host.</summary>
    public required HostId Host { get; init; }

    /// <summary>
    /// The distribution wsl.exe is given, read from the item's <c>.env</c> rather than from
    /// <c>config.json</c>, which git tracks and which therefore names no machine. WSL only.
    /// </summary>
    public string? Distribution { get; init; }

    /// <summary>
    /// The host's address as the item's <c>.env</c> declares it: a name, or an IP address. ssh is always
    /// given this, so that every Host block written for it applies. ssh only.
    /// </summary>
    public string? Address { get; init; }

    /// <summary>
    /// The name ssh's own configuration has it dial for <see cref="Address"/>, as <c>ssh -G</c> says it, the address itself
    /// where it maps none: what ssh names the host by in its own words. <see langword="null"/> where ssh could not say.
    /// ssh only.
    /// </summary>
    public string? HostName { get; init; }

    /// <summary>
    /// The address ssh dials in place of looking the name up, for every call the connection makes, while it
    /// holds; <see langword="null"/> where ssh looks the name up itself, or a jump host or a command it
    /// reaches the host through does. ssh only.
    /// </summary>
    public SshPin? Pin { get; init; }

    /// <summary>
    /// Every address the name ssh dials has resolved to here, <see cref="Pin"/>'s among them, shared by every copy
    /// of the connection: ssh names whichever it dialled when it fails, and each is written as <see cref="Address"/>
    /// wherever what the host said is shown or kept. <see langword="null"/> where no name was looked up here,
    /// as for a host reached through a jump host or a command. ssh only.
    /// </summary>
    public ResolvedAddresses? Resolved { get; init; }

    /// <summary>The user ssh logs in as, read from the item's <c>.env</c>. ssh only.</summary>
    public string? User { get; init; }

    /// <summary>The port ssh connects to. ssh only.</summary>
    public int Port { get; init; } = Secrets.SshItem.DefaultPort;

    /// <summary>The private key file ssh offers, and the only one it offers. ssh only.</summary>
    public string? KeyFile { get; init; }

    /// <summary>The file holding the host keys ssh may accept for this host. ssh only.</summary>
    public string? KnownHostsFile { get; init; }

    /// <summary>Seconds ssh may take to open the connection. ssh only.</summary>
    public int ConnectTimeoutSeconds { get; init; } = 25;

    /// <summary>Seconds between keep-alive probes; an unanswered probe ends the connection. ssh only.</summary>
    public int KeepAliveSeconds { get; init; } = 30;

    /// <summary>
    /// Seconds a host that sleeps is given to wake (<c>wakeWaitSeconds</c>), each time it is reached anew: at the first
    /// connection, and in each try after the host was lost (<see cref="HostOutages"/>); none for any other host. ssh only.
    /// </summary>
    public int WakeWaitSeconds { get; init; }

    /// <summary>
    /// The directory on this machine ssh starts in. Every path ssh is given is absolute, so this
    /// decides nothing ssh resolves - but it decides which ssh starts where the PATH holds an entry
    /// that is no whole path, read from there (the client named by HostConnector's SshClientAsync,
    /// looked for from this directory, for that reason); and it keeps ssh out of a directory this
    /// process may be about to delete. ssh only.
    /// </summary>
    public string? LocalDirectory { get; init; }

    /// <summary>The kind of shell the ssh server runs commands with, once measured. ssh only.</summary>
    public RemoteShell Shell { get; init; } = RemoteShell.Standard;

    /// <summary>
    /// Where each program asked about is on the host, by the name it was asked for, once measured.
    /// Measured per connection and never assumed: the PATH of a command run without a login shell is
    /// not the PATH a login shell shows, and on macOS it does not carry <c>/opt/homebrew/bin</c>.
    /// </summary>
    public IReadOnlyDictionary<string, ProgramLocation> Programs { get; init; } = NoPrograms;

    /// <summary>
    /// The host's home directory, a whole POSIX path as the host said it when a search for a program needed it;
    /// <see langword="null"/> until one did, or where what it said was no such path. Kept so that a program
    /// found under it off the PATH is named in the host's reason with the home as <c>~</c>, as a host names its
    /// own home to the machine that asks.
    /// </summary>
    public string? Home { get; init; }

    /// <summary>What was measured about <paramref name="program"/> here, or <see langword="null"/> when it was never asked about.</summary>
    public ProgramLocation? Located(string program)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(program);

        return Programs.TryGetValue(program, out var location) ? location : null;
    }

    /// <summary>
    /// How <paramref name="program"/> has to be spelt to start it here: its absolute path when the
    /// PATH of a command run without a login shell does not name it - refused as it is started where a command line here
    /// cannot carry it as its program - and the name itself otherwise, which that PATH resolves to the copy found.
    /// </summary>
    public string Spell(string program)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(program);

        return Located(program) is { Found: ProgramFound.OffPath, Path: { } path } ? path : program;
    }

    /// <summary>
    /// How the copy a survey of this host found as <paramref name="location"/> is spelt to start that copy here: by its
    /// path - one the host wrote from its home as <c>~</c> spelt from the home directory a command here starts in - and
    /// by the program's name only where a command line to this host cannot carry that path as its program and the survey
    /// shows the PATH of a command run here resolves the name to that same path (<see cref="NamesThisCopy"/>). Never by
    /// the name in place of the copy found: a path no command line here carries as its program, the PATH naming another
    /// copy or none by the name, is spelt as it is, and refused as it is started (<see cref="RemoteCommandLine.WhyNoProgram"/>),
    /// naming the path, why and the path to move it to. A program the survey found nowhere is spelt by its name.
    /// </summary>
    /// <param name="location">Where the host's survey found the program.</param>
    /// <param name="around">
    /// What the survey that found it put around the PATH of a command run here - its host's program directories, a
    /// directory raised ahead of that PATH among them; <see langword="null"/> where it looked on another PATH, a developer
    /// environment's, which shows nothing of that one.
    /// </param>
    /// <remarks>
    /// By the path wherever it can be: the survey looks in the searched directories, and ahead of the PATH in a directory
    /// a declared tool's minimum version raised, neither of which the PATH of a command run here names.
    /// </remarks>
    public string Spell(ProgramLocation location, ProgramDirectories? around)
    {
        ArgumentNullException.ThrowIfNull(location);

        if (location.Path is not { } path || ProcessRunner.IsPath(location.Program))
        {
            return location.Program;
        }

        var spelled = path.StartsWith("~/", StringComparison.Ordinal) || path.StartsWith(@"~\", StringComparison.Ordinal) ? path[2..] : path;

        return Host.Kind == HostKind.Ssh && !RemoteCommandLine.IsProgram(spelled, Shell) && NamesThisCopy(location, around)
            ? location.Program
            : spelled;
    }

    /// <summary>
    /// Whether the survey that found <paramref name="location"/> shows the PATH of a command run here resolves its name
    /// to that same copy: found on that PATH (<see cref="ProgramFound.OnPath"/>) with nothing put ahead of it - no copy a
    /// minimum version raised ahead of the PATH's first (<see cref="ProgramLocation.PassedOver"/>), and not in a directory
    /// raised ahead of the PATH, which a command run here is not given. Never where <paramref name="around"/> is
    /// <see langword="null"/>, the survey having looked on another PATH, nor where the copy's directory cannot be read.
    /// </summary>
    private static bool NamesThisCopy(ProgramLocation location, ProgramDirectories? around)
    {
        if (around is null || location.Found != ProgramFound.OnPath || location.PassedOver is not null || location.Path is not { } path)
        {
            return false;
        }

        // Read as either system writes a path, and compared in any case: a raised directory missed would start another copy.
        var end = path.AsSpan().LastIndexOfAny('/', '\\');

        if (end < 0)
        {
            return false;
        }

        var directory = path[..end].TrimEnd('/', '\\');

        return !around.Raised.Any(raised => string.Equals(raised.TrimEnd('/', '\\'), directory, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Drops what was measured about <paramref name="program"/>, so that the next resolution measures
    /// it again. Used after installing one: what was true before the install is exactly what the
    /// install changed, and reusing it would start the copy that was not there.
    /// </summary>
    public HostConnection Forget(string program)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(program);

        return this with
        {
            Programs = Programs
                .Where(entry => !string.Equals(entry.Key, program, StringComparison.Ordinal))
                .ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.Ordinal),
        };
    }
}

/// <summary>A program to run on a host, and what to hand it.</summary>
public sealed record HostCommand
{
    /// <summary>The program: a name looked up on the host's PATH, or a path from the home directory.</summary>
    public required string Program { get; init; }

    /// <summary>
    /// Arguments. Over ssh each one must be a word every shell reads literally; anything else belongs
    /// in <see cref="StandardInput"/>.
    /// </summary>
    public IReadOnlyList<string> Arguments { get; init; } = [];

    /// <summary>
    /// What is written to the program's standard input - text, or what a writer writes as it makes it - which is then
    /// closed unless <see cref="HoldStandardInputOpen"/> is set; empty by default. ssh forwards whatever input it is
    /// given, so the program on the host reads exactly this, and nothing piped to DssHarness.
    /// </summary>
    public ChildInput StandardInput { get; init; } = string.Empty;

    /// <summary>
    /// Keeps standard input open until the program exits, so that a program watching for its end learns when
    /// this process has gone; see <see cref="ProcessRequest.HoldStandardInputOpen"/>.
    /// </summary>
    public bool HoldStandardInputOpen { get; init; }

    /// <summary>
    /// What is written to the program's standard input again and again while it is held open, so that a program that
    /// counts on it learns this process has gone where the input's end never says so; see
    /// <see cref="ProcessRequest.StandardInputBeat"/>.
    /// </summary>
    public InputBeat? StandardInputBeat { get; init; }

    /// <summary>
    /// Further lines for the program's standard input, written as they come while it is held open; see
    /// <see cref="ProcessRequest.StandardInputLines"/>.
    /// </summary>
    public ChildLines? StandardInputLines { get; init; }

    /// <summary>Wall clock budget, or <see langword="null"/> for none.</summary>
    public TimeSpan? Timeout { get; init; }

    /// <summary>
    /// Binds the local process that reaches the host - ssh, wsl.exe, or the program itself on this machine - to this
    /// process's life, as a leg's own phase is bound; see <see cref="ProcessRequest.Bound"/>. A leg dispatched to a host
    /// is: its dispatcher on Windows ends with this process, and under a machine step's process scope it is apart from
    /// the engine's terminal and recorded while it runs, as a local leg's phase is.
    /// </summary>
    public bool Bound { get; init; }

    /// <summary>
    /// Runs the program as root: in a WSL distribution, as WSL's own root user, which asks for no password. No other host
    /// runs a command so, and one asked to starts nothing: root is reached there only through a password.
    /// </summary>
    public bool AsRoot { get; init; }

    /// <summary>
    /// Receives each line the program writes to standard output, as it arrives. One that throws is handed no more lines,
    /// and what it threw is raised once the program has gone.
    /// </summary>
    public Action<string>? OnOutputLine { get; init; }

    /// <summary>Receives each line the program writes to standard error, as it arrives, as <see cref="OnOutputLine"/> does.</summary>
    public Action<string>? OnErrorLine { get; init; }

    /// <summary>
    /// How much of standard output the result keeps: all of it, unless the caller keeps what it needs of each line
    /// <see cref="OnOutputLine"/> receives; see <see cref="ProcessRequest.OutputKept"/>.
    /// </summary>
    /// <remarks>
    /// What a host relays is as long as what its command prints, and a leg that runs there under --verbose prints every
    /// line its steps do: kept whole here too, two gigabytes of one step's output would end this machine's run as they
    /// ended the host's.
    /// </remarks>
    public StreamKept OutputKept { get; init; }

    /// <summary>How much of standard error the result keeps, as <see cref="OutputKept"/> says of standard output.</summary>
    public StreamKept ErrorKept { get; init; }

    /// <summary>
    /// Whether each stream's last line, where it ended with no line feed after it, is dropped rather than handed on: a held
    /// run's relay, whose every line is ended, so one with none was cut short by a lost connection and is relayed whole
    /// again, and a sync's request, whose cut answer is no answer (<see cref="ProcessRequest.DropsUnendedLastLine"/>).
    /// </summary>
    public bool DropsUnendedLastLine { get; init; }

    /// <summary>
    /// Where standard output is written whole as it arrives, so the result's tail is quoted by reference to it; see
    /// <see cref="ProcessRequest.OutputLog"/>. Over ssh and WSL it is what the local process that reaches the host relays,
    /// a host's startup output before the mark among it; <see langword="null"/> where the caller keeps or shows each line
    /// itself.
    /// </summary>
    public string? OutputLog { get; init; }

    /// <summary>Where standard error is written whole as it arrives, as <see cref="OutputLog"/> says of standard output.</summary>
    public string? ErrorLog { get; init; }
}

/// <summary>
/// Starts programs on hosts: this machine, a WSL distribution, or an ssh host. The only place that knows
/// how wsl.exe and ssh are invoked.
/// </summary>
public interface IHostCommandRunner
{
    /// <summary>Runs <paramref name="command"/> on the host <paramref name="connection"/> reaches.</summary>
    /// <exception cref="HarnessException">wsl.exe or ssh would not start, so the host could not be reached.</exception>
    /// <exception cref="ProgramStartException">
    /// A program run on this machine is not installed or would not start; or an ssh host's program is one no command line
    /// sent there carries as the program it runs (<see cref="RemoteCommandLine.WhyNoProgram"/>) - a path holding a space, a
    /// quote, an <c>=</c> - refused before anything is sent, naming it, why and the path to move it to, never started by
    /// another word. Either way nothing ran there.
    /// </exception>
    Task<ProcessResult> RunAsync(HostConnection connection, HostCommand command, CancellationToken cancellationToken = default);

    /// <summary>Runs <see cref="RemoteCommandLine.ShellProbe"/> on an ssh host, to learn which kind of shell it has.</summary>
    /// <exception cref="HarnessException">ssh would not start, so the host could not be reached.</exception>
    Task<ProcessResult> ProbeShellAsync(HostConnection connection, CancellationToken cancellationToken = default);

    /// <summary>
    /// Asks ssh what it would do to reach an ssh host over <paramref name="connection"/>, with <c>ssh -G</c>,
    /// which reads its configuration and prints the settings it would connect with, and connects to nothing.
    /// </summary>
    /// <exception cref="HarnessException">ssh would not start, so the host could not be reached.</exception>
    Task<ProcessResult> ReadSshSettingsAsync(HostConnection connection, CancellationToken cancellationToken = default);

    /// <summary>
    /// Asks WSL which distribution is its default, by running <c>printenv WSL_DISTRO_NAME</c> in it: the
    /// distribution answers with its own name.
    /// </summary>
    /// <exception cref="HarnessException">wsl.exe would not start, so WSL could not be reached.</exception>
    Task<ProcessResult> ProbeDefaultWslDistributionAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Asks WSL which of its distributions are running, with <c>wsl --list --running --quiet</c>: each one's name on a line
    /// of its own, and nothing where none is.
    /// </summary>
    /// <exception cref="HarnessException">wsl.exe would not start, so WSL could not be reached.</exception>
    Task<ProcessResult> ListRunningWslDistributionsAsync(CancellationToken cancellationToken = default);
}

/// <inheritdoc cref="IHostCommandRunner"/>
public sealed class HostCommandRunner(IProcessRunner processRunner) : IHostCommandRunner
{
    /// <summary>The program that reaches WSL distributions.</summary>
    public const string WslProgram = "wsl";

    /// <summary>The program that reaches ssh hosts.</summary>
    public const string SshProgram = "ssh";

    /// <summary>
    /// That the transport <paramref name="program"/> - <see cref="WslProgram"/> or <see cref="SshProgram"/> - is
    /// missing from this machine, as every reader says it: where a look found it nowhere, or found it as the start
    /// failed, alone; where only its start found none and no look could establish its place, given what that start said
    /// (<paramref name="why"/>), with whether it was there could not be established before it started said beside
    /// (<see cref="UnplacedStarts.Said"/>).
    /// </summary>
    /// <param name="program">The transport, as its request names it.</param>
    /// <param name="why">
    /// What its start said, where only that start found it missing and no look could establish its place; null where a
    /// look found it nowhere, or found it as the start failed.
    /// </param>
    public static string TransportMissing(string program, string? why)
        => UnplacedStarts.Said(program == WslProgram ? "wsl.exe was not found, so WSL is not installed on this machine" : $"{program} was not found on this machine", why);

    /// <summary>
    /// The environment every wsl.exe call runs with. wsl.exe writes its own messages in UTF-16 unless told
    /// otherwise, and a child's output is read as UTF-8.
    /// </summary>
    private static readonly FrozenDictionary<string, string?> WslEnvironment =
        new Dictionary<string, string?>(StringComparer.Ordinal) { ["WSL_UTF8"] = "1" }.ToFrozenDictionary(StringComparer.Ordinal);

    private readonly IProcessRunner _processRunner = processRunner;

    public async Task<ProcessResult> RunAsync(
        HostConnection connection,
        HostCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(command);

        return connection.Host.Kind switch
        {
            HostKind.Local => await _processRunner.RunAsync(BuildRequest(connection, command), cancellationToken).ConfigureAwait(false),
            HostKind.Ssh => await OverSshAsync(connection, ShellMarked(connection, command, NewShellMark()), cancellationToken).ConfigureAwait(false),
            _ => await ThroughTransportAsync(connection.Host.ToString(), BuildRequest(connection, command), cancellationToken).ConfigureAwait(false),
        };
    }

    /// <summary>
    /// A new mark for an ssh host's shell to write before the command (see <see cref="RemoteCommandLine.Marked"/>): named
    /// for the tool, so a reader of a raw capture can tell whose it is, and random, so no output holds it by chance.
    /// </summary>
    private static string NewShellMark() => $"{ToolPackage.Command}-{MarkedText.NewMark()}";

    /// <summary>
    /// The ssh calls that run <paramref name="command"/> on the host <paramref name="connection"/> reaches, its shell writing
    /// <paramref name="mark"/> first: each hands the command's own receivers only what follows the mark (see <see cref="MarkedLines"/>).
    /// </summary>
    private static Func<SshPin?, SshCall> ShellMarked(HostConnection connection, HostCommand command, string mark)
        => pin =>
        {
            var output = MarkedLines.For(mark, command.OnOutputLine);
            var error = MarkedLines.For(mark, command.OnErrorLine);
            var gated = command with { OnOutputLine = output is null ? null : output.Line, OnErrorLine = error is null ? null : error.Line };

            return new SshCall(BuildRequest(connection, gated, pin, mark), mark, output, error);
        };

    /// <summary>One ssh call, and what its shell writes first on each stream, where it writes anything.</summary>
    /// <param name="Request">The call.</param>
    /// <param name="Mark">What the shell writes first on each stream, or <see langword="null"/> where it writes nothing.</param>
    /// <param name="Output">Hands the lines of standard output on, where anything receives them.</param>
    /// <param name="Error">Hands the lines of standard error on, where anything receives them.</param>
    private sealed record SshCall(ProcessRequest Request, string? Mark = null, MarkedLines? Output = null, MarkedLines? Error = null);

    /// <summary>
    /// Runs the ssh call <paramref name="build"/> makes for <paramref name="connection"/>; and where it went to a
    /// pinned address and failed before any session began, drops the pin and runs it once more, letting ssh
    /// look the name up as it would have.
    /// </summary>
    /// <remarks>
    /// Nothing ran on the host before a session began, so running the call again runs nothing twice. The
    /// address resolved at the start of a command can stop answering part way through it - a machine that
    /// slept and woke with another lease, one that answers at another of its addresses - and ssh itself tries
    /// every address a name has. What the pinned call printed is kept apart from what the second one printed
    /// (<see cref="ProcessResult.EarlierError"/>): shown ahead of it, and no part of how the second one ended.
    /// </remarks>
    private async Task<ProcessResult> OverSshAsync(HostConnection connection, Func<SshPin?, SshCall> build, CancellationToken cancellationToken)
    {
        var (pin, result) = await AttemptAsync(connection, build, cancellationToken).ConfigureAwait(false);

        if (pin is null || !HostProbes.FailedBeforeAnySession(result, connection))
        {
            return result;
        }

        pin.Drop();

        var (_, again) = await AttemptAsync(connection, build, cancellationToken).ConfigureAwait(false);

        return again with
        {
            EarlierError = result.StandardError,
            Uncontained = result.Uncontained is not { } first ? again.Uncontained : again.Uncontained is not { } second ? first : $"{first}, and {second}",
        };
    }

    /// <summary>
    /// Runs the ssh call <paramref name="build"/> makes once, and says the pin it went to, or <see langword="null"/>
    /// where it let ssh look the host's name up itself - the connection was never pinned, or its pin was dropped - in
    /// which case the name is learnt afresh first, so that whichever address ssh dials is known, wherever this machine's
    /// own lookup returns it too, and written as the address declared in every line it says, as it says it (see
    /// <see cref="ResolvedAddresses"/>).
    /// </summary>
    /// <remarks>
    /// Whether the call is pinned is read once, and the call built from that reading: a copy of the connection running
    /// beside this one can drop the pin they share at any moment, and a call that learnt nothing because the pin held,
    /// then built once it was dropped, would let ssh dial an address nobody had learnt. Each stream keeps only what follows
    /// the mark the call's shell wrote first, where it wrote one. What ends it before ssh is started - a stop in the lookup,
    /// a command line no shell takes as it is - gave the host nothing, whatever call was made before it, which ran nothing
    /// there either: marked so (<see cref="HostOutages.MarkNeverServed"/>).
    /// </remarks>
    private async Task<(SshPin? Pin, ProcessResult Result)> AttemptAsync(
        HostConnection connection,
        Func<SshPin?, SshCall> build,
        CancellationToken cancellationToken)
    {
        var pin = connection.Pin is { Holds: true } holding ? holding : null;

        SshCall call;

        try
        {
            if (pin is null && connection.Resolved is { } resolved)
            {
                await resolved.LearnAsync(cancellationToken).ConfigureAwait(false);
            }

            call = build(pin);
        }
        catch (Exception unsent)
        {
            HostOutages.MarkNeverServed(unsent);
            throw;
        }

        var result = await ThroughTransportAsync(connection.Host.ToString(), call.Request, cancellationToken).ConfigureAwait(false);

        call.Output?.Ended();
        call.Error?.Ended();

        return (
            pin,
            call.Mark is not { } mark
                ? result
                : result with
                {
                    StandardOutput = MarkedText.Since(result.StandardOutput, mark),
                    StandardError = MarkedText.Since(result.StandardError, mark),
                });
    }

    /// <summary>
    /// Starts <paramref name="request"/>, whose program is the transport that reaches
    /// <paramref name="reached"/> - ssh, or wsl.exe.
    /// </summary>
    /// <remarks>
    /// What would not start is the transport itself - ssh, or wsl.exe in the middle of an update - so
    /// the host was never reached, whatever was asked of it: it is unavailable, which is no verdict
    /// about anything that runs there. Said here, where the program is known to be the transport,
    /// and not by a caller that cannot tell it from a program of its own; the cause travels with it,
    /// for a caller that names the host itself. A transport a look could not place was left to its start, and one that
    /// start finds none of is missing as one the look found nowhere is (<see cref="TransportMissing"/>), with whether it was
    /// there could not be established said beside only where a look asked as the start failed answers so
    /// (<see cref="UnplacedStarts.OrMissingAsync"/>), whether or not a caller looked before the start. Whatever ends the call
    /// before its transport has started - it would not start, or a stop came first - gave the host nothing, and is marked so
    /// (<see cref="HostOutages.MarkNeverServed"/>): the runner says when a child has started (<see cref="ProcessRequest.OnStarted"/>).
    /// </remarks>
    private async Task<ProcessResult> ThroughTransportAsync(string reached, ProcessRequest request, CancellationToken cancellationToken)
    {
        var started = false;
        var watched = request with
        {
            OnStarted = () =>
            {
                Volatile.Write(ref started, true);
                request.OnStarted?.Invoke();
            },
        };

        try
        {
            return await UnplacedStarts.OrMissingAsync(
                    _processRunner,
                    request.FileName,
                    () => _processRunner.RunAsync(watched, cancellationToken),
                    why => throw new ProgramStartException(request.FileName, TransportMissing(request.FileName, why)))
                .ConfigureAwait(false);
        }
        catch (ProgramStartException ex)
        {
            var unreached = new HarnessException(HarnessExit.HostUnavailable, $"{reached} could not be reached: {ReportText.Sentence(ex.Message)}", ex);

            HostOutages.MarkNeverServed(unreached);
            throw unreached;
        }
        catch (Exception raised)
        {
            // A stop the runner says came once the child had started says so, whether or not the start was told yet.
            if (!Volatile.Read(ref started) && KnownCauses.FirstEnd(raised) is not ProcessStoppedException)
            {
                HostOutages.MarkNeverServed(raised);
            }

            throw;
        }
    }

    public Task<ProcessResult> ProbeShellAsync(
        HostConnection connection,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);

        if (connection.Host.Kind != HostKind.Ssh)
        {
            throw new ArgumentException("Only an ssh host hands commands to a shell.", nameof(connection));
        }

        // Unmarked: which shell is there is what this asks, and how a mark is written is what the answer says.
        return OverSshAsync(
            connection,
            pin => new SshCall(SshRequest(connection, pin, RemoteCommandLine.ShellProbe) with { StandardInput = string.Empty }),
            cancellationToken);
    }

    public Task<ProcessResult> ReadSshSettingsAsync(
        HostConnection connection,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);

        if (connection.Host.Kind != HostKind.Ssh)
        {
            throw new ArgumentException("Only an ssh host has ssh settings.", nameof(connection));
        }

        return ThroughTransportAsync(
            connection.Host.ToString(),
            SshSettingsRequest(connection) with { StandardInput = string.Empty },
            cancellationToken);
    }

    /// <summary>
    /// The process that asks ssh what it would do for <paramref name="connection"/>: <c>ssh -G</c>, with every
    /// option a call over the connection is given, its pin's among them, and the same destination.
    /// </summary>
    public static ProcessRequest SshSettingsRequest(HostConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);

        return new()
        {
            FileName = SshProgram,
            Arguments = ["-G", .. SshOptions(connection, Holding(connection)), "--", Destination(connection)],
            WorkingDirectory = connection.LocalDirectory,
        };
    }

    public Task<ProcessResult> ProbeDefaultWslDistributionAsync(CancellationToken cancellationToken = default)
        => ThroughTransportAsync("WSL", DefaultWslDistributionRequest(), cancellationToken);

    /// <summary>
    /// The variable WSL sets, in every process it starts in a distribution, to that distribution's name: what the default
    /// distribution answers with its own name.
    /// </summary>
    public const string WslDistributionVariable = "WSL_DISTRO_NAME";

    /// <summary>
    /// The process that asks WSL for its default distribution. The name is read from inside that
    /// distribution rather than from wsl.exe's own listing, whose words are translated into the
    /// machine's language.
    /// </summary>
    public static ProcessRequest DefaultWslDistributionRequest() => new()
    {
        FileName = WslProgram,
        Arguments = ["--exec", "printenv", WslDistributionVariable],
        Environment = WslEnvironment,
        StandardInput = string.Empty,
    };

    public Task<ProcessResult> ListRunningWslDistributionsAsync(CancellationToken cancellationToken = default)
        => ThroughTransportAsync("WSL", RunningWslDistributionsRequest(), cancellationToken);

    /// <summary>
    /// The process that asks WSL which of its distributions are running: by name alone, which no language translates, where
    /// the listing's other words are translated into the machine's language.
    /// </summary>
    public static ProcessRequest RunningWslDistributionsRequest() => new()
    {
        FileName = WslProgram,
        Arguments = ["--list", "--running", "--quiet"],
        Environment = WslEnvironment,
        StandardInput = string.Empty,
    };

    /// <summary>The process that runs <paramref name="command"/> on the host <paramref name="connection"/> reaches.</summary>
    /// <param name="connection">The connection.</param>
    /// <param name="command">The command.</param>
    /// <param name="mark">
    /// What an ssh host's shell writes on each stream before the command (see <see cref="RemoteCommandLine.Marked"/>); none
    /// where left out. Neither this machine nor a WSL distribution starts a shell for a command, so none is written there.
    /// </param>
    public static ProcessRequest BuildRequest(HostConnection connection, HostCommand command, string? mark = null)
        => BuildRequest(connection, command, Holding(connection), mark);

    /// <summary>
    /// The process that runs <paramref name="command"/> on the host <paramref name="connection"/> reaches, going to
    /// <paramref name="pin"/>'s address where there is one, and an ssh host's shell writing <paramref name="mark"/> first
    /// where there is one.
    /// </summary>
    private static ProcessRequest BuildRequest(HostConnection connection, HostCommand command, SshPin? pin, string? mark)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(command);

        if (command.AsRoot && connection.Host.Kind != HostKind.Wsl)
        {
            throw new ArgumentException($"Only a WSL distribution runs a command as root, and {connection.Host} is none.", nameof(command));
        }

        var request = connection.Host.Kind switch
        {
            HostKind.Local => new ProcessRequest { FileName = command.Program, Arguments = command.Arguments },
            HostKind.Wsl => new ProcessRequest
            {
                FileName = WslProgram,

                // --exec starts the program without the distribution's shell, so each argument arrives
                // as it is; --cd ~ starts it in the home directory rather than in whatever the Windows
                // directory of this process translates to.
                Arguments =
                [
                    "--distribution",
                    Declared(connection.Distribution, nameof(HostConnection.Distribution)),
                    .. command.AsRoot ? ["--user", "root"] : Array.Empty<string>(),
                    "--cd",
                    "~",
                    "--exec",
                    command.Program,
                    .. command.Arguments,
                ],
                Environment = WslEnvironment,
            },
            _ => SshRequest(connection, pin, Marked(RemoteCommandLine.Join([Startable(connection, command.Program), .. command.Arguments], connection.Shell))),
        };

        return request with
        {
            StandardInput = command.StandardInput,
            HoldStandardInputOpen = command.HoldStandardInputOpen,

            // One whose input is held is stopped by that: by the stop written on it, or its end. An interruption typed at the
            // terminal ended ssh with it on Linux and macOS, before the stop was sent, and the run went on at the host. It
            // stays at the terminal, where a second ssh of a ProxyJump, which is given none of these options, may ask.
            IgnoresInterruption = command.HoldStandardInputOpen && connection.Host.Kind == HostKind.Ssh,
            StandardInputBeat = command.StandardInputBeat,
            StandardInputLines = command.StandardInputLines,
            Timeout = command.Timeout,
            Bound = command.Bound,
            OnOutputLine = command.OnOutputLine,
            OnErrorLine = command.OnErrorLine,
            OutputKept = command.OutputKept,
            ErrorKept = command.ErrorKept,
            DropsUnendedLastLine = command.DropsUnendedLastLine,
            OutputLog = command.OutputLog,
            ErrorLog = command.ErrorLog,
        };

        string Marked(string line) => mark is null ? line : RemoteCommandLine.Marked(line, mark, connection.Shell);
    }

    /// <summary>
    /// How ssh is invoked: everything the connection needs from the host's own item, on the command line,
    /// where it outranks what ssh's own configuration says. None is named with <c>-F</c>: a file passed so
    /// is read whatever its permissions, and a repository that named one would decide, through git, which
    /// machine a clone reaches. ssh still reads the user's and the system's own configuration for what the
    /// command line leaves unsaid - a ProxyJump there applies, and a HostName there is what is looked up
    /// and pinned - as it does for anybody, and the destination is always the address declared, so a Host
    /// block written for it matches.
    /// </summary>
    private static ProcessRequest SshRequest(HostConnection connection, SshPin? pin, string commandLine) => new()
    {
        FileName = SshProgram,
        Arguments =
        [
            .. SshOptions(connection, pin),

            // No terminal: standard input then carries its bytes unchanged, and nothing waits for a key.
            "-T",

            // What follows is the destination and the command, never an option of ssh's own, whatever either starts with:
            // ssh reads options after its destination too, and after this none.
            "--",
            Destination(connection),
            commandLine,
        ],
        WorkingDirectory = connection.LocalDirectory,
    };

    /// <summary>
    /// <paramref name="program"/>, the first word of a command line sent over ssh, refused as a program that could not start
    /// where the line cannot carry it exactly as the program it runs (<see cref="RemoteCommandLine.WhyNoProgram"/>) - a space
    /// or a quote in it, an <c>=</c> - naming it, why and the path to move it to: never swapped for another word, which would
    /// start whatever the host finds by it.
    /// </summary>
    /// <exception cref="ProgramStartException">The line cannot carry it exactly as the program to run.</exception>
    private static string Startable(HostConnection connection, string program)
        => RemoteCommandLine.WhyNoProgram(program, connection.Shell) is { } why
            ? throw new ProgramStartException(
                program,
                $"'{program}' could not be started on {connection.Host}: {why}, so no command line sent there starts it as its program; "
                    + $"move it to a path of {RemoteCommandLine.Characters(connection.Shell, program: true)} alone.")
            : program;

    /// <summary>Where every ssh call goes: the user and the address the host's item declares.</summary>
    private static string Destination(HostConnection connection)
        => $"{Declared(connection.User, nameof(HostConnection.User))}@{Declared(connection.Address, nameof(HostConnection.Address))}";

    /// <summary>The pin <paramref name="connection"/>'s calls go to now, or <see langword="null"/> where it has none that holds.</summary>
    private static SshPin? Holding(HostConnection connection) => connection.Pin is { Holds: true } pin ? pin : null;

    /// <summary>The options every ssh call over <paramref name="connection"/> is given, and <paramref name="pin"/>'s where it goes to one.</summary>
    private static string[] SshOptions(HostConnection connection, SshPin? pin)
        =>
        [
            "-i", Declared(connection.KeyFile, nameof(HostConnection.KeyFile)),

            // Only that key: without this, ssh offers every key an agent holds, and a host that counts
            // failed authentications locks the account before the right key is reached.
            "-o", "IdentitiesOnly=yes",

            // The host keys this repository set up, never the user's own file: a machine that never
            // connected by hand has none, and one that did may trust a key nobody here checked.
            "-o", $"UserKnownHostsFile={Declared(connection.KnownHostsFile, nameof(HostConnection.KnownHostsFile))}",

            // Batch mode: a host key not yet trusted, or a login that asks for a password, fails at once
            // with ssh's reason instead of waiting for somebody to type.
            "-o", "BatchMode=yes",
            "-o", $"ConnectTimeout={connection.ConnectTimeoutSeconds}",
            "-o", $"ServerAliveInterval={connection.KeepAliveSeconds}",
            "-o", "ServerAliveCountMax=1",

            // ssh's own log level, whatever a configuration asks: a quieter one (ERROR, QUIET) hides the words ssh ends a
            // session with - a keep-alive that went unanswered among them - so a startup file's line before them would be
            // read as how the call ended (SshEnd).
            "-o", "LogLevel=INFO",

            // Measured with OpenSSH for Windows 10.0p2 against a server whose key known_hosts held under a
            // name alone: reached by its address, ssh found no key; with the alias, it found it.
            .. pin is null ? [] : pin.Options(),
            "-p", connection.Port.ToString(CultureInfo.InvariantCulture),
        ];

    /// <summary>
    /// One part of a connection that the host's own item declares. Absent, it stops the call rather
    /// than falling back to a default: ssh's own defaults reach the current user on port 22 at
    /// whatever the name happens to resolve to, which is a machine nobody chose.
    /// </summary>
    private static string Declared(string? value, string part)
        => string.IsNullOrEmpty(value)
            ? throw new InvalidOperationException(
                $"The connection to this host declares no {part}; it is read from the host's item under .harness-config.")
            : value;
}
