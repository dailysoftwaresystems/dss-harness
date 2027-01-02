using DssHarness.Core.Hosts;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Waiting;

namespace DssHarness.Core.Git;

/// <summary>
/// The forge's host a remote's address reaches over ssh - an alias a person's ssh configuration maps to it, as one
/// account among several is reached - read as ssh would dial it (<c>ssh -G</c>, <see cref="SshSettings.Read"/>), which
/// connects to nothing, and named as the forge's tool translates it when it reads a remote itself: the host a forge
/// serves ssh from on the web's port is the forge's own (<see cref="SshOnlyHosts"/>).
/// </summary>
/// <remarks>
/// ssh is waited for until it says, however long its configuration takes to read - a <c>Match exec</c> line runs a
/// program of the person's - and the wait is told every <see cref="Waits.SaidEvery"/> while it lasts, so a slow
/// configuration reads as one, never as a hang; the caller's token ends it, and nothing of the code's own does.
/// </remarks>
/// <param name="processRunner">Runs ssh.</param>
/// <param name="platform">The system git runs on: how it reads an address, and whether it brings an ssh of its own.</param>
/// <param name="output">Tells a wait for ssh that lasts; null tells nothing.</param>
/// <param name="clock">Measures the wait; the system's where none is given.</param>
/// <param name="git">Says which command it reaches a host over ssh by; null takes the <c>ssh</c> of the PATH.</param>
/// <param name="variable">Reads a variable of the environment; this process's own where none is given.</param>
public sealed class SshHostNames(
    IProcessRunner processRunner,
    IHostPlatform platform,
    IHarnessOutput? output = null,
    TimeProvider? clock = null,
    IGitClient? git = null,
    Func<string, string?>? variable = null)
{
    /// <summary>What a person is told of a push over ssh where ssh, asked, does not say which server it reaches (<see cref="LeadsAsync"/>).</summary>
    public const string Untold = "its push goes over ssh, which did not say which server it reaches";

    /// <summary>What a wait for ssh is told under, as the harness's own lines name what speaks.</summary>
    public const string Said = HostCommandRunner.SshProgram;

    /// <summary>
    /// Each host a forge serves ssh from alone - through a firewall that lets only the web's port out - by the forge's own
    /// host, which its tool knows: as the forge's tool reads a remote itself.
    /// </summary>
    public static IReadOnlyDictionary<string, string> SshOnlyHosts { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["ssh.github.com"] = "github.com",
    };

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    /// <summary>
    /// The forge's host ssh's configuration gives <paramref name="host"/>; null where ssh is not here - known missing, or
    /// one a look could not place whose start found none (<see cref="UnplacedStarts"/>) - did not say, or the host starts
    /// with '-', as no host does, which a command ssh's configuration runs with it would read as an option - whoever asks
    /// then goes on without it. ssh is given <c>--</c> before the host, as every ssh call here is, and waited
    /// for as long as it takes, told every <see cref="Waits.SaidEvery"/> (<see cref="Waits.ForAsync"/>).
    /// </summary>
    /// <param name="host">The host, as the address names it.</param>
    /// <param name="startsIn">
    /// Where git starts the ssh that dials it - the checkout it pushes from - where ssh is started too: a PATH entry that
    /// is no whole path is read from there, so the ssh asked is the one git's push runs.
    /// </param>
    /// <param name="cancellationToken">Stops ssh, and the wait.</param>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> ended the wait.</exception>
    public async Task<string?> HostNameAsync(string host, string startsIn, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        ArgumentException.ThrowIfNullOrWhiteSpace(startsIn);

        return await AskAsync(host, [], host, startsIn, cancellationToken).ConfigureAwait(false) is { } settings ? ForgesOwn(settings.HostName) : null;
    }

    /// <summary>
    /// The repository on a forge as the forge's tool takes it: over ssh, on the host ssh's configuration dials
    /// (<see cref="HostNameAsync"/>), ssh asked where git's push starts it; where it names none, and where the address is not over
    /// ssh, as the address names it.
    /// </summary>
    /// <param name="address">The address of the remote.</param>
    /// <param name="checkout">The checkout the push is from.</param>
    /// <param name="cancellationToken">Stops ssh, and the wait.</param>
    public async Task<GitForgeAddress> DialedAsync(GitForgeAddress address, string checkout, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(address);

        return address.OverSsh && await HostNameAsync(address.Host, checkout, cancellationToken).ConfigureAwait(false) is { } dialed ? address with { Host = dialed } : address;
    }

    /// <summary>
    /// Where ssh takes a push to <paramref name="address"/>, as a clause a person reads after the repository the address names: what ssh's configuration makes of
    /// the host, its port and the way there, else that it cannot be told (<see cref="Untold"/>). Null where ssh reaches the very host and port the address names,
    /// and where the address is not over ssh. ssh is asked as git calls it: by the command git's own settings name, with the address's user and port.
    /// </summary>
    /// <param name="address">The address, as git is handed it, every rewrite of git's applied.</param>
    /// <param name="checkout">The checkout the push is from.</param>
    /// <param name="cancellationToken">Stops git and ssh, and the wait.</param>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> ended the wait.</exception>
    public async Task<string?> LeadsAsync(string address, string checkout, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(address);
        ArgumentException.ThrowIfNullOrWhiteSpace(checkout);

        var read = HostedOperands.GitAddressOf(address, platform.Current == PlatformId.Windows);

        if (read.Transport != "ssh")
        {
            return null;
        }

        if (read.Hosted is not { Host.Length: > 0 } named
            || await AskAsync(named.Host, read.Port is { } asked ? ["-p", asked] : [], named.User is { } user ? $"{user}@{named.Host}" : named.Host, checkout, cancellationToken).ConfigureAwait(false) is not { } settings)
        {
            return Untold;
        }

        // A port the address names is shown with it; a host a forge serves ssh from alone is the forge's own, whatever its port.
        var host = ForgesOwn(settings.HostName);
        var elsewhere = !string.Equals(host, ForgesOwn(named.Host), StringComparison.OrdinalIgnoreCase);
        var port = host == settings.HostName && settings.Port is { } dialed && dialed != (elsewhere ? DefaultPort : read.Port ?? DefaultPort) ? $"port {dialed} of " : string.Empty;
        var to = elsewhere || port.Length > 0 ? $" to {port}{host}" : string.Empty;
        var by = settings.ByCommand ? " through a command of its own (ProxyCommand), so which server it reaches cannot be told"
            : settings.ProxyJump is { } jump ? $" by way of {jump}"
            : string.Empty;

        return to.Length + by.Length == 0 ? null : ReportText.Printable($"your ssh configuration sends its push{to}{by}");
    }

    /// <summary>The port ssh dials where nothing names one.</summary>
    internal static readonly string DefaultPort = Secrets.SshItem.DefaultPort.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static string ForgesOwn(string dialed) => SshOnlyHosts.GetValueOrDefault(dialed, dialed);

    /// <summary>
    /// The command git reaches a host over ssh by, as git picks it - <c>GIT_SSH_COMMAND</c>, <c>core.sshCommand</c>, <c>GIT_SSH</c>, else <c>ssh</c> - a bare <c>ssh</c>, whichever
    /// names it, the one git for Windows brings along and finds before the PATH's; null where it is more than words, which a shell alone reads, and where it is no OpenSSH, by git's
    /// word (<c>GIT_SSH_VARIANT</c>, <c>ssh.variant</c>) or by its name: what it makes of <c>-G</c> is not known, a window or a connection among it.
    /// </summary>
    private async Task<List<string>?> CommandAsync(string checkout, CancellationToken cancellationToken)
    {
        if (git is null)
        {
            return [HostCommandRunner.SshProgram];
        }

        var read = variable ?? Environment.GetEnvironmentVariable;
        List<string>? command;

        if (read("GIT_SSH_COMMAND") is { Length: > 0 } given)
        {
            command = GitStartedPrograms.Words(given);
        }
        else if (await ConfiguredAsync("core.sshCommand").ConfigureAwait(false) is not { } configured)
        {
            return null;
        }
        else
        {
            command = configured.Length > 0 ? GitStartedPrograms.Words(configured) : [read("GIT_SSH") is { Length: > 0 } program ? program : HostCommandRunner.SshProgram];
        }

        if (command is not { Count: > 0 }
            || (read("GIT_SSH_VARIANT") is { Length: > 0 } variant ? variant : await ConfiguredAsync("ssh.variant").ConfigureAwait(false)) is not { } said
            || said.ToLowerInvariant() is not ("" or "auto" or "ssh")
            || NameOf(command[0]) is "plink" or "tortoiseplink" or "putty")
        {
            return null;
        }

        if (platform.Current == PlatformId.Windows
            && command[0].ToLowerInvariant() is HostCommandRunner.SshProgram or "ssh.exe"
            && await git.RunAsync(checkout, ["--exec-path"], cancellationToken: cancellationToken).ConfigureAwait(false) is { Succeeded: true } own
            && own.StandardOutput.Trim() is { Length: > 0 } programs)
        {
            // <root>/<its tools>/libexec/git-core: git puts <root>/usr/bin before the PATH.
            var beside = Path.GetFullPath(Path.Combine(programs, "..", "..", "..", "usr", "bin", "ssh.exe"));

            if (processRunner.Locate(beside).Found == ProgramFound.OnPath)
            {
                command[0] = beside;
            }
        }

        return command;

        // Empty where it is not set, git's code 1; null where git could not say.
        async Task<string?> ConfiguredAsync(string key)
            => await git.RunAsync(checkout, ["config", "--get", key], cancellationToken: cancellationToken).ConfigureAwait(false) is { TimedOut: false, ExitCode: 0 or 1 } answer ? answer.StandardOutput.Trim() : null;

        static string NameOf(string program)
        {
            var name = program[(program.LastIndexOfAny(['/', '\\']) + 1)..].ToLowerInvariant();
            return name.EndsWith(".exe", StringComparison.Ordinal) ? name[..^4] : name;
        }
    }

    /// <summary>What ssh would do to reach <paramref name="destination"/>, which it is asked and connects to nothing for; null where it is not here or did not say.</summary>
    private async Task<SshSettings?> AskAsync(string host, IReadOnlyList<string> options, string destination, string startsIn, CancellationToken cancellationToken)
    {
        if (host.StartsWith('-') || destination.StartsWith('-')
            || await CommandAsync(startsIn, cancellationToken).ConfigureAwait(false) is not [var ssh, .. var given]
            || processRunner.Locate(ssh).Found == ProgramFound.Nowhere)
        {
            return null;
        }

        var said = await UnplacedStarts.OrMissingAsync<WaitEnd<ProcessResult>?>(
                processRunner,
                ssh,
                async () => await Waits.ForAsync(
                        token => processRunner.RunAsync(
                            new ProcessRequest
                            {
                                FileName = ssh,
                                Arguments = [.. given, "-G", .. options, "--", destination],
                                StandardInput = string.Empty,
                                WorkingDirectory = startsIn,
                            },
                            token).SayingUnreached($"'ssh -G {host}'", line => output?.Warn(Said, line)),
                        new WaitWatch($"ssh -G {host} to say the host it dials", told => output?.Info(Said, told.Line()), null, _clock),
                        cancellationToken)
                    .ConfigureAwait(false),
                _ => null)
            .ConfigureAwait(false);

        // ssh a look could not place, whose start found none: not here, as a look that finds none says.
        if (said is null)
        {
            return null;
        }

        // No bound of its own is given the wait, so it ends only at its work's end or at the caller's token.
        if (said is not { Kind: WaitEndKind.Done, Value: { } answer })
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw new OperationCanceledException($"the wait for ssh -G {host} ended before ssh said", cancellationToken);
        }

        return SshSettings.Read(answer);
    }
}
