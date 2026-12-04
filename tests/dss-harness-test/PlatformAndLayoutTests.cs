using System.Runtime.InteropServices;
using NSubstitute;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Projects;
using DssHarness.Core.Repository;

namespace DssHarness.Tests;

/// <summary>
/// Expectations come from <see cref="RuntimeInformation"/>, never from the platform
/// object itself: a test that asks the code under test what to expect cannot fail.
/// </summary>
public sealed class HostPlatformTests
{
    private static readonly PlatformId Running =
        RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? PlatformId.Windows
        : RuntimeInformation.IsOSPlatform(OSPlatform.OSX) ? PlatformId.MacOs
        : PlatformId.Linux;

    [Fact]
    public void Current_IsTheRunningOperatingSystem()
    {
        Assert.Equal(Running, new HostPlatform().Current);
    }

    [Fact]
    public void PlatformKey_IsTheKeyConfigJsonUses()
    {
        var expected = Running switch
        {
            PlatformId.Windows => "windows",
            PlatformId.MacOs => "macos",
            _ => "linux",
        };

        Assert.Equal(expected, new HostPlatform().PlatformKey);
    }

    [Fact]
    public void MaxPathLength_IsSet_OnlyOnWindows()
    {
        Assert.Equal(Running == PlatformId.Windows ? 260 : null, new HostPlatform().MaxPathLength);
    }

    /// <summary>
    /// The machine's comparison of paths is the one rule of whether two paths are one place
    /// (<see cref="HeldDirectory.NamesCompared"/>): letter by letter on Linux alone, in any case on Windows, macOS and any
    /// other system.
    /// </summary>
    [Fact]
    public void PathComparison_IsTheOneRuleOfOnePlace_LetterByLetterOnLinuxAlone()
    {
        var expected = Running == PlatformId.Linux ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

        Assert.Equal((expected, expected), (new HostPlatform().PathComparison, HeldDirectory.NamesCompared));
    }

    [Fact]
    public void ExecutableName_AppendsExe_OnlyOnWindows()
    {
        Assert.Equal(Running == PlatformId.Windows ? "cmake.exe" : "cmake", new HostPlatform().ExecutableName("cmake"));
    }

    [Fact]
    public void ExecutableName_LeavesAnExplicitExtensionAlone()
    {
        Assert.Equal("tool.bat", new HostPlatform().ExecutableName("tool.bat"));
    }

    /// <summary>
    /// The account's home is the one the system keeps for the account, as the system's own readers name it beside the
    /// tool: on Windows the profile the registry's profile list records for the account's SID; elsewhere the passwd entry
    /// getent reads on Linux and id -P prints on macOS - never a variable of the process's. The passwd entry of another
    /// account, root's, is read alike, which no variable of this process names.
    /// </summary>
    [Fact]
    public async Task AccountHome_IsTheHomeTheSystemKeepsForTheAccount_NeverAVariablesOwn()
    {
        if (OperatingSystem.IsWindows())
        {
            var account = System.Security.Principal.WindowsIdentity.GetCurrent().User!.Value;
            using var profile = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(Path.Join("SOFTWARE", "Microsoft", "Windows NT", "CurrentVersion", "ProfileList", account));

            Assert.Equal(profile?.GetValue("ProfileImagePath") as string, new HostPlatform().AccountHome, StringComparer.OrdinalIgnoreCase);
            return;
        }

        var own = (await OutputOfAsync("id", "-u")).Trim();

        Assert.Equal(await KeptHomeAsync(own), new HostPlatform().AccountHome);
        Assert.Equal(await KeptHomeAsync("0"), HostPlatform.PasswdHomeOf(0));
    }

    /// <summary>
    /// No variable of a process moves its account's home: a child started with <c>HOME</c>, <c>XDG_CACHE_HOME</c> and the
    /// tool's state variable naming another directory - whose own home is that one - finds the home the passwd database
    /// keeps for the account, as the system's own reader prints it, and the account's isolation directory below it as
    /// this process finds it. A child, never this process's own environment, which every other test shares. On Windows the
    /// account's home is the very call the process's home makes (<see cref="IHostPlatform.AccountHome"/>), so there is
    /// nothing apart to ask.
    /// </summary>
    [Fact]
    public async Task AChildGivenAnotherHome_FindsTheAccountsHomeTheSystemKeeps()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows' account home is the process's home, by one call.");

        using var moved = new TempDirectory();
        var start = TestHost.StartOf(TestHost.ChildRequest(AccountHomeChild));
        start.RedirectStandardOutput = true;
        start.Environment["HOME"] = moved.Path;
        start.Environment["XDG_CACHE_HOME"] = moved.Combine("cache");
        start.Environment[UserState.Variable] = moved.Combine("state");

        using var child = System.Diagnostics.Process.Start(start)!;
        var said = await child.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        await child.WaitForExitAsync(TestContext.Current.CancellationToken);

        Assert.Equal(
            (0, $"{await KeptHomeAsync((await OutputOfAsync("id", "-u")).Trim())}\n{UserState.AccountIsolationDirectory(new HostPlatform())}\n{moved.Path}\n"),
            (child.ExitCode, said));
    }

    /// <summary>
    /// A system call the runtime cannot make - its native library, or its entry point, not there - answers no account home,
    /// as the machine's identifier beside it answers the machine's name, at every ask: the isolation alone refuses then,
    /// and no command that only builds the records fails on it. Any other failure is not taken for one.
    /// </summary>
    [Fact]
    public void ASystemCallThatCannotBeMade_AnswersNoAccountHome_AtEveryAsk()
    {
        using var temp = new TempDirectory();
        var unloaded = new HostPlatform(() => throw new DllNotFoundException("libSystem.Native"));
        var unexported = new HostPlatform(() => throw new EntryPointNotFoundException("SystemNative_GetPwUidR"));

        Assert.Equal(
            ((string?)null, (string?)null, (string?)null, (string?)null, (string?)temp.Path),
            (unloaded.AccountHome, unloaded.AccountHome, unexported.AccountHome, unexported.AccountHome, new HostPlatform(() => temp.Path).AccountHome));
        Assert.Equal("broken", Assert.Throws<InvalidOperationException>(() => new HostPlatform(() => throw new InvalidOperationException("broken")).AccountHome).Message);
    }

    /// <summary>The mode of the child <see cref="AccountHomeFromInside"/> runs as.</summary>
    internal const string AccountHomeChild = "account-home";

    /// <summary>
    /// Run as a child: prints the account's home, the account's isolation directory and the process's own home, a line
    /// each, as the machine names them in this process's environment.
    /// </summary>
    /// <param name="output">Where the lines are written.</param>
    internal static int AccountHomeFromInside(TextWriter output)
    {
        var platform = new HostPlatform();
        output.Write($"{platform.AccountHome}\n{UserState.AccountIsolationDirectory(platform)}\n{platform.HomeDirectory}\n");

        return 0;
    }

    /// <summary>
    /// A home the system names is the account's only where it stands: one that is not there - an account made with no home,
    /// or one whose home was removed - or a file in its place, is no home, so nothing is kept below it nor the home made by
    /// the tool; and none named is none.
    /// </summary>
    [Fact]
    public void AHomeTheSystemNames_IsTheAccountsOnlyWhereItStands()
    {
        using var temp = new TempDirectory();
        var file = temp.Combine("file");
        File.WriteAllText(file, "not a home");

        Assert.Equal(
            (temp.Path, (string?)null, (string?)null, (string?)null, (string?)null),
            (HostPlatform.Standing(temp.Path), HostPlatform.Standing(temp.Combine("gone")), HostPlatform.Standing(file), HostPlatform.Standing(string.Empty), HostPlatform.Standing(null)));
        Assert.False(Directory.Exists(temp.Combine("gone")));
    }

    /// <summary>The home the system's passwd database keeps for the account <paramref name="account"/>, as its own reader prints the entry.</summary>
    private static async Task<string> KeptHomeAsync(string account)
        => (OperatingSystem.IsMacOS() ? await OutputOfAsync("id", "-P", account) : await OutputOfAsync("getent", "passwd", account)).Trim().Split(':')[^2];

    /// <summary>What <paramref name="program"/> prints, given <paramref name="arguments"/>, where it ends well.</summary>
    private static async Task<string> OutputOfAsync(string program, params string[] arguments)
    {
        var start = new System.Diagnostics.ProcessStartInfo(program) { RedirectStandardOutput = true, UseShellExecute = false };

        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = System.Diagnostics.Process.Start(start)!;
        var output = await process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        await process.WaitForExitAsync(TestContext.Current.CancellationToken);

        Assert.Equal(0, process.ExitCode);
        return output;
    }
}

public sealed class HarnessLayoutTests
{
    private static readonly string Main = Path.Combine(TestHost.TemporaryRoot, "layout", "repo");

    private static readonly string Worktree = Path.Combine(Main, ".harness-config", "worktrees", "wt");

    [Fact]
    public void IsWorktree_IsFalse_ForTheMainCheckout_WithOrWithoutATrailingSeparator()
    {
        var platform = Comparing(StringComparison.Ordinal);

        Assert.False(new HarnessLayout(Main, Main).IsWorktree(platform));
        Assert.False(new HarnessLayout(Main + Path.DirectorySeparatorChar, Main).IsWorktree(platform));
    }

    [Fact]
    public void IsWorktree_IsTrue_ForALinkedWorktree()
    {
        Assert.True(new HarnessLayout(Worktree, Main).IsWorktree(Comparing(StringComparison.Ordinal)));
    }

    [Fact]
    public void IsWorktree_ComparesPathsTheWayThePlatformDoes()
    {
        // On Linux two directories differing only in case are two directories.
        var layout = new HarnessLayout(Main.ToUpperInvariant(), Main);

        Assert.False(layout.IsWorktree(Comparing(StringComparison.OrdinalIgnoreCase)));
        Assert.True(layout.IsWorktree(Comparing(StringComparison.Ordinal)));
    }

    [Fact]
    public void ConfigFile_ResolvesAgainstTheTree_BecauseItIsTrackedByGit()
    {
        var layout = new HarnessLayout(Worktree, Main);

        Assert.Equal(Path.Combine(Worktree, ".harness-config", "config.json"), layout.ConfigFile);
    }

    [Fact]
    public void IgnoredState_AlwaysResolvesAgainstTheMainCheckout()
    {
        // A worktree checks out the tracked parts of .harness-config but never the
        // ignored ones, and two runs of the same leg must contend over one lock.
        var layout = new HarnessLayout(Worktree, Main);
        var mainHarness = Path.Combine(Main, ".harness-config");

        Assert.Equal(mainHarness, layout.MainHarnessDirectory);
        Assert.Equal(Path.Combine(mainHarness, "worktrees"), layout.WorktreesDirectory);
        Assert.Equal(Path.Combine(mainHarness, "sshItems"), layout.SshItemsDirectory);
        Assert.Equal(Path.Combine(mainHarness, "wslDistros"), layout.WslDistrosDirectory);
        Assert.Equal(Path.Combine(mainHarness, "runner", ".env"), layout.RunnerEnvDirectory);
        Assert.Equal(Path.Combine(mainHarness, "runner", ".secrets"), layout.RunnerSecretsDirectory);
        Assert.Equal(Path.Combine(mainHarness, "workflows", ".env"), layout.WorkflowsEnvSlot);
        Assert.Equal(Path.Combine(mainHarness, "lock.json"), layout.LockFile);
    }

    /// <summary>
    /// A run's records belong to the tree that ran it, so a worktree reads what it judged without leaving
    /// its worktree - while the lock two runs contend over stays in the main checkout.
    /// </summary>
    [Fact]
    public void RunRecords_ResolveAgainstTheTreeThatRan_WhileTheLockStaysInTheMainCheckout()
    {
        var worktree = new HarnessLayout(Worktree, Main);
        var main = new HarnessLayout(Main, Main);

        Assert.Equal(Path.Combine(Worktree, ".harness-config", "runs"), worktree.RunsDirectory);
        Assert.Equal(Path.Combine(Worktree, ".harness-config", "runs", "r1"), worktree.RunDirectory("r1"));
        Assert.Equal(Path.Combine(Main, ".harness-config", "runs"), main.RunsDirectory);
        Assert.Equal(Path.Combine(Main, ".harness-config", "lock.json"), worktree.LockFile);
    }

    [Fact]
    public void ActionFiles_ResolveAgainstTheTreeBeingActedOn_BecauseGitTracksThem()
    {
        // The values an action reads are ignored state and belong to the main checkout; the action
        // files themselves are tracked, so a worktree has its own and a runner acts on the tree it
        // was asked about.
        var layout = new HarnessLayout(Worktree, Main);

        Assert.Equal(
            Path.Combine(Worktree, ".harness-config", "runner", "actions"),
            layout.RunnerActionsDirectory);
    }

    [Fact]
    public void WorktreesRoot_FollowsTheConfiguredRoot_BecauseItSpendsPathBudget()
    {
        // The default root spends 22 characters before a worktree's own name. On Windows that
        // difference decides whether any name fits inside the path limit at all.
        var layout = new HarnessLayout(Worktree, Main);

        PathAssert.Same(
            Path.Combine(Main, ".worktrees"),
            layout.WorktreesDirectoryUnder(".worktrees"));
    }

    [Fact]
    public void WorktreePath_LiesInsideTheWorktreesDirectory()
    {
        var layout = new HarnessLayout(Worktree, Main);

        Assert.True(PathContainment.IsStrictlyInside(
            layout.WorktreesDirectory,
            layout.WorktreePath("other"),
            StringComparison.Ordinal));
    }

    private static IHostPlatform Comparing(StringComparison comparison)
    {
        var platform = Substitute.For<IHostPlatform>();
        platform.PathComparison.Returns(comparison);
        return platform;
    }
}

public sealed class ProjectDetectorTests
{
    [Fact]
    public void Detect_FindsNothing_InAnEmptyDirectory()
    {
        using var temp = new TempDirectory();

        Assert.Empty(CreateDetector().Detect(temp.Path));
    }

    [Fact]
    public void Detect_FindsNothing_WhenTheDirectoryDoesNotExist()
    {
        using var temp = new TempDirectory();

        Assert.Empty(CreateDetector().Detect(temp.Combine("absent")));
    }

    [Fact]
    public void Detect_RecognisesCmake()
    {
        using var temp = new TempDirectory();
        temp.WriteFile("CMakeLists.txt");

        var project = Assert.Single(CreateDetector().Detect(temp.Path));

        Assert.Equal("cmake", project.Type);
        Assert.Equal(".", project.Path);
    }

    [Fact]
    public void Detect_RecognisesDart()
    {
        using var temp = new TempDirectory();
        temp.WriteFile("pubspec.yaml");

        Assert.Equal("dart", Assert.Single(CreateDetector().Detect(temp.Path)).Type);
    }

    [Theory]
    [InlineData("App.sln")]
    [InlineData("App.slnx")]
    [InlineData("Tool.csproj")]
    public void Detect_RecognisesDotnet_ByItsSolutionOrProjectFile(string fileName)
    {
        using var temp = new TempDirectory();
        temp.WriteFile(fileName);

        var project = Assert.Single(CreateDetector().Detect(temp.Path));

        Assert.Equal("dotnet", project.Type);
        Assert.Equal(fileName, project.Path);
    }

    [Fact]
    public void Detect_PrefersASolution_OverAProjectFile()
    {
        // The solution names the whole build; one project file is only part of it.
        using var temp = new TempDirectory();
        temp.WriteFile("A.csproj");
        temp.WriteFile("Z.sln");

        Assert.Equal("Z.sln", Assert.Single(CreateDetector().Detect(temp.Path)).Path);
    }

    [Fact]
    public void Detect_ReportsEveryProjectKind_InPriorityOrder()
    {
        using var temp = new TempDirectory();
        temp.WriteFile("App.sln");
        temp.WriteFile("pubspec.yaml");
        temp.WriteFile("CMakeLists.txt");

        var detected = CreateDetector().Detect(temp.Path);

        Assert.Equal(["cmake", "dart", "dotnet"], detected.Select(project => project.Type));
    }

    [Theory]
    [InlineData("""{ "test": { "runner": "Microsoft.Testing.Platform" } }""", true)]
    [InlineData("""{ "test": { "runner": "microsoft.testing.platform" } }""", true)]
    [InlineData("{\n  // the SDK's own\n  \"sdk\": { \"version\": \"10.0.100\", },\n  \"test\": { \"runner\": \"Microsoft.Testing.Platform\" },\n}", true)]
    [InlineData("""{ "test": { "runner": "VSTest" } }""", false)]
    [InlineData("""{ "test": { "runner": 1 } }""", false)]
    [InlineData("""{ "test": "Microsoft.Testing.Platform" }""", false)]
    [InlineData("""{ "sdk": { "version": "10.0.100" } }""", false)]
    [InlineData("""[ "Microsoft.Testing.Platform" ]""", false)]
    [InlineData("""{ "test": { "runner": """, false)]
    [InlineData(null, false)]
    public void Detect_ReadsDotnetsTestPlatform_FromTheRootsGlobalJson(string? globalJson, bool testingPlatform)
    {
        using var temp = new TempDirectory();
        temp.WriteFile("App.slnx");

        if (globalJson is not null)
        {
            temp.WriteFile("global.json", globalJson);
        }

        var detected = Assert.Single(CreateDetector().Detect(temp.Path));

        Assert.Equal(("dotnet", "App.slnx", "App.slnx", testingPlatform), (detected.Type, detected.Path, detected.Marker, detected.TestingPlatform));
    }

    /// <summary>
    /// A .NET project's build outputs are read from its files as written: each C#, F# or Visual Basic project its solution
    /// names - a .slnx's Project elements, a .sln's Project lines - or the project file itself, at its assembly, the
    /// project's AssemblyName else its file's name, in the artifacts layout's directory for it. What only an evaluation could name - a property in either - and what is no
    /// assembly-building project are left out, and a solution that does not read names none.
    /// </summary>
    [Fact]
    public void Detect_ReadsEachAssemblyADotnetBuildLeaves()
    {
        using var temp = new TempDirectory();
        temp.WriteFile("App.slnx", """
            <Solution>
              <Folder Name="/src/">
                <Project Path="src/Core/Core.csproj" />
                <Project Path="src\Cli\Cli.csproj" />
                <Project Path="src/Multi/Multi.fsproj" />
                <Project Path="src/Named/Named.csproj" />
                <Project Path="src/Native/Native.vcxproj" />
                <Project Path="src/Missing/Missing.csproj" />
              </Folder>
              <File Path="README.md" />
            </Solution>
            """);
        temp.WriteFile("Directory.Build.props", "<Project><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
        temp.WriteFile(Path.Combine("src", "Core", "Core.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        temp.WriteFile(Path.Combine("src", "Cli", "Cli.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><OutputType>Exe</OutputType><AssemblyName>tool</AssemblyName></PropertyGroup></Project>");
        temp.WriteFile(Path.Combine("src", "Multi", "Multi.fsproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFrameworks>net10.0; NetStandard2.0</TargetFrameworks></PropertyGroup></Project>");
        temp.WriteFile(Path.Combine("src", "Named", "Named.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><AssemblyName>$(Prefix).Named</AssemblyName></PropertyGroup></Project>");
        temp.WriteFile(Path.Combine("src", "Native", "Native.vcxproj"), "<Project />");

        Assert.Equal(
            [
                "bin/Core/{configDir}/Core.dll",
                "bin/Cli/{configDir}/tool.dll",

                // Its frameworks beside the TargetFramework the props set: a build of that one alone, measured so.
                "bin/Multi/{configDir}_net10.0/Multi.dll",
            ],
            Assert.Single(CreateDetector().Detect(temp.Path)).BuildOutputs);
    }

    /// <summary>
    /// A .sln names its projects on its Project lines, each path relative to it; a project file alone is its own build;
    /// the nearest Directory.Build.props is the one read; and wherever TargetFrameworks is set - one framework in it, or one
    /// TargetFramework names beside it - the SDK's pivot names the framework built.
    /// </summary>
    [Fact]
    public void Detect_ReadsTheAssembliesOfASlnAndOfAProjectFileAlone()
    {
        using var sln = new TempDirectory();
        sln.WriteFile("App.sln", "Microsoft Visual Studio Solution File, Format Version 12.00\r\n"
            + "Project(\"{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}\") = \"Lib\", \"src\\Lib\\Lib.csproj\", \"{11111111-1111-1111-1111-111111111111}\"\r\n"
            + "EndProject\r\n"
            + "Project(\"{2150E333-8FDC-42A3-9474-1A3956D46DE8}\") = \"src\", \"src\", \"{22222222-2222-2222-2222-222222222222}\"\r\n"
            + "EndProject\r\n");
        sln.WriteFile("Directory.Build.props", "<Project><PropertyGroup><TargetFrameworks>net8.0;net10.0</TargetFrameworks></PropertyGroup></Project>");
        sln.WriteFile(Path.Combine("src", "Directory.Build.props"), "<Project><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
        sln.WriteFile(Path.Combine("src", "Lib", "Lib.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");

        Assert.Equal(["bin/Lib/{configDir}/Lib.dll"], Assert.Single(CreateDetector().Detect(sln.Path)).BuildOutputs);

        using var alone = new TempDirectory();
        alone.WriteFile("Directory.Build.props", "<Project><PropertyGroup><TargetFrameworks>net8.0;net10.0</TargetFrameworks></PropertyGroup></Project>");
        alone.WriteFile("Tool.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");

        // TargetFrameworks set, beside the project's own TargetFramework: a build of that one, its pivot naming it.
        Assert.Equal(["bin/Tool/{configDir}_net10.0/Tool.dll"], Assert.Single(CreateDetector().Detect(alone.Path)).BuildOutputs);

        using var single = new TempDirectory();
        single.WriteFile("One.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFrameworks>net10.0;</TargetFrameworks></PropertyGroup></Project>");

        Assert.Equal(["bin/One/{configDir}_net10.0/One.dll"], Assert.Single(CreateDetector().Detect(single.Path)).BuildOutputs);

        using var several = new TempDirectory();
        several.WriteFile("Two.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFrameworks>net10.0; NetStandard2.0</TargetFrameworks></PropertyGroup></Project>");

        Assert.Equal(["bin/Two/{configDir}_net10.0/Two.dll", "bin/Two/{configDir}_netstandard2.0/Two.dll"], Assert.Single(CreateDetector().Detect(several.Path)).BuildOutputs);

        using var beside = new TempDirectory();
        beside.WriteFile("Directory.Build.props", "<Project><PropertyGroup><TargetFrameworks>net8.0;net10.0</TargetFrameworks></PropertyGroup></Project>");
        beside.WriteFile("One.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");

        Assert.Equal(["bin/One/{configDir}_net10.0/One.dll"], Assert.Single(CreateDetector().Detect(beside.Path)).BuildOutputs);

        using var unread = new TempDirectory();
        unread.WriteFile("App.slnx", "<Solution><Project Path=");

        Assert.Empty(Assert.Single(CreateDetector().Detect(unread.Path)).BuildOutputs);
    }

    /// <summary>
    /// A project whose output only an evaluation could place is left out of what init seeds - a property it reads set
    /// twice, under a condition of its own or its group's, or through another property; an output path, an artifacts pivot
    /// or name, or a runtime of its own; an import or a choice; a .NET Framework program, its .exe alone; or a file that does
    /// not read - and one beside it is still read: a guessed output is a build that never
    /// passes, where one left out is a witness fewer.
    /// </summary>
    [Theory]
    [InlineData("<PropertyGroup><TargetFramework>net10.0</TargetFramework><TargetFramework Condition=\"'$(OS)' == 'Windows_NT'\">net10.0-windows</TargetFramework></PropertyGroup>")]
    [InlineData("<PropertyGroup Condition=\"'$(Configuration)' == 'Release'\"><AssemblyName>Other</AssemblyName></PropertyGroup>")]
    [InlineData("<PropertyGroup><AssemblyName>$(Prefix).App</AssemblyName></PropertyGroup>")]
    [InlineData("<PropertyGroup><RuntimeIdentifier>win-x64</RuntimeIdentifier></PropertyGroup>")]
    [InlineData("<PropertyGroup><OutputPath>out</OutputPath></PropertyGroup>")]
    [InlineData("<PropertyGroup><ArtifactsPivots>mine</ArtifactsPivots></PropertyGroup>")]
    [InlineData("<PropertyGroup><UseArtifactsOutput>false</UseArtifactsOutput></PropertyGroup>")]
    [InlineData("<Import Project=\"shared.props\" />")]
    [InlineData("<Choose><When Condition=\"'$(OS)' == 'Windows_NT'\"><PropertyGroup><AssemblyName>Win</AssemblyName></PropertyGroup></When></Choose>")]
    [InlineData("<PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net48</TargetFramework></PropertyGroup>")]
    [InlineData("<PropertyGroup><Unclosed>")]
    public void Detect_LeavesOutAProjectWhoseOutputOnlyAnEvaluationCouldPlace(string properties)
    {
        using var temp = new TempDirectory();
        temp.WriteFile("App.slnx", "<Solution><Project Path=\"App/App.csproj\" /><Project Path=\"Lib/Lib.csproj\" /></Solution>");
        temp.WriteFile(Path.Combine("App", "App.csproj"), $"<Project Sdk=\"Microsoft.NET.Sdk\">{properties}</Project>");
        temp.WriteFile(Path.Combine("Lib", "Lib.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><UseArtifactsOutput>true</UseArtifactsOutput></PropertyGroup></Project>");

        Assert.Equal(["bin/Lib/{configDir}/Lib.dll"], Assert.Single(CreateDetector().Detect(temp.Path)).BuildOutputs);
    }
    private static ProjectDetector CreateDetector()
        => new(new PhysicalFileSystem(FilePermissionsFactory.Create()));
}
