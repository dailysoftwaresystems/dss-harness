using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Configuration;
using DssHarness.Core.Hosts;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>
/// The first command of a .NET SDK in the user's account, run before work that starts inside the isolation (<see cref="DotnetFirstCommand"/>): once, for the SDK a
/// tree asks for, from an empty folder and with nothing of the tree but what it asks; what is said where it fails; and by which executions.
/// </summary>
public sealed class DotnetFirstCommandTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly Dotnet _dotnet;
    private readonly HomedPlatform _account;

    public DotnetFirstCommandTests()
    {
        _dotnet = new Dotnet(_temp);
        _account = new HomedPlatform(_temp.Combine("account"));
        _ = Directory.CreateDirectory(_temp.Combine("tree"));
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => _temp.Dispose();

    /// <summary>
    /// An SDK the account holds no mark of has one command run, the listing of NuGet's sources, from the folder given, with the two settings and no check of the workloads; the SDK is
    /// the one the tree's <c>global.json</c> asks for, of which its version, how it rolls forward and whether a preview will do are given, and never the folders of SDKs it names. Asked again, nothing is started.
    /// </summary>
    [Fact]
    public async Task AnSdkThatHasRunNothingInTheAccount_HasOneCommandRun_AskedForAsTheTreeAsks_ButNeverFromItsOwnFolders()
    {
        File.WriteAllText(
            _temp.Combine("global.json"),
            """
            {
              // what the tree asks
              "sdk": { "version": "10.0.100", "rollForward": "latestFeature", "allowPrerelease": false, "paths": [ ".sdk", "$host$" ], "errorMessage": "x" },
              "msbuild-sdks": { "Own.Sdk": "1.0.0" },
            }
            """);
        var first = Command();

        Assert.Empty(await first.ReadyAsync([_temp.Combine("tree")], [], _temp.Combine("empty"), Token));

        Assert.Equal(["--version", "nuget list source"], _dotnet.Started.Select(one => string.Join(' ', one.Arguments)));
        Assert.All(_dotnet.Started, one => Assert.Equal(_temp.Combine("empty"), one.WorkingDirectory));
        Assert.All(_dotnet.Started, one => Assert.Equal(
            [("DOTNET_ADD_GLOBAL_TOOLS_TO_PATH", "false"), ("DOTNET_GENERATE_ASPNET_CERTIFICATE", "false"), ("DOTNET_SKIP_WORKLOAD_INTEGRITY_CHECK", "true")],
            one.Environment.Where(set => set.Key is not ("DOTNET_NOLOGO" or "DOTNET_CLI_TELEMETRY_OPTOUT")).Select(set => (set.Key, set.Value!)).Order()));
        Assert.All(_dotnet.Asked, asked => Assert.Equal("""{"sdk":{"version":"10.0.100","rollForward":"latestFeature","allowPrerelease":false}}""", JsonDepth.ParseNode(asked)!.ToJsonString()));

        Assert.Empty(await first.ReadyAsync([_temp.Combine("tree")], [], _temp.Combine("empty"), Token));
        Assert.Empty(await Command().ReadyAsync([_temp.Combine("tree")], [], _temp.Combine("empty"), Token));

        Assert.Single(_dotnet.Started, one => one.Arguments is ["nuget", ..]);
    }

    /// <summary>Where the account holds a mark of every SDK installed, <c>dotnet</c> is not even asked which one a tree chooses.</summary>
    [Fact]
    public async Task WhereEverySdkInstalledHasRunInTheAccount_NothingIsStarted()
    {
        _dotnet.Mark("10.0.100");
        _dotnet.Mark("11.0.100");

        Assert.Empty(await Command().ReadyAsync([_temp.Combine("tree")], [], _temp.Combine("empty"), Token));

        Assert.Empty(_dotnet.Started);
        Assert.False(Directory.Exists(_temp.Combine("empty")));
    }

    /// <summary>A command that fails, as where the account cannot be written, is said with why and what puts it right, and is not tried again by the process; the mark of another SDK is no mark of this one.</summary>
    [Fact]
    public async Task ACommandThatFails_IsSaidWithWhy_AndNotTriedAgain()
    {
        _dotnet.Mark("10.0.100");
        _dotnet.Fails = "Access to the path is denied.";
        var first = Command();

        var said = Assert.Single(await first.ReadyAsync([_temp.Combine("tree")], [], _temp.Combine("empty"), Token));

        Assert.Equal(
            $".NET SDK 11.0.100 has run no command in this account, and its first could not be run outside the isolation (Access to the path is denied): a dotnet command fails inside it until one has, for it writes to '{_temp.Combine("account", ".dotnet")}'; run 'dotnet nuget list source' yourself where the account can be written",
            said);
        Assert.Equal([said], await first.ReadyAsync([_temp.Combine("tree")], [], _temp.Combine("empty"), Token));
        Assert.Single(_dotnet.Started, one => one.Arguments is ["nuget", ..]);
    }

    /// <summary>
    /// An SDK a folder of the tree's <c>sdk.paths</c> holds, which <c>dotnet</c> would run inside, is said where it has run no command in the account, though each of the machine's has, and nothing is started; one that
    /// has is not, nor a folder of another machine's looked at. Red where the marks of the machine's SDKs end the look, or the tree's own SDK is run.
    /// </summary>
    [Fact]
    public async Task AnSdkTheTreeBringsItself_IsSaidWhereItHasRunNothing_AndNeverRun()
    {
        _dotnet.Mark("10.0.100");
        _dotnet.Mark("11.0.100");
        _dotnet.Mark("10.0.300");
        _ = Directory.CreateDirectory(_temp.Combine("tree", ".dotnet", "sdk", "10.0.200"));
        _ = Directory.CreateDirectory(_temp.Combine("tree", ".dotnet", "sdk", "10.0.300"));
        File.WriteAllText(_temp.Combine("tree", "global.json"), """{ "sdk": { "version": "10.0.200", "paths": [ ".dotnet", "$host$", "", "//no.such.machine/share", 1 ] } }""");

        var said = Assert.Single(await Command().ReadyAsync([_temp.Combine("tree")], [_temp.Combine("tree")], _temp.Combine("empty"), Token));

        Assert.Equal(
            $".NET SDK 10.0.200, which the tree's global.json has dotnet look for in '{_temp.Combine("tree", ".dotnet")}', has run no command in this account, and what a tree brings is not run outside the isolation: a dotnet command of it fails inside until one has, for it writes to '{_temp.Combine("account", ".dotnet")}'; where you trust that SDK, run 'dotnet nuget list source' with it yourself, where the account can be written",
            said);
        Assert.Empty(_dotnet.Started);
    }

    /// <summary>The names a tree gives its SDK and the folder of it are told on one line, a line's end in one escaped. Red where one is told as it stands: an agent's name would write a line that reads as the tool's.</summary>
    [Fact]
    public async Task AnSdkTheTreeNamesOverTwoLines_IsSaidOnOne()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows gives no file a name with a line's end in it.");
        _ = Directory.CreateDirectory(_temp.Combine("tree", "own\nfolder", "sdk", "10\nbuild: OK"));
        File.WriteAllText(_temp.Combine("tree", "global.json"), """{ "sdk": { "paths": [ "own\nfolder" ] } }""");
        _dotnet.Mark("10.0.100");
        _dotnet.Mark("11.0.100");

        var said = Assert.Single(await Command().ReadyAsync([_temp.Combine("tree")], [_temp.Combine("tree")], _temp.Combine("empty"), Token));

        Assert.StartsWith($".NET SDK {ReportText.Printable("10\nbuild: OK")}, which the tree's global.json has dotnet look for in ", said, StringComparison.Ordinal);
        Assert.DoesNotContain('\n', said);
    }

    /// <summary>A file that cannot be written before the command is one more thing said, and the work starts. Red where that failure ends it.</summary>
    [Fact]
    public async Task AFolderThatCannotBeMade_IsSaid_AndEndsNothing()
    {
        File.WriteAllText(_temp.Combine("empty"), "a file");

        var said = Assert.Single(await Command().ReadyAsync([_temp.Combine("tree")], [], _temp.Combine("empty"), Token));

        Assert.StartsWith("whether the .NET SDK of the work has run a command in this account could not be made sure of outside the isolation (", said, StringComparison.Ordinal);
        Assert.Empty(_dotnet.Started);
    }

    /// <summary>A stop while the command runs leaves nothing of the execution that was being made: neither its temporary directory nor the ones outside. Red where what it holds is let go by the decision alone, which nobody was given.</summary>
    [Fact]
    public async Task AStopWhileTheCommandRuns_LeavesNoDirectoryOfTheExecution()
    {
        using var repository = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(repository);
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings };
        var root = UserState.IsolationDirectory(_account.HomeDirectory, _account.Current, _ => null);
        string[] made = [];
        _dotnet.Meets = () =>
        {
            made = Left();
            throw new OperationCanceledException(new CancellationToken(canceled: true));
        };

        _ = await Assert.ThrowsAsync<OperationCanceledException>(() => Isolated(kit, IsolationAvailability.Of(new PassThroughMechanism())).ForExecutionAsync(config, ExecutionGrounds.OfLegs(config, kit.Main, kit.Main), kit.Main, Token));

        Assert.Equal([IsolationCaches.OutsideDirectory, IsolationCaches.OutsideDirectory, IsolationCaches.TempDirectory], made.Order(StringComparer.Ordinal));
        Assert.Empty(Left());

        string[] Left() => [.. new[] { IsolationCaches.OutsideDirectory, IsolationCaches.TempDirectory }
            .Where(name => Directory.Exists(Path.Combine(root, name)))
            .SelectMany(name => Directory.EnumerateDirectories(Path.Combine(root, name)).Select(_ => name))];
    }

    /// <summary>A <c>dotnet</c> that stands where agents write is theirs, and is never run outside the isolation.</summary>
    [Fact]
    public async Task ADotnetThatStandsWhereAgentsWrite_IsNotRun()
    {
        Assert.Empty(await Command().ReadyAsync([_temp.Combine("tree")], [_temp.Path], _temp.Combine("empty"), Token));

        Assert.Empty(_dotnet.Started);
    }

    /// <summary>
    /// A leg and a commit's hooks have it run before they start, their execution saying what could not be; the graph's own toolchain, whose commands leave no mark and which is given a configuration of NuGet's, does not,
    /// nor does work no mechanism isolates. The folder it ran from is taken away.
    /// </summary>
    [Fact]
    public async Task ALegAndAHook_HaveItRunBeforeTheyStart_TheGraphsToolchainNot()
    {
        using var repository = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(repository);
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings };
        _dotnet.Fails = "denied";

        foreach (var (ground, expected) in new[]
        {
            (ExecutionGrounds.OfToolchain(config, kit.Main, kit.Main, [], []), 0),
            (ExecutionGrounds.OfLegs(config, kit.Main, kit.Main), 1),
            (ExecutionGrounds.OfHooks(config, kit.Main, kit.Main, false), 1),
        })
        {
            using var held = await Isolated(kit, IsolationAvailability.Of(new PassThroughMechanism())).ForExecutionAsync(config, ground, kit.Main, Token);

            Assert.Equal((ground.Kind, expected), (ground.Kind, held.UnreadiedSdks.Count));
        }

        Assert.Equal(2, _dotnet.Started.Count(one => one.Arguments is ["nuget", ..]));
        Assert.All(_dotnet.Started, one => Assert.False(Directory.Exists(one.WorkingDirectory)));

        using var bare = await Isolated(kit, IsolationAvailability.None("no mechanism", "install one")).ForExecutionAsync(config, ExecutionGrounds.OfLegs(config, kit.Main, kit.Main), kit.Main, Token);

        Assert.Empty(bare.UnreadiedSdks);
        Assert.Equal(2, _dotnet.Started.Count(one => one.Arguments is ["nuget", ..]));
    }

    /// <summary>
    /// On Windows, where no child is given another place for it, the graph's toolchain has the command run once where NuGet's configuration is not there, whatever marks are, and never
    /// where it stands, though no mark does. Red where the toolchain's ground is left out, or asks for the marks it does not write.
    /// </summary>
    [Fact]
    public async Task OnWindows_TheGraphsToolchain_HasItRunOnce_WhereNuGetsConfigurationIsMissing_AndNeverWhereItStands()
    {
        using var repository = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(repository);
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings };
        var isolation = Isolated(kit, IsolationAvailability.Of(new PassThroughMechanism()), new HomedPlatform(_temp.Combine("account"), roaming: _temp.Combine("account", ".nuget")));
        _dotnet.Mark("10.0.100");
        _dotnet.Mark("11.0.100");
        File.Delete(_temp.Combine("account", ".nuget", "NuGet", "NuGet.Config"));

        await DecidedAsync();
        await DecidedAsync();

        Assert.Single(_dotnet.Started, one => one.Arguments is ["nuget", "list", "source"]);

        Directory.Delete(_temp.Combine("account", ".dotnet"), recursive: true);
        await DecidedAsync();

        Assert.Single(_dotnet.Started, one => one.Arguments is ["nuget", ..]);

        async Task DecidedAsync()
        {
            using var held = await isolation.ForExecutionAsync(config, ExecutionGrounds.OfToolchain(config, kit.Main, kit.Main, [], []), kit.Main, Token);

            Assert.Empty(held.UnreadiedSdks);
        }
    }

    /// <summary>
    /// NuGet's configuration alone is made by any SDK of the machine, whichever the tree asks: one it lacks, or one the tree brings itself, of which nothing is said once the configuration is there.
    /// Where none of the machine's could, both are said. Red where the tree's own version is asked: no command runs then.
    /// </summary>
    [Fact]
    public async Task NuGetsConfigurationAlone_IsMadeByAnySdkOfTheMachine_WhereTheTreeAsksOneItLacks()
    {
        _ = Directory.CreateDirectory(_temp.Combine("tree", ".dotnet", "sdk", "9.9.999"));
        File.WriteAllText(_temp.Combine("tree", "global.json"), """{ "sdk": { "version": "9.9.999", "rollForward": "disable", "paths": [ ".dotnet" ] } }""");
        var account = new HomedPlatform(_temp.Combine("account"), roaming: _temp.Combine("account", ".nuget"));
        _dotnet.Fails = "No room";

        var said = await ReadyAsync();

        Assert.Equal(2, said.Count);
        Assert.StartsWith(".NET SDK 11.0.100 has run no command in this account, and its first could not be run outside the isolation (No room): ", said[0], StringComparison.Ordinal);
        Assert.StartsWith(".NET SDK 9.9.999, which the tree's global.json has dotnet look for in ", said[1], StringComparison.Ordinal);

        _dotnet.Fails = null;
        _dotnet.Started.Clear();

        Assert.Empty(await ReadyAsync());
        Assert.Equal([["--version"], ["nuget", "list", "source"]], _dotnet.Started.Select(one => one.Arguments));
        Assert.True(File.Exists(_temp.Combine("account", ".nuget", "NuGet", "NuGet.Config")));

        Task<IReadOnlyList<string>> ReadyAsync() => Command(account).ReadyAsync([_temp.Combine("tree")], [_temp.Combine("tree")], _temp.Combine("empty"), Token, nuGetAlone: true);
    }

    private AgentIsolation Isolated(OrchestrationKit kit, IsolationAvailability availability, HomedPlatform? account = null)
        => new(
            new FixedIsolationPlatform(availability),
            kit.Harness.GitClient,
            kit.Harness.FileSystem,
            account ?? _account,
            WindowsDouble.Disks(),
            new HiddenGroundReader(kit.Harness.FileSystem, account ?? _account, keys: null, _ => null),
            dotnet: Command(account));

    /// <summary>
    /// The machine's own <c>dotnet</c>, in an account of its own, leaves by that command the mark this looks for, no mark of the PATH's or the certificate's beside it, and NuGet's
    /// configuration: what the harness takes for an SDK that has run is what the SDK writes.
    /// </summary>
    [Fact]
    public async Task TheMachinesOwnSdk_LeavesByThatCommand_TheMarkThisLooksFor_AndNeitherOfTheOthers()
    {
        var machine = new HarnessFactory().ProcessRunner;
        Assert.SkipUnless(machine.Locate("dotnet").Present, "The build tool is not on this machine.");
        var account = Directory.CreateDirectory(_temp.Combine("account")).FullName;
        var platform = new HomedPlatform(account, roaming: new HostPlatform().RoamingApplicationData);
        var first = new DotnetFirstCommand(new InAccount(machine, account), new HarnessFactory().FileSystem, platform, _ => null);

        Assert.Empty(await first.ReadyAsync([_temp.Combine("tree")], [], _temp.Combine("empty"), Token));

        var mark = Assert.Single(Directory.EnumerateFiles(Path.Combine(account, ".dotnet"), "*entinel"));
        Assert.EndsWith(".dotnetFirstUseSentinel", mark, StringComparison.Ordinal);
    }

    /// <summary>
    /// A leg of a .NET repository builds inside this machine's own isolation in an account its SDK never ran a command in, as right after it is installed, for the first is run before it:
    /// started without that, the same build ends at the folder of its marks, which it cannot write.
    /// </summary>
    [Fact]
    public async Task InsideTheSystemsOwnIsolation_ALegBuilds_InAnAccountTheSdkNeverRanIn()
    {
        var machine = RealIsolation.Runner();
        Assert.SkipUnless(machine.Locate("dotnet").Present, "The build tool is not on this machine.");
        using var temp = new TempDirectory();
        using var home = RealIsolation.Home();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var platform = RealIsolation.Platform();
        await RealIsolation.ProvedAsync(platform, kit.Main, system: true, string.Empty, "isolation");
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings };
        var worktree = await kit.CreateAgentAsync("a1");
        await File.WriteAllTextAsync(Path.Combine(worktree, "nuget.config"), "<configuration><packageSources><clear /></packageSources></configuration>", Token);
        await File.WriteAllTextAsync(Path.Combine(worktree, "App.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net$(BundledNETCoreAppTargetFrameworkVersion)</TargetFramework></PropertyGroup></Project>", Token);
        await File.WriteAllTextAsync(Path.Combine(worktree, "Limits.cs"), "public static class Limits { public static int Most => 10; }", Token);

        foreach (var readied in new[] { false, true })
        {
            var account = Directory.CreateDirectory(home.Combine(readied ? "readied" : "bare")).FullName;
            var first = new DotnetFirstCommand(
                readied ? new InAccount(machine, account) : new Dotnet(_temp) { Fails = "not run" },
                kit.Harness.FileSystem,
                new HomedPlatform(account, roaming: new HostPlatform().RoamingApplicationData),
                _ => null);
            using var held = await RealIsolation.Isolation(platform, kit.Harness.GitClient, kit.Harness.FileSystem, home.Path, dotnet: first)
                .ForExecutionAsync(config, ExecutionGrounds.OfLegs(config, kit.Main, worktree), kit.Main, Token);
            var environment = new Dictionary<string, string?> { ["DOTNET_CLI_HOME"] = account };

            var built = await RealIsolation.InsideAsync(Assert.IsType<ProcessIsolation>(held.ForProcess), worktree, environment, machine.Locate("dotnet").Path!, "build", "App.csproj");
            var said = $"{string.Join("; ", held.UnreadiedSdks)} exit {built.ExitCode}: {built.StandardOutput}{built.StandardError}";

            Assert.True(readied == (built.ExitCode == 0), said);
            Assert.True(readied == (held.UnreadiedSdks.Count == 0), said);
            Assert.True(readied != $"{built.StandardOutput}{built.StandardError}".Contains(Path.Combine(account, ".dotnet"), StringComparison.OrdinalIgnoreCase), said);
        }
    }

    private DotnetFirstCommand Command(HomedPlatform? account = null) => new(_dotnet, new HarnessFactory().FileSystem, account ?? _account, _ => null);

    /// <summary>The machine's runner, each child of which has <paramref name="account"/> for the .NET CLI's home.</summary>
    private sealed class InAccount(IProcessRunner machine, string account) : IProcessRunner
    {
        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
            => machine.RunAsync(request with { Environment = new Dictionary<string, string?>(request.Environment) { ["DOTNET_CLI_HOME"] = account } }, cancellationToken);

        public ProgramLocation Locate(string command) => machine.Locate(command);

        public ProgramLocation Locate(string command, string startsIn) => machine.Locate(command, startsIn);
    }

    /// <summary>A <c>dotnet</c> with SDKs 10.0.100 and 11.0.100 beside it, which answers the newest where no version is asked, and leaves its mark and NuGet's configuration at a command, or fails.</summary>
    private sealed class Dotnet : IProcessRunner
    {
        private readonly TempDirectory _temp;
        private readonly string _path;

        public Dotnet(TempDirectory temp)
        {
            _temp = temp;
            _ = Directory.CreateDirectory(temp.Combine("dotnet", "sdk", "10.0.100"));
            _ = Directory.CreateDirectory(temp.Combine("dotnet", "sdk", "11.0.100"));
            File.WriteAllText(_path = temp.Combine("dotnet", "dotnet"), string.Empty);
        }

        public List<ProcessRequest> Started { get; } = [];

        /// <summary>What the <c>global.json</c> of the folder each was started in held.</summary>
        public List<string> Asked { get; } = [];

        public string? Fails { get; set; }

        /// <summary>What a start of it meets first.</summary>
        public Action? Meets { get; set; }

        public void Mark(string sdk)
        {
            foreach (var file in new[] { _temp.Combine("account", ".dotnet", $"{sdk}.dotnetFirstUseSentinel"), _temp.Combine("account", ".nuget", "NuGet", "NuGet.Config") })
            {
                _ = Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.WriteAllText(file, string.Empty);
            }
        }

        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            Started.Add(request);
            Meets?.Invoke();
            Asked.Add(File.ReadAllText(Path.Combine(request.WorkingDirectory!, "global.json")));
            var sdk = Asked[^1].Contains("10.0.100", StringComparison.Ordinal) ? "10.0.100" : "11.0.100";

            if (Asked[^1].Contains("9.9.999", StringComparison.Ordinal))
            {
                return Task.FromResult(new ProcessResult(155, string.Empty, "A compatible .NET SDK was not found.\n", TimeSpan.Zero, false));
            }

            if (request.Arguments is ["--version"])
            {
                return Task.FromResult(new ProcessResult(0, sdk + "\n", string.Empty, TimeSpan.Zero, false));
            }

            if (Fails is { } why)
            {
                return Task.FromResult(new ProcessResult(1, string.Empty, why + "\n", TimeSpan.Zero, false));
            }

            Mark(sdk);
            return Task.FromResult(new ProcessResult(0, string.Empty, string.Empty, TimeSpan.Zero, false));
        }

        public ProgramLocation Locate(string command) => new(command, ProgramFound.OnPath, _path);

        public ProgramLocation Locate(string command, string startsIn) => Locate(command);
    }
}
