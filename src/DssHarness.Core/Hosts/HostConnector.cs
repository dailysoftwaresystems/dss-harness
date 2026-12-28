using System.Globalization;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Secrets;

namespace DssHarness.Core.Hosts;

/// <summary>What opening a connection to one host found.</summary>
public sealed record HostConnectionResult
{
    /// <summary>How programs are started there, or <see langword="null"/> when none can be.</summary>
    public HostConnection? Connection { get; init; }

    /// <summary>
    /// The superuser credential the host's item declares, for an install that needs one; kept off the
    /// connection so that it travels only to the one call that writes it to standard input.
    /// </summary>
    public HostCredential? Superuser { get; init; }

    /// <summary>The host's operating system, when opening the connection measured it.</summary>
    public string? Os { get; init; }

    /// <summary>The host's processor, when opening the connection measured it.</summary>
    public string? Processor { get; init; }

    /// <summary>Why the host cannot be reached; empty when it can.</summary>
    public string Problem { get; init; } = string.Empty;

    /// <summary>
    /// How long the host took to answer, where it was reached only after waiting for it to wake; said with what
    /// inspection did there, so the window a host is given can be judged against what it took.
    /// </summary>
    public string? Woke { get; init; }

    /// <summary>
    /// How the connection was lost as it was opened, where it was (<see cref="HostOutages.LostUnder"/>), beside
    /// <see cref="Problem"/>, which says the same to a reader: whoever asks a host before its legs opens it again.
    /// </summary>
    public string? Lost { get; init; }

    /// <summary>
    /// Whether the host was never connected to - its name did not resolve, or nothing answered as an ssh server - so that
    /// after a try that lost it, it is lost still.
    /// </summary>
    public bool Unreached { get; init; }

    /// <summary>A host that cannot be reached, and why.</summary>
    /// <param name="problem">Why, as a lower-case fragment with its remedy after a semicolon.</param>
    public static HostConnectionResult Refused(string problem) => new() { Problem = problem };
}

/// <summary>
/// Opens a connection to a host: reads the host's own item, refuses before connecting when that item
/// is not safe to use, asks ssh what it would do and - unless ssh reaches the host through a jump host
/// or a command - establishes that the name ssh would look up resolves and pins the address it resolved
/// to, measures which shell answers, and measures where the programs it will be asked to run actually are.
/// </summary>
/// <remarks>
/// Separate from inspection because the two are needed apart: inspection then asks whether DssHarness
/// can run there, while provisioning has to reach a host that cannot yet run DssHarness at all, which
/// is the whole point of installing the SDK on it.
/// </remarks>
public interface IHostConnector
{
    /// <summary>Opens a connection to <paramref name="host"/>, or says why it cannot be opened.</summary>
    /// <param name="context">The repository whose configuration and secrets declare the host.</param>
    /// <param name="host">The host.</param>
    /// <param name="programs">Programs whose place on the host is measured while the connection is open.</param>
    /// <param name="cancellationToken">Stops the probes.</param>
    Task<HostConnectionResult> ConnectAsync(
        HarnessContext context,
        HostId host,
        IReadOnlyList<string> programs,
        CancellationToken cancellationToken = default);
}

/// <inheritdoc cref="IHostConnector"/>
public sealed class HostConnector(
    IHostPlatform platform,
    IProcessRunner processRunner,
    IHostCommandRunner hostCommands,
    IHostSecretsStore secrets,
    IHostAddressResolver addresses,
    IHostProgramResolver programs,
    SshWakeWindow wakeWindow,
    SyncedCopyRefusals copyRefusals,
    IHarnessOutput? output = null,
    TimeProvider? clock = null) : IHostConnector
{

    /// <summary>
    /// What is said, once a command typed in a copy the harness synced to a host could not reach a host: that
    /// it is such a copy, and where the command belongs.
    /// </summary>
    /// <remarks>
    /// Said for every kind of host, because inside a copy every kind is refused for the same underlying
    /// reason. Connection data is gitignored and never synced, and a copy on Linux or macOS has no WSL to
    /// reach at all; either way a leg naming another host is placed by the machine that syncs here. Each
    /// kind's own refusal is still said: what is missing is true, only not the whole of it. Said once, as the
    /// command ends (<see cref="SyncedCopyRefusals"/>), because it is the same for every host.
    /// </remarks>
    public const string SyncedCopyNotice =
        "This tree is a copy the harness synced to a host: connection data is never synced, so nothing here "
        + "reaches another machine. Run this from the machine that syncs to this one, which places the legs it "
        + "dispatches here";

    private readonly IHostPlatform _platform = platform;
    private readonly IProcessRunner _processRunner = processRunner;
    private readonly IHostCommandRunner _hostCommands = hostCommands;
    private readonly IHostSecretsStore _secrets = secrets;
    private readonly IHostAddressResolver _addresses = addresses;
    private readonly IHostProgramResolver _programs = programs;
    private readonly SshWakeWindow _wakeWindow = wakeWindow;
    private readonly SyncedCopyRefusals _copyRefusals = copyRefusals;
    private readonly IHarnessOutput? _output = output;
    private readonly TimeProvider? _clock = clock;

    public Task<HostConnectionResult> ConnectAsync(
        HarnessContext context,
        HostId host,
        IReadOnlyList<string> programs,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(programs);

        return host.Kind switch
        {
            HostKind.Local => LocalAsync(programs, cancellationToken),
            HostKind.Wsl => FromACopyAsync(context, ReachedAsync(WslAsync(context, host, programs, cancellationToken))),
            _ => FromACopyAsync(context, ReachedAsync(SshAsync(context, host, programs, cancellationToken))),
        };
    }

    /// <summary>
    /// <paramref name="connecting"/>'s result, recording a host that a command typed in a synced copy could not
    /// reach, so the command ends with <see cref="SyncedCopyNotice"/>.
    /// </summary>
    /// <remarks>
    /// Here, where every kind of host is reached, rather than in each refusal: the ssh kind's missing item
    /// once said it alone, and a WSL leg in the same copy was refused only as WSL existing solely on Windows
    /// - true, and no help to a reader who had typed the command in the wrong tree.
    /// </remarks>
    private async Task<HostConnectionResult> FromACopyAsync(HarnessContext context, Task<HostConnectionResult> connecting)
    {
        var result = await connecting.ConfigureAwait(false);

        if (context.IsSyncedCopy && result is { Connection: null, Lost: null, Problem.Length: > 0 })
        {
            _copyRefusals.Refused();
        }

        return result;
    }

    /// <summary>
    /// A host whose transport would not start was never reached, and is refused as that - one host
    /// that cannot be used - rather than ending whatever asked for it, in the transport's own words.
    /// </summary>
    private static async Task<HostConnectionResult> ReachedAsync(Task<HostConnectionResult> connecting)
    {
        try
        {
            return await connecting.ConfigureAwait(false);
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex) && Unreached(ex) is { } reason)
        {
            return HostConnectionResult.Refused(reason);
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex) && HostOutages.UnreportedIn(ex)?.End is HostCallEnd.Lost lost)
        {
            // Lost while a program was looked for there: the connection's end, and nothing about the program.
            return new HostConnectionResult { Problem = lost.Cause, Lost = lost.Cause };
        }
    }

    /// <summary>
    /// Why the transport that reaches a host would not start, when that is what
    /// <paramref name="exception"/> says, or <see langword="null"/>.
    /// </summary>
    /// <param name="exception">What reaching the host raised.</param>
    public static string? Unreached(HarnessException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return exception.ExitCode == HarnessExit.HostUnavailable && exception.InnerException is ProgramStartException start
            ? start.Message
            : null;
    }

    private async Task<HostConnectionResult> LocalAsync(IReadOnlyList<string> wanted, CancellationToken cancellationToken)
    {
        var connection = await _programs
            .ResolveAsync(
                new HostConnection { Host = HostId.Local },
                wanted,
                ToolSearchDirectories.BuiltIn(_platform.PlatformKey),
                cancellationToken)
            .ConfigureAwait(false);

        return new HostConnectionResult
        {
            Connection = connection,
            Os = _platform.PlatformKey,
            Processor = _platform.Processor,
        };
    }

    private async Task<HostConnectionResult> WslAsync(
        HarnessContext context,
        HostId host,
        IReadOnlyList<string> wanted,
        CancellationToken cancellationToken)
    {
        if (_platform.Current != PlatformId.Windows)
        {
            return HostConnectionResult.Refused($"WSL exists only on Windows, and this machine runs {_platform.PlatformKey}");
        }

        // Refused only where it is known missing; one whose place a look cannot establish is left to its start (Locate).
        if (_processRunner.Locate(HostCommandRunner.WslProgram).Found == ProgramFound.Nowhere)
        {
            return HostConnectionResult.Refused(HostCommandRunner.TransportMissing(HostCommandRunner.WslProgram, why: null));
        }

        var read = _secrets.ReadWslItem(context.Layout, host.Name);

        if (read.Item is not { } item)
        {
            return HostConnectionResult.Refused(read.Problem);
        }

        // Running a program in the distribution is the test that it exists and starts; the program
        // chosen also measures what the distribution is.
        var connection = new HostConnection { Host = host, Distribution = item.Distribution };
        var uname = await RunAsync(connection, "uname", ["-sm"], cancellationToken).ConfigureAwait(false);

        if (!uname.Succeeded)
        {
            return HostConnectionResult.Refused(
                HostProbes.IsMissingDistribution(uname.StandardOutput + uname.StandardError)
                    ? $"WSL has no distribution named '{item.Distribution}'"
                    : HostProbes.Failure("the distribution did not start a program", uname, connection));
        }

        var (os, processor) = HostProbes.ReadUname(uname.StandardOutput);

        return new HostConnectionResult
        {
            Connection = await _programs
                .ResolveAsync(connection, wanted, ToolSearchDirectories.Posix, cancellationToken)
                .ConfigureAwait(false),
            Superuser = item.Superuser,
            Os = os,
            Processor = processor,
        };
    }

    private async Task<HostConnectionResult> SshAsync(
        HarnessContext context,
        HostId host,
        IReadOnlyList<string> wanted,
        CancellationToken cancellationToken)
    {
        if (!context.Config.Hosts.Ssh.TryGetValue(host.Name, out var settings))
        {
            return HostConnectionResult.Refused("it is not declared under hosts.ssh");
        }

        var read = _secrets.ReadSshItem(context.Layout, host.Name);

        if (read.Item is not { } item)
        {
            return HostConnectionResult.Refused(read.Problem);
        }

        // Refused only where it is known missing; one whose place a look cannot establish is left to its start (Locate).
        if (_processRunner.Locate(HostCommandRunner.SshProgram).Found == ProgramFound.Nowhere)
        {
            return HostConnectionResult.Refused(HostCommandRunner.TransportMissing(HostCommandRunner.SshProgram, why: null));
        }

        // The window a host that sleeps is given to wake, measured from here; none for any other host, which is
        // asked as it always was. One whose window ran out less than a window ago, earlier in this command, is refused
        // as it was then, rather than waited for again by every leg placed there.
        TimeSpan? window = settings.WakeWaitSeconds > 0 ? TimeSpan.FromSeconds(settings.WakeWaitSeconds) : null;
        var started = _wakeWindow.Now;

        if (window is not null && _wakeWindow.RanOut(host) is { } ranOut)
        {
            return new HostConnectionResult { Problem = ranOut, Unreached = true };
        }

        var lookups = 0;
        var connections = 1;

        var connection = new HostConnection
        {
            Host = host,
            Address = item.Address,
            User = item.User,
            Port = item.Port,
            KeyFile = item.KeyFile,
            KnownHostsFile = item.KnownHostsFile,
            ConnectTimeoutSeconds = settings.ConnectTimeoutSeconds,
            KeepAliveSeconds = settings.KeepAliveSeconds,
            WakeWaitSeconds = settings.WakeWaitSeconds,
            LocalDirectory = context.Layout.MainCheckoutRoot,
        };

        // What ssh would do, its own configuration read: which name it would look up, and whether it
        // would reach the host through something else. Unsaid where ssh could not say, and ssh is then
        // left to itself, with the name declared looked up here all the same.
        var seen = SshSettings.Read(
            await WaitedAsync(token => _hostCommands.ReadSshSettingsAsync(connection, token), "ssh to say what it would do", $"ssh reading its settings for {host}", cancellationToken).ConfigureAwait(false));

        connection = connection with { HostName = seen?.HostName };

        // Through a jump host or a command, the name is theirs to look up: the jump host looks it up on its
        // side, where an address this machine found means nothing, and a command is given the name to
        // reach as it chooses - a tunnel's client given an address in its place reaches nothing.
        if (seen is not { Proxied: true })
        {
            var resolution = await _addresses.ResolveAsync(seen?.HostName ?? item.Address, cancellationToken).ConfigureAwait(false);

            if (!resolution.Resolved && window is { } resolving)
            {
                resolution = await _wakeWindow.KeepResolvingAsync(resolution, started, resolving, cancellationToken).ConfigureAwait(false);
                lookups = resolution.Attempts;
            }

            if (!resolution.Resolved)
            {
                var unresolved = HostAddressResolver.Unresolved(resolution, item.Address, window);

                if (window is { } given)
                {
                    _wakeWindow.Remember(host, unresolved, given);
                }

                return new HostConnectionResult { Problem = unresolved, Unreached = true };
            }

            connection = connection with
            {
                Resolved = new ResolvedAddresses(resolution, _addresses),
                Pin = seen is null ? null : await PinAsync(connection, seen, resolution, cancellationToken).ConfigureAwait(false),
            };
        }

        // Waited for to its end: ssh's own ConnectTimeout, the bound the host's settings give, ends a connection that
        // never opens, and its keep-alive one that stops answering; a host merely slow to start a shell is waited for.
        var answered = $"{host} to answer over ssh";
        var probing = $"ssh probing the shell of {host}";
        var probe = await WaitedAsync(token => _hostCommands.ProbeShellAsync(connection, token), answered, probing, cancellationToken).ConfigureAwait(false);

        if (!probe.Succeeded && window is { } waking)
        {
            var waked = connection;
            (probe, connections) = await _wakeWindow
                .KeepProbingAsync(
                    probe,
                    started,
                    waking,
                    failed => HostProbes.MayBeWaking(failed, waked),
                    token => WaitedAsync(each => _hostCommands.ProbeShellAsync(waked, each), answered, probing, token),
                    cancellationToken)
                .ConfigureAwait(false);
        }

        if (!probe.Succeeded)
        {
            // The client is named in every one of these. Which ssh ran is decided by PATH order and
            // is invisible in the failure itself: measured, a Windows machine carried three, and the
            // in-box 9.5p2 could agree no key exchange with a 10.x server while a newer one sitting
            // elsewhere on the same machine connected without trouble. "Could not be reached" sends
            // the reader to the server; the client is what had changed.
            var client = await SshClientAsync(context.Layout.MainCheckoutRoot, cancellationToken).ConfigureAwait(false);

            // echo exits 255 nowhere, so here that code is ssh's own, whatever it failed over. And no
            // session has opened yet on this connection, so whatever ssh failed over - a key it refused
            // among them - the host could not be reached for this command.
            var refusal = probe switch
            {
                { ExitCode: HostProbes.SshFailed } => $"{HostProbes.CouldNotReach(probe, connection)} ({client})",
                _ => $"{HostProbes.Failure("its shell could not run echo", probe, connection)} ({client})",
            };

            if (window is { } waited && HostProbes.MayBeWaking(probe, connection))
            {
                refusal = string.Create(
                    CultureInfo.InvariantCulture,
                    $"{refusal}; tried {ReportText.Times(connections)} over the {waited.TotalSeconds:0} seconds wakeWaitSeconds gives it to wake");
                _wakeWindow.Remember(host, refusal, waited);
            }

            var lost = HostOutages.LostUnder(probe, connection);

            return new HostConnectionResult { Problem = refusal, Lost = lost is { Unreached: false } ? lost.Cause : null, Unreached = lost is { Unreached: true } };
        }

        connection = connection with { Shell = RemoteCommandLine.ReadShellProbe(probe.StandardOutput) };

        return new HostConnectionResult
        {
            // Before the host's platform is known, so the built-in list: what is looked for here is
            // the harness's own SDK, which a repository's toolSearchDirectories must never hide. cmd
            // and PowerShell are Windows's own shells, and Windows's built-in list is empty: a POSIX
            // directory is none a Windows host has, and the SDK there is on the machine PATH.
            Connection = await _programs
                .ResolveAsync(
                    connection,
                    wanted,
                    RemoteCommandLine.IsWindows(connection.Shell) ? ToolSearchDirectories.BuiltIn(PlatformNames.Windows) : ToolSearchDirectories.Posix,
                    cancellationToken)
                .ConfigureAwait(false),
            Superuser = item.Superuser,
            Woke = lookups > 0 || connections > 1
                ? string.Create(
                    CultureInfo.InvariantCulture,
                    $"answered after {_wakeWindow.Since(started).TotalSeconds:0} seconds of waiting for it to wake "
                    + $"({ReportText.Counted(lookups, "lookup")} of its name, {ReportText.Counted(connections, "connection attempt")})")
                : null,
        };
    }

    /// <summary>
    /// The address <paramref name="resolution"/> found, pinned for every call <paramref name="connection"/>
    /// makes, or <see langword="null"/> where ssh is to look the name up itself: where it would dial that
    /// address anyway, or where giving it the address would change anything else it does.
    /// </summary>
    /// <param name="connection">The connection, unpinned.</param>
    /// <param name="seen">What ssh would do over it unpinned.</param>
    /// <param name="resolution">What this machine resolved the name ssh would look up to.</param>
    /// <param name="cancellationToken">Stops the question.</param>
    /// <remarks>
    /// Asked of ssh a second time, pinned, and kept only where the two answers differ in where the connection
    /// goes and nothing else: a Match block keyed by the host, which a pin can switch on or off, shows there.
    /// </remarks>
    private async Task<SshPin?> PinAsync(
        HostConnection connection,
        SshSettings seen,
        AddressResolution resolution,
        CancellationToken cancellationToken)
    {
        if (resolution.ResolvedTo is not { } address || SshPin.For(seen, address, connection.Port) is not { } pin)
        {
            return null;
        }

        var pinned = SshSettings.Read(
            await WaitedAsync(token => _hostCommands.ReadSshSettingsAsync(connection with { Pin = pin }, token), "ssh to say what it would do pinned", $"ssh reading its settings for {connection.Host} pinned", cancellationToken).ConfigureAwait(false));

        return pinned is not null && seen.DifferOnlyInWhereTheyGo(pinned) ? pin : null;
    }

    /// <summary>
    /// Which ssh this machine actually ran for a connection that failed, and what version it is.
    /// </summary>
    /// <remarks>
    /// Measured rather than assumed, and only when something has already failed: several ssh
    /// clients commonly sit on one PATH and the first wins silently. Reported as best it can be —
    /// a client that will not say its version still has its path named, which is the half that
    /// tells a reader which one to replace.
    /// </remarks>
    /// <param name="startsIn">
    /// Where the connection's ssh started - its <see cref="HostConnection.LocalDirectory"/>, the repository's root - from
    /// which its client is asked.
    /// </param>
    /// <param name="cancellationToken">Stops the asking.</param>
    private async Task<string> SshClientAsync(string startsIn, CancellationToken cancellationToken)
    {
        // Found by the walk the connection's start made, from where its ssh started: a PATH entry that is no whole path is
        // read from there, ahead of a whole one after it, so the client named is the one that ran - never one a look that
        // passes such an entry by, or this tool's own directory, would find.
        var located = _processRunner.Locate(HostCommandRunner.SshProgram, startsIn);

        if (located.Found == ProgramFound.Nowhere)
        {
            return $"no '{HostCommandRunner.SshProgram}' on PATH";
        }

        // One whose place even that walk cannot establish is named as a connection starts it, and asked where the
        // connection's ssh started.
        var path = located.Path ?? HostCommandRunner.SshProgram;

        try
        {
            // Waited for like every other probe here, and told while it lasts: this runs whatever PATH resolved first,
            // on the failure path of every ssh connection, and a client that prompts or sits on a stalled mount is said
            // to, every few minutes, until the person stops the command.
            var version = await WaitedAsync(
                    token => _processRunner.RunAsync(new ProcessRequest { FileName = path, Arguments = ["-V"], WorkingDirectory = startsIn }, token),
                    $"'{path} -V' to say its version",
                    $"'{path} -V'",
                    cancellationToken)
                .ConfigureAwait(false);

            // ssh -V writes its banner to standard error, and has done for as long as it has had one.
            var banner = HostProbes.Quoted(
                version.StandardError.Length > 0 ? version.StandardError : version.StandardOutput);

            return banner.Length > 0 ? $"using {path}: {banner}" : $"using {path}";
        }
        catch (Exception exception) when (!KnownCauses.Stop(exception) && !KnownCauses.OutOfMemory(exception) && exception is not UntoldPathException)
        {
            // A client that will not say its version is itself worth reporting: not executable, the
            // wrong architecture, or refused. Naming it matters more than the reason, so the reason
            // is summarised rather than dropped.
            return $"using {path}, which would not report its version ({exception.Message})";
        }
    }

    private Task<ProcessResult> RunAsync(
        HostConnection connection,
        string program,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken)
        => WaitedAsync(
            token => _hostCommands.RunAsync(connection, new HostCommand { Program = program, Arguments = arguments }, token),
            $"'{program}' on {connection.Host} to answer",
            $"'{program}' on {connection.Host}",
            cancellationToken);

    /// <summary>
    /// <paramref name="run"/>'s answer, waited for to its end (<see cref="ProgramWait"/>): told every few minutes it
    /// lasts, and ended only by the person's token, or by ssh's own bounds, which the host's settings give - and what its
    /// end could not reach or end said under the command, as <paramref name="what"/> (<see cref="UnreachedSaying"/>).
    /// </summary>
    private Task<ProcessResult> WaitedAsync(Func<CancellationToken, Task<ProcessResult>> run, string subject, string what, CancellationToken cancellationToken)
        => ProgramWait.ToItsEndAsync(
            token => run(token).SayingUnreached(what, line => _output?.Warn(ToolPackage.Command, line)),
            subject,
            ProgramWait.Told(_output, ToolPackage.Command),
            _clock,
            cancellationToken);
}
