using NSubstitute;
using DssHarness.Core.Hosts;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// A login shell's PATH is not the PATH a command sees. Measured: /opt/homebrew/bin is absent from the
/// PATH of a command run over ssh on macOS, and ~/.dotnet is absent from the PATH of a command run with
/// wsl.exe --exec, which is where the .NET install script puts the SDK. Each leg then fails saying the
/// SDK is not installed, when it is.
/// </summary>
public sealed class HostProgramResolverTests
{
    private const string Home = "/home/harness";

    private static readonly HostConnection SshHost = new()
    {
        Host = HostId.Ssh("build-box"),
        Address = "host.invalid",
        User = "harness",
        KeyFile = "/repo/.key",
        KnownHostsFile = "/repo/known_hosts",
    };

    /// <summary>
    /// What the end of a lookup on a host could not reach or end is said under the tool, naming the program and the host,
    /// once (<see cref="UnreachedSaying"/>).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhatTheEndOfALookupCouldNotReachOrEnd_IsSaidNamingTheProgramAndTheHost(bool stopped)
    {
        var harness = new HarnessFactory();
        var commands = new ScriptedHostCommands((_, command) => (command.Program, command.Arguments.FirstOrDefault()) switch
        {
            ("command", "-v") => HostResults.Ok("/usr/bin/dotnet\n"),
            _ => throw HostResults.Unexpected(command),
        });

        var (said, _) = await UnreachedSaid.ByAsync(
            harness,
            stopped,
            (stop, token) => new HostProgramResolver(new LocalProgramResolver(HostDoubles.Platform(), Substitute.For<IFilePermissions>()), new UnreachingHostCommands(commands, stop), harness.Output)
                .ResolveAsync(SshHost, ["dotnet"], ToolSearchDirectories.Posix, token));

        Assert.Equal([UnreachedSaid.Warned(ToolPackage.Command, "'command' on ssh build-box")], said);
    }

    [Fact]
    public async Task AProgramThePathNames_IsStartedByItsName()
    {
        var commands = new ScriptedHostCommands((_, command) => (command.Program, command.Arguments.FirstOrDefault()) switch
        {
            ("command", "-v") => HostResults.Ok("/usr/bin/dotnet\n"),
            _ => throw HostResults.Unexpected(command),
        });

        var connection = await Resolve(commands, SshHost, ["dotnet"]);

        Assert.Equal(ProgramFound.OnPath, connection.Located("dotnet")?.Found);
        Assert.Equal("dotnet", connection.Spell("dotnet"));
    }

    [Fact]
    public async Task AProgramOffThePath_IsFoundWhereAnInstallerPutIt_AndStartedByItsAbsolutePath()
    {
        var listed = new List<IReadOnlyList<string>>();

        var commands = new ScriptedHostCommands((_, command) => (command.Program, command.Arguments.FirstOrDefault()) switch
        {
            ("command", "-v") => HostResults.Failed(1, string.Empty),
            ("where", _) => HostResults.Failed(1, "not found"),
            ("pwd", _) => HostResults.Ok(Home + "\n"),
            ("ls", _) => Listed(command, listed),
            _ => throw HostResults.Unexpected(command),
        });

        var connection = await Resolve(commands, SshHost, ["dotnet"]);

        Assert.Equal(ProgramFound.OffPath, connection.Located("dotnet")?.Found);
        Assert.Equal($"{Home}/.dotnet/dotnet", connection.Spell("dotnet"));

        // Every candidate is listed by one command: a separate one for each would open a separate ssh
        // connection for each, and a host that is merely far away would take a minute to answer.
        var candidates = Assert.Single(listed);
        Assert.Contains($"{Home}/.dotnet/dotnet", candidates);
        Assert.Contains("/opt/homebrew/bin/dotnet", candidates);
    }

    /// <summary>
    /// The home a search asked the host for is kept with what it found, so a program found under it can be
    /// named from there as <c>~</c>; a search the PATH answered asked for none, a later one keeps the home an
    /// earlier one was told, and an answer that is no whole POSIX path is no home.
    /// </summary>
    [Fact]
    public async Task TheHomeASearchAskedTheHostFor_IsKeptWithWhatItFound()
    {
        var offPath = new ScriptedHostCommands((_, command) => (command.Program, command.Arguments.FirstOrDefault()) switch
        {
            ("command", "-v") or ("where", _) => HostResults.Failed(1, string.Empty),
            ("pwd", _) => HostResults.Ok(Home + "\n"),
            ("ls", _) => Listed(command, []),
            _ => throw HostResults.Unexpected(command),
        });
        var onPath = new ScriptedHostCommands((_, command) => (command.Program, command.Arguments.FirstOrDefault()) switch
        {
            ("command", "-v") => HostResults.Ok("/usr/bin/cmake\n"),
            _ => throw HostResults.Unexpected(command),
        });

        var table = new ScriptedHostCommands((_, command) => (command.Program, command.Arguments.FirstOrDefault()) switch
        {
            ("command", "-v") or ("where", _) => HostResults.Failed(1, string.Empty),
            ("pwd", _) => HostResults.Ok("\nPath\n----\nC:\\Users\\harness\n"),
            ("ls", _) => HostResults.Failed(2, "ls: No such file or directory"),
            _ => throw HostResults.Unexpected(command),
        });

        var found = await Resolve(offPath, SshHost, ["dotnet"]);

        Assert.Equal(Home, found.Home);
        Assert.Null((await Resolve(onPath, SshHost, ["cmake"])).Home);
        Assert.Equal(Home, (await Resolve(onPath, found, ["cmake"])).Home);

        // PowerShell answers pwd with a table, which is no home to name anything from.
        Assert.Null((await Resolve(table, SshHost, ["dotnet"])).Home);
    }

    [Fact]
    public async Task AProgramNothingHas_IsReportedAsNowhere_RatherThanAsUnknown()
    {
        var commands = new ScriptedHostCommands((_, command) => command.Program switch
        {
            "command" or "where" => HostResults.Failed(1, string.Empty),
            "pwd" => HostResults.Ok(Home + "\n"),
            "ls" => HostResults.Failed(2, "ls: No such file or directory"),
            _ => throw HostResults.Unexpected(command),
        });

        var connection = await Resolve(commands, SshHost, ["ninja"]);

        Assert.Equal(ProgramFound.Nowhere, connection.Located("ninja")?.Found);
    }

    /// <summary>
    /// ssh's own 255 means ssh itself failed - here the connection was closed - so the host never answered, which says nothing about
    /// what is installed: the search ends as a host lost, asked nothing more, and never as a program missing or not known.
    /// </summary>
    [Fact]
    public async Task AHostLostUnderTheSearch_EndsIt_SoNoRefusalClaimsTheToolIsMissing()
    {
        var commands = new ScriptedHostCommands((_, _) => HostResults.Failed(255, "Connection to host.invalid closed by remote host."));

        await AssertLostAsync(commands, ["dotnet"]);
        Assert.Single(commands.Calls);
    }

    [Fact]
    public async Task InAWslDistribution_TheLookupIsRunThroughAShell_BecauseExecStartsNoShell()
    {
        var asked = new List<string>();

        var commands = new ScriptedHostCommands((_, command) =>
        {
            asked.Add($"{command.Program} {string.Join(' ', command.Arguments)}");

            return command.Program == "sh" ? HostResults.Ok("/usr/bin/dotnet\n") : throw HostResults.Unexpected(command);
        });

        var connection = await Resolve(
            commands,
            new HostConnection { Host = HostId.Wsl("wsl-a"), Distribution = "Example-Linux" },
            ["dotnet"]);

        Assert.Equal(ProgramFound.OnPath, connection.Located("dotnet")?.Found);
        Assert.Equal(["sh -c command -v dotnet"], asked);
    }

    /// <summary>
    /// cmd has no portable way to test one path, so a host told to look in directories cannot, and a
    /// program its PATH does not name is not known either way: calling it missing would have
    /// install-missing-tools install a second copy of one a leg there can already start.
    /// </summary>
    [Fact]
    public async Task OnACmdShell_TheDirectoriesCannotBeLookedIn_SoAProgramOffThePathIsUnknown()
    {
        var asked = new List<string>();

        var commands = new ScriptedHostCommands((_, command) =>
        {
            asked.Add(command.Program);
            return HostResults.Failed(1, "INFO: Could not find files");
        });

        var connection = await Resolve(commands, SshHost with { Shell = RemoteShell.Cmd }, ["cmake"], [@"C:\tools"]);
        var located = connection.Located("cmake");

        Assert.Equal(ProgramFound.Unreadable, located?.Found);
        Assert.Equal(
            "'cmake' is not on the PATH there, and its shell, cmd, gives this no way to look in the directories searched for programs",
            located?.Reason);
        Assert.Equal(["where.exe"], asked);
    }

    /// <summary>
    /// PowerShell reads a bare where as its own Where-Object, which finds nothing and says nothing, so its PATH is asked
    /// with where.exe; and its ls prints a table, so the directories searched beyond it are not looked in either.
    /// </summary>
    [Fact]
    public async Task OnAPowerShellShell_ThePathIsAskedWithWhereExe_AndTheDirectoriesAreNotLookedIn()
    {
        var asked = new List<string>();
        var commands = new ScriptedHostCommands((_, command) =>
        {
            asked.Add(command.Program);

            return (command.Program, command.Arguments[0]) switch
            {
                ("where.exe", "ninja") => HostResults.Ok("C:\\tools\\ninja.exe\r\n"),
                ("where.exe", _) => HostResults.Failed(1, "INFO: Could not find files"),
                _ => throw HostResults.Unexpected(command),
            };
        });

        var connection = await Resolve(commands, SshHost with { Shell = RemoteShell.PowerShell }, ["ninja", "cmake"], [@"C:\tools"]);

        Assert.Equal(ProgramFound.OnPath, connection.Located("ninja")?.Found);
        Assert.Equal(ProgramFound.Unreadable, connection.Located("cmake")?.Found);
        Assert.Equal(
            "'cmake' is not on the PATH there, and its shell, PowerShell, gives this no way to look in the directories searched for programs",
            connection.Located("cmake")?.Reason);
        Assert.Equal(["where.exe", "where.exe"], asked);
    }

    /// <summary>
    /// A Python a Windows host names in its folder of aliases may be the entry Windows keeps where none is installed: it is one where it says its version, else the next file named elsewhere is, and with
    /// none whether one is there is not established. One named elsewhere first, and another program's alias, are asked nothing.
    /// </summary>
    [Theory]
    [InlineData("python", "alias", true, ProgramFound.OnPath, "alias", true)]
    [InlineData("python", "alias,other", true, ProgramFound.OnPath, "alias", true)]
    [InlineData("python", "alias,other", false, ProgramFound.OnPath, "other", true)]
    [InlineData("python", "alias", false, ProgramFound.Unreadable, null, true)]
    [InlineData("python", "other,alias", false, ProgramFound.OnPath, "other", false)]
    [InlineData("winget", "alias", false, ProgramFound.OnPath, "alias", false)]
    public async Task OnAWindowsShell_AnAliasOfPythons_IsOneWhereItSaysItsVersion(string program, string named, bool says, ProgramFound found, string? at, bool asks)
    {
        string At(string which) => (which == "alias" ? @"C:\Users\dev\AppData\Local\Microsoft\WindowsApps\" : @"C:\Python\") + program + ".exe";
        var asked = 0;
        var commands = new ScriptedHostCommands((_, command) =>
        {
            if (command.Program == "where.exe")
            {
                return HostResults.Ok(string.Concat(named.Split(',').Select(which => At(which) + "\r\n")));
            }

            Assert.Equal((program, "--version"), (command.Program, Assert.Single(command.Arguments)));
            asked++;
            return says ? HostResults.Ok("Python 3.14.0\r\n") : HostResults.Failed(9009, "Python was not found");
        });

        var located = (await Resolve(commands, SshHost with { Shell = RemoteShell.Cmd }, [program], [])).Located(program)!;

        Assert.Equal((found, at is null ? null : At(at), asks ? 1 : 0), (located.Found, located.Path, asked));
        Assert.Equal(
            found == ProgramFound.Unreadable ? $"'{At("alias")}' does not say its version, as the entry Windows keeps there in the place of a Python that is not installed does not" : null,
            located.Reason);
    }

    /// <summary>With nothing to look in beyond the PATH, the PATH was everywhere there was to look.</summary>
    [Fact]
    public async Task OnACmdShell_WithNoDirectoriesToLookIn_AProgramOffThePathIsNowhere()
    {
        var commands = new ScriptedHostCommands((_, _) => HostResults.Failed(1, "INFO: Could not find files"));

        var connection = await Resolve(commands, SshHost with { Shell = RemoteShell.Cmd }, ["dotnet"], []);

        Assert.Equal(ProgramFound.Nowhere, connection.Located("dotnet")?.Found);
    }

    /// <summary>
    /// A POSIX 'ls' given files prints the ones that exist, as given, and nothing else. Anything else -
    /// a table, as PowerShell's prints - is no listing, and reading it as "none of them exist" would call
    /// every program there missing.
    /// </summary>
    [Fact]
    public async Task AListingThatIsNotPosixs_LeavesTheProgramUnknown_NotMissing()
    {
        var commands = new ScriptedHostCommands((_, command) => command.Program switch
        {
            "command" or "where" => HostResults.Failed(1, string.Empty),
            "pwd" => HostResults.Ok(Home + "\n"),
            "ls" => HostResults.Ok("\n    Directory: /usr/local/bin\n\nMode   LastWriteTime   Length Name\n----   -------------   ------ ----\n-a---  1/1/2026 0:00  1024   dotnet\n"),
            _ => throw HostResults.Unexpected(command),
        });

        var located = (await Resolve(commands, SshHost, ["dotnet"])).Located("dotnet");

        Assert.Equal(ProgramFound.Unreadable, located?.Found);
        Assert.Contains("is not a listing this can read", located?.Reason, StringComparison.Ordinal);
    }

    /// <summary>
    /// With no home directory to expand them against, the directories under it were not looked in,
    /// and a program not found in the others is not known either way.
    /// </summary>
    [Fact]
    public async Task AHomeThatCouldNotBeRead_LeavesAProgramFoundNowhereElseUnknown()
    {
        var commands = new ScriptedHostCommands((_, command) => command.Program switch
        {
            "command" or "where" => HostResults.Failed(1, string.Empty),
            "pwd" => HostResults.Failed(1, "pwd: cannot read"),
            "ls" => HostResults.Failed(2, "ls: No such file or directory"),
            _ => throw HostResults.Unexpected(command),
        });

        var located = (await Resolve(commands, SshHost, ["dotnet"], ["~/.dotnet", "/usr/local/bin"])).Located("dotnet");

        Assert.Equal(ProgramFound.Unreadable, located?.Found);
        Assert.Equal(
            "'dotnet' is not on the PATH there, and '~/.dotnet' could not be looked in, because its home directory could not be read",
            located?.Reason);
    }

    /// <summary>
    /// A Windows directory given to a host whose shell is a POSIX one cannot be listed with its 'ls', and
    /// is said to be that rather than searched and found empty.
    /// </summary>
    [Fact]
    public async Task AWindowsDirectoryGivenToAPosixShell_IsSaidToBeUnlooked()
    {
        var commands = new ScriptedHostCommands((_, command) => command.Program switch
        {
            "command" or "where" => HostResults.Failed(1, string.Empty),
            "pwd" => HostResults.Ok(Home + "\n"),
            _ => throw HostResults.Unexpected(command),
        });

        var located = (await Resolve(commands, SshHost, ["cmake"], [@"C:\tools"])).Located("cmake");

        Assert.Equal(ProgramFound.Unreadable, located?.Found);
        Assert.Contains(@"'C:\tools' could not be looked in, because only a POSIX path can be listed there", located?.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AHomeDirectoryHoldingASpace_IsPassedOver_AndTheOtherDirectoriesAreStillSearched()
    {
        // A command line an ssh server hands to a shell carries only words every shell reads literally,
        // so a path with a space cannot travel in one. Sending it anyway would have the shell split it
        // and list two directories that do not exist.
        IReadOnlyList<string> candidates = [];

        var commands = new ScriptedHostCommands((_, command) => command.Program switch
        {
            "command" or "where" => HostResults.Failed(1, string.Empty),
            "pwd" => HostResults.Ok("/home/two words\n"),
            "ls" => Remember(command, out candidates),
            _ => throw HostResults.Unexpected(command),
        });

        var connection = await Resolve(commands, SshHost, ["dotnet"]);
        var located = connection.Located("dotnet");

        // Looked for everywhere else, and said to be unknown rather than missing: the directories
        // passed over are the ones it may well be in.
        Assert.Equal(ProgramFound.Unreadable, located?.Found);
        Assert.Contains(
            "'~/.dotnet', '~/.local/bin', '~/bin' could not be looked in, because a path holding a space cannot be named",
            located?.Reason,
            StringComparison.Ordinal);
        Assert.DoesNotContain(candidates, path => path.Contains(' ', StringComparison.Ordinal));
        Assert.Contains("/usr/local/bin/dotnet", candidates);
    }

    /// <summary>
    /// A POSIX 'ls' given a candidate that is a directory prints what is in it as well. The candidate
    /// it printed as given is found all the same: read as "some other shell's listing", every program
    /// beside such a directory would be unknown.
    /// </summary>
    [Fact]
    public async Task ACandidateTheListingPrinted_IsFound_WhateverElseItPrinted()
    {
        var commands = new ScriptedHostCommands((_, command) => command.Program switch
        {
            "command" or "where" => HostResults.Failed(1, string.Empty),
            "pwd" => HostResults.Ok(Home + "\n"),
            "ls" => HostResults.Ok("/usr/local/bin/cmake\n\n/opt/homebrew/bin/cmake:\nbin\nshare\n"),
            _ => throw HostResults.Unexpected(command),
        });

        var located = (await Resolve(commands, SshHost, ["cmake"])).Located("cmake");

        Assert.Equal(new ProgramLocation("cmake", ProgramFound.OffPath, "/usr/local/bin/cmake"), located);
    }

    /// <summary>
    /// wsl.exe --exec hands each argument to the program as it is, with no shell to split it, so a
    /// home directory holding a space is looked in there - never passed over as it must be over ssh.
    /// </summary>
    [Fact]
    public async Task InAWslDistribution_AHomeDirectoryHoldingASpace_IsLookedIn()
    {
        const string home = "/home/two words";

        var commands = new ScriptedHostCommands((_, command) => command.Program switch
        {
            "sh" => HostResults.Failed(1, string.Empty),
            "pwd" => HostResults.Ok(home + "\n"),
            "ls" => HostResults.Ok(string.Join('\n', command.Arguments.Where(path => path == home + "/.dotnet/dotnet")) + "\n"),
            _ => throw HostResults.Unexpected(command),
        });

        var located = (await Resolve(
            commands,
            new HostConnection { Host = HostId.Wsl("wsl-a"), Distribution = "Example-Linux" },
            ["dotnet"])).Located("dotnet");

        Assert.Equal(new ProgramLocation("dotnet", ProgramFound.OffPath, home + "/.dotnet/dotnet"), located);
    }

    /// <summary>
    /// A name no command line sent there can carry is never looked for, and says that: "the host did
    /// not answer" would send somebody to a host that was never asked. One that starts with '=' is such a name - zsh reads
    /// it as the path of the program named after it - and one that starts with '-' is not looked for either, on any host:
    /// every lookup there would read it as an option of its own.
    /// </summary>
    [Theory]
    [InlineData("my tool", false, "'my tool' is no word a command line sent there carries as it is written, so it could not be looked for")]
    [InlineData("=ls", false, "'=ls' is no word a command line sent there carries as it is written, so it could not be looked for")]
    [InlineData("-v", false, "'-v' starts with '-', which every lookup there would read as an option of its own, so it could not be looked for")]
    [InlineData("-v", true, "'-v' starts with '-', which every lookup there would read as an option of its own, so it could not be looked for")]
    public async Task AProgramNoCommandLineCanCarry_IsUnknown_SayingWhy(string program, bool wsl, string why)
    {
        var commands = new ScriptedHostCommands((_, command) => throw HostResults.Unexpected(command));
        var host = wsl ? new HostConnection { Host = HostId.Wsl("wsl-a"), Distribution = "Example-Linux" } : SshHost;

        var located = (await Resolve(commands, host, [program])).Located(program);

        Assert.Equal(ProgramFound.Unreadable, located?.Found);
        Assert.Equal(why, located?.WhyUnestablished());
        Assert.Empty(commands.Calls);
    }

    /// <summary>
    /// The one sentence for a program no copy of is started, whichever reader says it: the reader's own words only where
    /// the look established nothing is there; otherwise - the look could not be made, or the host was never asked - that
    /// whether it is there could not be established and why, in the reader's sentence where it gives one. Red where a look
    /// never made, or one that could not be, is said as a program missing.
    /// </summary>
    /// <param name="found">What the look established.</param>
    /// <param name="own">Whether the reader gives its own sentence of an unestablished look.</param>
    /// <param name="said">What is said.</param>
    [Theory]
    [InlineData(ProgramFound.Nowhere, false, "cmake is missing")]
    [InlineData(ProgramFound.Nowhere, true, "cmake is missing")]
    [InlineData(ProgramFound.Unreadable, false, "whether 'cmake' is there could not be established: its directory could not be read")]
    [InlineData(ProgramFound.Unreadable, true, "cmake could not be looked for: its directory could not be read")]
    public void AProgramNoCopyOfIsStarted_IsSaidMissingOnlyWhereTheLookFoundNone(ProgramFound found, bool own, string said)
    {
        var located = new ProgramLocation("cmake", found, Reason: found == ProgramFound.Nowhere ? null : "its directory could not be read");

        Assert.Equal(said, located.Unstarted("cmake is missing", own ? why => $"cmake could not be looked for: {why}" : null));
    }

    /// <summary>
    /// A listing the host never answered - ssh's own 255 - looked nowhere: the host was lost, and a program not on the
    /// PATH is not said missing.
    /// </summary>
    [Fact]
    public async Task AListingTheHostNeverAnswered_IsTheHostLost_NeverTheProgramMissing()
    {
        var commands = new ScriptedHostCommands((_, command) => command.Program switch
        {
            "command" or "where" => HostResults.Failed(1, string.Empty),
            "pwd" => HostResults.Ok(Home + "\n"),
            "ls" => HostResults.Failed(HostProbes.SshFailed, "Connection to host.invalid closed by remote host."),
            _ => throw HostResults.Unexpected(command),
        });

        await AssertLostAsync(commands, ["cmake"]);
    }

    /// <summary>
    /// A home directory the host never said, because it did not answer, is no reason of the
    /// search's own: that is the host lost, which asking again may change - never "its
    /// home directory could not be read".
    /// </summary>
    [Fact]
    public async Task AHomeTheHostNeverAnsweredFor_IsTheHostLost_NotAHomeThatCouldNotBeRead()
    {
        var commands = new ScriptedHostCommands((_, command) => command.Program switch
        {
            "command" or "where" => HostResults.Failed(1, string.Empty),
            "pwd" => HostResults.Failed(HostProbes.SshFailed, "Connection to host.invalid closed by remote host."),
            _ => throw HostResults.Unexpected(command),
        });

        await AssertLostAsync(commands, ["dotnet"], ["~/.dotnet", "/usr/local/bin"]);
    }

    /// <summary>
    /// wsl.exe that fails itself exits with a code no program in a distribution can: the host did not
    /// answer, and a program asked about there is not known either way - never "not installed".
    /// </summary>
    [Fact]
    public async Task AWslThatFailedItself_IsNoAnswer_AndCallsNothingMissing()
    {
        var commands = new ScriptedHostCommands((_, command) => command.Program == "sh"
            ? HostResults.Failed(-1, "Wsl/Service/E_UNEXPECTED")
            : throw HostResults.Unexpected(command));

        var located = (await Resolve(
            commands,
            new HostConnection { Host = HostId.Wsl("wsl-a"), Distribution = "Example-Linux" },
            ["cmake"],
            [])).Located("cmake");

        Assert.Equal(ProgramFound.Unreadable, located?.Found);
    }

    [Fact]
    public async Task AProgramAlreadyMeasured_IsNotMeasuredAgain()
    {
        var commands = new ScriptedHostCommands((_, command) => command.Program == "command"
            ? HostResults.Ok("/usr/bin/git\n")
            : throw HostResults.Unexpected(command));

        var already = SshHost with
        {
            Programs = new Dictionary<string, ProgramLocation>(StringComparer.Ordinal)
            {
                ["dotnet"] = new("dotnet", ProgramFound.OffPath, "/opt/dotnet/dotnet"),
            },
        };

        var connection = await Resolve(commands, already, ["dotnet", "git"]);

        Assert.Equal("/opt/dotnet/dotnet", connection.Spell("dotnet"));
        Assert.Equal(["git"], commands.Calls.Select(call => call.Command.Arguments[^1]));
    }

    [Fact]
    public async Task OnThisMachine_ThePathIsWhatAChildOfThisProcessWouldFind()
    {
        var permissions = Substitute.For<IFilePermissions>();
        permissions.IsExecutable(Arg.Any<string>())
            .Returns(call => Path.GetFileNameWithoutExtension(call.Arg<string>()) == "dotnet");

        var commands = new ScriptedHostCommands((_, command) => throw HostResults.Unexpected(command));
        var resolver = new HostProgramResolver(
            new LocalProgramResolver(HostDoubles.Platform(), permissions, () => Path.Combine(TestHost.TemporaryRoot, "dh-on-the-path")),
            commands);

        var connection = await resolver.ResolveAsync(
            new HostConnection { Host = HostId.Local },
            ["dotnet", "ninja"],
            [],
            TestContext.Current.CancellationToken);

        Assert.Equal(ProgramFound.OnPath, connection.Located("dotnet")?.Found);
        Assert.Equal(ProgramFound.Nowhere, connection.Located("ninja")?.Found);
        Assert.Empty(commands.Calls);
    }

    /// <summary>
    /// A survey's PATH entry that is no whole path - an empty one, the current directory on Linux and macOS, or a relative
    /// one - is never where this process stands: each leg starts what the survey finds in its own copy, so nothing is found
    /// there, its directory is added to no leg's PATH, and the directories found keep the order the PATH's whole entries
    /// and the searched ones give them; a program found in none of the others is not established, each such entry said
    /// once, as the PATH holds it - an empty one as '' on Linux and macOS, never as the '.' it means there; Windows' names
    /// nothing - and what to do said with them - never said missing, which would send somebody to install what a leg finds
    /// there. Red where such an entry is read from this process's directory - a program found there, or this directory
    /// ranked by it (LocalProgramResolver.Find, PathDirectories) - or such a program is said nowhere
    /// (LocalProgramResolver.Unsearched), or an empty entry named as '.' (ProcessRunner.PassedBy).
    /// </summary>
    [Fact]
    public void ASurveysPathEntryThatIsNoWholePath_IsNeverWhereThisProcessStands()
    {
        var here = Environment.CurrentDirectory;
        var bin = Path.Combine(TestHost.TemporaryRoot, "dh-survey-bin");
        string[] present = [Path.Combine(here, "bin", "ninja"), Path.Combine(here, "make"), Path.Combine(bin, "cmake")];
        var permissions = Substitute.For<IFilePermissions>();
        permissions.IsExecutable(Arg.Any<string>()).Returns(call => present.Contains(call.Arg<string>()));
        var resolver = new LocalProgramResolver(
            HostDoubles.Platform(),
            permissions,
            () => string.Join(Path.PathSeparator, string.Empty, ".", "bin", bin));

        var search = resolver.Resolve(["ninja", "cmake", "make"], [here]);
        var passed = OperatingSystem.IsWindows() ? "'.', 'bin'" : "'' (empty), '.', 'bin'";

        (string, ProgramFound, string?, string?)[] expected =
            [
                ("cmake", ProgramFound.OnPath, Path.Combine(bin, "cmake"), null),
                ("make", ProgramFound.OffPath, Path.Combine(here, "make"), null),
                ("ninja", ProgramFound.Unreadable, null, $"the PATH's entries {passed} are no whole path, which a command reads from the directory it starts in, "
                    + "not known here: make each a whole path or remove it from the PATH"),
            ];

        Assert.Equal(
            expected,
            search.Found.Values.Select(location => (location.Program, location.Found, location.Path, location.Reason)).OrderBy(found => found.Item1, StringComparer.Ordinal));
        Assert.Equal([bin, here], search.Directories.Appended);
        Assert.Empty(search.Directories.Raised);
    }

    /// <summary>Records the candidate paths a listing was asked about, and answers that it has none of them.</summary>
    private static ProcessResult Remember(HostCommand command, out IReadOnlyList<string> candidates)
    {
        candidates = command.Arguments;
        return HostResults.Failed(2, "ls: No such file or directory");
    }

    /// <summary>Answers a listing of candidate paths with the ones a host would have, sorted as ls sorts them.</summary>
    private static ProcessResult Listed(HostCommand command, List<IReadOnlyList<string>> listed)
    {
        listed.Add(command.Arguments);

        var present = command.Arguments
            .Where(path => path.StartsWith(Home + "/.dotnet/", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal);

        return HostResults.Ok(string.Join('\n', present) + "\n");
    }

    /// <summary>
    /// ssh's code with no word of ssh's that it lost the connection is the lookup's own end there, a signal's among them: the program is
    /// not known either way, and nobody is told the host was lost.
    /// </summary>
    [Fact]
    public async Task ALookupThatEndedByItself_WithSshsCode_LeavesTheProgramUnknown()
    {
        var connection = await Resolve(new ScriptedHostCommands((_, _) => HostResults.Failed(255, "Killed")), SshHost, ["dotnet"]);

        Assert.Equal(ProgramFound.Unreadable, connection.Located("dotnet")?.Found);
    }

    /// <summary>Asserts that a search over ssh ended as the host lost under it, with ssh's words.</summary>
    private static async Task AssertLostAsync(ScriptedHostCommands commands, string[] wanted, IReadOnlyList<string>? directories = null)
    {
        var raised = await Assert.ThrowsAsync<HarnessException>(() => Resolve(commands, SshHost, wanted, directories));

        Assert.Equal(
            new HostCallEnd.Lost($"the connection to {SshHost.Host} ended before it answered (exit 255): Connection to host.invalid closed by remote host", Unreached: false),
            HostOutages.UnreportedIn(raised)?.End);
    }

    private static Task<HostConnection> Resolve(
        ScriptedHostCommands commands,
        HostConnection connection,
        string[] wanted,
        IReadOnlyList<string>? directories = null)
        => new HostProgramResolver(
                new LocalProgramResolver(HostDoubles.Platform(), Substitute.For<IFilePermissions>()),
                commands)
            .ResolveAsync(
                connection,
                wanted,
                directories ?? ToolSearchDirectories.Posix,
                TestContext.Current.CancellationToken);
}
