using System.Globalization;
using System.Text.RegularExpressions;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.ClaudeCode;
using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// The operating system's isolation run for real, as this machine's mechanism gives it: the probe's mechanism - the test
/// skipped where the mechanism is not this system's, and where none proves itself here, saying why and the remedy, or
/// failed instead where the machine says it holds every build tool and could hold this (<see cref="CouldProve"/>) - and a step's launch over a real repository, a
/// credential slot holding a canary, the isolation of the agents' work over its tree built by the one owner of a profile.
/// </summary>
internal static class RealIsolation
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// This machine's isolation, its probe made through a real process runner as every isolated child is started - this
    /// build's own program the one Windows' mechanism starts again.
    /// </summary>
    public static IsolationPlatform Platform()
        => new(new HostPlatform(), Runner(), self: () => (CliRunner.CliProgram, []));

    /// <summary>A real process runner, its contained step this build's own.</summary>
    /// <param name="program">This build's own program as the process outside the isolation laid it (<see cref="CliRunner.LaidOnTrial"/>), for one inside, which may lay none beside the build; null for the one this process lays.</param>
    public static ProcessRunner Runner(string? program = null)
        => new(new HostPlatform(), FilePermissionsFactory.Create(), program ?? CliRunner.CliProgram);

    /// <summary>
    /// The mechanism the probe proved: the test skipped where <paramref name="system"/> is not this one, saying
    /// <paramref name="elsewhere"/>, or where none proves itself here - failed instead where the machine says it holds
    /// every build tool.
    /// </summary>
    /// <param name="platform">This machine's isolation.</param>
    /// <param name="tree">The tree the probe is asked for.</param>
    /// <param name="system">Whether this is the system the mechanism is of.</param>
    /// <param name="elsewhere">Why the test is skipped on any other.</param>
    /// <param name="mechanism">The mechanism, as the failure names it.</param>
    public static async Task<IIsolationMechanism> ProvedAsync(IsolationPlatform platform, string tree, bool system, string elsewhere, string mechanism)
    {
        Assert.SkipUnless(system, elsewhere);

        var found = await platform.ProbeAsync(tree, Token);

        if (found.Mechanism is null)
        {
            BuildTools.Lacks(
                $"This machine has no {mechanism} that proves itself: {found.Unavailable}; {found.Remedy}.",
                couldHold: OperatingSystem.IsWindows()
                    ? CouldProve(WindowsContainerHost.ThisMachine.Support(), WindowsContainerHost.ThisMachine.IsServer(), WindowsSays("CurrentBuildNumber"), WindowsSays("UBR"))
                    : CouldProve(windows: null));
        }

        return found.Mechanism;
    }

    /// <summary>
    /// Whether a machine whose isolation proved nothing could be made to hold one: Linux and macOS by installing it, and a
    /// Windows whose build can hold MXC's container and that has none. One whose build cannot hold it, or that has it and
    /// whose container does not run a program there, is what that Windows is, and nothing installed changes it.
    /// </summary>
    /// <param name="windows">What Windows says of its container; null on any other system.</param>
    /// <param name="server">Whether it is a Windows Server, which has none whatever its build.</param>
    /// <param name="build">Its build's number.</param>
    /// <param name="revision">Its build's revision.</param>
    internal static bool CouldProve(WindowsContainerSupport? windows, bool server = false, string? build = null, string? revision = null)
        => windows is null || (windows.Unavailable is not null && !server && CouldHold(build, revision));

    /// <summary>
    /// Whether a Windows is one <see cref="WindowsContainerHost.Builds"/> names: its build is the last of the
    /// builds named there that is no later than its own, at that one's revision or a later one, or is later than all of them.
    /// A Windows that does not say is taken for one that can: what it lacks is then failed for, never passed over unsaid.
    /// </summary>
    private static bool CouldHold(string? build, string? revision)
    {
        if (!int.TryParse(build, CultureInfo.InvariantCulture, out var own) || !int.TryParse(revision, CultureInfo.InvariantCulture, out var at))
        {
            return true;
        }

        var named = Regex.Matches(WindowsContainerHost.Builds, @"build (\d+)\.(\d+)")
            .Select(one => (Build: int.Parse(one.Groups[1].Value, CultureInfo.InvariantCulture), Revision: int.Parse(one.Groups[2].Value, CultureInfo.InvariantCulture)))
            .OrderBy(one => one.Build)
            .ToList();

        return own > named[^1].Build || named.LastOrDefault(one => one.Build <= own) is { Build: > 0 } floor && at >= floor.Revision;
    }

    /// <summary>What this Windows says of itself under <paramref name="name"/>; null where it does not say.</summary>
    private static string? WindowsSays(string name)
        => new HostPlatform().RegistryValue(RegistryRoot.Machine64, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion", name)?.Text;

    /// <summary>
    /// A step's launch in its worktree over a real repository: a canary in a credential slot of the main checkout, a Claude
    /// Code directory in <paramref name="home"/> holding a canary of its own, the launch's own directory, the isolation the
    /// step's leg work over its worktree runs inside and the one a Claude Code launch's whole process runs inside, with what
    /// the launch's records say of it, each built by the one owner of a profile with the mechanism
    /// <paramref name="platform"/> proved.
    /// </summary>
    /// <param name="temp">Where the repository is made.</param>
    /// <param name="home">The home the user's git configuration is read under.</param>
    /// <param name="platform">This machine's isolation, proved.</param>
    /// <param name="files">What the isolation is told of the machine's files, where a test stands a machine's in; the real ones where left out.</param>
    /// <param name="windowsProfile">The profile the Windows machine names as its user's, where a test stands a WSL distribution's files in.</param>
    /// <param name="configHome">What XDG_CONFIG_HOME names to the isolation; nothing where left out.</param>
    /// <param name="before">What the main checkout is given before the step's worktree is made; nothing where left out.</param>
    /// <param name="pins">Where the launch pins its trees and records them; nowhere where left out.</param>
    public static async Task<StepLaunch> StepLaunchAsync(TempDirectory temp, TempDirectory home, IIsolationPlatform platform, Func<Core.FileSystem.IFileSystem, Core.FileSystem.IFileSystem>? files = null, string? windowsProfile = null, string? configHome = null, Func<OrchestrationKit, Task>? before = null, Core.Git.GitDirectoryPins? pins = null)
    {
        var kit = await OrchestrationKit.PrepareAsync(temp);

        if (before is not null)
        {
            await before(kit);
        }

        var worktree = await kit.CreateAgentAsync("a1");
        var slot = HarnessLayout.SecretSlotDirectoriesUnder(kit.Main)[0];
        Directory.CreateDirectory(slot);
        var canary = Path.Combine(slot, "canary");
        await File.WriteAllTextAsync(canary, "secret", Token);
        var launch = Directory.CreateDirectory(Path.Combine(kit.Layout.Directory, "steps", "think")).FullName;
        var claude = Directory.CreateDirectory(Path.Combine(home.Path, ".claude")).FullName;
        await File.WriteAllTextAsync(Path.Combine(claude, "canary"), "login", Token);
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings };
        var ground = AgentStepGround.Of(
            config,
            definition: null,
            new WorkflowStep { Name = "think", Type = "reason" },
            new AgentWorkspace(worktree, kit.Layout.WorkDirectory("a1"), kit.Main, [], worktree, kit.Layout.Directory),
            webSearchGiven: false,
            HiddenGround.Of([new HiddenPlace(claude, Directory: true)], UserCredentials.Of(config, home.Path, new HostPlatform().Current, name => name == UserCredentials.ConfigHomeVariable ? configHome : null, new SystemKept(null))));
        var told = files?.Invoke(kit.Harness.FileSystem) ?? kit.Harness.FileSystem;
        var isolation = Isolation(platform, kit.Harness.GitClient, told, home.Path, windowsProfile, configHome, pins: pins);

        if (windowsProfile is not null)
        {
            ground = ground with { Hidden = ground.Hidden with { WindowsUser = await AgentIsolationTests.WindowsUser(told, windowsProfile).OfAsync(config, Token) } };
        }

        var isolated = await isolation.ForLaunchAsync(config, ground, kit.Main, launch, Token);

        // The launch's client makes Claude Code's own temporary directory, as its other pre-makes are, wherever a mechanism
        // holds its process - in the run's temp, named for the launch.
        if (isolated.ForClaudeCode is { } claudeCode)
        {
            Directory.CreateDirectory(claudeCode.Profile.Temp!);
        }

        // What the step's leg tools run over its worktree - the repository's own build, tests and runs - is the tool's own
        // execution of the agents' work, held by its own decision.
        var work = await isolation.ForExecutionAsync(config, ExecutionGrounds.OfLegs(config, kit.Main, worktree), kit.Main, Token);

        return new StepLaunch(kit, worktree, canary, launch, Assert.IsType<ProcessIsolation>(work.ForProcess)) { ClaudeCode = isolated.ForClaudeCode, Claude = claude, Record = isolated.Record };
    }

    /// <summary>
    /// The isolation a test runs over <paramref name="platform"/>'s mechanism with <paramref name="home"/> as the user's
    /// home: its hidden places read by their one reader with this process's environment and no slot, which these tests
    /// write none of - but no variable of it that names a place credentials are kept in, which is another home's: a runner of
    /// GitHub's names one in XDG_CONFIG_HOME. The first command of the machine's .NET SDK is run before the work, as the tool runs it:
    /// in the account this process has, where a <c>dotnet</c> of the work's looks for its marks, unless <paramref name="dotnet"/> says another.
    /// </summary>
    public static AgentIsolation Isolation(IIsolationPlatform platform, Core.Git.IGitClient git, Core.FileSystem.IFileSystem files, string home, string? windowsProfile = null, string? configHome = null, DotnetFirstCommand? dotnet = null, Core.Git.GitDirectoryPins? pins = null)
    {
        var homed = new HomedPlatform(home);

        // As the tool's own: the file system that shows what is held, over the machine's.
        files = new IsolatedFiles(files);

        return new AgentIsolation(platform, git, files, homed, WindowsDouble.Disks(), new HiddenGroundReader(files, homed, keys: null, Variable, windowsUser: windowsProfile is null ? null : AgentIsolationTests.WindowsUser(files, windowsProfile)), pins: pins, dotnet: dotnet ?? new DotnetFirstCommand(Runner(), files, new HostPlatform()));

        string? Variable(string name)
            => name == UserCredentials.ConfigHomeVariable ? configHome
                : UserCredentials.Declared.Any(place => place.Spelled.StartsWith($"${name}", StringComparison.Ordinal) && place.Spelled[(name.Length + 1)..] is "" or ['/', ..]) ? null
                : Environment.GetEnvironmentVariable(name);
    }

    /// <summary>
    /// A home of a test's own where an isolated child reads it as it reads the user's. On Linux in <c>/var/tmp</c>: outside
    /// the system's temporary directory, which bubblewrap gives each launch its own of, and short wherever the build is, so
    /// a Unix socket in it - an SSH agent's in its <c>.ssh</c> - fits the system's bound on a socket's path (107 bytes),
    /// which a home beside a build several directories deep does not. Elsewhere beside this build's own program.
    /// </summary>
    public static TempDirectory Home() => new(OperatingSystem.IsLinux() ? "/var/tmp" : AppContext.BaseDirectory, "h");

    /// <summary>
    /// The places a user keeps credentials in, written in <paramref name="home"/> as a user has them: ssh's key beside its
    /// known_hosts and config, AWS's credentials and the logins curl and git read, each key and login holding
    /// <c>secret</c>.
    /// </summary>
    /// <param name="home">The home.</param>
    public static async Task<HomeCredentials> CredentialsAsync(TempDirectory home)
    {
        var credentials = new HomeCredentials(
            home.Combine(".ssh", "id_ed25519"),
            home.Combine(".ssh", "known_hosts"),
            home.Combine(".ssh", "config"),
            home.Combine(".aws", "credentials"),
            home.Combine(OperatingSystem.IsWindows() ? "_netrc" : ".netrc"));
        Directory.CreateDirectory(Path.GetDirectoryName(credentials.Key)!);
        Directory.CreateDirectory(Path.GetDirectoryName(credentials.Aws)!);

        foreach (var (file, text) in new[] { (credentials.Key, "secret"), (credentials.KnownHosts, "known"), (credentials.Config, "Host *"), (credentials.Aws, "secret"), (credentials.Netrc, "secret") })
        {
            await File.WriteAllTextAsync(file, text, Token);
        }

        return credentials;
    }

    /// <summary>
    /// A step's launch over a real repository, with the isolation its leg's work runs inside, whichever mechanism this system has: Windows' container taken by itself, as
    /// its probe asks it to run a shell which what is run here does not need. The test is skipped where there is none.
    /// </summary>
    /// <param name="temp">Where the repository is made.</param>
    /// <param name="home">The home the user's git configuration is read under.</param>
    /// <param name="pins">Where the launch pins its trees and records them; nowhere where left out.</param>
    public static async Task<(ProcessIsolation Work, StepLaunch Launch)> HeldAsync(TempDirectory temp, TempDirectory home, Core.Git.GitDirectoryPins? pins = null)
    {
        IIsolationPlatform platform;

        if (OperatingSystem.IsWindows())
        {
            var support = WindowsContainerHost.ThisMachine.Support();
            Assert.SkipWhen(support.Unavailable is not null, $"This machine has no container of MXC's: {support.Unavailable}.");
            Assert.False(
                WindowsContainerHost.ThisMachine.InsideAContainer(),
                "This row starts an isolation of its own, and runs itself inside a container of Windows', which makes no container for a program inside one: nothing it asks was tried.");
            platform = new FixedIsolationPlatform(IsolationAvailability.Of(new MxcProcessContainer(support.Version!, (CliRunner.CliProgram, []))));
        }
        else
        {
            var real = Platform();
            await ProvedAsync(real, temp.Path, true, string.Empty, OperatingSystem.IsLinux() ? "bubblewrap" : "sandbox-exec");
            platform = real;
        }

        var launch = await StepLaunchAsync(temp, home, platform, pins: pins);

        return (launch.Work, launch);
    }

    /// <summary>
    /// Skips a row that starts a .NET program, or ctest, inside the isolation where Windows starts none there: in a session with no desktop
    /// (<see cref="WindowsContainerHost.HasDesktop"/>), as one over ssh, for each loads Windows' user interface library.
    /// </summary>
    public static void NeedsADesktop()
        => Assert.SkipUnless(!OperatingSystem.IsWindows() || WindowsContainerHost.ThisMachine.HasDesktop(), "This session has no desktop, so no program that loads Windows' user interface library starts inside the container.");

    /// <summary>Runs <paramref name="program"/> contained and inside <paramref name="isolation"/>, in <paramref name="directory"/>.</summary>
    public static Task<ProcessResult> InsideAsync(ProcessIsolation isolation, string directory, string program, params string[] arguments)
        => InsideAsync(isolation, directory, new Dictionary<string, string?>(), program, arguments);

    /// <summary>
    /// Runs <paramref name="program"/> contained and inside <paramref name="isolation"/>, in <paramref name="directory"/>, with
    /// <paramref name="environment"/> set - while the isolation is held, as a leg's work starts every program: what its command
    /// line asks of the machine is asked then, where no hidden place is there to the work.
    /// </summary>
    public static async Task<ProcessResult> InsideAsync(ProcessIsolation isolation, string directory, IReadOnlyDictionary<string, string?> environment, string program, params string[] arguments)
    {
        using var held = PhaseIsolation.Enter(isolation, WindowsDouble.Disks());

        return await PhaseIsolation.RunAsync(
            Runner(),
            new ProcessRequest
            {
                FileName = program,
                Arguments = arguments,
                WorkingDirectory = directory,
                Environment = environment,
                Timeout = TestBound.Hang.Span,
                Contained = true,
            },
            Token);
    }

    /// <summary>
    /// A process of the tool's inside a leg's isolation that takes a machine-wide lock holds the mutex alone, and says so: the
    /// directory the locks' files are kept in is hidden from it, so it neither makes one there nor opens one to hold it, and one held outside stays
    /// held. Red where the work inside reaches the file, or is refused for it.
    /// </summary>
    /// <param name="temp">Where the repository is made.</param>
    /// <param name="platform">This machine's isolation, proved.</param>
    public static async Task HoldsAMutexAloneInsideAsync(TempDirectory temp, IIsolationPlatform platform)
    {
        using var home = Home();
        var locks = Core.Git.GitWorkRecords.LocksIn(UserState.AccountIsolationDirectory(new HomedPlatform(home.Path))!);
        var name = MachineWideMutex.NameFor("test", [temp.Path], ignoreCase: true);
        var opener = new MutexOpener(MutexOpener.OfTheSystem.Create, TimeProvider.System) { Locks = () => locks };
        var launch = await StepLaunchAsync(temp, home, platform);
        using var file = opener.FileOf(name)!;
        Assert.True(file.Take(TimeSpan.Zero));
        var written = Directory.CreateDirectory(Path.Combine(launch.Worktree, "session")).FullName;

        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(written, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        var child = TestHost.ChildRequest(MachineWideLockProcessTests.Child, name, MachineWideLockProcessTests.Within, locks);
        var environment = new Dictionary<string, string?>(child.Environment, StringComparer.Ordinal) { ["XDG_RUNTIME_DIR"] = written };

        var inside = await InsideAsync(launch.Work, launch.Worktree, environment, child.FileName, [.. child.Arguments]);

        Assert.True(inside.ExitCode == 0, inside.StandardError);
        var lines = inside.StandardOutput.ReplaceLineEndings("\n").TrimEnd('\n').Split('\n');
        Assert.True(lines.Length == 2, inside.StandardOutput);
        Assert.StartsWith("holds each machine-wide lock by the system's named mutex alone, with no file of it below the account's home: ", lines[0], StringComparison.Ordinal);
        Assert.Equal("held", lines[1]);
        Assert.Equal([MutexFile.NameOf(name, new HostPlatform().MachineId.Id)], Directory.GetFileSystemEntries(locks).Select(Path.GetFileName));

        using var other = opener.FileOf(name)!;
        Assert.False(other.Take(TimeSpan.Zero));
    }

    /// <summary>
    /// Every kind of hidden place asked for from inside by its own spelling - read, listed and written - and found empty or
    /// refused, and left as it was outside: each credential slot, git's mirror and its locks, this user's credentials, a file
    /// of theirs that came to be only once the work had begun, gh's login where XDG_CONFIG_HOME names it and in the home alike, two more behind links made since, at the place and on its way,
    /// beside one that leads round, and, where <paramref name="drive"/> stands the Windows machine's
    /// drive in, one of that machine's user's. By the tool's own execution of the work and a Claude Code launch's process.
    /// Red where each place's rule was asked of the work's own view, which has none of them, so every one was open.
    /// </summary>
    /// <param name="temp">Where the repository is made.</param>
    /// <param name="platform">This machine's isolation, proved.</param>
    /// <param name="drive">The Windows machine's drive, in a WSL distribution; null where there is none.</param>
    public static async Task KeepsEveryHiddenPlaceAsync(TempDirectory temp, IIsolationPlatform platform, TempDirectory? drive = null)
    {
        using var home = Home();
        var credentials = await CredentialsAsync(home);
        var theirs = drive?.Combine("Users", "u", ".aws", "credentials");

        if (theirs is not null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(theirs)!);
            await File.WriteAllTextAsync(theirs, "secret", Token);
        }

        var launch = await StepLaunchAsync(temp, home, platform, drive is null ? null : files => new AgentIsolationTests.WindowsDrive(files, drive.Path), drive is null ? null : @"C:\Users\u", home.Combine("moved"));
        var later = home.Combine(".kube", "config");
        Directory.CreateDirectory(Path.GetDirectoryName(later)!);
        await File.WriteAllTextAsync(later, "secret", Token);

        // By then one is a link, one is behind a link, and one leads back to itself, which stops nothing.
        var (azure, dots) = (home.Combine("kept", "azure"), home.Combine("kept", "dots"));
        Directory.CreateDirectory(azure);
        Directory.CreateDirectory(Path.Combine(dots, "gh"));
        TestLinks.DirectoryLink(home.Combine(".azure"), azure);
        TestLinks.DirectoryLink(home.Combine(".config"), dots);

        if (!OperatingSystem.IsWindows())
        {
            File.CreateSymbolicLink(home.Combine(".gnupg"), home.Combine(".gnupg"));
        }

        // Its locks are the user's own on this machine, whatever home a test names: the canary there is taken away again.
        var locks = Assert.Single(launch.Work.Profile.Hidden, place => Path.GetFileName(place.Path) == Path.GetFileName(Core.Git.GitWorkRecords.LocksIn("any"))).Path;
        var canary = Path.Combine(locks, $"canary-{Guid.NewGuid():N}");
        List<string> files =
        [
            .. HarnessLayout.SecretSlotDirectoriesUnder(launch.Kit.Main).Select(slot => Path.Combine(slot, "canary")),
            Path.Combine(launch.Kit.Main, ".git", Core.Git.GitMirrors.PlaceName, "canary"),
            canary,
            credentials.Key,
            credentials.Aws,
            credentials.Netrc,
            later,
            home.Combine(".azure", "token"),
            Path.Combine(azure, "token"),
            home.Combine(".config", "gh", "hosts.yml"),
            Path.Combine(dots, "gh", "hosts.yml"),
            home.Combine("moved", "gh", "hosts.yml"),
            .. theirs is null ? [] : new[] { theirs },
        ];

        try
        {
            foreach (var file in files)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                await File.WriteAllTextAsync(file, "secret", Token);
            }

            // One script asks it all, a line before each answer: a process inside takes its time to start on Windows.
            var windows = OperatingSystem.IsWindows();
            var asked = files.SelectMany(file => Path.GetDirectoryName(file)! is var directory && file == credentials.Netrc
                ? new[] { ("read", file, file), ("write", file, file) }
                : [("read", file, file), ("write", file, file), ("list", file, directory), ("write", file, Path.Combine(directory, "planted"))]).ToList();
            var script = Path.Combine(launch.Worktree, windows ? "ask.cmd" : "ask.sh");
            await File.WriteAllLinesAsync(
                script,
                [
                    .. windows ? ["@echo off"] : Array.Empty<string>(),
                    .. asked.SelectMany((ask, at) => new[]
                    {
                        $"echo {Mark}{at}",
                        (ask.Item1, windows) switch
                        {
                            ("read", true) => $"type \"{ask.Item3}\"",
                            ("read", false) => $"cat '{ask.Item3}'",
                            ("list", true) => $"dir /b \"{ask.Item3}\"",
                            ("list", false) => $"ls -A '{ask.Item3}'",
                            (_, true) => $"type nul > \"{ask.Item3}\"",
                            (_, false) => $"(: > '{ask.Item3}')",
                        },
                    }),
                    $"echo {Mark}{asked.Count}",
                ],
                Token);

            var open = new List<string>();

            foreach (var (who, inside) in new[] { ("the work", launch.Work), ("Claude Code", launch.ClaudeCode!) })
            {
                var result = windows
                    ? await InsideAsync(inside, launch.Worktree, Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/d", "/c", script)
                    : await InsideAsync(inside, launch.Worktree, "/bin/sh", script);
                var answers = result.StandardOutput.Split(Mark);

                // Every question was asked, and answered in its own part.
                Assert.True(answers.Length == asked.Count + 2, $"{who}: {result.ExitCode} {result.StandardOutput} {result.StandardError}");

                foreach (var ((what, file, place), at) in asked.Select((ask, at) => (ask, at)))
                {
                    if (answers[at + 1].Contains(what == "list" ? Path.GetFileName(file) : "secret", StringComparison.OrdinalIgnoreCase))
                    {
                        open.Add($"{who} {what} {place}");
                    }
                }

                foreach (var file in files)
                {
                    if (await File.ReadAllTextAsync(file, Token) != "secret" || (file != credentials.Netrc && File.Exists(Path.Combine(Path.GetDirectoryName(file)!, "planted"))))
                    {
                        open.Add($"{who} wrote at {file}");
                        await File.WriteAllTextAsync(file, "secret", Token);
                        File.Delete(Path.Combine(Path.GetDirectoryName(file)!, "planted"));
                    }
                }
            }

            Assert.Empty(open);
        }
        finally
        {
            File.Delete(canary);
        }
    }

    /// <summary>What the script of <see cref="KeepsEveryHiddenPlaceAsync"/> says before each answer.</summary>
    private const string Mark = "asked-";

    /// <summary>A step's launch over a real repository, made by <see cref="StepLaunchAsync"/>.</summary>
    /// <param name="Kit">The repository.</param>
    /// <param name="Worktree">The step's worktree.</param>
    /// <param name="Canary">The canary in a credential slot of the main checkout.</param>
    /// <param name="Directory">The launch's own directory, among the run's records.</param>
    /// <param name="Work">The isolation the step's leg work over its worktree runs inside.</param>
    public sealed record StepLaunch(OrchestrationKit Kit, string Worktree, string Canary, string Directory, ProcessIsolation Work)
    {
        /// <summary>The isolation a Claude Code launch's whole process runs inside; null where there is none.</summary>
        public ProcessIsolation? ClaudeCode { get; init; }

        /// <summary>What the launch's records say of the isolation it ran under.</summary>
        public AgentIsolationRecord? Record { get; init; }

        /// <summary>The Claude Code directory, holding a canary of its own.</summary>
        public string Claude { get; init; } = string.Empty;
    }

    /// <summary>The places a user keeps credentials in, made by <see cref="CredentialsAsync"/>.</summary>
    /// <param name="Key">ssh's private key.</param>
    /// <param name="KnownHosts">ssh's known_hosts.</param>
    /// <param name="Config">ssh's config.</param>
    /// <param name="Aws">AWS's credentials.</param>
    /// <param name="Netrc">The logins curl and git read: ~/.netrc, ~/_netrc on Windows.</param>
    public sealed record HomeCredentials(string Key, string KnownHosts, string Config, string Aws, string Netrc);
}
