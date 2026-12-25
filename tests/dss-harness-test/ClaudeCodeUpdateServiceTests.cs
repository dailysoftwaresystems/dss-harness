using System.Text.Json;
using DssHarness.Core.Agents.ClaudeCode;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Secrets;
using Xunit;

namespace DssHarness.Tests;

public sealed class ClaudeCodeUpdateServiceTests
{
    /// <summary>
    /// What a stop of a program the update asks - npm's prefix through its node, npm's root, Claude Code's version - could
    /// not reach or end is said under the command asking, naming the program, once each (<see cref="UnreachedSaying"/>):
    /// the update is what hands npm's client and the installation its sayer.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhatAStopOfAProgramTheUpdateAsksCouldNotReachOrEnd_IsSaidUnderTheCommandAsking(bool stopped)
    {
        using var kit = new Kit(package: "2.1.340", program: "2.1.340");
        var harness = new HarnessFactory();
        var asker = ClaudeCodeAsker.Run();

        var (said, _) = await UnreachedSaid.ByAsync(
            harness,
            stopped,
            (stop, token) => kit.Service(output: harness.Output, runner: UnreachingRunner.For(stop, request => kit.Runner.RunAsync(request, token).GetAwaiter().GetResult()))
                .ReadyAsync(kit.Layout, [], client: null, asker, token));

        Assert.Equal(
            [
                UnreachedSaid.Warned(asker.Command, $"'{kit.Node}' saying npm's prefix"),
                .. stopped ? Array.Empty<string>() : [UnreachedSaid.Warned(asker.Command, "'npm root -g'"), UnreachedSaid.Warned(asker.Command, $"'{kit.Program} --version'")],
            ],
            said);
    }

    /// <summary>
    /// What a stop of Claude Code asked its version could not reach or end is handed to the caller that owns the
    /// operation, naming the program, once (<see cref="UnreachedSaying"/>): the installation has no output of its own.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhatAStopOfClaudeCodeAskedItsVersionCouldNotReachOrEnd_IsHandedToItsCaller(bool stopped)
    {
        var (said, _) = await UnreachedSaid.HandedAsync(
            stopped,
            (stop, token, say) => new ClaudeCodeInstall(new HarnessFactory().FileSystem, UnreachingRunner.For(stop, _ => HostResults.Ok("2.1.340 (Claude Code)\n")))
                .VersionAsync("claude", say, cancellationToken: token));

        Assert.Equal([UnreachedSaid.Handed("'claude --version'")], said);
    }

    /// <summary>
    /// A ready installation is said by the version its program answered - read from the line Claude Code really prints,
    /// <c>2.1.340 (Claude Code)</c>, and never compared as that text - and nothing is changed.
    /// </summary>
    [Fact]
    public async Task AReadyInstallation_IsSaidInOneLine_AndNothingIsChanged()
    {
        using var kit = new Kit(package: "2.1.340", program: "2.1.340");

        var answer = await kit.Service().ReadyAsync(kit.Layout, [], client: null, ClaudeCodeAsker.Run(), Token);

        Assert.True(answer.Ready);
        Assert.Equal($"claude 2.1.340, installed with npm: '{kit.Program}'", answer.Message);
        Assert.Empty(answer.Details);
        Assert.Equal(
            [$"{kit.Node} {kit.PrefixScript}", $"{kit.Node} {kit.RootScript} root -g", $"{kit.Program} --version"],
            kit.Runner.Ran);
        Assert.Equal(0, kit.Table.Reads);
    }

    /// <summary>
    /// A ready installation is left alone whatever else holds: a session of it running, installing and updating turned
    /// off either way, another update holding npm's place. Each of those stands only in the way of a change, and a run
    /// refused for one while Claude Code is open elsewhere would refuse every run.
    /// </summary>
    [Theory]
    [InlineData("session")]
    [InlineData("update-false")]
    [InlineData("DISABLE_UPDATES")]
    [InlineData("lock")]
    public async Task AReadyInstallation_IsReady_WhateverStandsInTheWayOfAChange(string standing)
    {
        using var kit = new Kit(package: "2.1.340", program: "2.1.340", disableUpdates: standing == "DISABLE_UPDATES");
        kit.Table = new ScriptedTable([[new(4242, 1, "claude", null, kit.Program, kit.Program)]]);
        using var held = standing == "lock" ? new ProgramUpdate(kit.Runner, kit.Platform).TryHold(kit.Root) : null;

        var answer = await kit.Service().ReadyAsync(
            kit.Layout,
            [],
            client: standing == "update-false" ? new AgentClientConfig { Update = false } : null,
            ClaudeCodeAsker.Run(),
            Token);

        Assert.True(answer.Ready);
        Assert.Equal($"claude 2.1.340, installed with npm: '{kit.Program}'", answer.Message);
        Assert.Equal(0, kit.Table.Reads);
    }

    [Fact]
    public async Task NoNpm_IsRefusedWithWhatWasLookedFor()
    {
        using var kit = new Kit(npm: false);

        var answer = await kit.Service().ReadyAsync(kit.Layout, [], client: null, ClaudeCodeAsker.Run(" (steps: plan, plan-audit)"), Token);

        Assert.False(answer.Ready);
        Assert.Equal(HarnessExit.ToolMissing, answer.ExitCode);
        Assert.Equal(
            "this run needs a Claude model through the client 'claude-code' (steps: plan, plan-audit), and no npm is on the PATH. "
            + "Looked for: npm.exe and npm.cmd, and the node.exe and npm-cli.js npm.cmd starts. This tool installs Claude Code "
            + "and brings it up to date with npm. Install Node.js 22 or later, which brings npm, and start the run again",
            answer.Message);

        // A side-task is told in its own words what needs the client and what to start again.
        var sideTask = await kit.Service().ReadyAsync(kit.Layout, [], client: null, ClaudeCodeAsker.SideTask("t1"), Token);

        Assert.Equal(
            "this side-task needs a Claude model through the client 'claude-code' (side-task 't1'), and no npm is on the PATH. "
            + "Looked for: npm.exe and npm.cmd, and the node.exe and npm-cli.js npm.cmd starts. This tool installs Claude Code "
            + "and brings it up to date with npm. Install Node.js 22 or later, which brings npm, and start the side-task again",
            sideTask.Message);
    }

    /// <summary>
    /// On Linux and macOS the refusal of a run with no npm says what was looked for there - npm, and nothing of the
    /// Windows batch file and what it starts.
    /// </summary>
    [Theory]
    [InlineData(PlatformId.Linux)]
    [InlineData(PlatformId.MacOs)]
    public async Task NoNpm_OnLinuxAndMacOs_SaysItLookedForNpm(PlatformId system)
    {
        using var kit = new Kit(npm: false, platform: system);

        var answer = await kit.Service().ReadyAsync(kit.Layout, [], client: null, ClaudeCodeAsker.Run(), Token);

        Assert.Equal(HarnessExit.ToolMissing, answer.ExitCode);
        Assert.Equal(
            "this run needs a Claude model through the client 'claude-code', and no npm is on the PATH. Looked for: npm. "
            + "This tool installs Claude Code and brings it up to date with npm. Install Node.js 22 or later, which brings npm, "
            + "and start the run again",
            answer.Message);
    }

    /// <summary>
    /// Where the PATH gives npm.cmd and node is nowhere, the refusal says that - npm.cmd is on the PATH, and nothing can
    /// start what it starts - never that no npm is on the PATH.
    /// </summary>
    [Fact]
    public async Task AnNpmCmdWithNoNodeAnywhere_IsRefusedSayingSo()
    {
        using var kit = new Kit(package: null);
        File.Delete(kit.Node);

        var answer = await kit.Service().ReadyAsync(kit.Layout, [], client: null, ClaudeCodeAsker.Run(), Token);

        Assert.Equal(HarnessExit.ToolMissing, answer.ExitCode);
        Assert.Equal(
            $"this run needs a Claude model through the client 'claude-code', and '{kit.NpmCmd}' is on the PATH, but no node.exe "
            + "is beside it or on the PATH to start what it starts. Looked for: npm.exe and npm.cmd, and the node.exe and "
            + "npm-cli.js npm.cmd starts. This tool installs Claude Code and brings it up to date with npm. Install Node.js 22 "
            + "or later, which brings npm, and start the run again",
            answer.Message);
        Assert.Empty(kit.Runner.Ran);
    }

    /// <summary>
    /// npm with no Claude Code installs it, says so in one line, and reads no process table: an installation where there
    /// was none meets no session of it, and a claude of any other installation is not one.
    /// </summary>
    [Fact]
    public async Task NpmWithNoClaudeCode_InstallsIt_AndSaysSoInOneLine()
    {
        using var kit = new Kit(package: null);
        kit.Table = new ScriptedTable([[new(4242, 1, "claude", null, "claude", @"C:\Users\someone\.local\bin\claude.exe")]]);
        kit.Runner.OnInstall = () => kit.WritePackage(ClaudeCodeUpdateService.Needed, ClaudeCodeUpdateService.Needed);

        var answer = await kit.Service().ReadyAsync(kit.Layout, [], client: null, ClaudeCodeAsker.Run(), Token);

        Assert.True(answer.Ready);
        Assert.Equal($"npm has no Claude Code installed: installed {ClaudeCodeUpdateService.Needed} with '{ClaudeCodeUpdateService.InstallCommand()}'", answer.Message);
        Assert.Contains($"{kit.Node} {kit.RootScript} install -g @anthropic-ai/claude-code@{ClaudeCodeUpdateService.Needed}", kit.Runner.Ran);
        Assert.Equal(0, kit.Table.Reads);
    }

    /// <summary>The client's entry saying nothing of update is installing and updating on: the one default, the service's own.</summary>
    [Fact]
    public async Task AClientEntryThatSaysNothingOfUpdate_InstallsAndUpdates()
    {
        using var kit = new Kit(package: null);
        kit.Runner.OnInstall = () => kit.WritePackage(ClaudeCodeUpdateService.Needed, ClaudeCodeUpdateService.Needed);

        var answer = await kit.Service().ReadyAsync(kit.Layout, [], client: new AgentClientConfig(), ClaudeCodeAsker.Run(), Token);

        Assert.True(answer.Ready);
        Assert.Equal($"npm has no Claude Code installed: installed {ClaudeCodeUpdateService.Needed} with '{ClaudeCodeUpdateService.InstallCommand()}'", answer.Message);
    }

    /// <summary>What the client's update key comes to: on where no entry or no key says, and as the key says otherwise.</summary>
    [Fact]
    public void TheUpdateKey_IsOnWhereNothingIsSaid()
    {
        Assert.True(ClaudeCodeUpdateService.UpdatesOn(null));
        Assert.True(ClaudeCodeUpdateService.UpdatesOn(new AgentClientConfig()));
        Assert.True(ClaudeCodeUpdateService.UpdatesOn(new AgentClientConfig { Update = true }));
        Assert.False(ClaudeCodeUpdateService.UpdatesOn(new AgentClientConfig { Update = false }));
    }

    [Fact]
    public async Task AClaudeCodeOlderThanNeeded_IsBroughtUpToDate_AndSaysSoInOneLine()
    {
        using var kit = new Kit(package: "2.1.201", program: "2.1.201");
        kit.Runner.OnInstall = () => kit.WritePackage(ClaudeCodeUpdateService.Needed, ClaudeCodeUpdateService.Needed);

        var answer = await kit.Service().ReadyAsync(kit.Layout, [], client: null, ClaudeCodeAsker.Run(), Token);

        Assert.True(answer.Ready);
        Assert.Equal($"claude 2.1.201 is older than this tool needs ({ClaudeCodeUpdateService.Needed}): updated with '{ClaudeCodeUpdateService.InstallCommand()}'; it now says {ClaudeCodeUpdateService.Needed}", answer.Message);
    }

    /// <summary>
    /// What only reads finds Claude Code and never changes it: a ready installation is ready as a run's step finds it,
    /// one older than this tool needs, none at all and no npm are each refused (14) with the command to run by hand -
    /// and npm is never asked to install.
    /// </summary>
    [Fact]
    public async Task WhatOnlyReads_FindsClaudeCode_AndNeverChangesIt()
    {
        using (var ready = new Kit(package: "2.1.340", program: "2.1.340"))
        {
            var answer = await ready.Service().FoundAsync(ready.Layout, [], client: null, ClaudeCodeAsker.Run(" (the run's reporter)"), Token);

            Assert.True(answer.Ready);
            Assert.Equal($"claude 2.1.340, installed with npm: '{ready.Program}'", answer.Message);
        }

        foreach (var (package, held) in new (string?, string)[] { ("2.1.201", "npm holds claude 2.1.201"), (null, "npm holds no Claude Code") })
        {
            using var kit = new Kit(package: package, program: package);
            kit.Runner.OnInstall = () => throw new InvalidOperationException("npm was asked to install");

            var answer = await kit.Service().FoundAsync(kit.Layout, [], client: null, ClaudeCodeAsker.Run(" (the run's reporter)"), Token);

            Assert.Equal((false, HarnessExit.ToolMissing), (answer.Ready, answer.ExitCode));
            Assert.Equal(
                $"this needs a Claude model through the client 'claude-code' (the run's reporter), {held}, and this tool needs {ClaudeCodeUpdateService.Needed}; "
                + $"this only finds Claude Code - installing it and bringing it up to date are a run's step's or a side-task's to do. Run it by hand: {ClaudeCodeUpdateService.InstallCommand()}",
                answer.Message);
            Assert.DoesNotContain(kit.Runner.Ran, ran => ran.Contains(" install -g ", StringComparison.Ordinal));
        }

        using var none = new Kit(npm: false, platform: PlatformId.Linux);
        var refused = await none.Service().FoundAsync(none.Layout, [], client: null, ClaudeCodeAsker.Run(" (the run's advisor)"), Token);

        Assert.Equal(HarnessExit.ToolMissing, refused.ExitCode);
        Assert.Equal(
            "this needs a Claude model through the client 'claude-code' (the run's advisor), and no npm is on the PATH. Looked for: npm; "
            + "this only finds Claude Code - installing it and bringing it up to date are a run's step's or a side-task's to do. Install Node.js 22 or later, "
            + $"which brings npm, and then run it by hand: {ClaudeCodeUpdateService.InstallCommand()}",
            refused.Message);
    }

    /// <summary>
    /// Neither the change nor any question around it - npm's prefix, its root before and since, the program's version - is
    /// given a time of its own: each runs to its end, told while it lasts, and the caller's stop ends a question.
    /// </summary>
    [Fact]
    public async Task NoQuestionNorTheChange_IsGivenATimeOfItsOwn()
    {
        using var kit = new Kit(package: "2.1.201", program: "2.1.201");
        kit.Runner.OnInstall = () => kit.WritePackage(ClaudeCodeUpdateService.Needed, ClaudeCodeUpdateService.Needed);

        await kit.Service().ReadyAsync(kit.Layout, [], client: null, ClaudeCodeAsker.Run(), Token);

        Assert.Equal(5, kit.Runner.Requests.Count);
        Assert.All(kit.Runner.Requests, request => Assert.Null(request.Timeout));
    }

    /// <summary>
    /// An npm install through a slow proxy that takes twenty minutes is waited for to its end - no question and no change
    /// of it bounded by a time of its own - each five minutes of it told as a line of the asker's command, and the Claude
    /// Code it leaves is ready.
    /// </summary>
    [Fact]
    public async Task ATwentyMinuteNpmInstall_IsWaitedAndTold()
    {
        using var kit = new Kit(package: "2.1.201", program: "2.1.201");
        var clock = new TimerClock();
        var harness = new HarnessFactory();
        kit.Runner.InstallRun = async (request, cancellationToken) =>
        {
            // Twenty minutes and a little more, so no line is told in the minute it ends.
            var lasts = TimeSpan.FromMinutes(22);

            if (request.Timeout is { } bound && bound < lasts)
            {
                await Task.Delay(bound, clock, cancellationToken);
                return new ProcessResult(-1, "running postinstall\n", string.Empty, bound, TimedOut: true);
            }

            await Task.Delay(lasts, clock, cancellationToken);
            kit.WritePackage(ClaudeCodeUpdateService.Needed, ClaudeCodeUpdateService.Needed);

            return new ProcessResult(0, "added 1 package in 22m\n", string.Empty, lasts, TimedOut: false);
        };

        var making = kit.Service(clock, output: harness.Output).ReadyAsync(kit.Layout, [], client: null, ClaudeCodeAsker.SideTask("slow"), Token);

        // The install's own twenty-two minutes wait on the clock beside each pause of the wait that tells them, so the
        // clock is moved only once both stand: five minutes at a time, each move waited for the pause to be armed
        // again - the wait having told its line - before the next. A drive by steps alone would race the telling, for
        // the install's own timer keeps the clock moving while the wait has not yet said where it stands.
        await clock.WaitingAsync(2).WaitAsync(ClockDrive.Within, Token);

        for (var minutes = 5; minutes <= 20; minutes += 5)
        {
            clock.Advance(TimeSpan.FromMinutes(5));
            await clock.WaitingAsync(2).WaitAsync(ClockDrive.Within, Token);
        }

        // Two minutes more, telling nothing, so the install ends off a telling's mark.
        clock.Advance(TimeSpan.FromMinutes(2));

        var answer = await making.WaitAsync(ClockDrive.Within, Token);
        var told = harness.StandardOutput.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        var install = kit.Runner.Requests.Single(request => request.Arguments.Contains("install", StringComparer.Ordinal));

        Assert.True(answer.Ready, answer.Message);
        Assert.Equal(
            [.. new[] { 5, 10, 15, 20 }.Select(minutes => $"run-side-task: has waited {minutes}m00s for {ProgramUpdate.ChangeSubject(install.FileName)}")],
            told);
    }

    /// <summary>
    /// Every claude this tool starts - a package's program and a program a person named alike - is started with Claude
    /// Code's own background update off, so only this tool moves an installation.
    /// </summary>
    [Fact]
    public async Task EveryClaudeStarted_HasItsOwnUpdaterTurnedOff()
    {
        using var kit = new Kit(package: "2.1.201", program: "2.1.201");
        kit.Runner.OnInstall = () => kit.WritePackage(ClaudeCodeUpdateService.Needed, ClaudeCodeUpdateService.Needed);
        await kit.Service().ReadyAsync(kit.Layout, [], client: null, ClaudeCodeAsker.Run(), Token);
        var named = kit.Temp.WriteFile("mine.exe", "a program");
        kit.Temp.WriteFile(".harness-config/workflows/.env/named.env", $"CLAUDE_EXECUTABLE={named}\n");
        kit.Runner.Versions[$"{named} --version"] = Says("2.1.340");
        await kit.Service().ReadyAsync(kit.Layout, [Named()], client: null, ClaudeCodeAsker.Run(), Token);

        var started = kit.Runner.Requests.Where(request => request.Arguments is ["--version"]).ToList();

        Assert.Equal([kit.Program, named], started.Select(request => request.FileName));
        Assert.All(started, request => Assert.Equal("1", request.Environment["DISABLE_AUTOUPDATER"]));
    }

    [Fact]
    public async Task OnceTheChangeHasBegun_NothingStopsIt()
    {
        using var kit = new Kit(package: "2.1.201", program: "2.1.201");
        kit.Runner.OnInstall = () => kit.WritePackage(ClaudeCodeUpdateService.Needed, ClaudeCodeUpdateService.Needed);

        await kit.Service().ReadyAsync(kit.Layout, [], client: null, ClaudeCodeAsker.Run(), Token);

        // The readings before the change take the token; the change, its reading back and the program's own version
        // take none.
        Assert.Equal([true, true, false, false, false], kit.Runner.Stoppable);
    }

    /// <summary>A session whose program is the installation's own refuses the change, named by its id.</summary>
    [Fact]
    public async Task ASessionOfTheInstallation_RefusesTheChange_NamedByItsId()
    {
        using var kit = new Kit(package: "2.1.201", program: "2.1.201");
        kit.Table = new ScriptedTable([[new(4242, 1, "claude", null, "claude --resume", kit.Program), new(9000, 1, "dotnet", null, null)]]);

        var answer = await kit.Service().ReadyAsync(kit.Layout, [], client: null, ClaudeCodeAsker.Run(), Token);

        Assert.False(answer.Ready);
        Assert.Equal(HarnessExit.Refused, answer.ExitCode);
        Assert.Equal("a session of Claude Code is running on this machine (pid 4242); start the run again when they have ended.", answer.Message);
        Assert.DoesNotContain(kit.Runner.Ran, line => line.Contains(" install ", StringComparison.Ordinal));
    }

    /// <summary>
    /// An older installation started by node - Claude Code before its native program - is a session of it too: node
    /// running the package's script refuses the change, though no process is called claude.
    /// </summary>
    [Fact]
    public async Task NodeRunningTheInstallationsScript_RefusesTheChange()
    {
        using var kit = new Kit(package: "2.1.201", program: "2.1.201");
        var script = Path.Combine(kit.Root, "@anthropic-ai", "claude-code", "cli.js");
        kit.Table = new ScriptedTable([[new(5150, 1, "node", null, $"\"{kit.Node}\" \"{script}\" --continue", kit.Node)]]);

        var answer = await kit.Service().ReadyAsync(kit.Layout, [], client: null, ClaudeCodeAsker.Run(), Token);

        Assert.Equal(HarnessExit.Refused, answer.ExitCode);
        Assert.Equal("a session of Claude Code is running on this machine (pid 5150); start the run again when they have ended.", answer.Message);
    }

    /// <summary>
    /// A path on a session's command line is followed through its links: npm's launcher on Linux and macOS is a link into
    /// the package, and node started through it names the link, never the package.
    /// </summary>
    [Fact]
    public async Task ASessionStartedThroughALinkIntoThePackage_RefusesTheChange()
    {
        using var kit = new Kit(package: "2.1.201", program: "2.1.201");
        var link = Path.Combine(kit.Temp.Path, "launchers");
        TestLinks.OrSkip(() => TestLinks.DirectoryLink(link, Path.Combine(kit.Root, "@anthropic-ai", "claude-code")));
        kit.Table = new ScriptedTable([[new(6060, 1, "node", null, $"node {Path.Combine(link, "cli.js")}", null)]]);

        var answer = await kit.Service().ReadyAsync(kit.Layout, [], client: null, ClaudeCodeAsker.Run(), Token);

        Assert.Equal(HarnessExit.Refused, answer.ExitCode);
        Assert.Equal("a session of Claude Code is running on this machine (pid 6060); start the run again when they have ended.", answer.Message);
    }

    /// <summary>
    /// A claude of another installation - a native launcher, Homebrew's, WinGet's - is no session of npm's: npm's change
    /// never touches it, and the update goes ahead beside it.
    /// </summary>
    [Fact]
    public async Task AClaudeOfAnotherInstallation_DoesNotStopTheUpdate()
    {
        using var kit = new Kit(package: "2.1.201", program: "2.1.201");
        var native = kit.Temp.WriteFile(".local/bin/claude.exe", "a program");
        kit.Table = new ScriptedTable([[new(4242, 1, "claude", null, $"\"{native}\"", native)]]);
        kit.Runner.OnInstall = () => kit.WritePackage(ClaudeCodeUpdateService.Needed, ClaudeCodeUpdateService.Needed);

        var answer = await kit.Service().ReadyAsync(kit.Layout, [], client: null, ClaudeCodeAsker.Run(), Token);

        Assert.True(answer.Ready);
        Assert.Equal(1, kit.Table.Reads);
    }

    /// <summary>
    /// A claude whose program the table could not read - another user's, or a table read by names alone - cannot be told
    /// apart from a session of the installation, and is counted as one, said as that: a change beside a session takes
    /// its program from under it.
    /// </summary>
    [Fact]
    public async Task AClaudeWhoseProgramCouldNotBeRead_RefusesTheChange_SaidAsThat()
    {
        using var kit = new Kit(package: "2.1.201", program: "2.1.201");
        kit.Table = new ScriptedTable([[new(7070, 1, "claude", null, null), new(7071, 1, "node", null, null)]]);

        var answer = await kit.Service().ReadyAsync(kit.Layout, [], client: null, ClaudeCodeAsker.Run(), Token);

        Assert.Equal(HarnessExit.Refused, answer.ExitCode);
        Assert.Equal(
            "a session of Claude Code is running on this machine (pid 7070 (claude, whose program could not be read)); start the run again when they have ended.",
            answer.Message);
        Assert.DoesNotContain(kit.Runner.Ran, line => line.Contains(" install ", StringComparison.Ordinal));
    }

    /// <summary>
    /// A session of an older installation that node runs names itself claude: Claude Code sets its process title, and on
    /// Linux and macOS node writes it over the process's name and its command line, so the table reads a process called
    /// claude whose line is that bare word and whose program is node. A claude that node runs is npm's, and counts -
    /// read by its program's path alone it was taken for another installation's, and npm installed over it.
    /// </summary>
    [Theory]
    [InlineData("/usr/bin/node")]
    [InlineData("/usr/bin/nodejs")]
    [InlineData("/opt/homebrew/Cellar/node/22.9.0/bin/node")]
    public async Task AClaudeThatNodeRuns_AsLinuxAndMacOsShowIt_RefusesTheChange(string node)
    {
        using var kit = new Kit(package: "2.1.201", program: "2.1.201");
        kit.Table = new ScriptedTable([[new(5151, 1, "claude", null, "claude", node)]]);

        var answer = await kit.Service().ReadyAsync(kit.Layout, [], client: null, ClaudeCodeAsker.Run(), Token);

        Assert.Equal(HarnessExit.Refused, answer.ExitCode);
        Assert.Equal(
            $"a session of Claude Code is running on this machine (pid 5151 (claude, run by node '{node}')); start the run again when they have ended.",
            answer.Message);
        Assert.DoesNotContain(kit.Runner.Ran, line => line.Contains(" install ", StringComparison.Ordinal));
    }

    /// <summary>
    /// A process table read by names alone - Windows' list or ps having failed - says nothing of what any process runs, so a session
    /// node runs, which no name tells, cannot be looked for: the change is refused (13) with why the table was read so,
    /// never run beside a session nobody could see. Nobody looked and nothing was found are different facts.
    /// </summary>
    [Fact]
    public async Task ATableReadByNamesAlone_RefusesTheChange_SayingWhy()
    {
        const string Why = "the process table could not be read: Windows did not give its list of processes";
        using var kit = new Kit(package: "2.1.201", program: "2.1.201");
        kit.Table = new ScriptedTable([[new(5150, null, "node", null, null)]], degraded: Why);

        var answer = await kit.Service().ReadyAsync(kit.Layout, [], client: null, ClaudeCodeAsker.Run(), Token);

        Assert.Equal(HarnessExit.Refused, answer.ExitCode);
        Assert.Equal(
            $"what each process on this machine runs could not be read - {Why} - so whether a session of Claude Code is running "
                + "could not be told, and a change beside one takes its program from under it. Nothing was changed; with every "
                + $"session of Claude Code ended, run it by hand: {ClaudeCodeUpdateService.InstallCommand()}",
            answer.Message);
        Assert.Empty(answer.Details);
        Assert.DoesNotContain(kit.Runner.Ran, line => line.Contains(" install ", StringComparison.Ordinal));
    }

    /// <summary>
    /// Links are followed only for a process that could be a session - one called claude or node, by its name or its
    /// program's - and only where its paths, read as text, do not already say: every path once per reading, the package's
    /// first. A browser's paths, a node already shown to run elsewhere by its text, and the same path named twice cost the
    /// file system nothing more - each was once a walk of the disk, a stale network mount among them able to hold the
    /// update for good.
    /// </summary>
    [Fact]
    public async Task OnlyAProcessThatCouldBeASession_HasItsLinksFollowed_EachPathOnce()
    {
        using var kit = new Kit(package: "2.1.201", program: "2.1.201");
        var browser = Path.Combine(kit.Temp.Path, "apps", "browser.exe");
        var profile = Path.Combine(kit.Temp.Path, "profile");
        var server = Path.Combine(kit.Temp.Path, "work", "server.js");
        kit.Table = new ScriptedTable(
            [
                [
                    new(100, 1, "browser", null, $"\"{browser}\" --user-data-dir {profile}", browser),
                    new(200, 1, "node", null, $"\"{kit.Node}\" \"{server}\" {server}", kit.Node),
                ],
            ]);
        kit.Runner.OnInstall = () => kit.WritePackage(ClaudeCodeUpdateService.Needed, ClaudeCodeUpdateService.Needed);

        var answer = await kit.Service().ReadyAsync(kit.Layout, [], client: null, ClaudeCodeAsker.Run(), Token);

        Assert.True(answer.Ready);
        Assert.Equal([ClaudeCodeInstall.PackageDirectory(kit.Root), kit.Node, server], kit.Files.Followed);
    }

    /// <summary>
    /// Where npm names its packages through a link, as nvm-windows does, a program of the package is counted by where the
    /// link leads, whatever it is called - the table names a program with each link followed - and its own path is never
    /// followed: the package's directory alone is, once. One beside the package is not counted.
    /// </summary>
    [Fact]
    public async Task AProgramOfAPackageNpmNamesThroughALink_IsCounted_WhateverItIsCalled()
    {
        using var temp = new TempDirectory();
        var package = ClaudeCodeInstall.PackageDirectory(temp.Combine("nodejs"));
        var held = ClaudeCodeInstall.PackageDirectory(temp.Combine("v22"));
        SampledProcess ofIt = new(8080, 1, "rg", null, "rg --files", Path.Combine(held, "vendor", "rg.exe"));
        SampledProcess ofNone = new(9090, 1, "rg", null, "rg --files", temp.Combine("v22", "other", "rg.exe"));
        var files = new FollowingFiles(new PhysicalFileSystem(new FixedPermissions())) { Leads = { [package] = held } };

        var sessions = await new ClaudeCodeInstall(files, new ScriptedRunner())
            .SessionsAsync([ofIt, ofNone], temp.Combine("nodejs"), StringComparison.OrdinalIgnoreCase, OperatingSystem.IsWindows(), cancellationToken: Token);

        Assert.Equal((true, false), (sessions.Counts(ofIt), sessions.Counts(ofNone)));
        Assert.Equal([package], files.Followed);
    }

    /// <summary>
    /// A process that could be a session, whose text does not say, cannot be told apart from one where a path of it leads
    /// past a place the walk could not see past - and no more can any where the package's own directory does: each is
    /// counted, naming that place, never taken for one that runs elsewhere. One whose paths are all told is not.
    /// </summary>
    [Fact]
    public async Task AProcessWhosePathIsUntold_CountsAsASession_NamingThePlace()
    {
        using var temp = new TempDirectory();
        var root = temp.Combine("npm");
        var node = temp.WriteFile(Path.Combine("bin", "node.exe"), "a program");
        var locked = temp.Combine("locked");
        var cli = Path.Combine(locked, "cli.js");
        var server = temp.Combine("work", "server.js");
        SampledProcess untoldNode = new(8080, 1, "node", null, $"\"{node}\" \"{cli}\"", node);
        SampledProcess toldNode = new(9090, 1, "node", null, $"\"{node}\" \"{server}\"", node);
        var processes = new[] { untoldNode, toldNode };

        var pathUntold = new UntoldPast(new PhysicalFileSystem(new FixedPermissions()), locked);
        var sessions = await new ClaudeCodeInstall(pathUntold, new ScriptedRunner())
            .SessionsAsync(processes, root, StringComparison.OrdinalIgnoreCase, OperatingSystem.IsWindows(), cancellationToken: Token);

        Assert.Same(untoldNode, Assert.Single(processes, sessions.Counts));
        Assert.Equal($"pid 8080 (node, which cannot be told apart from a session: {pathUntold.Message(cli).TrimEnd('.')})", sessions.Said(untoldNode));

        var packageUntold = new UntoldPast(new PhysicalFileSystem(new FixedPermissions()), root);
        var all = await new ClaudeCodeInstall(packageUntold, new ScriptedRunner())
            .SessionsAsync(processes, root, StringComparison.OrdinalIgnoreCase, OperatingSystem.IsWindows(), cancellationToken: Token);
        var said = $"which cannot be told apart from a session: {packageUntold.Message(ClaudeCodeInstall.PackageDirectory(root)).TrimEnd('.')}";

        Assert.Equal(
            [$"pid 8080 (node, {said})", $"pid 9090 (node, {said})"],
            processes.Where(all.Counts).Select(all.Said));
    }

    /// <summary>
    /// A word on another program's command line that is no path this platform reads - one holding a NUL - is no path into
    /// the package, read as text or followed: it never stops the update, and never ends it with a crash.
    /// </summary>
    [Fact]
    public async Task AWordThatIsNoPath_OnAnotherProgramsLine_NeverStopsTheUpdate()
    {
        using var kit = new Kit(package: "2.1.201", program: "2.1.201");
        var broken = Path.Combine(kit.Temp.Path, "a\0b.js");
        kit.Table = new ScriptedTable([[new(7272, 1, "node", null, $"\"{kit.Node}\" {broken}", kit.Node)]]);
        kit.Runner.OnInstall = () => kit.WritePackage(ClaudeCodeUpdateService.Needed, ClaudeCodeUpdateService.Needed);

        var answer = await kit.Service().ReadyAsync(kit.Layout, [], client: null, ClaudeCodeAsker.Run(), Token);

        Assert.True(answer.Ready);
        Assert.Contains($"{kit.Node} {kit.RootScript} install -g @anthropic-ai/claude-code@{ClaudeCodeUpdateService.Needed}", kit.Runner.Ran);
    }

    /// <summary>
    /// A path slow to follow - a network mount under a node's script that answers late - is waited for, never cut at a
    /// time of the tool's own: the wait told every five minutes as a line of the asker's command, and once the path is
    /// followed the process is read as what it is - a node of no installation of Claude Code's - and the update goes on.
    /// Red where the following is cut at ten seconds (FollowBudget) and the process counted as a session.
    /// </summary>
    [Fact]
    public async Task APathSlowToFollow_IsWaitedForAndTold()
    {
        using var kit = new Kit(package: "2.1.201", program: "2.1.201");
        var clock = new TimerClock();
        var harness = new HarnessFactory();
        var stale = Path.Combine(kit.Temp.Path, "mnt", "share", "server.js");
        var told = $"{DssHarness.Core.Orchestration.Flow.FlowService.RunCommand}: has waited 5m00s for {ClaudeCodeInstall.FollowingSubject}";
        kit.Table = new ScriptedTable([[new(6161, 1, "node", null, $"\"{kit.Node}\" \"{stale}\"", kit.Node)]]);
        kit.Files.Stalls = stale;
        kit.Runner.OnInstall = () => kit.WritePackage(ClaudeCodeUpdateService.Needed, ClaudeCodeUpdateService.Needed);

        try
        {
            var asked = kit.Service(clock, output: harness.Output).ReadyAsync(kit.Layout, [], client: null, ClaudeCodeAsker.Run(), Token);

            // The clock is moved only once the following stands stalled and the wait on it is armed; the path is let go
            // only once the wait has been told.
            Assert.True(kit.Files.Reached.Wait(TestBound.Hang, Token), "The stalling path was never followed.");
            await clock.WaitingAsync().WaitAsync(TestBound.Hang, Token);
            clock.Advance(DssHarness.Core.Waiting.Waits.SaidEvery);
            Assert.True(SpinWait.SpinUntil(() => harness.StandardOutput.ToString().Contains(told, StringComparison.Ordinal), TimeSpan.FromSeconds(30)), "The wait was never told.");
            kit.Files.Released.Set();
            var answer = await asked.WaitAsync(TestBound.Hang, Token);

            Assert.True(answer.Ready, answer.Message);
            Assert.Contains(kit.Runner.Ran, line => line.Contains(" install ", StringComparison.Ordinal));
        }
        finally
        {
            kit.Files.Released.Set();
        }
    }

    [Fact]
    public async Task ASecondUpdateOfNpmPlace_RefusedAtOnce()
    {
        using var kit = new Kit(package: "2.1.201", program: "2.1.201");
        using var held = new ProgramUpdate(kit.Runner, kit.Platform).TryHold(kit.Root);

        var answer = await kit.Service().ReadyAsync(kit.Layout, [], client: null, ClaudeCodeAsker.Run(), Token);

        Assert.False(answer.Ready);
        Assert.Equal(HarnessExit.Refused, answer.ExitCode);
        Assert.Equal($"another update is changing npm's '{kit.Root}' on this machine; run again once it has ended.", answer.Message);
    }

    [Fact]
    public async Task TheUpdateKeyOff_RefusesWithTheCommandToRunByHand()
    {
        using var kit = new Kit(package: "2.1.201", program: "2.1.201");

        var answer = await kit.Service().ReadyAsync(kit.Layout, [], client: new AgentClientConfig { Update = false }, ClaudeCodeAsker.Run(), Token);

        Assert.False(answer.Ready);
        Assert.Equal(HarnessExit.ToolMissing, answer.ExitCode);
        Assert.Equal(
            $"installing and updating Claude Code are turned off (the client's update key is false); npm holds claude 2.1.201, "
            + $"and this tool needs {ClaudeCodeUpdateService.Needed}. Run it by hand: {ClaudeCodeUpdateService.InstallCommand()}",
            answer.Message);
    }

    [Fact]
    public async Task DISABLE_UPDATES_RefusesWithTheCommandToRunByHand()
    {
        using var kit = new Kit(package: null, disableUpdates: true);

        var answer = await kit.Service().ReadyAsync(kit.Layout, [], client: null, ClaudeCodeAsker.Run(), Token);

        Assert.False(answer.Ready);
        Assert.Equal(HarnessExit.ToolMissing, answer.ExitCode);
        Assert.Equal(
            $"installing and updating Claude Code are turned off ({ClaudeCodeUpdateService.UpdatesVariable} is set in this tool's own environment); "
            + $"npm holds no Claude Code, and this tool needs {ClaudeCodeUpdateService.Needed}. Run it by hand: {ClaudeCodeUpdateService.InstallCommand()}",
            answer.Message);
    }

    [Fact]
    public async Task APackageWithNoBinClaude_IsRefusedAsNoneThisToolCanStart()
    {
        using var kit = new Kit(package: null);
        kit.WritePackage("2.1.340", "2.1.340", bin: false);

        var answer = await kit.Service().ReadyAsync(kit.Layout, [], client: null, ClaudeCodeAsker.Run(), Token);

        Assert.False(answer.Ready);
        Assert.Equal(HarnessExit.ToolMissing, answer.ExitCode);
        Assert.Equal(
            $"'{kit.Manifest}' names no program under bin.claude: this is not a Claude Code this tool can start. "
            + $"Install it again: {ClaudeCodeUpdateService.InstallCommand()}",
            answer.Message);
    }

    /// <summary>A package.json that does not read is refused with what stopped the reading, never as one that names no program.</summary>
    [Fact]
    public async Task APackageJsonThatDoesNotRead_IsRefusedWithWhatStoppedIt()
    {
        using var kit = new Kit(package: null);
        const string broken = "{ \"version\": \"2.1.340\", ";
        kit.Temp.WriteFile(Path.GetRelativePath(kit.Temp.Path, kit.Manifest).Replace('\\', '/'), broken);
        var stopped = Assert.ThrowsAny<JsonException>(() => JsonDocument.Parse(broken)).Message.TrimEnd('.');

        var answer = await kit.Service().ReadyAsync(kit.Layout, [], client: null, ClaudeCodeAsker.Run(), Token);

        Assert.Equal(HarnessExit.ToolMissing, answer.ExitCode);
        Assert.Equal(
            $"'{kit.Manifest}' could not be read ({stopped}): this is not a Claude Code this tool can start. "
            + $"Install it again: {ClaudeCodeUpdateService.InstallCommand()}",
            answer.Message);
    }

    /// <summary>
    /// A package.json that reads but says no version, or holds no object at all, is refused by its sentence - never taken
    /// for no installation and installed over, and never a crash.
    /// </summary>
    [Theory]
    [InlineData("{ \"bin\": { \"claude\": \"bin/claude.exe\" } }", "names no version")]
    [InlineData("{ \"version\": \"latest\", \"bin\": { \"claude\": \"bin/claude.exe\" } }", "names version 'latest', which is no version this tool reads")]
    [InlineData("[]", "could not be read (it holds a JSON array, not an object)")]
    public async Task APackageJsonThatSaysNoVersion_IsRefusedBySentence(string manifest, string why)
    {
        using var kit = new Kit(package: null);
        kit.Temp.WriteFile(Path.GetRelativePath(kit.Temp.Path, kit.Manifest).Replace('\\', '/'), manifest);

        var answer = await kit.Service().ReadyAsync(kit.Layout, [], client: null, ClaudeCodeAsker.Run(), Token);

        Assert.Equal(HarnessExit.ToolMissing, answer.ExitCode);
        Assert.Equal(
            $"'{kit.Manifest}' {why}: this is not a Claude Code this tool can start. Install it again: {ClaudeCodeUpdateService.InstallCommand()}",
            answer.Message);
        Assert.DoesNotContain(kit.Runner.Ran, line => line.Contains(" install ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AProgramThatWouldNotAnswerItsVersion_IsRefused()
    {
        using var kit = new Kit(package: "2.1.340", program: "2.1.340");
        kit.Runner.Versions.Clear();

        var answer = await kit.Service().ReadyAsync(kit.Layout, [], client: null, ClaudeCodeAsker.Run(), Token);

        Assert.False(answer.Ready);
        Assert.Equal(HarnessExit.ToolMissing, answer.ExitCode);
        Assert.Equal(
            $"'{kit.Program}' would not answer its own --version, so this tool cannot start it: it printed nothing. "
            + $"Install it again: {ClaudeCodeUpdateService.InstallCommand()}; an installation whose step after the install did not run "
            + "(npm install --ignore-scripts) is the usual cause.",
            answer.Message);
    }

    /// <summary>A program whose --version failed is refused with its exit code and its own words.</summary>
    [Fact]
    public async Task AProgramWhoseVersionFailed_IsRefusedWithItsExitAndItsWords()
    {
        using var kit = new Kit(package: "2.1.340", program: "2.1.340");
        kit.Runner.Versions[$"{kit.Program} --version"] = new ProcessResult(3, string.Empty, "error: the platform's binary is missing\n", TimeSpan.Zero, TimedOut: false);

        var answer = await kit.Service().ReadyAsync(kit.Layout, [], client: null, ClaudeCodeAsker.Run(), Token);

        Assert.Equal(
            $"'{kit.Program}' would not answer its own --version, so this tool cannot start it: asking it failed (exit 3): "
            + "error: the platform's binary is missing. "
            + $"Install it again: {ClaudeCodeUpdateService.InstallCommand()}; an installation whose step after the install did not run "
            + "(npm install --ignore-scripts) is the usual cause.",
            answer.Message);
    }

    [Fact]
    public async Task NpmRanAndClaudeIsStillOlder_IsRefusedNamingTheCauses()
    {
        using var kit = new Kit(package: "2.1.201", program: "2.1.201");

        var answer = await kit.Service().ReadyAsync(kit.Layout, [], client: null, ClaudeCodeAsker.Run(), Token);

        Assert.False(answer.Ready);
        Assert.Equal(HarnessExit.ToolMissing, answer.ExitCode);
        Assert.Equal(
            $"npm ran, and Claude Code is still missing or older than this tool needs: npm holds claude 2.1.201, and this tool needs {ClaudeCodeUpdateService.Needed}. "
            + $"The command that ran: '{ClaudeCodeUpdateService.InstallCommand()}'. "
            + "A Node.js older than 22, which the package asks for, and an installation whose step after the install did not run (npm install --ignore-scripts) are the causes.",
            answer.Message);
        Assert.Equal(["added 1 package in 4s"], answer.Details);
    }

    /// <summary>An install that left a package naming no program is refused by the package's sentence, never a crash.</summary>
    [Fact]
    public async Task AnInstallThatLeftNoBinClaude_IsRefusedAsNoneThisToolCanStart()
    {
        using var kit = new Kit(package: null);
        kit.Runner.OnInstall = () => kit.WritePackage(ClaudeCodeUpdateService.Needed, ClaudeCodeUpdateService.Needed, bin: false);

        var answer = await kit.Service().ReadyAsync(kit.Layout, [], client: null, ClaudeCodeAsker.Run(), Token);

        Assert.Equal(HarnessExit.ToolMissing, answer.ExitCode);
        Assert.Equal(
            $"'{kit.Manifest}' names no program under bin.claude: this is not a Claude Code this tool can start. "
            + $"Install it again: {ClaudeCodeUpdateService.InstallCommand()}",
            answer.Message);
        Assert.Equal(["added 1 package in 4s"], answer.Details);
    }

    /// <summary>
    /// An install whose program then does not answer is refused as that - never as one still missing or older, which
    /// its package is not.
    /// </summary>
    [Fact]
    public async Task AnInstallWhoseProgramDoesNotAnswer_IsRefusedAsThat()
    {
        using var kit = new Kit(package: "2.1.201", program: "2.1.201");
        kit.Runner.OnInstall = () => kit.WritePackage(ClaudeCodeUpdateService.Needed, answered: null);

        var answer = await kit.Service().ReadyAsync(kit.Layout, [], client: null, ClaudeCodeAsker.Run(), Token);

        Assert.Equal(HarnessExit.ToolMissing, answer.ExitCode);
        Assert.Equal(
            $"npm ran, and the Claude Code it holds does not answer: its package says {ClaudeCodeUpdateService.Needed}, and its program '{kit.Program}' "
            + $"would not answer its --version (it printed nothing). The command that ran: '{ClaudeCodeUpdateService.InstallCommand()}'. "
            + "A Node.js older than 22, which the package asks for, and an installation whose step after the install did not run (npm install --ignore-scripts) are the causes.",
            answer.Message);
    }

    /// <summary>An install whose program still says an older version is refused naming both, though its package says the new one.</summary>
    [Fact]
    public async Task AnInstallWhoseProgramIsStillOlder_IsRefusedNamingBoth()
    {
        using var kit = new Kit(package: "2.1.201", program: "2.1.201");
        kit.Runner.OnInstall = () => kit.WritePackage(ClaudeCodeUpdateService.Needed, "2.1.201");

        var answer = await kit.Service().ReadyAsync(kit.Layout, [], client: null, ClaudeCodeAsker.Run(), Token);

        Assert.Equal(HarnessExit.ToolMissing, answer.ExitCode);
        Assert.Equal(
            $"npm ran, and Claude Code is still older than this tool needs: its package says {ClaudeCodeUpdateService.Needed}, its program '{kit.Program}' "
            + $"says 2.1.201, and this tool needs {ClaudeCodeUpdateService.Needed}. The command that ran: '{ClaudeCodeUpdateService.InstallCommand()}'. "
            + "A Node.js older than 22, which the package asks for, and an installation whose step after the install did not run (npm install --ignore-scripts) are the causes.",
            answer.Message);
    }

    [Fact]
    public async Task AProgramWhoseVersionDisagreesWithItsPackage_IsRefused()
    {
        using var kit = new Kit(package: "2.1.340", program: "2.1.344");

        var answer = await kit.Service().ReadyAsync(kit.Layout, [], client: null, ClaudeCodeAsker.Run(), Token);

        Assert.False(answer.Ready);
        Assert.Equal(HarnessExit.ToolMissing, answer.ExitCode);
        Assert.Equal(
            $"'{kit.Program}' says it is claude 2.1.344 and its package says 2.1.340, and the two do not agree. "
            + $"Install it again: {ClaudeCodeUpdateService.InstallCommand()}; an installation whose step after the install did not run "
            + "(npm install --ignore-scripts) is the usual cause.",
            answer.Message);
    }

    [Fact]
    public async Task NpmThatWouldNotSayItsRoot_IsRefused()
    {
        using var kit = new Kit(package: "2.1.340", program: "2.1.340");
        kit.Runner.Root = null;

        var answer = await kit.Service().ReadyAsync(kit.Layout, [], client: null, ClaudeCodeAsker.Run(), Token);

        Assert.False(answer.Ready);
        Assert.Equal(HarnessExit.ToolMissing, answer.ExitCode);
        Assert.Equal(
            $"npm was found but would not say where its global packages are ('npm root -g' printed nothing), so Claude Code could not be looked for. "
            + $"{ClaudeCodeUpdateService.InstallCommand()} by hand installs the one this tool needs ({ClaudeCodeUpdateService.Needed}).",
            answer.Message);
    }

    /// <summary>npm failing to say its root is refused with npm's exit code and its own words.</summary>
    [Fact]
    public async Task NpmFailingToSayItsRoot_IsRefusedWithItsExitAndItsWords()
    {
        using var kit = new Kit(package: "2.1.340", program: "2.1.340");
        kit.Runner.RootAnswers.Enqueue(new ProcessResult(1, string.Empty, "npm ERR! Cannot find module 'semver'\n", TimeSpan.Zero, TimedOut: false));

        var answer = await kit.Service().ReadyAsync(kit.Layout, [], client: null, ClaudeCodeAsker.Run(), Token);

        Assert.Equal(
            "npm was found but would not say where its global packages are ('npm root -g' failed (exit 1): npm ERR! Cannot find module 'semver'), "
            + $"so Claude Code could not be looked for. {ClaudeCodeUpdateService.InstallCommand()} by hand installs the one this tool needs ({ClaudeCodeUpdateService.Needed}).",
            answer.Message);
    }

    /// <summary>
    /// The registry or the download not reached is the network's, in each of the ways npm says it, and running it again
    /// can help; what npm holds since is said under it.
    /// </summary>
    [Theory]
    [InlineData("npm ERR! network request to https://registry.npmjs.org failed, reason: getaddrinfo ENOTFOUND registry.npmjs.org")]
    [InlineData("npm ERR! code ECONNRESET")]
    [InlineData("npm ERR! code ETIMEDOUT")]
    [InlineData("npm ERR! network This is a problem related to network connectivity.")]
    public async Task ARegistryNotReached_IsRefusedAsIncomplete_AndTryingAgainCanHelp(string said)
    {
        using var kit = new Kit(package: "2.1.201", program: "2.1.201");
        kit.Runner.Install = new ProcessResult(1, string.Empty, said + "\n", TimeSpan.FromSeconds(3), TimedOut: false);

        var answer = await kit.Service().ReadyAsync(kit.Layout, [], client: null, ClaudeCodeAsker.Run(), Token);

        Assert.False(answer.Ready);
        Assert.Equal(HarnessExit.Incomplete, answer.ExitCode);
        Assert.Equal(
            $"npm reached neither the registry nor the download (the install was not reached (exit 1): {said}); running it again can help. "
            + $"Run it by hand: {ClaudeCodeUpdateService.InstallCommand()}.",
            answer.Message);
        Assert.Equal([$"npm holds claude 2.1.201 since, and its program '{kit.Program}' answers 2.1.201.", said], answer.Details);
    }

    /// <summary>
    /// A failed install that left a package whose program does not answer is said to have left half an installation:
    /// the command never stays silent on which of the two a failure left.
    /// </summary>
    [Fact]
    public async Task AFailedInstallThatLeftHalfAnInstallation_SaysSo()
    {
        using var kit = new Kit(package: "2.1.201", program: "2.1.201");
        kit.Runner.OnInstall = () => kit.WritePackage(ClaudeCodeUpdateService.Needed, answered: null);
        kit.Runner.Install = new ProcessResult(1, string.Empty, "npm ERR! code ENOTEMPTY\n", TimeSpan.FromSeconds(3), TimedOut: false);

        var answer = await kit.Service().ReadyAsync(kit.Layout, [], client: null, ClaudeCodeAsker.Run(), Token);

        Assert.Equal(HarnessExit.ToolMissing, answer.ExitCode);
        Assert.Equal(
            $"npm could not change what it holds (the install failed (exit 1): npm ERR! code ENOTEMPTY). Run it by hand: {ClaudeCodeUpdateService.InstallCommand()}.",
            answer.Message);
        Assert.Equal(
            [
                $"npm holds claude {ClaudeCodeUpdateService.Needed} since, and its program '{kit.Program}' would not answer its --version (it printed nothing): the change left half an installation.",
                "npm ERR! code ENOTEMPTY",
            ],
            answer.Details);
    }

    /// <summary>A failed first install that left nothing says so, and one whose reading since failed says that it is not known, in npm's words.</summary>
    [Fact]
    public async Task AFailedInstall_SaysWhatNpmHoldsSince_OrThatItIsNotKnown()
    {
        using var kit = new Kit(package: null);
        kit.Runner.Install = new ProcessResult(1, string.Empty, "npm ERR! code E404\n", TimeSpan.FromSeconds(3), TimedOut: false);

        var nothing = await kit.Service().ReadyAsync(kit.Layout, [], client: null, ClaudeCodeAsker.Run(), Token);

        kit.Runner.RootAnswers.Enqueue(new ProcessResult(0, kit.Root + "\n", string.Empty, TimeSpan.Zero, TimedOut: false));
        kit.Runner.RootAnswers.Enqueue(new ProcessResult(1, string.Empty, "npm ERR! EPERM\n", TimeSpan.Zero, TimedOut: false));
        var unknown = await kit.Service().ReadyAsync(kit.Layout, [], client: null, ClaudeCodeAsker.Run(), Token);

        Assert.Equal(["npm holds no Claude Code since.", "npm ERR! code E404"], nothing.Details);
        Assert.Equal(["What npm holds since is not known: 'npm root -g' failed (exit 1): npm ERR! EPERM.", "npm ERR! code E404"], unknown.Details);
    }

    [Fact]
    public async Task AProgramTheSlotNames_ThatWouldNotAnswer_IsRefused()
    {
        using var kit = new Kit(package: "2.1.201", program: "2.1.201");
        var named = kit.Temp.WriteFile("mine.exe", "a program");
        kit.Temp.WriteFile(".harness-config/workflows/.env/named.env", $"CLAUDE_EXECUTABLE={named}\n");

        var answer = await kit.Service().ReadyAsync(kit.Layout, [Named()], client: null, ClaudeCodeAsker.Run(), Token);

        Assert.False(answer.Ready);
        Assert.Equal(HarnessExit.ToolMissing, answer.ExitCode);
        Assert.Equal(
            $"'{named}', the program the slot names, would not answer its --version: it printed nothing. "
            + $"Update it by hand, or take {ClaudeCodeUpdateService.ExecutableVariable} out of the slot",
            answer.Message);
    }

    [Fact]
    public async Task ASlotThatDoesNotRead_IsRefusedBeforeNpmIsAsked()
    {
        using var kit = new Kit(package: "2.1.201", program: "2.1.201");
        var slot = Path.Combine(kit.Temp.Path, ".harness-config", "workflows", ".env");
        kit.Temp.WriteFile(".harness-config/workflows/.env/keys.env", "CLAUDE_EXECUTABLE=one\n");
        kit.Temp.WriteFile(".harness-config/workflows/.env/work.env", "CLAUDE_EXECUTABLE=two\n");

        var answer = await kit.Service().ReadyAsync(kit.Layout, [Named()], client: null, ClaudeCodeAsker.Run(), Token);

        Assert.False(answer.Ready);
        Assert.Equal(HarnessExit.ConfigInvalid, answer.ExitCode);
        Assert.Equal(
            $"'CLAUDE_EXECUTABLE' is declared in '{Path.Combine(slot, "keys.env")}' and in '{Path.Combine(slot, "work.env")}': a name is declared once",
            answer.Message);
        Assert.Empty(kit.Runner.Ran);
    }

    /// <summary>
    /// A program the slot names that the slot will not give - its file one other users can change - is refused (12) as
    /// the slot refuses it; npm is never asked, and npm's Claude Code, which the person did not name, never started.
    /// </summary>
    [Fact]
    public async Task AProgramTheSlotNamesButWillNotGive_IsRefused_AndNpmIsNeverAsked()
    {
        using var kit = new Kit(package: "2.1.340", program: "2.1.340");
        kit.Temp.WriteFile(".harness-config/workflows/.env/named.env", "CLAUDE_EXECUTABLE=mine.exe\n");
        var file = Path.Combine(kit.Temp.Path, ".harness-config", "workflows", ".env", "named.env");
        kit.Permissions.OthersCanWrite = true;

        var answer = await kit.Service().ReadyAsync(kit.Layout, [Named()], client: null, ClaudeCodeAsker.Run(), Token);

        Assert.False(answer.Ready);
        Assert.Equal(HarnessExit.ConfigInvalid, answer.ExitCode);
        Assert.Equal(
            $"other users can change '{file}', and whoever can change it can point a run at another key; {ItemEnvironment.HowToProtect(kit.Platform, file)}",
            answer.Message);
        Assert.Empty(kit.Runner.Ran);
    }

    [Fact]
    public async Task NpmRefusedForNoRightToWrite_SaysTheToolNeverRunsSudo()
    {
        using var kit = new Kit(package: "2.1.201", program: "2.1.201");
        kit.Runner.Install = new ProcessResult(1, string.Empty, "EACCES: permission denied, access '/usr/lib/node_modules'\n", TimeSpan.FromSeconds(3), TimedOut: false);

        var answer = await kit.Service().ReadyAsync(kit.Layout, [], client: null, ClaudeCodeAsker.Run(), Token);

        Assert.False(answer.Ready);
        Assert.Equal(HarnessExit.ToolMissing, answer.ExitCode);
        Assert.Equal(
            "npm could not change what it holds (the install failed (exit 1): EACCES: permission denied, access '/usr/lib/node_modules'); "
            + $"this tool never runs sudo. Run it by hand: {ClaudeCodeUpdateService.InstallCommand()}.",
            answer.Message);
        Assert.Equal(
            [$"npm holds claude 2.1.201 since, and its program '{kit.Program}' answers 2.1.201.", "EACCES: permission denied, access '/usr/lib/node_modules'"],
            answer.Details);
    }

    [Fact]
    public async Task AProgramTheSlotNames_IsReadAndNeverMoved()
    {
        using var kit = new Kit(package: "2.1.201", program: "2.1.201");
        var named = kit.Temp.WriteFile("mine.exe", "a program");
        kit.Temp.WriteFile(".harness-config/workflows/.env/named.env", $"CLAUDE_EXECUTABLE={named}\n");
        kit.Runner.Versions[$"{named} --version"] = Says("2.1.340");

        var answer = await kit.Service().ReadyAsync(kit.Layout, [Named()], client: null, ClaudeCodeAsker.Run(), Token);

        Assert.True(answer.Ready);
        Assert.Equal($"claude 2.1.340, named by the slot: '{named}'", answer.Message);
        Assert.Equal([$"{named} --version"], kit.Runner.Ran);
    }

    /// <summary>
    /// A program the slot holds under the name the client's executable gives is the one started, and the refusal of one
    /// names that name; the slot's CLAUDE_EXECUTABLE, which the client then does not read, is passed by.
    /// </summary>
    [Fact]
    public async Task AProgramTheSlotNames_IsReadUnderTheNameTheClientsExecutableGives()
    {
        using var kit = new Kit(package: "2.1.201", program: "2.1.201");
        var named = kit.Temp.WriteFile("mine.exe", "a program");
        var ignored = kit.Temp.WriteFile("other.exe", "another program");
        kit.Temp.WriteFile(".harness-config/workflows/.env/named.env", $"MY_CLAUDE={named}\nCLAUDE_EXECUTABLE={ignored}\n");
        kit.Runner.Versions[$"{named} --version"] = Says("2.1.340");
        var client = new AgentClientConfig { Executable = "MY_CLAUDE" };
        AppointedKey[] appointed = [new("MY_CLAUDE", "agentClients.claude-code", "the program's path", "executable", Secret: false)];

        var answer = await kit.Service().ReadyAsync(kit.Layout, appointed, client, ClaudeCodeAsker.Run(), Token);

        Assert.True(answer.Ready);
        Assert.Equal($"claude 2.1.340, named by the slot: '{named}'", answer.Message);
        Assert.Equal([$"{named} --version"], kit.Runner.Ran);

        kit.Runner.Versions[$"{named} --version"] = Says("2.1.100");

        var older = await kit.Service().ReadyAsync(kit.Layout, appointed, client, ClaudeCodeAsker.Run(), Token);

        Assert.EndsWith("Update it by hand, or take MY_CLAUDE out of the slot", older.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AProgramTheSlotNames_OlderThanNeeded_IsRefusedWithTheTwoWaysOn()
    {
        using var kit = new Kit(package: "2.1.201", program: "2.1.201");
        var named = kit.Temp.WriteFile("mine.exe", "a program");
        kit.Temp.WriteFile(".harness-config/workflows/.env/named.env", $"CLAUDE_EXECUTABLE={named}\n");
        kit.Runner.Versions[$"{named} --version"] = Says("2.1.100");

        var answer = await kit.Service().ReadyAsync(kit.Layout, [Named()], client: null, ClaudeCodeAsker.Run(), Token);

        Assert.False(answer.Ready);
        Assert.Equal(HarnessExit.ToolMissing, answer.ExitCode);
        Assert.Equal(
            $"'{named}' is claude 2.1.100, older than this tool needs ({ClaudeCodeUpdateService.Needed}), and a program a person named is never updated. "
            + $"Update it by hand, or take {ClaudeCodeUpdateService.ExecutableVariable} out of the slot",
            answer.Message);
    }

    /// <summary>A program the slot names that is a batch file or a PowerShell script - by its extension in any case, the dots a name ends in dropped - is refused.</summary>
    [Theory]
    [InlineData("claude.cmd")]
    [InlineData("claude.BAT.")]
    [InlineData("claude.ps1")]
    public async Task AProgramTheSlotNames_AsABatchFile_IsRefused(string name)
    {
        using var kit = new Kit(package: "2.1.201", program: "2.1.201");
        var named = kit.Temp.WriteFile(name, "@echo off\n");
        kit.Temp.WriteFile(".harness-config/workflows/.env/named.env", $"CLAUDE_EXECUTABLE={named}\n");

        var answer = await kit.Service().ReadyAsync(kit.Layout, [Named()], client: null, ClaudeCodeAsker.Run(), Token);

        Assert.False(answer.Ready);
        Assert.Equal(HarnessExit.ToolMissing, answer.ExitCode);
        Assert.Equal($"'{named}' is a batch file, which is never started (its arguments would be parsed twice); name the program it starts", answer.Message);
    }

    private static AppointedKey Named()
        => new(ClaudeCodeUpdateService.ExecutableVariable, "agentClients.claude-code", "the program's path", "executable", Secret: false);

    /// <summary>What Claude Code prints for its --version: the version, then its name.</summary>
    private static ProcessResult Says(string version)
        => new(0, $"{version} (Claude Code)\n", string.Empty, TimeSpan.Zero, TimedOut: false);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// A machine of fakes: npm on the PATH as <c>npm.cmd</c> with node beside it and a prefix of its own (on Windows; on
    /// another system the PATH holds no npm), a global place holding whatever package the test writes, a process table the
    /// test scripts, and one runner that records every command and stops nothing once begun. No test reaches npm, the
    /// network or the machine's own table.
    /// </summary>
    internal sealed class Kit : IDisposable
    {
        public TempDirectory Temp { get; } = new();

        public ScriptedRunner Runner { get; } = new();

        public IHostPlatform Platform { get; }

        public ScriptedTable Table { get; set; } = new([[]]);

        public FixedPermissions Permissions { get; } = new();

        public DssHarness.Core.Repository.HarnessLayout Layout { get; }

        public string Root { get; }

        public string NpmCmd { get; }

        public string Node { get; }

        public string PrefixScript { get; }

        public string RootScript { get; }

        public string Manifest { get; }

        public string Program { get; }

        public FollowingFiles Files { get; } = new(new PhysicalFileSystem(new FixedPermissions()));

        private readonly string? _path;

        private readonly string? _disableUpdates;

        public Kit(string? package = null, string? program = null, bool npm = true, bool disableUpdates = false, PlatformId platform = PlatformId.Windows)
        {
            Platform = HostDoubles.Platform(platform);
            Layout = new(Temp.Path, Temp.Path);
            _path = Path.Combine(Temp.Path, npm ? "path" : "empty");
            _disableUpdates = disableUpdates ? "1" : null;

            var path = Path.Combine(Temp.Path, "path");
            var prefix = Path.Combine(Temp.Path, "prefix");
            Temp.WriteFile("path/npm.cmd", "@echo off\n");
            NpmCmd = Path.Combine(path, "npm.cmd");
            Temp.WriteFile("path/node.exe", "a program");
            Temp.WriteFile("path/node_modules/npm/bin/npm-prefix.js", "a script");
            Temp.WriteFile("prefix/node_modules/npm/bin/npm-cli.js", "a script");

            Node = Path.Combine(path, "node.exe");
            PrefixScript = Path.Combine(path, "node_modules", "npm", "bin", "npm-prefix.js");
            RootScript = Path.Combine(prefix, "node_modules", "npm", "bin", "npm-cli.js");
            Root = Path.Combine(Temp.Path, "root");
            Manifest = Path.Combine(Root, "@anthropic-ai", "claude-code", "package.json");
            Program = Path.Combine(Root, "@anthropic-ai", "claude-code", "bin", "claude.exe");

            Runner.Prefix = prefix;
            Runner.Root = Root;

            if (package is not null)
            {
                WritePackage(package, program);
            }
        }

        /// <summary>
        /// The service over the kit's machine, its bound on following links measured by <paramref name="clock"/> where one
        /// is given, and its process table <paramref name="table"/> where one is given - else the kit's own.
        /// </summary>
        public ClaudeCodeUpdateService Service(TimeProvider? clock = null, IProcessTable? table = null, DssHarness.Core.Output.IHarnessOutput? output = null, IProcessRunner? runner = null)
            => new(
                table ?? Table,
                runner ?? Runner,
                Files,
                Permissions,
                Platform,
                new HarnessFactory().Identity,
                keys: new AgentKeyStore(Files, Permissions, Platform),
                environment: Name,
                install: clock is null ? null : new ClaudeCodeInstall(Files, Runner, clock),
                clock: clock,
                output: output);

        /// <summary>Writes the package at <paramref name="version"/>, whose program answers <paramref name="answered"/> - or nothing, where that is null.</summary>
        public void WritePackage(string version, string? answered, bool bin = true)
        {
            Temp.WriteFile(
                Path.GetRelativePath(Temp.Path, Manifest).Replace('\\', '/'),
                "{\n  \"version\": \"" + version + "\",\n  \"bin\": " + (bin ? "{\"claude\": \"bin/claude.exe\"}" : "{}") + "\n}\n");

            if (answered is null)
            {
                Runner.Versions.Remove($"{Program} --version");
            }
            else
            {
                Runner.Versions[$"{Program} --version"] = Says(answered);
            }
        }

        private string? Name(string variable)
            => variable switch
            {
                "PATH" => _path,
                ClaudeCodeUpdateService.UpdatesVariable => _disableUpdates,
                _ => null,
            };

        public void Dispose() => Temp.Dispose();
    }

    /// <summary>Runs what the test scripts: npm's prefix, npm's root, the install, and any program's own version.</summary>
    internal sealed class ScriptedRunner : IProcessRunner
    {
        public List<string> Ran { get; } = [];

        public List<bool> Stoppable { get; } = [];

        public List<ProcessRequest> Requests { get; } = [];

        public Action? OnInstall { get; set; }

        public ProcessResult Install { get; set; } = new(0, "added 1 package in 4s\n", string.Empty, TimeSpan.FromSeconds(4), TimedOut: false);

        /// <summary>How the install runs, where a test scripts how long it takes; <see cref="Install"/> at once where none is given.</summary>
        public Func<ProcessRequest, CancellationToken, Task<ProcessResult>>? InstallRun { get; set; }

        public string? Prefix { get; set; }

        public string? Root { get; set; }

        /// <summary>How npm answers its root, in turn, before it answers as <see cref="Root"/> says.</summary>
        public Queue<ProcessResult> RootAnswers { get; } = [];

        public Dictionary<string, ProcessResult> Versions { get; } = [];

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => new(command, DssHarness.Core.Hosts.ProgramFound.Nowhere);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => Locate(command);

        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            var line = string.Join(' ', [request.FileName, .. request.Arguments]);

            Ran.Add(line);
            Stoppable.Add(cancellationToken.CanBeCanceled);
            Requests.Add(request);

            if (InstallRun is { } installing && line.Contains(" install -g ", StringComparison.Ordinal))
            {
                return installing(request, cancellationToken);
            }

            return Task.FromResult(line.EndsWith("npm-prefix.js", StringComparison.Ordinal)
                ? new ProcessResult(0, (Prefix ?? string.Empty) + "\n", string.Empty, TimeSpan.Zero, TimedOut: false)
                : line.EndsWith("root -g", StringComparison.Ordinal)
                    ? RootAnswers.Count > 0
                        ? RootAnswers.Dequeue()
                        : new ProcessResult(0, (Root is { Length: > 0 } root ? root + "\n" : string.Empty), string.Empty, TimeSpan.Zero, TimedOut: false)
                    : line.Contains(" install -g ", StringComparison.Ordinal)
                        ? SideEffect()
                        : Versions.TryGetValue(line, out var version)
                            ? version
                            : new ProcessResult(0, string.Empty, string.Empty, TimeSpan.Zero, TimedOut: false));
        }

        private ProcessResult SideEffect()
        {
            OnInstall?.Invoke();

            return Install;
        }
    }

    /// <summary>
    /// A process table that reads as each of <paramref name="readings"/> in turn, and as the last of them from then on -
    /// read by names alone, and why, where <paramref name="degraded"/> says so; counts its readings.
    /// </summary>
    internal sealed class ScriptedTable(SampledProcess[][] readings, string? degraded = null) : IProcessTable
    {
        public int Reads { get; private set; }

        public Task<ProcessTableReading> ReadAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(new ProcessTableReading(readings[Math.Min(Reads++, readings.Length - 1)], degraded));
    }

    /// <summary>
    /// The machine's files, recording every path whose links are followed - and, for the one path a test names, a
    /// following that does not end until the test lets it: a stale network mount, which answers nothing and never fails.
    /// </summary>
    internal sealed class FollowingFiles(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public System.Collections.Concurrent.ConcurrentQueue<string> Followed { get; } = new();

        /// <summary>Where each path a test names leads; any other leads where the machine says.</summary>
        public Dictionary<string, string> Leads { get; } = new(StringComparer.Ordinal);

        /// <summary>The path whose following stalls, where a test names one.</summary>
        public string? Stalls { get; set; }

        /// <summary>Set once the stalling path's following has begun.</summary>
        public ManualResetEventSlim Reached { get; } = new();

        /// <summary>Lets the stalling path's following end.</summary>
        public ManualResetEventSlim Released { get; } = new();

        public override string ResolveLinks(string path)
        {
            Followed.Enqueue(path);

            if (string.Equals(path, Stalls, StringComparison.Ordinal))
            {
                Reached.Set();
                Assert.True(Released.Wait(TestBound.Hang), "the stalling path was never let go");
            }

            return Leads.TryGetValue(path, out var leads) ? leads : base.ResolveLinks(path);
        }
    }

    /// <summary>
    /// Every file private and a file that is there one this machine starts, as Windows decides it; another user able to
    /// change the slot's files where a test says so.
    /// </summary>
    internal sealed class FixedPermissions : IFilePermissions
    {
        public bool OthersCanWrite { get; set; }

        public void ProtectSecret(string path)
        {
        }

        public bool KeepsExecutable => false;

        public bool IsRecordedExecutable(string path) => false;

        public bool IsExecutable(string path) => File.Exists(path);

        public void SetExecutable(string path, bool executable)
        {
        }

        public void SetReadOnly(string path)
        {
        }

        public void CopyMode(string from, string to)
        {
        }

        public bool IsPrivate(string path) => true;

        public bool IsWritableByOthers(string path) => OthersCanWrite;
    }
}
