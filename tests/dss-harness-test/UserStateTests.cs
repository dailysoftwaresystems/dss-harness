using DssHarness.Core.Agents.ClaudeCode;
using DssHarness.Core.Application;
using DssHarness.Core.Hosts;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>
/// Where this tool keeps its per-user state (<see cref="UserState"/>): in the directory its own variable names, on every
/// system, before the system's default - the isolation's own directory below it - an empty value read as unset, and any
/// other value that names no directory refused rather than read as the default; and the test process's own, never the
/// machine user's.
/// </summary>
public sealed class UserStateTests
{
    /// <summary>Every system, for what does not depend on the one the test runs on.</summary>
    private static readonly PlatformId[] Systems = [PlatformId.Windows, PlatformId.Linux, PlatformId.MacOs];

    /// <summary>
    /// The variable of the tool's own names the directory its per-user state is kept in, on every system and before the
    /// system's own places: the state is that directory, and the isolation's own directory is below it, whatever the
    /// user's cache variables name - so moving the tool's state moves the isolation's with it, and nothing of anyone
    /// else's.
    /// </summary>
    [Fact]
    public void TheToolsOwnVariable_NamesWhereItsStateIs_OnEverySystem_BeforeTheSystemsOwnPlaces()
    {
        using var temp = new TempDirectory();
        var state = temp.Combine("state");
        var home = temp.Combine("home");

        string? Environment(string name) => name switch
        {
            UserState.Variable => state,
            "LOCALAPPDATA" => temp.Combine("local"),
            "XDG_CACHE_HOME" => temp.Combine("cache"),
            _ => null,
        };

        var isolation = Path.Combine(state, UserState.IsolationDirectoryName);

        Assert.Equal(state, UserState.DirectoryOf(Environment));
        Assert.Equal([isolation, isolation, isolation], Systems.Select(system => UserState.IsolationDirectory(home, system, Environment)));
    }

    /// <summary>Windows' container writes nothing below AppData in the home, but in its Temp and Packages.</summary>
    [Fact]
    public void BelowAppData_IsWhereWindowsContainerWritesNothing()
    {
        using var temp = new TempDirectory();
        var home = temp.Combine("home");

        Assert.Equal(
            [true, true, false, false, false, false],
            new[]
            {
                Path.Combine(home, "AppData", "Local", "state"), Path.Combine(home, "appdata", "Roaming", "x"),
                Path.Combine(home, "AppData", "Local", "Temp", "x"), Path.Combine(home, "AppData", "Local", "Packages", "x"),
                Path.Combine(home, ".dssharness-isolation"), Path.Combine(home, "AppDataOther", "x"),
            }.Select(directory => UserState.IsBelowAppData(home, directory)));
    }

    /// <summary>
    /// Where the variable names nothing - not set, or set to nothing - the isolation's own directory is in the user's cache
    /// directory as each system places it: XDG_CACHE_HOME, else the home's cache directory, macOS's the Library's. An empty value counts as unset on every system,
    /// as the XDG variables' empty values do: a shell's export of a variable that holds nothing sets it so. On Windows it is in
    /// the home itself, whatever LOCALAPPDATA names: nothing inside Windows' container writes below AppData, so a restore kept
    /// there ended at NuGet's first lock.
    /// </summary>
    [Fact]
    public void WhereTheVariableNamesNothing_TheIsolationsDirectory_IsInTheUsersCacheDirectory()
    {
        using var temp = new TempDirectory();
        var home = temp.Combine("home");
        var local = temp.Combine("local");
        var cache = temp.Combine("cache");

        string? Named(string name) => name switch
        {
            UserState.Variable => string.Empty,
            "LOCALAPPDATA" => local,
            "XDG_CACHE_HOME" => cache,
            _ => null,
        };

        Assert.Equal(
            [
                Path.Combine(home, ".dssharness-isolation"),
                Path.Combine(home, ".cache", UserState.IsolationDirectoryName),
                Path.Combine(home, "Library", "Caches", UserState.IsolationDirectoryName),
                Path.Combine(home, ".dssharness-isolation"),
                Path.Combine(cache, UserState.IsolationDirectoryName),
                Path.Combine(cache, UserState.IsolationDirectoryName),
            ],
            Systems.Select(system => UserState.IsolationDirectory(home, system, _ => null))
                .Concat(Systems.Select(system => UserState.IsolationDirectory(home, system, Named))));
    }

    /// <summary>
    /// The account's isolation directory - where the lock of every mirror's place and the records of what each launch's
    /// work writes are kept, which every process of the account shares - is in the cache directory each system keeps by
    /// default below the account's home as the system keeps it, on every system, whatever home the process was given: no
    /// variable reaches it, so a process given its own state, cache or home finds the same one. Where the system keeps no
    /// home for the account, or names one no fully qualified path, there is none.
    /// </summary>
    [Fact]
    public void TheAccountsIsolationDirectory_IsBelowTheAccountsOwnHome_WhateverHomeTheProcessWasGiven()
    {
        using var temp = new TempDirectory();
        var account = temp.Combine("account");
        var given = temp.Combine("given");
        var none = Substitute.For<IHostPlatform>();
        var relative = Substitute.For<IHostPlatform>();
        none.AccountHome.Returns((string?)null);
        relative.AccountHome.Returns("account");

        Assert.Equal(
            [
                Path.Combine(account, "AppData", "Local", UserState.IsolationDirectoryName),
                Path.Combine(account, ".cache", UserState.IsolationDirectoryName),
                Path.Combine(account, "Library", "Caches", UserState.IsolationDirectoryName),
                null,
                null,
            ],
            Systems.Select(system => UserState.AccountIsolationDirectory(HostDoubles.Platform(system, home: given, account: account)))
                .Concat([UserState.AccountIsolationDirectory(none), UserState.AccountIsolationDirectory(relative)]));
    }

    /// <summary>
    /// A variable naming no fully qualified path names no directory, and is refused, naming what it holds - never read as
    /// the system's default, the very place it was set to leave - by the state's directory and the isolation's alike, as
    /// the variable's own refusal, which the settings file tells apart from a process given no home.
    /// </summary>
    [Theory]
    [InlineData("state")]
    [InlineData("~/state")]
    public void AVariableNamingNoFullyQualifiedPath_IsRefused_NeverReadAsTheDefault(string given)
    {
        using var temp = new TempDirectory();

        string? Environment(string name) => name == UserState.Variable ? given : null;

        var state = Assert.Throws<VariableNamesNoDirectoryException>(() => UserState.DirectoryOf(Environment));
        var isolation = Systems.Select(system => Assert.Throws<VariableNamesNoDirectoryException>(() => UserState.IsolationDirectory(temp.Path, system, Environment)).Message);
        var said = $"{UserState.Variable} names '{given}', which is no fully qualified path";

        Assert.Equal(said, state.Message);
        Assert.Equal([said, said, said], isolation);
    }

    /// <summary>
    /// The test process keeps this tool's per-user state in its own, below the suite's temporary root, never in the
    /// machine user's: the state's directory, and the isolation's own directory as the registrations name it from this
    /// process's environment and the machine's own home - so no test reads or writes the settings file or the caches the
    /// machine's user keeps; and the account's isolation directory, as the suite's machines give the account's home -
    /// so no test keeps a place's lock or a launch's record in the machine user's, which no variable moves.
    /// </summary>
    [Fact]
    public void TheTestProcess_KeepsTheToolsStateInItsOwn_NeverTheMachineUsers()
    {
        var platform = new HostPlatform();
        var isolation = UserState.IsolationDirectory(platform.HomeDirectory, platform.Current, System.Environment.GetEnvironmentVariable);

        Assert.Equal(
            (TestHost.UserStateDirectory, Path.Combine(TestHost.UserStateDirectory, UserState.IsolationDirectoryName)),
            (UserState.Directory, isolation));
        TestHost.IsKeptInTheProcesssOwnState(UserState.Directory);
        TestHost.IsKeptInTheProcesssOwnState(isolation);
        TestHost.IsKeptInTheProcesssOwnState(UserState.AccountIsolationDirectory(Elevation.User)!);
        TestHost.IsKeptInTheProcesssOwnState(UserState.AccountIsolationDirectory(new SaidPlatform(platform.Current))!);
        TestHost.IsKeptInTheProcesssOwnState(UserState.AccountIsolationDirectory(HostDoubles.Platform(platform.Current))!);
    }

    /// <summary>
    /// Nothing a test runs finds the machine's Claude Code, which is paid for: npm, asked by this process or a child of it, names
    /// a global place of this process's own, the services a command resolves refuse what stands there by the words that name the
    /// test's fault - asked to find one, and asked to install one, which they never do - and a CLI given no directory starts in
    /// no repository, so its keys are no developer's.
    /// </summary>
    [Fact]
    public async Task NothingATestRuns_FindsTheMachinesClaudeCode_NorTheCheckoutsKeys()
    {
        var token = TestContext.Current.CancellationToken;
        var manifest = Assert.Single(Directory.EnumerateFiles(TestHost.NpmGlobal, "*", SearchOption.AllDirectories));

        TestHost.IsKeptInTheProcesssOwnState(TestHost.NpmGlobal);
        Assert.Equal(TestHost.NpmGlobal, System.Environment.GetEnvironmentVariable(TestHost.NpmPrefixVariable));
        Assert.False(CliRunner.Request(["--version"]).Environment!.ContainsKey(TestHost.NpmPrefixVariable));
        Assert.Equal(TestHost.TemporaryRoot, CliRunner.Request(["--version"]).WorkingDirectory);
        Assert.NotEqual(0, (await new HarnessFactory().GitClient.RunAsync(TestHost.TemporaryRoot, ["rev-parse", "--show-toplevel"], cancellationToken: token)).ExitCode);

        await using var provider = TestRegistrations.Of(new SessionOptions { Command = "test" }, OperationId.New()).BuildServiceProvider();
        var service = provider.GetRequiredService<ClaudeCodeUpdateService>();
        var asker = ClaudeCodeAsker.Run();

        foreach (var answer in new[] { await service.FoundAsync(null, [], null, asker, token), await service.ReadyAsync(null, [], null, asker, token) })
        {
            Assert.False(answer.Ready);
            Assert.True(
                answer.Message.Contains(TestHost.NoClaude, StringComparison.Ordinal) || answer.Message.Contains("no npm is on the PATH", StringComparison.Ordinal),
                answer.Message);
        }

        Assert.Equal([manifest], Directory.EnumerateFiles(TestHost.NpmGlobal, "*", SearchOption.AllDirectories));
    }

    /// <summary>
    /// Every CLI a test starts keeps npm's cache - where npm writes a log of each of its runs - in the test process's own
    /// state, never in the machine user's, by its own environment and not this process's; and a test that names a cache of
    /// its own to a CLI has that one.
    /// </summary>
    [Fact]
    public void EveryCliATestStarts_KeepsNpmsCacheInTheProcesssOwnState_NeverTheMachineUsers()
    {
        var given = CliRunner.Request(["--version"]).Environment!;

        Assert.Equal(CliRunner.NpmCache, given.GetValueOrDefault(CliRunner.NpmCacheVariable));
        TestHost.IsKeptInTheProcesssOwnState(CliRunner.NpmCache);
        Assert.NotEqual(CliRunner.NpmCache, System.Environment.GetEnvironmentVariable(CliRunner.NpmCacheVariable));

        var own = Path.Combine(TestHost.UserStateDirectory, "own-npm-cache");

        Assert.Equal(own, CliRunner.Request(["--version"], environment: new Dictionary<string, string?> { [CliRunner.NpmCacheVariable] = own }).Environment!.GetValueOrDefault(CliRunner.NpmCacheVariable));
    }

    /// <summary>
    /// What a host is asked to print of this user's state there is what stands in the directory this tool keeps it in, and
    /// nothing where the file is not there; and its words are ones a line sent over ssh to a Linux or a macOS host carries,
    /// and to a Windows one.
    /// </summary>
    [Fact]
    public async Task WhatAHostPrintsOfTheUsersState_IsTheFileThere_AndItsWordsTravelOverSsh()
    {
        using var temp = new TempDirectory();
        var windows = OperatingSystem.IsWindows();

        temp.WriteFile(Path.Combine("a b", "hold.json"), "{\"until\":\"now\"}");

        async Task<string> PrintedAsync(string name)
        {
            var (program, arguments, input) = UserState.Printing(name, windows);
            var printed = await new HarnessFactory().ProcessRunner.RunAsync(
                new ProcessRequest
                {
                    FileName = program,
                    Arguments = arguments,
                    StandardInput = input,
                    Environment = new Dictionary<string, string?> { [UserState.Variable] = temp.Combine("a b") },
                },
                TestContext.Current.CancellationToken);

            Assert.True(printed.Succeeded, printed.StandardError);
            return printed.StandardOutput.Trim();
        }

        Assert.Equal("{\"until\":\"now\"}", await PrintedAsync("hold.json"));
        Assert.Empty(await PrintedAsync("none.json"));

        foreach (var (shell, onWindows) in new[] { (RemoteShell.Standard, false), (RemoteShell.Cmd, true), (RemoteShell.PowerShell, true) })
        {
            var (program, arguments, _) = UserState.Printing("hold.json", onWindows);

            Assert.StartsWith(program, RemoteCommandLine.Join([program, .. arguments], shell), StringComparison.Ordinal);
        }
    }
}
