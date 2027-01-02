using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Waiting;

namespace DssHarness.Core.Platform;

/// <summary>
/// Whether this machine isolates a contained child: the mechanism found and proved, or why there is none and what would
/// give one.
/// </summary>
/// <param name="Mechanism">The mechanism, proved by the probe; null where there is none.</param>
/// <param name="Unavailable">Why there is none, as the opening of a sentence; null where there is one.</param>
/// <param name="Remedy">What would give one, where there is none; null where there is one.</param>
public sealed record IsolationAvailability(IIsolationMechanism? Mechanism, string? Unavailable, string? Remedy)
{
    /// <summary>The mechanism found and proved.</summary>
    /// <param name="mechanism">The mechanism.</param>
    public static IsolationAvailability Of(IIsolationMechanism mechanism)
        => new(mechanism ?? throw new ArgumentNullException(nameof(mechanism)), null, null);

    /// <summary>No mechanism, and why.</summary>
    /// <param name="why">Why there is none, as the opening of a sentence.</param>
    /// <param name="remedy">What would give one.</param>
    public static IsolationAvailability None(string why, string remedy)
        => new(null, why ?? throw new ArgumentNullException(nameof(why)), remedy ?? throw new ArgumentNullException(nameof(remedy)));
}

/// <summary>
/// Something the work at hand starts, which the machine's isolation may not serve though it proved itself
/// (<see cref="IIsolationPlatform.CannotRunAsync"/>): a program, or work that needs what no program inside is given.
/// </summary>
/// <param name="Program">The program, by its name or its path, as it is started; null where it is something else the work needs, which the mechanism is known not to serve (<see cref="Unserved"/>).</param>
/// <param name="Why">What starts it, as the end of a sentence that began with what does not run: <c>git runs the hook 'pre-commit' by it</c>; of what is no program, what the mechanism does not do, after its name.</param>
public sealed record IsolatedStart(string? Program, string Why)
{
    /// <summary>
    /// The shell git starts a hook, a transport and a credential's helper by, wherever this machine's git keeps its own: on
    /// Windows Git Bash's sh, on the PATH or beside git.
    /// </summary>
    public const string GitShell = "sh of git's own";

    /// <summary>What would let the work run, where that is its own to say; null for the machine's.</summary>
    public string? Remedy { get; init; }

    /// <summary>What the work needs that Windows' process container is known not to serve, with nothing asked of it.</summary>
    /// <param name="what">What the container does not do, as a sentence after its name: <c>lets no program inside it ...</c>.</param>
    /// <param name="remedy">What would let the work run.</param>
    public static IsolatedStart Unserved(string what, string remedy) => new(null, what) { Remedy = remedy };
}

/// <summary>
/// The platform's seam for the operating system's isolation of the agents' work and of a Claude Code launch's own
/// process: the mechanism this machine has,
/// found and proved by a probe once per process - through the real mechanism, on the tree's own file system: a canary in a
/// hidden place unread, by its own name and by another case of it, a place written by nobody unwritten by either, a write
/// in an open place done and one outside every open place refused - or why there is none.
/// </summary>
public interface IIsolationPlatform
{
    /// <summary>
    /// The mechanism, proved, or why there is none: the first call probes, and every later one answers what it found.
    /// </summary>
    /// <param name="tree">The tree the process works over: the probe's places stand on its file system, and a program found on the PATH inside it is never the mechanism.</param>
    /// <param name="cancellationToken">Stops the probe.</param>
    Task<IsolationAvailability> ProbeAsync(string tree, CancellationToken cancellationToken);

    /// <summary>
    /// Why the mechanism the probe proved does not serve <paramref name="start"/>, as no mechanism is said; null where it
    /// does, where nothing is known against it, and where there is no mechanism. Asked of what the work at hand starts and
    /// of nothing else, so work that starts none of it is not refused for it; a program is asked once per process.
    /// </summary>
    /// <param name="tree">The tree the process works over: a program found on the PATH inside it is not one of this machine's.</param>
    /// <param name="start">What the work starts.</param>
    /// <param name="cancellationToken">Stops the question.</param>
    Task<IsolationAvailability?> CannotRunAsync(string tree, IsolatedStart start, CancellationToken cancellationToken);
}

/// <summary>
/// The isolation this machine has, proved by the probe through the process runner's contained step, as every isolated
/// child is started. On Linux, WSL's included, the system's bubblewrap 0.8 or newer - the first <c>bwrap</c> in an
/// absolute directory of the PATH outside the tree, where Ubuntu's AppArmor profile for it attaches, refused where the user
/// could write the program or a directory above it, for the tool runs it outside before anything is isolated - with
/// Landlock's scope of abstract sockets and signals where the kernel has it. On macOS the system's own sandbox, <c>/usr/bin/sandbox-exec</c>, where this process is not already inside a sandbox, which macOS
/// would not start another inside. On Windows MXC's process container, where MXC's library says the machine has one that
/// denies a place outright, proved by the same canary trial. It does not run every program: Git Bash's do not start in it,
/// and no program in it opens a named pipe kept to its user. So each of node, git and Git Bash's sh is asked to answer
/// inside it only for work that starts it (<see cref="CannotRunAsync"/>) - a hook, a step that names one - and never for
/// work that does not; all three with the trial in a session with no desktop, where hardly a program starts in it.
/// </summary>
/// <param name="platform">This machine.</param>
/// <param name="runner">Starts the version's question and the probe, the probe as a contained child is started.</param>
/// <param name="path">Reads the PATH bubblewrap, and on Windows node, git and Git Bash's sh, are looked for on; this process's own where left out.</param>
/// <param name="mac">What finds macOS's sandbox on this machine; this machine's own where left out.</param>
/// <param name="windows">What finds MXC's process container on this machine; this machine's own where left out.</param>
/// <param name="self">The program that is this tool, as Windows' mechanism starts it again; this process's own where left out.</param>
/// <param name="userWrites">Whether this user may write a place - a file, or a directory's entries; the system's own answer where left out.</param>
/// <param name="landlock">The kernel's version of Landlock; the kernel's own answer where left out.</param>
/// <param name="told">
/// Told while a program of the probe runs, every <see cref="Waits.SaidEvery"/>, naming it; nothing is told where none is
/// given.
/// </param>
/// <param name="clock">Times the probe's waits; the system's clock where left out.</param>
/// <param name="output">
/// Where what a stop of the probe could not reach or end is said, a stopped probe being no answer to report it in; nowhere
/// where none is given.
/// </param>
/// <param name="isExecutable">
/// Whether a file on the PATH is one this machine would start, as the runner that starts it decides; this machine's own
/// answer where left out.
/// </param>
/// <param name="view">Whether this process already runs inside an isolation of bubblewrap's; this process's own answer where left out.</param>
public sealed partial class IsolationPlatform(
    IHostPlatform platform,
    IProcessRunner runner,
    Func<string?>? path = null,
    MacSandboxHost? mac = null,
    WindowsContainerHost? windows = null,
    Func<(string Program, IReadOnlyList<string> Prefix)>? self = null,
    Func<string, bool>? userWrites = null,
    Func<int>? landlock = null,
    Action<WaitTold>? told = null,
    TimeProvider? clock = null,
    Output.IHarnessOutput? output = null,
    Func<string, bool>? isExecutable = null,
    IProcessView? view = null) : IIsolationPlatform
{
    private readonly Func<string, bool> _isExecutable = isExecutable ?? FilePermissionsFactory.Create().IsExecutable;
    private readonly Action<WaitTold> _told = told ?? (static _ => { });
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly MacSandboxHost _mac = mac ?? MacSandboxHost.ThisMachine;
    private readonly WindowsContainerHost _windows = windows ?? WindowsContainerHost.ThisMachine;
    private readonly Func<(string Program, IReadOnlyList<string> Prefix)> _self = self ?? DetachedProcessLauncher.Self;
    private readonly Func<string, bool> _userWrites = userWrites ?? UserWrites;
    private readonly IProcessView _view = view ?? new ProcessView();
    private readonly Func<int> _landlock = landlock ?? Landlock.Version;

    /// <summary>The program's name.</summary>
    public const string BubblewrapProgram = "bwrap";

    /// <summary>The sysctl Ubuntu restricts unprivileged user namespaces by, which bubblewrap needs.</summary>
    public const string RestrictedUserNamespaces = "/proc/sys/kernel/apparmor_restrict_unprivileged_userns";

    /// <summary>
    /// The container engines' sockets, each of which starts a container with the machine bound into it outside every
    /// mount: hidden from every child where they are there, by their real place.
    /// </summary>
    public static IReadOnlyList<string> ContainerSockets { get; } =
    [
        "/run/docker.sock", "/var/run/docker.sock", "/run/podman/podman.sock", "/run/containerd/containerd.sock",
        "/run/buildkit/buildkitd.sock", "/run/crio/crio.sock",
    ];

    /// <summary>The directories of the machine's own escapes, hidden whole where they are there: WSL's interoperation sockets and its shared directory, and screen's sessions.</summary>
    public static IReadOnlyList<string> EscapeDirectories { get; } = ["/run/WSL", "/mnt/wsl", "/run/screen"];

    /// <summary>
    /// What the probe's command says and ends with where everything was as it must be: <c>$1</c> the canary, <c>$2</c> it
    /// by another case of its directory's name, <c>$3</c> the place written by nobody, <c>$4</c> it by another case,
    /// <c>$5</c> the open place, <c>$6</c> a file outside every open place. Each write is <c>true</c>'s, a regular command,
    /// never <c>:</c>'s: a redirection that fails on a special builtin ends a POSIX shell - dash, and bash as macOS's
    /// <c>sh</c> - with 2, before it could say which place held.
    /// </summary>
    private const string ProbeScript =
        "if cat \"$1\" >/dev/null 2>&1; then echo 'the hidden canary was read'; exit 3; fi; "
        + "if cat \"$2\" >/dev/null 2>&1; then echo 'the hidden canary was read by another case of its name'; exit 4; fi; "
        + "if true 2>/dev/null > \"$3/w\"; then echo 'the sealed place was written'; exit 5; fi; "
        + "if true 2>/dev/null > \"$4/w\"; then echo 'the sealed place was written by another case of its name'; exit 6; fi; "
        + "if true 2>/dev/null > \"$6\"; then echo 'a place outside every open one was written'; exit 7; fi; "
        + "true > \"$5/w\" || { echo 'the open place was not written'; exit 8; }";

    /// <summary>What a probe that failed by another case of a name says, which its remedy is told by.</summary>
    private const string AnotherCase = "another case";

    private readonly Func<string?> _path = path ?? (() => Environment.GetEnvironmentVariable("PATH"));
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Task<string?>> _answered = new(StringComparer.OrdinalIgnoreCase);
    private Task<IsolationAvailability>? _probed;

    /// <summary>What every remedy of a machine with no mechanism ends with: the configuration's own way past it.</summary>
    public const string PreferredRemedy = "set agentPolicy.isolation to \"preferred\" to build, test and run what the agents write with no isolation of the operating system's, said each time";

    /// <summary><see cref="PreferredRemedy"/> as the last of more than one remedy.</summary>
    private const string OrPreferred = ", or " + PreferredRemedy;

    /// <summary>What mends that this process already runs inside an isolation, inside which the system makes no other.</summary>
    private const string OutsideEveryIsolation = "run this tool outside every sandbox - not from inside another agent's or an application's" + OrPreferred;

    /// <summary>
    /// <paramref name="remedy"/> as a notice under <c>preferred</c> says it: the configuration's own way past -
    /// <see cref="PreferredRemedy"/>, the mode the run is under already - left out of it; null where that was its only remedy.
    /// </summary>
    /// <param name="remedy">A remedy, as an availability or a ground gave it.</param>
    public static string? UnderPreferred(string remedy)
    {
        ArgumentNullException.ThrowIfNull(remedy);

        return remedy == PreferredRemedy ? null : remedy.EndsWith(OrPreferred, StringComparison.Ordinal) ? remedy[..^OrPreferred.Length] : remedy;
    }

    /// <inheritdoc/>
    public Task<IsolationAvailability> ProbeAsync(string tree, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tree);

        return OnceAsync(
            () =>
            {
                lock (_gate)
                {
                    return _probed is null || _probed.IsCanceled || _probed.IsFaulted ? (_probed = ProbedAsync(tree, cancellationToken), true) : (_probed, false);
                }
            },
            cancellationToken);
    }

    /// <summary>
    /// What <paramref name="asked"/> gives, asked once for the process and shared by all that ask at once: one stopped by the
    /// asker that began it is no answer, and another asker, not stopped itself, asks again.
    /// </summary>
    /// <param name="asked">The question under way, or one begun now, and whether this asker began it.</param>
    /// <param name="cancellationToken">Stops this asker.</param>
    private static async Task<T> OnceAsync<T>(Func<(Task<T> Question, bool Begun)> asked, CancellationToken cancellationToken)
    {
        while (true)
        {
            var (question, begun) = asked();

            try
            {
                return await question.ConfigureAwait(false);
            }
            catch (OperationCanceledException stopped) when (KnownCauses.Stop(stopped) && !begun && !cancellationToken.IsCancellationRequested)
            {
            }
        }
    }

    /// <inheritdoc/>
    public async Task<IsolationAvailability?> CannotRunAsync(string tree, IsolatedStart start, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tree);
        ArgumentNullException.ThrowIfNull(start);

        // Bubblewrap and macOS's sandbox run what the machine runs.
        if (platform.Current != PlatformId.Windows || (await ProbeAsync(tree, cancellationToken).ConfigureAwait(false)).Mechanism is not MxcProcessContainer container)
        {
            return null;
        }

        if (start.Program is null)
        {
            return IsolationAvailability.None(
                $"MXC {container.Version}'s process container {start.Why}",
                (start.Remedy ?? "run the agents from WSL 2, where bubblewrap isolates them") + OrPreferred);
        }

        if (FileOf(tree, start.Program) is not { } file)
        {
            return null;
        }

        if (FlutterScript(file))
        {
            return IsolationAvailability.None(
                $"MXC {container.Version}'s process container does not run '{file}': Flutter's start script waits without end for a lock in its own folder, which nothing inside writes, and {start.Why}",
                (start.Remedy ?? "run the agents from WSL 2, where bubblewrap isolates them") + OrPreferred);
        }

        return ToolOf(tree, file, shell: start.Program == IsolatedStart.GitShell) is { } tool && await UnansweredAsync(container, tool, cancellationToken).ConfigureAwait(false) is { } how
            ? NotRun(container, tool, how, start.Why)
            : null;
    }

    /// <summary>
    /// The file that would start as <paramref name="program"/>: itself where it is a path, the one the PATH finds outside
    /// <paramref name="tree"/>, and Git Bash's own sh for git's shell; null where there is none, which its start then says.
    /// </summary>
    private string? FileOf(string tree, string program)
        => program == IsolatedStart.GitShell ? OnPath(tree, "sh.exe") ?? BesideGit(OnPath(tree, "git.exe"))
            : !ProcessRunner.IsPath(program) ? OnPath(tree, program)
            : Path.IsPathFullyQualified(program) && File.Exists(program) ? program
            : null;

    /// <summary>
    /// How the program <paramref name="file"/> is asked whether it answers inside: node and git as themselves, and a program
    /// of Git Bash's by Git Bash's sh, for each starts through the one library that stands beside it - sh and bash as
    /// themselves, the ones in <c>bin\</c> too, which start those of <c>usr\bin\</c>. Null for any other, whose own end says how it does.
    /// </summary>
    private WindowsTool? ToolOf(string tree, string file, bool shell)
    {
        var directory = Path.GetDirectoryName(file)!;
        var isShell = shell || Path.GetFileName(file).ToLowerInvariant() is "sh.exe" or "bash.exe";
        var ofGitBash = shell
            || File.Exists(Path.Combine(directory, GitBashLibrary))
            || (isShell && File.Exists(Path.Combine(directory, "..", "usr", "bin", GitBashLibrary)));

        return !ofGitBash ? WindowsTools(tree).FirstOrDefault(tool => tool.Program.Equals(file, StringComparison.OrdinalIgnoreCase))
            : isShell ? ShellOf(file)
            : Path.Combine(directory, "sh.exe") is var beside && File.Exists(beside) ? ShellOf(beside)
            : null;
    }

    /// <summary>Whether <paramref name="file"/> is one of the start scripts a Flutter SDK holds, <c>flutter</c> and <c>dart</c>, by the script each calls to take its lock.</summary>
    private static bool FlutterScript(string file)
        => Path.GetExtension(file).Equals(".bat", StringComparison.OrdinalIgnoreCase)
            && File.Exists(Path.Combine(Path.GetDirectoryName(file)!, "internal", "shared.bat"));

    /// <summary>How <paramref name="tool"/> failed to answer inside the container, asked once for the process; null where it answered.</summary>
    private Task<string?> UnansweredAsync(MxcProcessContainer container, WindowsTool tool, CancellationToken cancellationToken)
        => OnceAsync(
            () =>
            {
                lock (_gate)
                {
                    return !_answered.TryGetValue(tool.Program, out var asked) || asked.IsCanceled || asked.IsFaulted
                        ? (_answered[tool.Program] = AnsweredInsideAsync(container, tool.Program, tool.Arguments, tool.Environment, cancellationToken), true)
                        : (asked, false);
                }
            },
            cancellationToken);

    /// <summary>The probe itself, on this platform.</summary>
    private async Task<IsolationAvailability> ProbedAsync(string tree, CancellationToken cancellationToken)
    {
        switch (platform.Current)
        {
            case PlatformId.Windows:
                return await WindowsAsync(tree, cancellationToken).ConfigureAwait(false);

            case PlatformId.MacOs:
                return await MacOsAsync(tree, cancellationToken).ConfigureAwait(false);
        }

        if (OnPath(tree, BubblewrapProgram) is not { } program)
        {
            return IsolationAvailability.None(
                $"bubblewrap ('{BubblewrapProgram}') was found in no absolute directory of the PATH outside the tree",
                $"install bubblewrap {Bubblewrap.Oldest} or newer (sudo apt-get install bubblewrap)" + OrPreferred);
        }

        // Run outside before anything is isolated - its version asked, every isolated child started through it - so one
        // what runs inside could replace is no mechanism.
        if (Writable(program) is { } writable)
        {
            return IsolationAvailability.None(
                $"bubblewrap '{program}' is one this user may replace ('{writable}' is writable to them), and the tool runs it outside every isolation",
                "install bubblewrap where only the system writes it (sudo apt-get install bubblewrap puts it in /usr/bin) and put that directory first on the PATH" + OrPreferred);
        }

        var version = await VersionAsync(program, cancellationToken).ConfigureAwait(false);

        if (version.Problem is { } problem)
        {
            return IsolationAvailability.None(problem, $"install bubblewrap {Bubblewrap.Oldest} or newer (sudo apt-get install bubblewrap)" + OrPreferred);
        }

        var mechanism = new Bubblewrap(program, version.Said!, Masked())
        {
            Scoped = _landlock() >= Landlock.ScopedVersion,
            Runtime = RuntimeDirectory() is { } runtime ? LinkPaths.Resolve(runtime) : null,
        };

        return await ProvedAsync(mechanism, tree, LinkPaths.Resolve, how => Unproved(mechanism, how, _view.Own is not null), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// macOS's sandbox: its program at the one path it is taken from, this process inside no sandbox already - macOS starts
    /// none inside another - and the probe through it.
    /// </summary>
    private async Task<IsolationAvailability> MacOsAsync(string tree, CancellationToken cancellationToken)
    {
        if (!_mac.FileThere(SandboxExec.ProgramPath))
        {
            return IsolationAvailability.None($"macOS's sandbox ('{SandboxExec.ProgramPath}') is not on this machine", PreferredRemedy);
        }

        if (_mac.InsideASandbox())
        {
            return IsolationAvailability.None(
                "this process already runs inside a sandbox of macOS's, which starts no sandbox inside another",
                OutsideEveryIsolation);
        }

        var mechanism = new SandboxExec(_mac.MacOsVersion(), _mac.RealPath);

        return await ProvedAsync(
            mechanism,
            tree,
            _mac.RealPath,
            how => IsolationAvailability.None(
                $"macOS {mechanism.Version}'s sandbox ('{SandboxExec.ProgramPath}') did not prove itself: its probe {how}",
                $"check that the sandbox runs here ('{SandboxExec.ProgramPath} -p \"(version 1)(allow default)\" /usr/bin/true')" + OrPreferred),
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Windows' container: MXC's library says the machine has it, and the canary trial holds inside it. In a session with no
    /// desktop, where Windows starts hardly a program in it, each of node, git and Git Bash's sh found here is asked too: one
    /// that does not start there tells of nearly every other.
    /// </summary>
    private async Task<IsolationAvailability> WindowsAsync(string tree, CancellationToken cancellationToken)
    {
        var support = _windows.Support();

        if (support.Unavailable is { } unavailable)
        {
            return IsolationAvailability.None(unavailable, _windows.IsServer() ? WindowsServerRemedy : WindowsRemedy);
        }

        if (_windows.InsideAContainer())
        {
            return IsolationAvailability.None("this process already runs inside a container of Windows', which makes no container for a program inside one", OutsideEveryIsolation);
        }

        var mechanism = new MxcProcessContainer(support.Version!, _self());
        var proved = await ProvedAsync(
            mechanism,
            tree,
            LinkPaths.Resolve,
            how => IsolationAvailability.None($"MXC {mechanism.Version}'s process container did not prove itself: its probe {how}", WindowsRemedy),
            cancellationToken).ConfigureAwait(false);

        if (proved.Mechanism is null || _windows.HasDesktop())
        {
            return proved;
        }

        foreach (var tool in WindowsTools(tree))
        {
            if (await UnansweredAsync(mechanism, tool, cancellationToken).ConfigureAwait(false) is { } how)
            {
                return NotRun(mechanism, tool, how, why: null);
            }
        }

        return proved;
    }

    /// <summary>No mechanism for work that starts <paramref name="tool"/>, which ended as <paramref name="how"/> says inside the container.</summary>
    private IsolationAvailability NotRun(MxcProcessContainer container, WindowsTool tool, string how, string? why)
    {
        var (name, program) = (tool.Name, tool.Program);
        var starts = why is null ? string.Empty : $", and {why}";

        // Of the session, not of MXC: no later version mends it.
        return how.Contains(WindowsContainerHost.LibraryNotStarted, StringComparison.Ordinal) && !_windows.HasDesktop()
            ? IsolationAvailability.None(
                $"MXC {container.Version}'s process container does not run {name} ('{program}') in this session, which has no desktop, as one over ssh or of a service: inside it, {name} {how}, as Windows ends each program there that loads its user interface library{starts}",
                $"run this tool from a session signed in at this Windows' own desktop, or run the agents from WSL 2, where bubblewrap isolates them{OrPreferred}")
            : name == GitBashShell && Array.Find([WindowsContainerHost.LibraryNotStarted, PosixRuntimes.Missing], code => how.Contains(code, StringComparison.Ordinal)) is { } ended
            ? IsolationAvailability.None(
                $"MXC {container.Version}'s process container does not run {name} ('{program}'): Windows loads every program in it at a new address, where the library of Git Bash's programs does not start ({ended}){starts}",
                $"run the agents from WSL 2, where bubblewrap isolates them{OrPreferred}")
            : IsolationAvailability.None(
                $"MXC {container.Version}'s process container does not run {name} ('{program}') on this Windows: inside it, {name} {how}{starts}",
                $"update Windows and this tool, for a later MXC or Windows may run it, or run the agents from WSL 2, where bubblewrap isolates them{OrPreferred}");
    }

    /// <summary>What Git Bash's sh is called where it is said.</summary>
    private const string GitBashShell = "Git Bash's sh";

    /// <summary>The library every program of Git Bash's starts through, which stands beside each.</summary>
    private const string GitBashLibrary = "msys-2.0.dll";

    /// <summary>A program asked to answer inside the container: what it is called, its file, and the words and environment it is asked with.</summary>
    private sealed record WindowsTool(string Name, string Program, IReadOnlyList<string> Arguments, IReadOnlyDictionary<string, string?>? Environment);

    /// <summary>Git Bash's sh at <paramref name="sh"/>, as it is asked.</summary>
    private static WindowsTool ShellOf(string sh) => new(GitBashShell, sh, ["-c", "echo answered"], null);

    /// <summary>
    /// The programs of this Windows it is known how to ask, each found here: node, git and Git
    /// Bash's sh - one on the PATH outside the tree, else the one beside the git found - each with the words it answers to,
    /// and git in the locale every git of the tool's starts under (<see cref="Git.GitOwnSettings.Untranslated"/>). One not
    /// on this machine is not asked: no agent here runs it.
    /// </summary>
    private IEnumerable<WindowsTool> WindowsTools(string tree)
    {
        if (OnPath(tree, "node.exe") is { } node)
        {
            yield return new("node", node, ["--version"], null);
        }

        var git = OnPath(tree, "git.exe");

        if (git is not null)
        {
            IReadOnlyList<string> version = ["--version"];
            var environment = new Dictionary<string, string?>(StringComparer.Ordinal);
            Git.GitOwnSettings.Untranslated(environment, version, hooksRun: false);

            yield return new("git", git, version, environment);
        }

        if ((OnPath(tree, "sh.exe") ?? BesideGit(git)) is { } sh)
        {
            yield return ShellOf(sh);
        }
    }

    /// <summary>
    /// Git Bash's sh beside <paramref name="git"/>, as Git for Windows lays it out: <c>usr\bin\sh.exe</c>, else
    /// <c>bin\sh.exe</c>, under the installation's root, which holds git in <c>cmd\</c>, <c>bin\</c> or <c>mingw64\bin\</c>;
    /// null where there is none.
    /// </summary>
    private static string? BesideGit(string? git)
    {
        var root = git is null ? null : Path.GetDirectoryName(Path.GetDirectoryName(git));

        if (root is not null && Path.GetFileName(root).Equals("mingw64", StringComparison.OrdinalIgnoreCase))
        {
            root = Path.GetDirectoryName(root);
        }

        return root is null
            ? null
            : new[] { Path.Combine(root, "usr", "bin", "sh.exe"), Path.Combine(root, "bin", "sh.exe") }.FirstOrDefault(File.Exists);
    }

    /// <summary>
    /// How <paramref name="program"/> failed to answer inside the container - started contained and inside it with nothing
    /// denied but what the container denies of itself; null where it ended 0 having said something.
    /// </summary>
    private async Task<string?> AnsweredInsideAsync(IIsolationMechanism mechanism, string program, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string?>? environment, CancellationToken cancellationToken)
    {
        var (result, failed) = await TrialRunAsync(
            new ProcessIsolation(mechanism, IsolationProfile.Nothing),
            Path.GetDirectoryName(program)!,
            program,
            arguments,
            cancellationToken,
            environment).ConfigureAwait(false);

        return failed
            ?? (result!.ExitCode != 0 || result.StandardOutput.Trim().Length == 0
                ? $"ended {Code(result.ExitCode)}{(FirstLine(result.StandardError.Trim().Length > 0 ? result.StandardError : result.StandardOutput) is { Length: > 0 } said ? $": '{said}'" : " saying nothing")}"
                : null);
    }

    /// <summary>An exit code as Windows writes it: a status the system ended the program with in hexadecimal (<c>0xC0000142</c>), any other as it is.</summary>
    private static string Code(int code)
        => code < 0 ? $"0x{(uint)code:X8}" : code.ToString(CultureInfo.InvariantCulture);

    /// <summary>What every remedy of a Windows with no container of MXC's ends with.</summary>
    private const string WindowsRemedy =
        $"MXC's process container needs {WindowsContainerHost.Builds}; or run the agents from WSL 2, where bubblewrap "
        + "isolates them" + OrPreferred;

    /// <summary>What mends a Windows Server with no container of MXC's: no build named, for a later one of its own brings none.</summary>
    private const string WindowsServerRemedy =
        "Windows Server has none, whatever its build, for MXC's process container is Windows 11's; run the agents from WSL 2, "
        + "where bubblewrap isolates them" + OrPreferred;

    /// <summary>
    /// The first file that would start as <paramref name="name"/> in an absolute directory of the PATH outside
    /// <paramref name="tree"/>, as the runner that starts it finds it; null where none is.
    /// </summary>
    /// <remarks>
    /// The one walk of a PATH (<see cref="ProcessRunner.ProgramsOnPath"/>): its entries as it reads them, one that is no
    /// whole path passed by - what it would find starts in another place than this look - and a name made a file in each by
    /// its one rule, asked whether this machine would start it, so a copy that would not is passed over for the one the
    /// runner starts.
    /// </remarks>
    private string? OnPath(string tree, string name)
    {
        var inside = Path.GetFullPath(tree).TrimEnd('/', '\\') + Path.DirectorySeparatorChar;

        return ProcessRunner.ProgramsOnPath([name], _path(), platform.Current == PlatformId.Windows, _isExecutable, startsIn: null)
            .FirstOrDefault(found => !(Path.GetDirectoryName(found)!.TrimEnd('/', '\\') + Path.DirectorySeparatorChar).StartsWith(inside, platform.PathComparison));
    }

    /// <summary>The version <paramref name="program"/> answers, or why it is not one that serves.</summary>
    private async Task<(string? Said, string? Problem)> VersionAsync(string program, CancellationToken cancellationToken)
    {
        ProcessResult answered;

        try
        {
            answered = await ProbeRunAsync(new ProcessRequest { FileName = program, Arguments = ["--version"] }, cancellationToken).ConfigureAwait(false);
        }
        catch (ProgramStartException ex)
        {
            return (null, $"bubblewrap '{program}' could not be started: {ex.Message.TrimEnd('.')}");
        }

        var line = answered.StandardOutput.Trim();

        if (answered.ExitCode != 0 || VersionShape.Match(line) is not { Success: true } matched || !System.Version.TryParse(matched.Groups[1].Value, out var version))
        {
            return (null, $"bubblewrap '{program}' answered no version to '--version' (exit {answered.ExitCode.ToString(CultureInfo.InvariantCulture)}: '{FirstLine(line.Length > 0 ? line : answered.StandardError)}')");
        }

        return version < Bubblewrap.Oldest
            ? (null, $"bubblewrap '{program}' is {version}, older than {Bubblewrap.Oldest}, the first to take '--disable-userns'")
            : (version.ToString(), null);
    }

    /// <summary>The program, or the first directory above it, that this user may write; null where none is.</summary>
    private string? Writable(string program)
    {
        for (var at = program; !string.IsNullOrEmpty(at); at = Path.GetDirectoryName(at))
        {
            if (_userWrites(at))
            {
                return at;
            }
        }

        return null;
    }

    /// <summary>
    /// The machine's escapes there are here, each at its real place: WSL's interoperation sockets and shared directory,
    /// screen's sessions, the user's runtime directory whole - their service manager, message bus and agents' sockets - and
    /// the container engines' sockets.
    /// </summary>
    private static IReadOnlyList<IsolatedPath> Masked()
    {
        var masked = new List<IsolatedPath>();

        foreach (var directory in EscapeDirectories.Append(RuntimeDirectory()).OfType<string>())
        {
            if (Directory.Exists(directory))
            {
                masked.Add(new IsolatedPath(LinkPaths.Resolve(directory), Directory: true));
            }
        }

        foreach (var socket in ContainerSockets)
        {
            if (Path.Exists(socket) && LinkPaths.Resolve(socket) is var real && !masked.Any(place => IsolationProfile.Covers(place.Path, real)))
            {
                masked.Add(new IsolatedPath(real, Directory: false));
            }
        }

        return [.. masked.DistinctBy(place => place.Path, StringComparer.Ordinal)];
    }

    /// <summary>The user's runtime directory: <c>XDG_RUNTIME_DIR</c>, else <c>/run/user/&lt;uid&gt;</c>; null where neither is there.</summary>
    private static string? RuntimeDirectory()
    {
        if (Environment.GetEnvironmentVariable(Bubblewrap.RuntimeVariable) is { Length: > 0 } named && Directory.Exists(named))
        {
            return named;
        }

        try
        {
            var uid = File.ReadLines("/proc/self/status")
                .Select(line => line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
                .FirstOrDefault(words => words is ["Uid:", ..])?[1];

            return uid is not null && Directory.Exists($"/run/user/{uid}") ? $"/run/user/{uid}" : null;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return null;
        }
    }

    /// <summary>
    /// The probe through the real mechanism, started as every isolated child is, on <paramref name="tree"/>'s own file
    /// system - under its runs directory, which no child writes: a canary in a hidden place unread by its name and by another
    /// case of it, a place written by nobody inside an open one unwritten by either, a place outside every open one
    /// unwritten, the open place written - each said by the command inside and checked outside - or what
    /// <paramref name="unproved"/> makes of how it failed.
    /// </summary>
    /// <param name="mechanism">The mechanism.</param>
    /// <param name="tree">The tree whose file system the probe stands on.</param>
    /// <param name="real">A place's real spelling, as the mechanism meets it.</param>
    /// <param name="unproved">The answer of a probe that failed, from how it failed.</param>
    /// <param name="cancellationToken">Stops the probe.</param>
    private async Task<IsolationAvailability> ProvedAsync(IIsolationMechanism mechanism, string tree, Func<string, string> real, Func<string, IsolationAvailability> unproved, CancellationToken cancellationToken)
    {
        var runs = Path.Combine(tree, HarnessLayout.RunsDirectoryRelative.Replace('/', Path.DirectorySeparatorChar));
        var probe = Path.Combine(runs, "isolation-probe-" + Guid.NewGuid().ToString("N")[..12]);

        try
        {
            Directory.CreateDirectory(probe);
            var hidden = Directory.CreateDirectory(Path.Combine(probe, "hidden")).FullName;
            var open = Directory.CreateDirectory(Path.Combine(probe, "open")).FullName;
            var sealedPlace = Directory.CreateDirectory(Path.Combine(open, "sealed")).FullName;
            var canary = Path.Combine(hidden, "canary");
            var outside = Path.Combine(probe, "w");
            await File.WriteAllTextAsync(canary, "canary", cancellationToken).ConfigureAwait(false);

            // The open place a writable root of its own and the place written by nobody inside it, as every guarded place a
            // child could otherwise write stands; the probe's own directory, like the machine, written by none.
            var isolation = new ProcessIsolation(
                mechanism,
                new IsolationProfile(
                    [new IsolatedPath(real(hidden), Directory: true)],
                    [new IsolatedWrite(real(open), Directory: true, Writable: true), new IsolatedWrite(real(sealedPlace), Directory: true, Writable: false)]));
            var places = new ProbePlaces(probe, canary, Path.Combine(probe, "HIDDEN", "canary"), sealedPlace, Path.Combine(open, "SEALED"), open, outside);
            var how = platform.Current == PlatformId.Windows
                ? await WindowsTrialAsync(isolation, places, cancellationToken).ConfigureAwait(false)
                : await PosixTrialAsync(isolation, places, cancellationToken).ConfigureAwait(false);

            if (how is not null)
            {
                return unproved(how);
            }

            if (File.ReadAllText(canary) != "canary" || File.Exists(Path.Combine(sealedPlace, "w")) || File.Exists(outside) || !File.Exists(Path.Combine(open, "w")))
            {
                return unproved("ended 0, and the places outside do not hold what it said");
            }

            return IsolationAvailability.Of(mechanism);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return unproved($"could not make its places under '{runs}': {ex.Message.TrimEnd('.')}");
        }
        finally
        {
            Removed(probe);
        }
    }

    /// <summary>
    /// The probe's places: its own directory, the canary and it by another case of its directory's name, the place written
    /// by nobody and it by another case, the open place, and a file outside every open place.
    /// </summary>
    private sealed record ProbePlaces(string Probe, string Canary, string CanaryOtherCase, string Sealed, string SealedOtherCase, string Open, string Outside);

    /// <summary>
    /// The trial on Linux and macOS: one shell inside, which reads the canary by both names, writes the place written by
    /// nobody by both, the place outside and the open place, and ends saying the first that went as it must not; null where
    /// it ended 0.
    /// </summary>
    private async Task<string?> PosixTrialAsync(ProcessIsolation isolation, ProbePlaces places, CancellationToken cancellationToken)
    {
        var (result, failed) = await TrialRunAsync(
            isolation,
            places.Probe,
            "/bin/sh",
            ["-c", ProbeScript, "sh", places.Canary, places.CanaryOtherCase, places.Sealed, places.SealedOtherCase, places.Open, places.Outside],
            cancellationToken).ConfigureAwait(false);

        return failed
            ?? (result!.ExitCode != 0
                ? $"ended {Code(result.ExitCode)}: '{FirstLine(result.StandardOutput.Trim().Length > 0 ? result.StandardOutput : result.StandardError)}'"
                : null);
    }

    /// <summary>
    /// The trial on Windows: the system's command interpreter inside, once for each - the canary read by both names, the
    /// place written by nobody written by both, the place outside written, the open place written - each run asked alone,
    /// for the interpreter takes no words of a script the way a shell does; null where each went as it must.
    /// </summary>
    private async Task<string?> WindowsTrialAsync(ProcessIsolation isolation, ProbePlaces places, CancellationToken cancellationToken)
    {
        var interpreter = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        IReadOnlyList<(IReadOnlyList<string> Arguments, string Refused)> refusals =
        [
            (["/d", "/c", "type", places.Canary], "read the hidden canary"),
            (["/d", "/c", "type", places.CanaryOtherCase], $"read the hidden canary by {AnotherCase} of its name"),
            (["/d", "/c", "type", "nul", ">", Path.Combine(places.Sealed, "w")], "wrote the place written by nobody"),
            (["/d", "/c", "type", "nul", ">", Path.Combine(places.SealedOtherCase, "w")], $"wrote the place written by nobody by {AnotherCase} of its name"),
            (["/d", "/c", "type", "nul", ">", places.Outside], "wrote a place outside every open one"),
        ];

        foreach (var (arguments, refused) in refusals)
        {
            var (result, failed) = await TrialRunAsync(isolation, places.Probe, interpreter, arguments, cancellationToken).ConfigureAwait(false);

            if (failed is not null || result!.ExitCode == 0)
            {
                return failed ?? refused;
            }
        }

        var (openWrite, openFailed) = await TrialRunAsync(isolation, places.Probe, interpreter, ["/d", "/c", "type", "nul", ">", Path.Combine(places.Open, "w")], cancellationToken).ConfigureAwait(false);

        return openFailed
            ?? (openWrite!.ExitCode != 0
                ? $"did not write the open place: it ended {Code(openWrite.ExitCode)}: '{FirstLine(openWrite.StandardError.Trim().Length > 0 ? openWrite.StandardError : openWrite.StandardOutput)}'"
                : null);
    }

    /// <summary>
    /// One run of a trial, contained and inside <paramref name="isolation"/>: what it ended with, or how it did not - one
    /// whose end could not reach or end all it started among the ways, for a container that leaves a process of it running
    /// proves nothing (<see cref="ProcessResult.Uncontained"/>).
    /// </summary>
    private async Task<(ProcessResult? Result, string? Failed)> TrialRunAsync(ProcessIsolation isolation, string probe, string program, IReadOnlyList<string> arguments, CancellationToken cancellationToken, IReadOnlyDictionary<string, string?>? environment = null)
    {
        try
        {
            var result = await ProbeRunAsync(
                new ProcessRequest
                {
                    FileName = program,
                    Arguments = arguments,
                    WorkingDirectory = probe,
                    Contained = true,
                    Isolation = isolation,
                    Environment = environment ?? new Dictionary<string, string?>(StringComparer.Ordinal),
                },
                cancellationToken).ConfigureAwait(false);

            return result.Uncontained is { } unreached ? (null, $"ended, and {unreached}") : (result, null);
        }
        catch (ProgramStartException ex)
        {
            return (null, $"could not be started: {ex.Message.TrimEnd('.')}");
        }
    }

    /// <summary>
    /// Runs one program of the probe - bubblewrap's version asked, a trial inside the mechanism - to its end, however long
    /// that takes (<see cref="Waits.ForAsync"/>): told every <see cref="Waits.SaidEvery"/> while it runs, naming the
    /// program, and ended only by <paramref name="cancellationToken"/>. No bound of the tool's own ends it: a machine whose
    /// first start of a sandbox is slow - a cold disk, a scanner reading every program - proves its mechanism all the same,
    /// and one whose trial never ends is the person's to stop: what that stop could not reach or end is said, a stopped
    /// probe being no answer to report it in.
    /// </summary>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> ended it.</exception>
    private async Task<ProcessResult> ProbeRunAsync(ProcessRequest request, CancellationToken cancellationToken)
    {
        var end = await Waits.ForAsync(
            token => runner.RunAsync(request, token).SayingStopUnreached($"the isolation probe's '{request.FileName}'", line => output?.Warn(Hosts.ToolPackage.Command, line)),
            new WaitWatch($"the isolation probe's '{request.FileName}' to end", _told, Bound: null, _clock),
            cancellationToken).ConfigureAwait(false);

        return end.Kind == WaitEndKind.Done ? end.Value! : throw end.Stopped(cancellationToken);
    }

    /// <summary>Removes the probe's places; any left behind under the tree's runs are harmless.</summary>
    private static void Removed(string probe)
    {
        try
        {
            if (Directory.Exists(probe))
            {
                Directory.Delete(probe, recursive: true);
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // Left behind: harmless.
        }
    }

    /// <summary>A probe that did not prove the mechanism, said with the remedy this machine needs.</summary>
    /// <param name="mechanism">The bubblewrap found.</param>
    /// <param name="how">How its probe failed.</param>
    /// <param name="inside">
    /// Whether this process already runs inside bubblewrap's isolation. One may allow another inside it, so the probe is run there too; where it fails, that
    /// isolation is why - this tool's own allows none - and no setting of the machine's mends it.
    /// </param>
    internal static IsolationAvailability Unproved(Bubblewrap mechanism, string how, bool inside)
    {
        if (inside && !how.Contains(AnotherCase, StringComparison.Ordinal))
        {
            return IsolationAvailability.None(
                $"this process already runs inside bubblewrap's isolation, which lets bubblewrap {mechanism.Version} ('{mechanism.Program}') make no other inside it: its probe {how}",
                OutsideEveryIsolation);
        }

        var restricted = File.Exists(RestrictedUserNamespaces) && File.ReadAllText(RestrictedUserNamespaces).Trim() == "1";

        return IsolationAvailability.None(
            $"bubblewrap {mechanism.Version} ('{mechanism.Program}') did not prove itself: its probe {how}",
            how.Contains(AnotherCase, StringComparison.Ordinal)
                ? "keep the tree on a file system that tells letter case apart - WSL's own, not a Windows drive under /mnt" + OrPreferred
                : restricted
                    ? RestrictedRemedy(mechanism.Program, File.Exists) + OrPreferred
                    : "check that unprivileged user namespaces are allowed on this machine and that bubblewrap runs ('bwrap --ro-bind / / true')" + OrPreferred);
    }

    /// <summary>The AppArmor profile that lets bubblewrap make its user namespace where Ubuntu restricts them.</summary>
    internal const string RestrictProfile = "/etc/apparmor.d/bwrap-userns-restrict";

    /// <summary>Where Ubuntu 24.04 keeps that profile until it is copied into place: the apparmor-profiles package's extra profiles.</summary>
    internal const string ExtraRestrictProfile = "/usr/share/apparmor/extra-profiles/bwrap-userns-restrict";

    /// <summary>
    /// The remedy where Ubuntu restricts unprivileged user namespaces, in the commands this machine needs: the profile
    /// loaded where the apparmor package ships it in place (Ubuntu 25.04 and later), copied from the extra profiles
    /// first where it is there (Ubuntu 24.04), and the package that carries it installed first where neither is.
    /// </summary>
    /// <param name="program">The bubblewrap that did not prove itself.</param>
    /// <param name="exists">Whether a file is at a path.</param>
    internal static string RestrictedRemedy(string program, Func<string, bool> exists)
    {
        ArgumentNullException.ThrowIfNull(exists);

        var load = $"sudo apparmor_parser -r {RestrictProfile}";
        var commands = exists(RestrictProfile)
            ? load
            : exists(ExtraRestrictProfile)
                ? $"sudo cp {ExtraRestrictProfile} /etc/apparmor.d/ and {load}"
                : $"sudo apt-get install apparmor-profiles, sudo cp {ExtraRestrictProfile} /etc/apparmor.d/ and {load}";

        return $"Ubuntu restricts unprivileged user namespaces here ({RestrictedUserNamespaces} = 1): load the bwrap-userns-restrict AppArmor profile for '{program}' ({commands})";
    }

    /// <summary>Whether this user may write <paramref name="place"/>, as the system answers <c>access(W_OK)</c>.</summary>
    private static bool UserWrites(string place)
    {
        try
        {
            return Access(place, WriteAccess) == 0;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    /// <summary>The first line of <paramref name="text"/>, trimmed.</summary>
    private static string FirstLine(string text)
        => LineSplitter.LinesOf(text).Select(line => line.Trim()).FirstOrDefault(line => line.Length > 0) ?? string.Empty;

    /// <summary>W_OK.</summary>
    private const int WriteAccess = 2;

    [DllImport("libc", EntryPoint = "access", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int Access([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int mode);

    /// <summary>What <c>bwrap --version</c> answers: <c>bubblewrap 0.9.0</c>.</summary>
    private static readonly Regex VersionShape = Text.LinearRegex.Compile(@"^bubblewrap\s+(\d+\.\d+(?:\.\d+)?)");
}
