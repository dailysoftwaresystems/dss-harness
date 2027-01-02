using DssHarness.Core.Output;
using DssHarness.Core.Execution;
using System.Text.Json;
using NSubstitute;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;
using DssHarness.Core.Secrets;
using DssHarness.Core.Tools;

namespace DssHarness.Tests;

/// <summary>
/// Inspection decides whether anything runs on a host, and changes what is installed there. Every
/// command a host receives is answered by a script, so each rule is exercised exactly, and none of
/// these tests needs WSL, ssh or a network. Every address, user and distribution here is fictitious.
/// </summary>
public sealed class HostInspectorTests
{
    private const string Distro = "wsl-a";

    private const string SshName = "build-box";

    /// <summary>A second ssh host, for what two of them do beside each other.</summary>
    private const string SecondName = "test-box";

    private const string Home = "/home/harness";

    private static readonly ToolIdentity Root = new("1.2.0", "roothash");

    private static readonly string[] ToolChanges = ["install", "update"];

    /// <summary>
    /// What the end of a program the inspection runs on a host could not reach or end is said under the tool, naming what
    /// ran, once (<see cref="UnreachedSaying"/>): ssh reading its settings, and again pinned, and probing the host's shell,
    /// and a program run there by the connection - <c>uname</c> - or by the inspection itself - the SDKs' listing.
    /// </summary>
    [Theory]
    [InlineData(false, "ReadSshSettingsAsync")]
    [InlineData(true, "ReadSshSettingsAsync")]
    [InlineData(false, "ProbeShellAsync")]
    [InlineData(true, "ProbeShellAsync")]
    [InlineData(false, "uname -sm")]
    [InlineData(true, "uname -sm")]
    [InlineData(false, "dotnet --list-sdks")]
    [InlineData(true, "dotnet --list-sdks")]
    public async Task WhatTheEndOfAProgramRunOnAHostCouldNotReachOrEnd_IsSaidNamingWhatRan(bool stopped, string call)
    {
        var harness = new HarnessFactory();
        var ssh = call is "ReadSshSettingsAsync" or "ProbeShellAsync";

        var (said, _) = await UnreachedSaid.ByAsync(
            harness,
            stopped,
            async (stop, _) =>
            {
                using var fixture = new Fixture(PlatformId.Windows, respond: HostThat(), output: harness.Output, runs: commands => new UnreachingHostCommands(commands, stop, asked => asked == call));

                await fixture.InspectAsync(ssh ? HostId.Ssh(SshName) : HostId.Wsl(Distro));
            });

        string[] what = call switch
        {
            // Read again pinned once the first reading ended, to see the pin goes where the name does.
            "ReadSshSettingsAsync" => stopped
                ? [$"ssh reading its settings for ssh {SshName}"]
                : [$"ssh reading its settings for ssh {SshName}", $"ssh reading its settings for ssh {SshName} pinned"],
            "ProbeShellAsync" => [$"ssh probing the shell of ssh {SshName}"],
            "uname -sm" => [$"'uname' on wsl {Distro}"],
            _ => [$"'dotnet' on wsl {Distro}"],
        };

        Assert.Equal([.. what.Select(ran => UnreachedSaid.Warned(ToolPackage.Command, ran))], said);
    }

    [Fact]
    public async Task Local_IsMeasuredInProcess_WithoutRunningAnything()
    {
        using var fixture = new Fixture(PlatformId.Linux);

        var report = await fixture.InspectAsync(HostId.Local);

        Assert.True(report.Available, report.Reason);
        Assert.Equal("linux", report.Os);
        Assert.Equal("x86_64", report.Processor);
        Assert.Empty(fixture.Commands.Calls);
    }

    /// <summary>
    /// This machine is asked about developer environments in process too, and says whether it can set
    /// each one up: this one runs Linux, where Visual Studio never does.
    /// </summary>
    [Fact]
    public async Task Local_SaysWhichDeveloperEnvironmentsItCanSetUp()
    {
        using var fixture = new Fixture(PlatformId.Linux);

        var report = await fixture.InspectAsync(
            HostId.Local,
            environments: new Dictionary<string, DeveloperEnvironmentConfig>(StringComparer.OrdinalIgnoreCase)
            {
                ["vs"] = new() { Kind = DeveloperEnvironmentKinds.VisualStudio },
            });

        Assert.Equal("Visual Studio is set up on windows, and this host runs linux", report.DeveloperEnvironments["VS"].Reason);
        Assert.Empty(fixture.Commands.Calls);
    }

    [Fact]
    public async Task Wsl_IsUnavailable_OnAMachineThatIsNotWindows()
    {
        using var fixture = new Fixture(PlatformId.Linux);

        var report = await fixture.InspectAsync(HostId.Wsl(Distro));

        Assert.Contains("WSL exists only on Windows", report.Reason, StringComparison.Ordinal);
        Assert.Empty(fixture.Commands.Calls);

        // Nothing about a copy, in a checkout somebody works in: there the machine is simply the wrong one.
        fixture.CopyRefusals.SayOnce("legs");
        Assert.DoesNotContain(HostConnector.SyncedCopyNotice, report.Reason + fixture.CopyNotices, StringComparison.Ordinal);
    }

    /// <summary>
    /// A host of any kind that a command typed in a synced copy cannot reach is refused in its own words, and
    /// the command then says where it belongs. Only the ssh kind's missing item once said so: a WSL leg in the
    /// same copy - on Linux, where there is no WSL - was refused as WSL existing solely on Windows, true
    /// and no help to somebody who had typed the command in the wrong tree.
    /// </summary>
    [Theory]
    [InlineData("wsl", "WSL exists only on Windows, and this machine runs linux")]
    [InlineData("ssh", $"'.harness-config/sshItems/{SshName}' does not exist")]
    public async Task AHostACopyCannotReach_IsRefusedWithWhereTheCommandBelongs(string kind, string own)
    {
        using var fixture = new Fixture(PlatformId.Linux, writeItems: false, syncedCopy: true);

        var report = await fixture.InspectAsync(kind == "wsl" ? HostId.Wsl(Distro) : HostId.Ssh(SshName));

        Assert.Equal(own, report.Reason);
        Assert.DoesNotContain("create it", report.Reason, StringComparison.Ordinal);
        Assert.Empty(fixture.Commands.Calls);

        fixture.CopyRefusals.SayOnce("legs");
        Assert.Contains(HostConnector.SyncedCopyNotice, fixture.CopyNotices, StringComparison.Ordinal);
    }

    /// <summary>
    /// Every host a command in a synced copy cannot reach is refused for the same reason, so the command says
    /// where it belongs once, however many hosts it was refused: each refusal once carried the whole notice.
    /// </summary>
    [Fact]
    public async Task HostsACopyCannotReach_AreFollowedByTheNoticeOnce()
    {
        using var fixture = new Fixture(PlatformId.Linux, writeItems: false, syncedCopy: true);

        var wsl = await fixture.InspectAsync(HostId.Wsl(Distro));
        var ssh = await fixture.InspectAsync(HostId.Ssh(SshName));

        fixture.CopyRefusals.SayOnce("legs");
        fixture.CopyRefusals.SayOnce("legs");

        Assert.DoesNotContain(HostConnector.SyncedCopyNotice, wsl.Reason + ssh.Reason, StringComparison.Ordinal);
        Assert.Single(fixture.CopyNotices.Split(HostConnector.SyncedCopyNotice)[1..]);
    }

    [Fact]
    public async Task Wsl_IsUnavailable_WhenNoItemDeclaresWhichDistributionItIs()
    {
        using var fixture = new Fixture(PlatformId.Windows, writeItems: false);

        var report = await fixture.InspectAsync(HostId.Wsl(Distro));

        Assert.Contains($".harness-config/wslDistros/{Distro}' does not exist", report.Reason, StringComparison.Ordinal);
        Assert.Empty(fixture.Commands.Calls);
    }

    /// <summary>
    /// wsl a look could not place is left to its start, never said not installed: the host is judged on, here refused for
    /// its missing item, as it is where wsl is found. Red where the look's not-established verdict is refused as missing
    /// (HostConnector's precheck for WSL).
    /// </summary>
    [Fact]
    public async Task AWslALookCannotPlace_IsNeverSaidNotInstalled()
    {
        using var fixture = new Fixture(PlatformId.Windows, writeItems: false);
        fixture.Processes.Locate(HostCommandRunner.WslProgram).Returns(HostDoubles.Unplaced(HostCommandRunner.WslProgram));

        var report = await fixture.InspectAsync(HostId.Wsl(Distro));

        Assert.False(report.Available);
        Assert.Contains($".harness-config/wslDistros/{Distro}' does not exist", report.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain("not installed", report.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Wsl_NamesADistributionThatDoesNotExist()
    {
        using var fixture = new Fixture(
            PlatformId.Windows,
            respond: (_, command) => command.Program == "uname"
                ? HostResults.Failed(127, "Código de erro: Wsl/Service/WSL_E_DISTRO_NOT_FOUND")
                : throw HostResults.Unexpected(command));

        var report = await fixture.InspectAsync(HostId.Wsl(Distro));

        Assert.Equal("WSL has no distribution named 'Example-Linux'", report.Reason);
    }

    [Fact]
    public async Task AHostWithoutDotnetAnywhere_SaysTheSdkIsNotInstalled_AndHowToInstallIt()
    {
        using var fixture = new Fixture(PlatformId.Windows, respond: HostThat(dotnet: Where.Nowhere));

        var report = await fixture.InspectAsync(HostId.Wsl(Distro));

        Assert.StartsWith("the .NET 11 SDK is not installed there", report.Reason, StringComparison.Ordinal);
        Assert.Contains("install-missing-tools", report.Reason, StringComparison.Ordinal);
        Assert.Equal("linux", report.Os);
    }

    /// <summary>
    /// No program a host is asked to run while it is reached and measured - uname, the lookups of where programs are, the
    /// SDK's listing, the tool's, the survey itself - carries a bound of the code's own: each is waited for to its end, and
    /// only the person's stop, or ssh's own bounds, ends one. Held to two minutes, a survey whose witnesses and developer
    /// environments took longer was cut off, and the host said to have stopped answering.
    /// </summary>
    [Fact]
    public async Task NoProgramAHostIsAsked_CarriesABoundOfTheCodesOwn()
    {
        using var fixture = new Fixture(PlatformId.Windows, respond: HostThat());

        var report = await fixture.InspectAsync(HostId.Wsl(Distro));

        Assert.True(report.Available, report.Reason);
        Assert.Contains(fixture.Commands.Calls, call => call.Command.Program == "uname");
        Assert.Contains(fixture.Commands.Calls, call => call.Command.Arguments.Contains(HostAgentProtocol.CommandName));
        Assert.All(fixture.Commands.Calls, call => Assert.Null(call.Command.Timeout));
    }
    [Fact]
    public async Task AHostWhoseDotnetIsOffThePath_RunsItByItsAbsolutePath()
    {
        // Measured: ~/.dotnet is absent from the PATH of a command run with wsl.exe --exec, and
        // /opt/homebrew/bin from an ssh command's PATH on macOS. Reported as "not installed", it sends
        // somebody to install a second copy of what is already there.
        using var fixture = new Fixture(PlatformId.Windows, respond: HostThat(dotnet: Where.OffPath));

        var report = await fixture.InspectAsync(HostId.Wsl(Distro));

        Assert.True(report.Available, report.Reason);
        Assert.All(
            fixture.Commands.Calls.Where(call => call.Command.Arguments.Contains("--list-sdks")),
            call => Assert.Equal($"{Home}/.dotnet/dotnet", call.Command.Program));
    }

    /// <summary>
    /// Said from the home the host named, as <c>~</c>: the host's reason reaches every leg reported unavailable,
    /// the ledger and <c>--json</c>, and the home names the account the host was reached as. The program is
    /// still started by its whole path.
    /// </summary>
    [Fact]
    public async Task AHostWhoseDotnetIsOffThePathAndWillNotRun_SaysWhereItWasFound()
    {
        using var fixture = new Fixture(
            PlatformId.Windows,
            respond: HostThat(dotnet: Where.OffPath, listSdks: HostResults.Failed(126, "Permission denied")));

        var report = await fixture.InspectAsync(HostId.Wsl(Distro));

        Assert.Contains("'dotnet' is installed at '~/.dotnet/dotnet'", report.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain(Home, report.Reason, StringComparison.Ordinal);
        Assert.Contains(
            fixture.Commands.Calls,
            call => call.Command.Arguments.Contains("--list-sdks") && call.Command.Program == $"{Home}/.dotnet/dotnet");
        Assert.Contains("off the PATH of a command run without a login shell", report.Reason, StringComparison.Ordinal);
        Assert.Contains("Permission denied", report.Reason, StringComparison.Ordinal);
    }

    /// <summary>
    /// A host ssh never connected to while DssHarness was asked about it is said as that, in ssh's words,
    /// and nothing about DssHarness is: said as DssHarness not answering from its tool path, a name that did
    /// not resolve sent the reader after an install that was fine. So is one whose connection ended, once every try was
    /// made; a host ssh reached, where DssHarness gave no answer, is still said as that, and asked once.
    /// </summary>
    [Theory]
    [InlineData(255, "ssh: Could not resolve hostname host.invalid: No such host is known.", "the host could not be reached: ssh said ssh: Could not resolve hostname host.invalid: No such host is known.")]
    [InlineData(255, "banner exchange: Connection to UNKNOWN port -1: Connection refused", "the host could not be reached: ssh said banner exchange: Connection to UNKNOWN port -1: Connection refused")]
    [InlineData(255, "Connection timed out during banner exchange", "the host could not be reached: ssh said Connection timed out during banner exchange")]
    [InlineData(255, "Connection to host.invalid closed by remote host.", "the connection to ssh build-box ended before it answered (exit 255)")]
    [InlineData(1, "Segmentation fault", "DssHarness did not answer from")]
    public async Task AHostSshNeverConnectedTo_IsSaidAsThat_AndNotAsDssHarnessNotAnswering(int exitCode, string said, string reason)
    {
        var clock = Passing();
        using var fixture = new Fixture(PlatformId.Windows, respond: HostThat(agent: _ => HostResults.Failed(exitCode, said)), clock: clock);

        var report = await fixture.InspectAsync(HostId.Ssh(SshName));

        Assert.False(report.Available);
        Assert.Contains(reason.TrimEnd('.'), report.Reason, StringComparison.Ordinal);
        Assert.Contains(said.TrimEnd('.'), report.Reason, StringComparison.Ordinal);

        var silent = reason.StartsWith("DssHarness", StringComparison.Ordinal);
        Assert.Equal(silent, report.Reason!.Contains("DssHarness did not answer", StringComparison.Ordinal));
        Assert.Equal(silent ? [] : HostOutages.Schedule, clock.Waits);
    }

    /// <summary>
    /// A host whose login profile writes before its agent does: what it wrote reaches neither the answer nor
    /// the reason, both of which are read from the agent's own marker on.
    /// </summary>
    /// <remarks>
    /// An inspection's reason is quoted into the host's report, which reaches the reader, <c>--json</c> and
    /// every leg reported unavailable on that host - so a profile printing the account's home layout
    /// published it there, exactly as a relayed leg line did. A profile that prints a brace would also have
    /// been read as the start of the answer.
    /// </remarks>
    [Fact]
    public async Task AProfileThatPrintsBeforeTheAgent_ReachesNeitherTheAnswerNorTheReason()
    {
        const string profile = "PATH += /Users/someone/Library/emsdk {not a document}";

        using var answered = new Fixture(PlatformId.Windows, respond: HostThat(agent: command => HostResults.Ok(
            profile + "\n" + Marker(command) + "\n" + JsonSerializer.Serialize(
                new HostAgentInfo { Version = Root.Version, AssemblySha256 = "roothash", Os = "linux", Processor = "x86_64" },
                HostAgentProtocol.JsonOptions))));

        var reached = await answered.InspectAsync(HostId.Ssh(SshName));

        Assert.True(reached.Available, reached.Reason);

        using var refused = new Fixture(PlatformId.Windows, respond: HostThat(agent: command => HostResults.Failed(
            3,
            profile + "\n" + Marker(command) + "\nhost-agent: this host holds no copy of the repository")));

        var stopped = await refused.InspectAsync(HostId.Ssh(SshName));

        Assert.False(stopped.Available);
        Assert.Contains("this host holds no copy of the repository", stopped.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain("someone", stopped.Reason, StringComparison.Ordinal);
    }

    /// <summary>
    /// A host that never reached its agent wrote no marker, so the whole of what it said is quoted: it is
    /// all the reader has to go on.
    /// </summary>
    [Fact]
    public async Task AHostThatNeverReachedItsAgent_IsQuotedWhole()
    {
        using var fixture = new Fixture(PlatformId.Windows, respond: HostThat(
            agent: _ => HostResults.Failed(127, "sh: dssharness: command not found")));

        var report = await fixture.InspectAsync(HostId.Ssh(SshName));

        Assert.False(report.Available);
        Assert.Contains("sh: dssharness: command not found", report.Reason, StringComparison.Ordinal);
    }

    /// <summary>
    /// A served agent's failure is said in its own words, from its marker on: what a call made before its own said is
    /// ahead of the marker, as the shell's words are, and reaches no reason. Red where the earlier call's words led it.
    /// </summary>
    [Fact]
    public async Task AServedAgentsFailure_IsSaidWithoutWhatAnEarlierCallSaid()
    {
        const string earlier = "Warning: the call before this one reached nothing";

        using var fixture = new Fixture(PlatformId.Windows, respond: HostThat(
            agent: command => HostResults.Failed(1, Marker(command) + "\nSegmentation fault") with { EarlierError = earlier + "\n" }));

        var report = await fixture.InspectAsync(HostId.Ssh(SshName));

        Assert.False(report.Available);
        Assert.Contains("Segmentation fault", report.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain(earlier, report.Reason, StringComparison.Ordinal);
    }

    /// <summary>The line the host's agent writes to mark where its own answer begins, for the nonce it was sent.</summary>
    private static string Marker(HostCommand command)
    {
        var request = JsonSerializer.Deserialize<HostAgentRequest>(command.StandardInput.Read(), HostAgentProtocol.JsonOptions);

        return HostAgentProtocol.StartedLine(request!.Nonce!);
    }

    [Fact]
    public async Task AHostThatNeverAnsweredTheLookup_IsNotReportedAsMissingTheSdk()
    {
        using var fixture = new Fixture(PlatformId.Windows, respond: (_, _) => HostResults.Failed(255, "Connection reset by host.invalid port 2222"), clock: Passing());

        var report = await fixture.InspectAsync(HostId.Ssh(SshName));

        Assert.StartsWith("the host was lost 4 times - the connection to ssh build-box ended before it answered", report.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain("SDK", report.Reason, StringComparison.Ordinal);
    }

    /// <summary>What ssh says as a connection under it is reset.</summary>
    private const string Reset = "Read from remote host host.invalid: Connection reset by peer\nclient_loop: send disconnect: Connection reset by peer\n";

    /// <summary>How a host lost so is said.</summary>
    private const string ResetSaid = "the connection to ssh build-box ended before it answered (exit 255): Read from remote host host.invalid: Connection reset by peer / "
        + "client_loop: send disconnect: Connection reset by peer";

    /// <summary>A clock that passes the waits between the tries of a lost host at once, and no other.</summary>
    private static JumpingClock Passing() => new() { Only = HostOutages.Schedule };

    /// <summary>
    /// A host whose connection ends with <paramref name="said"/> the first <paramref name="times"/> times it is asked
    /// <paramref name="question"/>: which shell answers, where a program is, its SDKs, its tools, or what its DssHarness says of it.
    /// </summary>
    private static Fixture LosingAt(string question, int times, JumpingClock clock, string said = Reset, IHarnessOutput? output = null)
    {
        var host = HostThat();
        var left = times;

        var fixture = new Fixture(
            PlatformId.Linux,
            respond: (connection, command) => question == command switch
            {
                { Program: "command" } => "search",
                { Arguments: ["--list-sdks"] } => "sdks",
                { Arguments: ["tool", "list", ..] } => "tools",
                { Arguments: [HostAgentProtocol.CommandName, ..] } => "answer",
                _ => null,
            } && left-- > 0 ? HostResults.Failed(255, said) : host(connection, command),
            output: output,
            clock: clock);

        for (var probe = 0; question == "shell" && probe < times; probe++)
        {
            fixture.Commands.ShellProbesFirst.Enqueue(HostResults.Failed(255, said));
        }

        return fixture;
    }

    /// <summary>
    /// A host whose connection is reset at any question it is asked before a leg's work there is asked again from the first after the
    /// schedule's first wait, which is said, and then takes legs: no question's reset is an answer to it. The tries are kept, and said
    /// with what the inspection did there. Red where a reset is read as the question's answer: a tool that did not answer, a program
    /// that could not be looked for, a host that could not be reached.
    /// </summary>
    [Theory]
    [InlineData("shell")]
    [InlineData("search")]
    [InlineData("sdks")]
    [InlineData("tools")]
    [InlineData("answer")]
    public async Task AHostResetAtAQuestion_IsAskedAgain_AndTakesLegsAtTheSecondTry(string question)
    {
        var clock = Passing();
        var error = new StringWriter();
        using var fixture = LosingAt(question, times: 1, clock, output: new ConsoleHarnessOutput(new StringWriter(), error, verbose: false));

        var report = await fixture.InspectAsync(HostId.Ssh(SshName));

        Assert.True(report.Available, report.Reason);
        Assert.Equal([TimeSpan.FromSeconds(5)], clock.Waits);
        Assert.Equal(2, fixture.Commands.ShellProbes.Count);
        Assert.Equal(
            [new HostOutage(HostOutageStage.Ask, 1, null, ResetSaid, HostOutageCame.Lost), new HostOutage(HostOutageStage.Ask, 2, 5, null, HostOutageCame.StartedAgain)],
            report.Outages);
        Assert.Equal(["lost the host once (ask started-again)"], report.Actions);
        Assert.Contains($"waits for what ssh build-box is asked before a leg runs there: {ResetSaid}; tries again in 5s", error.ToString(), StringComparison.Ordinal);
        Assert.False(HostOutages.LeftLost(report.Outages));
    }

    /// <summary>
    /// A host lost at every try is said so, each try with ssh's words, whatever it was asked - never as a DssHarness that did not
    /// answer - and leaves a run whose legs all needed it incomplete, exit 21.
    /// </summary>
    [Theory]
    [InlineData("shell")]
    [InlineData("search")]
    [InlineData("answer")]
    public async Task AHostLostAtEveryTry_IsSaidLost_AndLeavesTheRunIncomplete(string question)
    {
        var clock = Passing();
        using var fixture = LosingAt(question, times: 4, clock);

        var report = await fixture.InspectAsync(HostId.Ssh(SshName));

        Assert.Equal(HostOutages.Schedule, clock.Waits);
        Assert.Equal(
            $"the host was lost 4 times - {ResetSaid}; tried again after 5s: {ResetSaid}; tried again after 10s: {ResetSaid}; tried again after 30s: {ResetSaid}",
            report.Reason);
        Assert.Equal(
            [HostOutageCame.Lost, HostOutageCame.LostAgain, HostOutageCame.LostAgain, HostOutageCame.LostAgain, HostOutageCame.Spent],
            report.Outages.Select(tried => tried.Came));

        var nothing = LegRunPlan.NothingRuns([new LegEntry { Leg = "arm", Verdict = LegVerdict.SkippedUnavailable, Detail = report.Reason!, Outages = report.Outages }]);

        Assert.Equal((HarnessExit.Incomplete, "no selected leg can run"), (nothing.ExitCode, nothing.Message));
    }

    /// <summary>
    /// What no waiting changes is asked once, as it was: a key the host showed that is not the one known, a login it refused, no way to
    /// speak agreed on - and a host ssh never connects to at first, which only its wake window waits for.
    /// </summary>
    [Theory]
    [InlineData("Host key verification failed.")]
    [InlineData("harness@192.0.2.10: Permission denied (publickey).")]
    [InlineData("Received disconnect from 192.0.2.10 port 2222:2: Too many authentication failures\nDisconnected from 192.0.2.10 port 2222")]
    [InlineData("Unable to negotiate with 192.0.2.10 port 2222: no matching host key type found. Their offer: ssh-dss")]
    [InlineData("ssh: connect to host 192.0.2.10 port 2222: Connection refused")]
    public async Task WhatNoWaitingChanges_IsAskedOnce(string said)
    {
        var clock = Passing();
        using var fixture = LosingAt("shell", times: 9, clock, said + "\n");

        var report = await fixture.InspectAsync(HostId.Ssh(SshName));

        Assert.StartsWith("the host could not be reached: ssh said ", report.Reason, StringComparison.Ordinal);
        Assert.Single(fixture.Commands.ShellProbes);
        Assert.Empty(clock.Waits);
        Assert.Empty(report.Outages);
    }

    /// <summary>
    /// A DssHarness there that ends as it is first asked - the runtime aborting it, a signal ending it, which over ssh may be ssh's own
    /// code - is said at once as one that did not answer, with what it said, asked once: ssh lost nothing. Red where that code alone
    /// is read as the host lost.
    /// </summary>
    [Theory]
    [InlineData("Process terminated. Couldn't find a valid ICU package installed on the system.\nAborted\n")]
    [InlineData("Unhandled exception. System.IO.IOException: Connection reset by peer\n   at Program.Main()\n")]
    [InlineData("")]
    public async Task ADssHarnessThatEndsAsItIsAsked_IsSaidAtOnce_AsOneThatDidNotAnswer(string said)
    {
        var clock = Passing();
        using var fixture = LosingAt("answer", times: 9, clock, said);

        var report = await fixture.InspectAsync(HostId.Ssh(SshName));

        Assert.StartsWith("DssHarness did not answer from", report.Reason, StringComparison.Ordinal);
        Assert.Contains(said.Split('\n')[0], report.Reason, StringComparison.Ordinal);
        Assert.Empty(clock.Waits);
        Assert.Empty(report.Outages);
        Assert.Single(fixture.Commands.ShellProbes);
    }

    /// <summary>
    /// After a try that lost the host, one that finds the key refused ends the asking at once, said in its own words and recorded as
    /// final; one that never connects is a host lost still, tried again.
    /// </summary>
    [Fact]
    public async Task ALaterTry_EndsAtARefusedKey_AndGoesOnPastAHostNotConnectedTo()
    {
        var clock = Passing();
        using var fixture = new Fixture(PlatformId.Linux, clock: clock);
        fixture.Commands.ShellProbesFirst.Enqueue(HostResults.Failed(255, Reset));
        fixture.Commands.ShellProbesFirst.Enqueue(HostResults.Failed(255, "ssh: connect to host 192.0.2.10 port 2222: Connection refused\n"));
        fixture.Commands.ShellProbe = HostResults.Failed(255, "Host key verification failed.\n");

        var report = await fixture.InspectAsync(HostId.Ssh(SshName));

        Assert.StartsWith("the host could not be reached: ssh said Host key verification failed.", report.Reason, StringComparison.Ordinal);
        Assert.Equal([TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10)], clock.Waits);
        Assert.Equal([HostOutageCame.Lost, HostOutageCame.LostAgain, HostOutageCame.Final], report.Outages.Select(tried => tried.Came));
        Assert.False(HostOutages.LeftLost(report.Outages));
    }

    /// <summary>
    /// A host lost while DssHarness was being installed, updated or tried there is lost for the command, that work never begun again
    /// beside itself, what was under way said with it, and is a host left lost.
    /// </summary>
    [Theory]
    [InlineData(null, "install", "as DssHarness 1.2.0 was being installed there")]
    [InlineData("1.1.9", "update", "as DssHarness was being updated to 1.2.0 there")]
    [InlineData("1.1.9", "put", "as DssHarness 1.2.0 was being tried there")]
    public async Task AHostLostAsItsToolWasChanged_IsNotAskedAgain(string? installed, string change, string doing)
    {
        var clock = Passing();
        var lost = HostResults.Failed(255, Reset);
        using var fixture = new Fixture(
            PlatformId.Linux,
            respond: HostThat(installed: installed, install: change == "put" ? null : lost, put: change == "put" ? lost : null),
            clock: clock);

        var report = await fixture.InspectAsync(HostId.Ssh(SshName));

        var cause = $"{doing}, which may go on, {ResetSaid}";
        Assert.Equal($"the host was lost once - {cause}", report.Reason);
        Assert.Empty(clock.Waits);
        Assert.Single(fixture.Commands.ShellProbes);
        Assert.Equal([new HostOutage(HostOutageStage.Ask, 1, null, cause, HostOutageCame.Lost)], report.Outages);
        Assert.True(HostOutages.LeftLost(report.Outages));
    }

    /// <summary>
    /// What a host was updated to is said though its connection was lost after the update and it was asked again, when it was found
    /// updated already; and a hold whose end was asked as the connection was lost is asked to end again.
    /// </summary>
    [Fact]
    public async Task AnUpdateBeforeTheHostWasLost_IsSaid_AndDoneOnce()
    {
        var clock = Passing();
        var (updated, held, asked, ends) = (false, true, 0, 0);
        const string Generation = "0123456789abcdef0123456789abcdef";
        var before = HostRunning("1.1.9", () => held ? ["77 501 dssharness host-hold " + Generation] : [], _ =>
        {
            held = false;
            return null;
        });
        var after = HostThat();

        using var fixture = new Fixture(
            PlatformId.Linux,
            respond: (connection, command) =>
            {
                if (HostResults.Carried(command) is { Kind: HostAgentRequestKind.Hold } && ends++ == 0)
                {
                    return HostResults.Failed(255, Reset);
                }

                if (HostResults.Carried(command) is { Kind: HostAgentRequestKind.Info } && asked++ == 0)
                {
                    return HostResults.Failed(255, Reset);
                }

                var answer = (updated ? after : before)(connection, command);
                updated |= Updates(command);

                return answer;
            },
            clock: clock);

        var report = await fixture.InspectAsync(HostId.Ssh(SshName));

        Assert.True(report.Available, report.Reason);
        Assert.Equal(["updated DssHarness 1.1.9 to 1.2.0, and it answers as 1.2.0", "lost the host twice (ask started-again)"], report.Actions);
        Assert.Equal([TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10)], clock.Waits);
        Assert.Single(fixture.Commands.Calls, call => Updates(call.Command));
    }

    /// <summary>Whether <paramref name="command"/> updates the tool installed on a host, and not the one put beside it to be tried.</summary>
    private static bool Updates(HostCommand command)
        => command.Arguments is ["tool", "update", ..] && !command.Arguments.Any(argument => argument.Contains("dssharness-trial", StringComparison.Ordinal));

    /// <summary>Two hosts lost at once wait beside each other: one wait of the schedule passes, and both have answered.</summary>
    [Fact]
    public async Task TwoHostsLostAtOnce_WaitBesideEachOther()
    {
        var clock = new TimerClock(HostOutages.Schedule);
        using var fixture = new Fixture(PlatformId.Linux, respond: HostThat(), clock: clock, second: true);
        fixture.Commands.ShellProbesFirst.Enqueue(HostResults.Failed(255, Reset));
        fixture.Commands.ShellProbesFirst.Enqueue(HostResults.Failed(255, Reset));

        var both = Task.WhenAll(fixture.InspectAsync(HostId.Ssh(SshName)), fixture.InspectAsync(HostId.Ssh(SecondName)));

        await clock.WaitingAsync(HostOutages.Schedule[0], count: 2).WaitAsync(TestBound.Hang, TestContext.Current.CancellationToken);
        await clock.AdvanceAsync(HostOutages.Schedule[0]);

        Assert.All(await both.WaitAsync(TestBound.Hang, TestContext.Current.CancellationToken), report => Assert.True(report.Available, report.Reason));
        Assert.Equal(HostOutages.Schedule[0], clock.Moved);
    }

    /// <summary>
    /// A host that answered, and could not look everywhere it was told to, gives the search's own
    /// reason - which running again does not change, so nothing tells the reader to.
    /// </summary>
    [Fact]
    public async Task AHostThatCouldNotLookEverywhereForDotnet_SaysWhy_AndSendsNobodyToRunAgain()
    {
        var host = HostThat(dotnet: Where.OffPath);

        using var fixture = new Fixture(
            PlatformId.Windows,
            respond: (connection, command) => command.Program == "pwd"
                ? HostResults.Failed(1, "pwd: cannot read")
                : host(connection, command));

        var report = await fixture.InspectAsync(HostId.Wsl(Distro));

        Assert.Contains("could not be established: 'dotnet' is not on the PATH there, and '~/.dotnet'", report.Reason, StringComparison.Ordinal);
        Assert.Contains("because its home directory could not be read", report.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain("run again", report.Reason, StringComparison.Ordinal);
    }

    /// <summary>
    /// A host that did not answer while its SDK was looked for leaves no reason of the search's own,
    /// and running again may well change that: the reader is told so.
    /// </summary>
    [Fact]
    public async Task AHostThatStoppedAnsweringWhileDotnetWasLookedFor_SaysToRunAgain()
    {
        var host = HostThat(dotnet: Where.OffPath);

        using var fixture = new Fixture(
            PlatformId.Windows,
            respond: (connection, command) => command.Program == "pwd"
                ? new ProcessResult(-1, string.Empty, string.Empty, TimeSpan.FromMinutes(2), TimedOut: true)
                : host(connection, command));

        var report = await fixture.InspectAsync(HostId.Wsl(Distro));

        Assert.Contains("the host did not answer when asked where 'dotnet' is; run again once it does", report.Reason, StringComparison.Ordinal);
    }

    /// <summary>
    /// A host whose transport would not start is one host that cannot take legs, in the transport's
    /// own words - whether it failed on the first command or part way through - never an end to the
    /// whole survey, which took every leg on every other host with it.
    /// </summary>
    [Fact]
    public async Task AHostWhoseTransportWouldNotStart_IsUnavailable_AndTheSurveyGoesOn()
    {
        using var atConnect = new Fixture(PlatformId.Windows, respond: (_, _) => throw HostResults.TransportWouldNotStart(HostId.Wsl(Distro)));

        var refused = await atConnect.InspectAsync(HostId.Wsl(Distro));

        Assert.False(refused.Available);
        Assert.Equal("'wsl' could not be started: The file cannot be accessed by the system.", refused.Reason);

        var host = HostThat();

        using var partWay = new Fixture(
            PlatformId.Windows,
            respond: (connection, command) => command.Arguments.Contains("--list-sdks")
                ? throw HostResults.TransportWouldNotStart(HostId.Wsl(Distro))
                : host(connection, command));

        var stopped = await partWay.InspectAsync(HostId.Wsl(Distro));

        Assert.False(stopped.Available);
        Assert.Equal("'wsl' could not be started: The file cannot be accessed by the system.", stopped.Reason);

        // And ssh, whose first command is the probe that learns its shell.
        using var ssh = new Fixture(PlatformId.Windows);
        ssh.Commands.ShellProbeRaises = HostResults.TransportWouldNotStart(HostId.Ssh(SshName));

        var unreached = await ssh.InspectAsync(HostId.Ssh(SshName));

        Assert.False(unreached.Available);
        Assert.Equal("'ssh' could not be started: The file cannot be accessed by the system.", unreached.Reason);
    }

    /// <summary>
    /// A program of the host's own that no command line sent there carries as its program - its dotnet off the PATH at a
    /// path holding a space, refused before anything is sent (HostCommandRunner's refusal) - leaves that host unavailable,
    /// the refusal its reason, whichever of the inspection's runs of it is refused: never thrown out of the inspection,
    /// which would end the survey of every other host. Red where the inspection lets it through (HostInspector's
    /// InspectRemoteAsync).
    /// </summary>
    [Theory]
    [InlineData("--list-sdks")]
    [InlineData("tool")]
    public async Task AHostProgramNoLineThereCarries_LeavesTheHostUnavailable_SayingWhy(string refusedAt)
    {
        const string Refusal = "'/opt/my dotnet/dotnet' could not be started on ssh build-box: it holds a character other than letters, digits and any "
            + "of '._-/=:+', which alone a command line sent there carries as they are, so no command line sent there starts it as its program; "
            + "move it to a path of letters, digits and any of '._-/:+' alone.";
        var host = HostThat();

        using var fixture = new Fixture(
            PlatformId.Windows,
            respond: (connection, command) => command.Arguments.FirstOrDefault() == refusedAt
                ? throw new ProgramStartException(command.Program, Refusal)
                : host(connection, command));

        var report = await fixture.InspectAsync(HostId.Ssh(SshName));

        Assert.Equal((false, Refusal), (report.Available, report.Reason));
        Assert.DoesNotContain(fixture.Commands.Calls, call => call.Command.Arguments.Contains(HostAgentProtocol.CommandName));
    }

    /// <summary>
    /// Two programs whose names differ only in case are two files on Linux, and the host's answer
    /// about both is kept whole: read into a map that ignored case, it was refused, and every leg on
    /// the host read as unavailable.
    /// </summary>
    [Fact]
    public async Task AnAnswerAboutProgramsDifferingOnlyInCase_KeepsBoth()
    {
        using var fixture = new Fixture(PlatformId.Windows, respond: HostThat(agent: _ => HostResults.Ok(JsonSerializer.Serialize(
            new HostAgentInfo
            {
                Version = Root.Version,
                AssemblySha256 = "roothash",
                Os = "linux",
                Processor = "x86_64",
                Programs = [new("cmake", ProgramFound.OnPath, "/usr/bin/cmake"), new("CMake", ProgramFound.Nowhere)],
                MemoryUnread = "its memory cannot be told",
            },
            HostAgentProtocol.JsonOptions))));

        var report = await fixture.InspectAsync(HostId.Wsl(Distro));

        Assert.True(report.Available, report.Reason);
        Assert.Equal(ProgramFound.OnPath, report.Programs["cmake"].Found);
        Assert.Equal(ProgramFound.Nowhere, report.Programs["CMake"].Found);
        Assert.Equal("its memory cannot be told", report.MemoryUnread);
    }

    [Fact]
    public async Task AnSdkOlderThanTheToolNeeds_IsNamed()
    {
        using var fixture = new Fixture(PlatformId.Windows, respond: HostThat(sdks: "8.0.414 [/usr/lib/dotnet/sdk]\n"));

        var report = await fixture.InspectAsync(HostId.Wsl(Distro));

        Assert.Equal($"DssHarness needs the .NET 11 SDK there, and it has 8.0.414; nothing was changed there: {InstallNet}", report.Reason);
        AssertToolUntouched(fixture);
    }

    private const string InstallNet =
        "install the .NET 11 SDK or newer (https://dotnet.microsoft.com/download) with the system's own installer, or in the directory DOTNET_ROOT names";

    /// <summary>
    /// A host whose first dotnet is older than the tool runs on - Homebrew's, ahead of the .NET installer's on a Mac - has the
    /// tool listed, tried and updated with the first after it that is new enough, by its path; one with none new enough is
    /// refused, naming every SDK it has.
    /// </summary>
    [Theory]
    [InlineData("11.0.101", null)]
    [InlineData("9.0.300", "DssHarness needs the .NET 11 SDK there, and it has 10.0.105, 9.0.300; nothing was changed there: " + InstallNet)]
    public async Task AHostWhoseFirstDotnetIsTooOld_IsUpdatedWithTheFirstNewEnough(string second, string? refused)
    {
        const string Second = "/usr/local/share/dotnet/dotnet";
        var host = HostThat(installed: "1.1.9", sdks: "10.0.105 [/opt/homebrew/dotnet/sdk]\n");
        using var fixture = new Fixture(PlatformId.Windows, respond: (connection, command) => command.Program switch
        {
            "ls" => HostResults.Ok(string.Join('\n', command.Arguments.Where(path => path is "/usr/bin/dotnet" or Second)) + "\n"),
            Second when command.Arguments[0] == "--list-sdks" => HostResults.Ok($"{second} [/usr/local/share/dotnet/sdk]\n"),
            Second => host(connection, command with { Program = "dotnet" }),
            _ => host(connection, command),
        });

        var report = await fixture.InspectAsync(HostId.Ssh(SshName));

        Assert.Equal((refused is null, refused ?? string.Empty), (report.Available, report.Reason ?? string.Empty));

        var tools = fixture.Commands.Calls.Where(call => call.Command.Arguments.FirstOrDefault() == "tool").Select(call => call.Command.Program).Distinct();
        Assert.Equal(refused is null ? [Second] : [], tools);
    }

    /// <summary>
    /// A release that does not start on a host - its program finds no .NET it runs on, though the dotnet that put it there has
    /// one in the home directory - replaces nothing there: refused in .NET's own words with what to install, and taken away.
    /// </summary>
    [Fact]
    public async Task AReleaseThatDoesNotStartOnAHost_ReplacesNothingThere()
    {
        using var fixture = new Fixture(PlatformId.Windows, respond: HostThat(
            installed: "1.1.9",
            started: HostResults.Failed(131, "You must install or update .NET to run this application.")));

        var report = await fixture.InspectAsync(HostId.Wsl(Distro));

        Assert.Equal(
            $"DssHarness 1.2.0 does not run there, so DssHarness 1.1.9 there was left as it is; {InstallNet} (exit 131): You must install or update .NET to run this application.",
            report.Reason);
        Assert.Single(fixture.Commands.Calls, call => call.Command.Arguments is ["tool", "uninstall", ..]);
        Assert.DoesNotContain(fixture.Commands.Calls, call => call.Command.Arguments.Contains("--global") && call.Command.Arguments.Contains("update"));
    }

    /// <summary>A release an SDK there is too old for is told by the file it names as not found, and replaces nothing.</summary>
    [Fact]
    public async Task AReleaseBuiltForANewerNetThanAHostsSdk_ReplacesNothingThere()
    {
        using var fixture = new Fixture(PlatformId.Windows, respond: HostThat(
            installed: "1.1.9",
            put: HostResults.Failed(1, "Settings file 'DotnetToolSettings.xml' was not found in the package.")));

        var report = await fixture.InspectAsync(HostId.Wsl(Distro));

        Assert.Equal($"DssHarness 1.2.0 is built for a newer .NET than the SDKs there, so DssHarness 1.1.9 there was left as it is: {InstallNet}", report.Reason);
        Assert.DoesNotContain(fixture.Commands.Calls, call => call.Command.Arguments.Contains("--global") && call.Command.Arguments.Contains("update"));
    }

    [Fact]
    public async Task AnSdkListingThatCannotBeRead_IsReportedAsUnreadable_RatherThanAsNoSdk()
    {
        using var fixture = new Fixture(PlatformId.Windows, respond: HostThat(sdks: "Welcome to .NET! Telemetry is collected.\n"));

        var report = await fixture.InspectAsync(HostId.Wsl(Distro));

        Assert.StartsWith("dotnet --list-sdks printed nothing this build can read as an SDK", report.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AHostWithoutTheTool_GetsThisMachinesVersionInstalled_ThenAnswers()
    {
        using var fixture = new Fixture(PlatformId.Windows, respond: HostThat(installed: null));

        var report = await fixture.InspectAsync(HostId.Wsl(Distro));

        Assert.True(report.Available, report.Reason);
        Assert.Equal(["installed DssHarness 1.2.0, and it answers as 1.2.0"], report.Actions);
        Assert.Equal(
            ["tool", "install", "--global", "DssHarness", "--version", "1.2.0", "--source", "https://api.nuget.org/v3/index.json"],
            fixture.Commands.Single("tool", "install").Arguments);
        Assert.Equal(".dotnet/tools/dssharness", report.Session?.ToolPath);
        Assert.Equal("linux", report.Os);
        Assert.Equal("x86_64", report.Processor);
    }

    [Fact]
    public async Task TheQuestionToTheHost_IsOneLine_WhoseInputStaysOpenUntilItIsAnswered()
    {
        using var fixture = new Fixture(PlatformId.Windows, respond: HostThat());

        var report = await fixture.InspectAsync(HostId.Wsl(Distro));

        Assert.True(report.Available, report.Reason);

        var question = fixture.Commands.Single(HostAgentProtocol.CommandName);
        Assert.True(question.HoldStandardInputOpen);
        Assert.Single(question.StandardInput.Read(), character => character == '\n');
        Assert.EndsWith("\n", question.StandardInput.Read(), StringComparison.Ordinal);

        // Every other probe is given no input, so none can take input meant for something else.
        Assert.All(
            fixture.Commands.Calls.Where(call => !ReferenceEquals(call.Command, question)),
            call => Assert.Equal(string.Empty, call.Command.StandardInput));
    }

    [Fact]
    public async Task AHostThatIsBehind_IsUpdated_AndNeverWithADowngradeAllowed()
    {
        using var fixture = new Fixture(PlatformId.Windows, respond: HostThat(installed: "1.1.9"));

        var report = await fixture.InspectAsync(HostId.Wsl(Distro));

        Assert.True(report.Available, report.Reason);
        Assert.Equal(["updated DssHarness 1.1.9 to 1.2.0, and it answers as 1.2.0"], report.Actions);

        // nuget.org is named as the only source, so no feed configured on the host can supply another
        // package under the same name.
        Assert.Equal(
            ["tool", "update", "--global", "DssHarness", "--version", "1.2.0", "--source", "https://api.nuget.org/v3/index.json"],
            fixture.Commands.Single("tool", "update", "--global").Arguments);

        // Put in a directory of its own there and started from it first, and taken away before the update.
        string[] trial = [".dotnet/dssharness-trial/1.2.0"];
        Assert.Equal(
            [
                $"dotnet tool update --tool-path {trial[0]} DssHarness --version 1.2.0 --source https://api.nuget.org/v3/index.json",
                $"{trial[0]}/dssharness --version",
                $"dotnet tool uninstall --tool-path {trial[0]} DssHarness",
                "dotnet tool update --global DssHarness --version 1.2.0 --source https://api.nuget.org/v3/index.json",
            ],
            fixture.Commands.Calls
                .Select(call => string.Join(' ', [call.Command.Program, .. call.Command.Arguments]))
                .Where(ran => ran.Contains("-trial", StringComparison.Ordinal) || ran.StartsWith("dotnet tool update", StringComparison.Ordinal)));
        Assert.DoesNotContain(fixture.Commands.Calls, call => call.Command.Arguments.Contains("--allow-downgrade"));
    }

    /// <summary>
    /// A host that is behind is not updated while a DssHarness is at work there, each named by its process and what it was
    /// asked and nothing else of its line - nor while the only one there is another user's hold, or one of a program kept
    /// under a path with a space, which nothing here can end - and a hold beside one at work is left standing.
    /// </summary>
    [Theory]
    [InlineData("pid 4242 (dssharness test)", "4242 501 dssharness test --input token=s3cret")]
    [InlineData("pid 4242", "4242 501 /Volumes/My Disk/dssharness")]
    [InlineData("pid 4242 (dssharness test)", "4242 501 dssharness test", "77 501 dssharness host-hold 0123456789abcdef0123456789abcdef")]
    [InlineData("pid 78 (dssharness host-hold)", "78 502 dssharness host-hold 0123456789abcdef0123456789abcdef")]
    public async Task AHostThatIsBehind_IsNotUpdated_WhileDssHarnessWorksThere_EachNamed(string named, params string[] running)
    {
        var asked = new List<string>();
        using var fixture = new Fixture(PlatformId.Windows, respond: HostRunning("1.1.9", () => running, line =>
        {
            asked.Add(line);
            return null;
        }));

        var report = await fixture.InspectAsync(HostId.Wsl(Distro));

        Assert.Equal($"DssHarness is running there ({named}), so it was not updated to 1.2.0; run again once it has finished", report.Reason);
        Assert.Empty(asked);
        AssertToolUntouched(fixture);
    }

    /// <summary>
    /// A host that is behind, whose only DssHarness running is the hold a command left there, has the hold ended through
    /// its own DssHarness, of a version that speaks an older protocol, waits until the hold's process has gone, however
    /// many looks that takes, and is updated. Measured: the end was asked in this build's own protocol, which every host
    /// behind refuses unread, so each command was turned away from the host, as though a run were going on there, until
    /// the hold's hours were up.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AHostThatIsBehind_WhoseOnlyDssHarnessIsAHold_HasItEndedInItsOwnVersion_AndIsUpdatedOnceItHasGone(bool replaced)
    {
        const string First = "77 501 /Users/a b/.dotnet/tools/dssharness host-hold 0123456789abcdef0123456789abcdef";
        const string Second = "79 501 dssharness host-hold fedcba9876543210fedcba9876543210";
        var asked = 0;
        var looks = 0;
        var second = false;

        // Its process goes on for five looks once its state is gone; or, meanwhile, another machine's command leaves
        // a hold of its own, which is ended in its turn.
        using var fixture = new Fixture(PlatformId.Windows, respond: HostRunning(
            "1.1.9",
            () => asked == 0 ? [First] : ++looks <= 5 ? [First] : replaced && !second ? [Second] : [],
            _ =>
            {
                asked++;
                second = looks > 5;
                return null;
            }));

        var report = await fixture.InspectAsync(HostId.Ssh(SshName));

        Assert.True(report.Available, report.Reason);
        Assert.InRange(asked, replaced ? 2 : 1, int.MaxValue);
        Assert.Equal(["updated DssHarness 1.1.9 to 1.2.0, and it answers as 1.2.0"], report.Actions);
    }

    /// <summary>
    /// A host whose release says a hold ended though it could not remove its file - 0.7.3 and those before it do - is asked
    /// again at each look, so a file held for a moment costs one look more. One that stands past them is waited for, and said:
    /// when it ends by itself, as its file there says, and what ends it by hand - or what ends it alone where that file could not
    /// be read, which ends no wait.
    /// </summary>
    [Theory]
    [InlineData(2, "linux", false)]
    [InlineData(5, "linux", false)]
    [InlineData(5, "macos", false)]
    [InlineData(5, "macos", true)]
    public async Task AHoldSaidEndedThatStands_IsAskedAgain_AndSaidWithWhenItEndsAndHowToEndIt(int endsAt, string os, bool unread)
    {
        const string Generation = "0123456789abcdef0123456789abcdef";
        var asked = 0;
        var host = HostRunning("1.1.9", () => asked >= endsAt ? [] : ["77 501 dssharness host-hold " + Generation], _ =>
        {
            asked++;
            return null;
        }, answeredOs: os);
        var said = new StringWriter();
        using var fixture = new Fixture(
            PlatformId.Windows,
            respond: (connection, command) => command.Program == "sh" && command.StandardInput.Read().Contains("hold-awake.json", StringComparison.Ordinal)
                ? unread ? throw HostResults.TransportWouldNotStart(connection.Host) : HostResults.Ok($$"""{"generation":"{{Generation}}","until":"2026-12-25T05:39:54+00:00","keepAwake":["caffeinate"],"environment":{},"programDirectories":[]}""")
                : host(connection, command),
            output: new ConsoleHarnessOutput(said, said, verbose: false));

        var report = await fixture.InspectAsync(HostId.Ssh(SshName));

        Assert.True(report.Available, report.Reason);
        Assert.Equal(endsAt, asked);
        Assert.Equal(
            endsAt > 3
                ?
                [
                    $"dssharness: {HostId.Ssh(SshName)}: waits for pid 77 (dssharness host-hold), which keeps it awake between commands, to end: "
                    + (unread ? "its hold was ended, and it goes on" : "its file 'hold-awake.json' could not be removed there, so it ends by itself at 2026-12-25 05:39:54 UTC")
                    + "; to end it now, run 'kill 77' there",
                ]
                : [],
            said.ToString().Split(said.NewLine, StringSplitOptions.RemoveEmptyEntries).Where(sentence => sentence.Contains("pid 77", StringComparison.Ordinal)));
    }

    /// <summary>Windows says whose each process is, and its line: this one's own, asked of the machine itself.</summary>
    [Fact]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public async Task AWindowsMachine_TellsWhoseEachProcessIs()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows PowerShell stands on Windows alone.");

        var asked = await new HarnessFactory().ProcessRunner.RunAsync(
            new ProcessRequest { FileName = WindowsHostProcesses.Program, Arguments = WindowsHostProcesses.Asking(Path.GetFileName(Environment.ProcessPath)!) },
            TestContext.Current.CancellationToken);

        Assert.True(asked.Succeeded, asked.StandardError);
        var (process, own) = Assert.Single(WindowsHostProcesses.Read(asked.StandardOutput), one => one.Process.Id == Environment.ProcessId);
        Assert.True(own);
        Assert.NotNull(process.CommandLine);
    }

    /// <summary>A hold the host could not end keeps it from the update, said with why, rather than waited for.</summary>
    [Fact]
    public async Task AHoldTheHostCannotEnd_KeepsItFromTheUpdate_SaidWithWhy()
    {
        using var fixture = new Fixture(PlatformId.Windows, respond: HostRunning(
            "1.1.9",
            () => ["77 501 dssharness host-hold 0123456789abcdef0123456789abcdef"],
            _ => "the hold here could not be ended: access is denied"));

        var report = await fixture.InspectAsync(HostId.Ssh(SshName));

        Assert.Equal(
            "pid 77 (dssharness host-hold) keeps it awake between commands and could not be ended, so DssHarness there was not updated "
            + "to 1.2.0: the hold here could not be ended: access is denied",
            report.Reason);
        AssertToolUntouched(fixture);
    }

    /// <summary>
    /// A Windows host's processes are read with their command lines by the reading this tool makes of its own machine, so a
    /// hold there is told from a command at work too; one whose line that user is not shown is a command at work.
    /// </summary>
    [Theory]
    [InlineData("own", "\"C:\\Users\\a b\\.dotnet\\tools\\dssharness.exe\" host-hold 0123456789abcdef0123456789abcdef", null)]
    [InlineData("other", "dssharness.exe host-hold 0123456789abcdef0123456789abcdef", "DssHarness is running there (pid 77 (dssharness host-hold)), so it was not updated to 1.2.0; run again once it has finished")]
    [InlineData("other", "", "DssHarness is running there (pid 77), so it was not updated to 1.2.0; run again once it has finished")]
    public async Task AWindowsHostsHold_IsToldByItsUserAndItsCommandLine_AndEnded(string whose, string line, string? reason)
    {
        var ended = false;
        var host = HostRunning("1.1.9", () => [], _ =>
        {
            ended = true;
            return null;
        }, answeredOs: "windows", sdks: "11.0.100 [C:\\Program Files\\dotnet\\sdk]\n");

        using var fixture = new Fixture(PlatformId.Linux, respond: (connection, command) => command.Program switch
        {
            "tasklist" => HostResults.Ok("\"dssharness.exe\",\"77\",\"Services\",\"0\",\"9 K\"\r\n"),
            "powershell" => HostResults.Ok(ended ? "\r\n" : $"77\u001f{whose}\u001f{line}\r\n"),
            _ => host(connection, command),
        });
        fixture.Commands.ShellProbe = HostResults.Ok("C:\\WINDOWS\\system32\\cmd.exe C:\\WINDOWS\\system32\\cmd.exe\r\n");

        var report = await fixture.InspectAsync(HostId.Ssh(SshName));

        Assert.Equal(reason, report.Reason);
        Assert.Equal(reason is null, ended);
    }

    /// <summary>
    /// An update is said with whether the host then answered as the build it was updated to, and what stopped
    /// it answering is said as coming after the update: a host that stopped answering, one whose transport would
    /// no longer start, and one whose DssHarness still answers as the version before. Measured: an update said
    /// alone, beside every leg on that host warned that DssHarness there did not answer, left a reader unable to
    /// tell which version it runs.
    /// </summary>
    [Theory]
    [InlineData("stopped", "the host was lost 4 times - ssh build-box did not answer: the host could not be reached: ssh said Connection timed out during banner exchange;")]
    [InlineData("unstarted", "'ssh' could not be started: The file cannot be accessed by the system.")]
    [InlineData("behind", "DssHarness there reports 1.1.9, and 1.2.0 was expected")]
    public async Task AnUpdate_SaysWhetherTheHostThenAnsweredAsThatBuild_AndWhatStoppedItAfter(string after, string why)
    {
        using var fixture = new Fixture(PlatformId.Windows, respond: HostThat(installed: "1.1.9", agent: _ => after switch
        {
            "stopped" => HostResults.Failed(255, "Connection timed out during banner exchange\r\nConnection to host.invalid port 2222 timed out\r\n"),
            "unstarted" => throw HostResults.TransportWouldNotStart(HostId.Ssh(SshName)),
            _ => HostResults.Ok(JsonSerializer.Serialize(
                new HostAgentInfo { Version = "1.1.9", AssemblySha256 = "oldhash", Os = "linux", Processor = "x86_64" },
                HostAgentProtocol.JsonOptions)),
        }), clock: Passing());

        var report = await fixture.InspectAsync(HostId.Ssh(SshName));

        Assert.False(report.Available);
        Assert.Equal(["updated DssHarness 1.1.9 to 1.2.0, and it has not answered as 1.2.0 since"], report.Actions);
        Assert.StartsWith($"updated DssHarness 1.1.9 to 1.2.0, then {why}", report.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AHostThatIsBehind_IsNotUpdated_WhenItsProcessesCannotBeListed()
    {
        // Read as "nothing is running", a listing that failed would replace a tool in the middle of a run.
        using var fixture = new Fixture(
            PlatformId.Windows,
            respond: HostThat(installed: "1.1.9", listProcesses: HostResults.Failed(127, "ps: command not found")));

        var report = await fixture.InspectAsync(HostId.Wsl(Distro));

        Assert.Contains("its running processes could not be listed", report.Reason, StringComparison.Ordinal);
        AssertToolUntouched(fixture);
    }

    [Fact]
    public async Task AToolListThatCannotBeRead_IsReported_AndNothingIsInstalled()
    {
        // Read as "not installed", it would install over a tool that may be newer, and skip the refusal.
        using var fixture = new Fixture(PlatformId.Windows, respond: HostThat(toolList: HostResults.Ok("Tool list failed\n")));

        var report = await fixture.InspectAsync(HostId.Wsl(Distro));

        Assert.Contains("its global .NET tools could not be listed", report.Reason, StringComparison.Ordinal);
        AssertToolUntouched(fixture);
    }

    [Fact]
    public async Task AnInstalledVersionThatCannotBeCompared_IsReported_AndNothingIsInstalled()
    {
        using var fixture = new Fixture(PlatformId.Windows, respond: HostThat(installed: "latest"));

        var report = await fixture.InspectAsync(HostId.Wsl(Distro));

        Assert.Contains("DssHarness latest there cannot be compared with 1.2.0 here", report.Reason, StringComparison.Ordinal);
        AssertToolUntouched(fixture);
    }

    [Fact]
    public async Task AHostOnThisVersion_IsLeftAlone_EvenWhileDssHarnessRunsThere()
    {
        using var fixture = new Fixture(PlatformId.Windows, respond: HostThat(installed: "1.2.0", processes: "DssHarness\n"));

        var report = await fixture.InspectAsync(HostId.Wsl(Distro));

        Assert.True(report.Available, report.Reason);
        Assert.Empty(report.Actions);
        AssertToolUntouched(fixture);
        Assert.DoesNotContain(fixture.Commands.Calls, call => call.Command.Program is "ps" or "tasklist");
    }

    [Fact]
    public async Task AHostThatIsAhead_StopsEverything_WithTheCommandThatUpdatesThisMachine()
    {
        using var fixture = new Fixture(PlatformId.Windows, respond: HostThat(installed: "1.3.0"));

        var exception = await Assert.ThrowsAsync<HarnessException>(() => fixture.InspectAsync(HostId.Wsl(Distro)));

        Assert.Equal(HarnessExit.Refused, exception.ExitCode);
        // Through the one door a machine's own tool is updated by, never a bare update typed beside whatever is running.
        Assert.EndsWith(
            "Versions only move up, so update this machine first, once no DssHarness runs on it: "
            + "dotnet tool exec DssHarness --yes --no-http-cache --source https://api.nuget.org/v3/index.json -- update-tool",
            exception.Message,
            StringComparison.Ordinal);
        AssertToolUntouched(fixture);
    }

    [Fact]
    public async Task AHostWithADifferentBuildOfTheSameVersion_IsUnavailable()
    {
        // A build from source reports the same version as the published package; only its bytes differ.
        using var fixture = new Fixture(PlatformId.Windows, respond: HostThat(installed: "1.2.0", answeredHash: "otherhash"));

        var report = await fixture.InspectAsync(HostId.Wsl(Distro));

        Assert.Contains("is a different build from this machine's", report.Reason, StringComparison.Ordinal);
        Assert.Null(report.Session);
    }

    [Fact]
    public async Task ADifferentBuild_IsReportedAsThat_ThoughItsAnswerHasFieldsThisBuildDoesNotKnow()
    {
        // Identified before the rest of the answer is read, so a build that answers in another shape still gets the remedy.
        using var fixture = new Fixture(
            PlatformId.Windows,
            respond: HostThat(agent: _ => HostResults.Ok("""{"version":"1.2.0","assemblySha256":"otherhash","os":"linux","processor":"x86_64","addedLater":true}""")));

        var report = await fixture.InspectAsync(HostId.Wsl(Distro));

        Assert.Contains("is a different build from this machine's", report.Reason, StringComparison.Ordinal);
    }

    /// <summary>
    /// A program in this build's answer that says nothing of what its look found is refused with the answer, never read as
    /// found on the PATH - the first of what a look answers (<see cref="ProgramFound"/>), which no look made it. Red where an
    /// answer's program may leave out what was found.
    /// </summary>
    [Fact]
    public async Task AProgramInThisBuildsAnswer_SayingNothingOfWhatWasFound_IsRefusedWithIt_NeverReadAsThere()
    {
        using var fixture = new Fixture(
            PlatformId.Windows,
            respond: HostThat(agent: _ => HostResults.Ok(
                """{"version":"1.2.0","assemblySha256":"roothash","os":"linux","processor":"x86_64","programs":[{"program":"cmake"}]}""")));

        var report = await fixture.InspectAsync(HostId.Wsl(Distro));

        Assert.False(report.Available);
        Assert.Contains("answered in a form this build cannot read", report.Reason, StringComparison.Ordinal);
        Assert.Empty(report.Programs);
    }

    /// <summary>
    /// A host's room measured with its free or whole bytes below none - or with no disk at all - is refused as it is read,
    /// naming the count, as an answer this build cannot read, which leaves the host unavailable, never a room read as
    /// negative and weighed: the room a build directory is on as the room the host is on. Red where a measured room's
    /// counts are not held to none or more: the host read as available.
    /// </summary>
    /// <param name="room">The room answered, as the host's answer writes it.</param>
    /// <param name="expected">What the refusal says of it.</param>
    [Theory]
    [InlineData("""{"kind":"measured","disk":{"freeBytes":-1,"totalBytes":2,"filesystem":"/"}}""", "A filesystem's free room was answered holding -1 bytes, which no filesystem's free room does.")]
    [InlineData("""{"kind":"measured","disk":{"freeBytes":1,"totalBytes":-2,"filesystem":"/"}}""", "A filesystem was answered holding -2 bytes, which no filesystem does.")]
    [InlineData("""{"kind":"measured"}""", "A measure of a filesystem's room was answered with its 'disk' as none.")]
    public async Task AHostsRoomMeasuredBelowNone_IsRefusedAsItIsRead_LeavingTheHostUnavailable(string room, string expected)
    {
        foreach (var answer in new[]
        {
            $$"""{"version":"1.2.0","assemblySha256":"roothash","os":"linux","processor":"x86_64","space":{{room}}}""",
            $$"""{"version":"1.2.0","assemblySha256":"roothash","os":"linux","processor":"x86_64","builds":[{"path":"~/b","exists":true,"room":{{room}}}]}""",
        })
        {
            using var fixture = new Fixture(PlatformId.Windows, respond: HostThat(agent: _ => HostResults.Ok(answer)));

            var report = await fixture.InspectAsync(HostId.Wsl(Distro));

            Assert.False(report.Available);
            Assert.EndsWith($"answered in a form this build cannot read: {expected}", report.Reason, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// A host's description whose list or map - its programs, its build directories, its emulators - or a member of one is
    /// answered as none, or whose build directory's path or room is answered as none or left out, is one no build of this
    /// tool gives: refused as it is read by the protocol's one strict reading (<see cref="HostAgentProtocol.JsonOptions"/>:
    /// a list's member by its non-null lists, a map's by its maps, any other member by its nullable annotations, and a
    /// member every build writes left out by its required members) - an answer this build cannot read that leaves the host
    /// unavailable, said with where it stands in the answer as a file's refusal is (<see cref="DssHarness.Core.Json.JsonRefusal.Said"/>), never
    /// read as a defect (70) where a member of it is read; and so is a build directory whose record is answered holding
    /// fewer bytes than none, never weighed as room a build gives back. Red where the description was taken as answered:
    /// the inspection ended as a defect, or the host read as available; where the refusal did not say where it stands; and
    /// where a path left out was read as none.
    /// </summary>
    /// <param name="member">The member answered, as the host's answer writes it.</param>
    /// <param name="expected">What the refusal says of it, whole.</param>
    [Theory]
    [InlineData("\"programs\":null", "'programs' is null; give it a value or remove it (at $.programs, line 1)")]
    [InlineData("\"programs\":[null]", "Item 0 of a list is null; a list in this file cannot contain null. (at $.programs[0], line 1)")]
    [InlineData("\"builds\":[null]", "Item 0 of a list is null; a list in this file cannot contain null. (at $.builds[0], line 1)")]
    [InlineData("\"builds\":[{\"path\":\"~/b\",\"exists\":true,\"room\":null}]", "'room' is null; give it a value or remove it (at $.builds[0].room, line 1)")]
    [InlineData("\"builds\":[{\"path\":\"~/b\",\"exists\":true}]", "what must be given is missing: 'room' (at $.builds[0], line 1)")]
    [InlineData("\"builds\":[{\"exists\":true,\"room\":{\"kind\":\"measured\",\"disk\":{\"freeBytes\":1,\"totalBytes\":2,\"filesystem\":\"/\"}}}]", "what must be given is missing: 'path' (at $.builds[0], line 1)")]
    [InlineData("\"emulators\":{\"qemu\":null}", "'qemu' is null; give it a value or remove it. (at $.emulators.qemu, line 1)")]
    [InlineData("\"builds\":[{\"path\":\"~/b\",\"exists\":true,\"recordedBytes\":-1,\"room\":{\"kind\":\"measured\",\"disk\":{\"freeBytes\":1,\"totalBytes\":2,\"filesystem\":\"/\"}}}]", "A build directory was answered holding -1 bytes, which no build directory does.")]
    [InlineData("\"inDeveloperEnvironments\":[{\"name\":\"vs\",\"processor\":\"x86_64\",\"programs\":[null]}]", "Item 0 of a list is null; a list in this file cannot contain null. (at $.inDeveloperEnvironments[0].programs[0], line 1)")]
    public async Task AHostsDescriptionWithAMemberOfNone_IsRefusedAsItIsRead_LeavingTheHostUnavailable(string member, string expected)
    {
        const string Unreadable = "answered in a form this build cannot read: ";

        using var fixture = new Fixture(
            PlatformId.Windows,
            respond: HostThat(agent: _ => HostResults.Ok($$"""{"version":"1.2.0","assemblySha256":"roothash","os":"linux","processor":"x86_64",{{member}}}""")));

        var report = await fixture.InspectAsync(HostId.Wsl(Distro));
        var reason = report.Reason ?? string.Empty;

        Assert.False(report.Available);
        Assert.Contains(Unreadable, reason, StringComparison.Ordinal);

        Assert.Equal(expected, reason[(reason.IndexOf(Unreadable, StringComparison.Ordinal) + Unreadable.Length)..]);
    }

    /// <summary>
    /// A build directory's recorded bytes are set only as it is made, where they are checked, so no copy of one made with
    /// <c>with</c> holds bytes below none past that check. Red where the member took an init of its own.
    /// </summary>
    [Fact]
    public void ABuildDirectorysRecordedBytes_AreSetOnlyAsItIsMade()
        => Assert.Null(typeof(BuildDirectoryRoom).GetProperty(nameof(BuildDirectoryRoom.RecordedBytes))!.SetMethod);

    [Fact]
    public async Task AnAnswerFromThisBuild_ThatCannotBeRead_IsReportedAsUnreadable()
    {
        using var fixture = new Fixture(
            PlatformId.Windows,
            respond: HostThat(agent: _ => HostResults.Ok("""{"version":"1.2.0","assemblySha256":"roothash","os":"linux","processor":"x86_64","addedLater":true}""")));

        var report = await fixture.InspectAsync(HostId.Wsl(Distro));

        Assert.Contains("answered in a form this build cannot read", report.Reason, StringComparison.Ordinal);
        Assert.Null(report.Session);
    }

    [Theory]
    [InlineData("""{"version":"1.1.9","assemblySha256":"roothash","os":"linux","processor":"x86_64"}""", "DssHarness there reports 1.1.9, and 1.2.0 was expected")]
    [InlineData("Segmentation fault", "answered with no document")]
    public async Task AnAnswerThatIsNotFromThisBuild_LeavesTheHostUnavailable(string answer, string expected)
    {
        using var fixture = new Fixture(PlatformId.Windows, respond: HostThat(agent: _ => HostResults.Ok(answer)));

        var report = await fixture.InspectAsync(HostId.Wsl(Distro));

        Assert.Contains(expected, report.Reason, StringComparison.Ordinal);
        Assert.Null(report.Session);
    }

    [Fact]
    public async Task EmulatorsTravelToTheHost_AndWhatItFoundComesBack()
    {
        var emulators = new Dictionary<string, EmulatorConfig>(StringComparer.OrdinalIgnoreCase)
        {
            ["qemu-arm64"] = new()
            {
                HostOs = "linux",
                HostProcessor = "x86_64",
                Processor = "arm64",
                Witness = new EmulatorWitness { Command = ["/opt/arm64/uname"], Pattern = "aarch64" },
            },
        };

        using var fixture = new Fixture(PlatformId.Windows, respond: HostThat(agent: command =>
        {
            var request = JsonSerializer.Deserialize<HostAgentRequest>(command.StandardInput.Read(), HostAgentProtocol.JsonOptions);

            var checks = request!.Emulators.Keys.ToDictionary(
                name => name,
                _ => new EmulatorCheck(true, null, "aarch64"),
                StringComparer.OrdinalIgnoreCase);

            return HostResults.Ok(JsonSerializer.Serialize(
                new HostAgentInfo { Version = Root.Version, AssemblySha256 = Root.AssemblySha256, Os = "linux", Processor = "x86_64", Emulators = checks },
                HostAgentProtocol.JsonOptions));
        }));

        var report = await fixture.InspectAsync(HostId.Wsl(Distro), emulators);

        Assert.True(report.Available, report.Reason);
        Assert.True(report.Emulators["QEMU-ARM64"].Available);
    }

    /// <summary>
    /// A host that sleeps, given a window, is looked up again until its name answers, and connected to again
    /// until a connection is taken: it is reached, and its report says how long it took to wake.
    /// </summary>
    [Fact]
    public async Task AHostGivenAWindow_IsWaitedForUntilItWakes_AndSaysHowLongItTook()
    {
        var wakeLookup = new WakingLookup(answersOnCall: 2);

        using var fixture = new Fixture(PlatformId.Windows, respond: HostThat(), resolves: false, wakeWaitSeconds: 30, wakeLookup: wakeLookup);
        fixture.Commands.ShellProbesFirst.Enqueue(HostResults.Failed(HostProbes.SshFailed, "ssh: connect to host host.invalid port 2222: Connection refused\n"));

        var report = await fixture.InspectAsync(HostId.Ssh(SshName));

        Assert.True(report.Available, report.Reason);
        Assert.Equal(2, wakeLookup.Calls);
        Assert.Contains(report.Actions, action => action.StartsWith("answered after ", StringComparison.Ordinal)
            && action.EndsWith("(4 lookup(s) of its name, 2 connection attempt(s))", StringComparison.Ordinal));
    }

    /// <summary>
    /// A host whose window runs out is refused naming the window it was given; asked for again in the same
    /// command, it is refused at once, rather than waited for again by every leg placed there. A host given no
    /// window is looked up as every host is, and asked nothing more.
    /// </summary>
    [Fact]
    public async Task AHostWhoseWindowRunsOut_IsRefusedNamingIt_AndIsNotWaitedForAgain()
    {
        var clock = new ManualClock();
        var wakeLookup = new WakingLookup(answersOnCall: int.MaxValue, looked: () => clock.Advance(TimeSpan.FromSeconds(1)));

        using var fixture = new Fixture(PlatformId.Windows, respond: HostThat(), resolves: false, wakeWaitSeconds: 1, wakeLookup: wakeLookup, wakeClock: clock);

        var report = await fixture.InspectAsync(HostId.Ssh(SshName));
        var calls = wakeLookup.Calls;
        var again = await fixture.InspectAsync(HostId.Ssh(SshName));

        Assert.False(report.Available);
        Assert.Contains("over the 1 seconds wakeWaitSeconds gives it to wake", report.Reason, StringComparison.Ordinal);
        Assert.Equal(1, calls);
        Assert.Equal(report.Reason, again.Reason);
        Assert.Equal(calls, wakeLookup.Calls);

        using var unwaited = new Fixture(PlatformId.Windows, respond: HostThat(), resolves: false, wakeLookup: wakeLookup);
        var plain = await unwaited.InspectAsync(HostId.Ssh(SshName));

        Assert.DoesNotContain("wakeWaitSeconds", plain.Reason, StringComparison.Ordinal);
        Assert.Equal(calls, wakeLookup.Calls);
    }

    /// <summary>
    /// A host whose name answers but whose connections go untaken for the whole window - or are taken by
    /// something that never says it is an ssh server, as a sleeping host's are - is refused naming the window,
    /// and, asked for again in the same command, refused at once rather than connected to again. On a clock each wait
    /// between tries moves: a connection at once and one after each tenth of the window's second but the last, however
    /// loaded the machine is.
    /// </summary>
    [Theory]
    [InlineData("ssh: connect to host host.invalid port 2222: Connection refused\n")]
    [InlineData("Connection timed out during banner exchange\nConnection to host.invalid port 2222 timed out\n")]
    public async Task AHostWhoseConnectionsGoUntakenForTheWindow_IsRefusedNamingIt_AndIsNotTriedAgain(string said)
    {
        using var fixture = new Fixture(PlatformId.Windows, respond: HostThat(), wakeWaitSeconds: 1, wakePoll: TimeSpan.FromMilliseconds(100), wakeClock: new JumpingClock());
        fixture.Commands.ShellProbe = HostResults.Failed(HostProbes.SshFailed, said);

        var report = await fixture.InspectAsync(HostId.Ssh(SshName));
        var probes = fixture.Commands.ShellProbes.Count;
        var again = await fixture.InspectAsync(HostId.Ssh(SshName));

        Assert.False(report.Available);
        Assert.Equal(10, probes);

        // Each connection the window made is a try, said by its count's word.
        Assert.Contains($"; tried {ReportText.Times(probes)} over the 1 seconds wakeWaitSeconds gives it to wake", report.Reason, StringComparison.Ordinal);
        Assert.Equal(report.Reason, again.Reason);
        Assert.Equal(probes, fixture.Commands.ShellProbes.Count);
    }

    /// <summary>
    /// An ssh host that asks to be held awake between commands is held once it has been reached, with its
    /// keepAwake and its seconds, as the command ends; one that could not be reached is asked nothing.
    /// </summary>
    [Fact]
    public async Task AReachedHostThatAsksForAHold_IsHeldAsTheCommandEnds_AndOneNeverReachedIsNot()
    {
        var holds = new List<HostAgentRequest>();

        using var fixture = new Fixture(PlatformId.Windows, respond: HostThat(agent: command =>
        {
            var request = JsonSerializer.Deserialize<HostAgentRequest>(command.StandardInput.Read(), HostAgentProtocol.JsonOptions)!;

            if (request.Kind != HostAgentRequestKind.Hold)
            {
                return HostResults.Ok(JsonSerializer.Serialize(
                    new HostAgentInfo { Version = Root.Version, AssemblySha256 = Root.AssemblySha256, Os = "linux", Processor = "x86_64" },
                    HostAgentProtocol.JsonOptions));
            }

            holds.Add(request);
            command.OnErrorLine?.Invoke(HostAgentProtocol.CompletionLine(request.Nonce!, HarnessExit.Success));
            return HostResults.Ok(string.Empty);
        }), holdAwakeSeconds: 600);

        var report = await fixture.InspectAsync(HostId.Ssh(SshName));
        await fixture.Holds.LeaveHoldsAsync("test", TestContext.Current.CancellationToken);

        Assert.True(report.Available, report.Reason);
        var hold = Assert.Single(holds);
        Assert.Equal(600, hold.HoldAwakeSeconds);
        Assert.Equal(["caffeinate", "-w", "{pid}"], hold.KeepAwake);

        using var unreached = new Fixture(PlatformId.Windows, respond: HostThat(), resolves: false, holdAwakeSeconds: 600);
        await unreached.InspectAsync(HostId.Ssh(SshName));
        await unreached.Holds.LeaveHoldsAsync("test", TestContext.Current.CancellationToken);

        Assert.DoesNotContain(unreached.Commands.Calls, call => call.Command.StandardInput.Read().Contains("\"hold\"", StringComparison.Ordinal));
    }

    /// <summary>A name that answers from a given lookup on, each lookup doing what it is told to, such as taking time on the test's clock.</summary>
    private sealed class WakingLookup(int answersOnCall, Action? looked = null) : INameLookup
    {
        public int Calls { get; private set; }

        public Task<IReadOnlyList<string>> LookupAsync(string name, CancellationToken cancellationToken = default)
        {
            Calls++;
            looked?.Invoke();

            return Task.FromResult<IReadOnlyList<string>>(Calls >= answersOnCall ? ["192.0.2.7"] : []);
        }
    }

    /// <summary>
    /// What a host is asked about the room on it travels to it as asked, and what it answers - the room where
    /// its copies are kept, each build directory's record and room, and the held runs it keeps with who asked each - comes
    /// back on its report.
    /// </summary>
    [Fact]
    public async Task TheRoomAHostIsAskedAbout_TravelsToIt_AndWhatItAnswersComesBack()
    {
        HostAgentRequest? asked = null;
        var disk = new DiskSpace(3L << 30, 48L << 30, "/");

        using var fixture = new Fixture(PlatformId.Windows, respond: HostThat(agent: command =>
        {
            asked = JsonSerializer.Deserialize<HostAgentRequest>(command.StandardInput.Read(), HostAgentProtocol.JsonOptions);

            return HostResults.Ok(JsonSerializer.Serialize(
                new HostAgentInfo
                {
                    Version = Root.Version,
                    AssemblySha256 = Root.AssemblySha256,
                    Os = "linux",
                    Processor = "x86_64",
                    Space = new RoomReading.Measured(disk),
                    Builds = [new BuildDirectoryRoom("~/repo/build/x86_64-gcc-debug", true, 4096, new RoomReading.Measured(disk))],
                    Held = [new HostHeldRunAsked("n-1", new HostRunAsker("this-machine", 7001, "stamp-7001"))],
                },
                HostAgentProtocol.JsonOptions));
        }));

        var report = await fixture.InspectAsync(HostId.Wsl(Distro), room: new RoomQuestions("~/repo", ["~/repo/build/x86_64-gcc-debug"]));

        Assert.True(report.Available, report.Reason);
        Assert.Equal("~/repo", asked!.SpaceAt);
        Assert.Equal(["~/repo/build/x86_64-gcc-debug"], asked.Builds);
        Assert.Equal(new RoomReading.Measured(disk), report.Space);
        Assert.Equal(new ReportedBuildRoom("~/repo/build/x86_64-gcc-debug", true, 4096, new RoomReading.Measured(disk)), Assert.Single(report.Builds));
        Assert.Equal([new HostHeldRunAsked("n-1", new HostRunAsker("this-machine", 7001, "stamp-7001"))], report.Held);
    }

    /// <summary>
    /// A host whose room - where its copies are kept, or where any build directory is, beside rooms it told - leads past a
    /// place its walk could not see past carries that place in its answer, and it is raised here, naming the place as the
    /// host spelt it: never a host whose room could not be measured, admitted or turned away by a room nobody read.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(1)]
    public async Task AHostsRoomUntoldPastAPlace_IsRaisedHere_NamingThePlace(int? build)
    {
        var untold = new UntoldPlace("~/repo", "~/locked", "is a directory this process may not look in");
        var told = new RoomReading.Measured(new DiskSpace(1L << 30, 2L << 30, "/"));
        string[] builds = ["~/repo/build/a", "~/repo/build/b"];

        using var fixture = new Fixture(PlatformId.Windows, respond: HostThat(agent: _ => HostResults.Ok(JsonSerializer.Serialize(
            new HostAgentInfo
            {
                Version = Root.Version,
                AssemblySha256 = Root.AssemblySha256,
                Os = "linux",
                Processor = "x86_64",
                Space = build is null ? new RoomReading.Untold(untold) : told,
                Builds = [.. builds.Select((path, index) => new BuildDirectoryRoom(path, false, null, index == build ? new RoomReading.Untold(untold) : told))],
            },
            HostAgentProtocol.JsonOptions))));

        var raised = await Assert.ThrowsAsync<UntoldPathException>(
            () => fixture.InspectAsync(HostId.Ssh(SshName), room: new RoomQuestions("~/repo", builds)));

        Assert.Equal("Where '~/repo' leads cannot be told past '~/locked', which is a directory this process may not look in.", raised.Message);
    }

    /// <summary>
    /// The directory WSL registers for a distribution's disk is read without the prefix it sometimes writes, as every device
    /// prefix is: a drive's or a share's path by either separator; one naming neither is kept as it was registered.
    /// </summary>
    [Theory]
    [InlineData(@"\\?\C:\Users\me\AppData\Local\Docker\wsl\main", @"C:\Users\me\AppData\Local\Docker\wsl\main")]
    [InlineData(@"C:\Users\me\AppData\Local\Packages\Ubuntu\LocalState", @"C:\Users\me\AppData\Local\Packages\Ubuntu\LocalState")]
    [InlineData(@"\\?\UNC\machine.invalid\share\wsl", @"\\machine.invalid\share\wsl")]
    [InlineData("//./D:/wsl", "D:/wsl")]
    [InlineData(@"\\?\Volume{00000000-0000-0000-0000-000000000000}\wsl", @"\\?\Volume{00000000-0000-0000-0000-000000000000}\wsl")]
    public void TheDirectoryWslRegistersForADisk_IsReadWithoutItsPrefix(string registered, string plain)
        => Assert.Equal(plain, WslDiskImages.Plain(registered));

    /// <summary>
    /// A WSL distribution asked about its room also has the room measured on this machine's drive where WSL keeps
    /// its disk: the distribution measures its virtual disk, a terabyte by default, whatever that drive has left - or
    /// why it could not be, where WSL names no directory holding the disk. A host of any other kind is asked nothing of it.
    /// </summary>
    [Fact]
    public async Task AWslDistributionsRoom_IsAlsoMeasuredWhereWslKeepsItsDisk()
    {
        using var images = new TempDirectory();
        var diskImages = Substitute.For<IWslDiskImages>();
        diskImages.DirectoryOf(Distro).Returns(images.Path);

        using var fixture = new Fixture(PlatformId.Windows, respond: HostThat(), diskImages: diskImages);

        var wsl = await fixture.InspectAsync(HostId.Wsl(Distro), room: new RoomQuestions("~/repo", []));
        var ssh = await fixture.InspectAsync(HostId.Ssh(SshName), room: new RoomQuestions("/srv/repo", []));

        Assert.True(wsl.Available, wsl.Reason);
        Assert.Equal(new PhysicalFileSystem(FilePermissionsFactory.Create()).SpaceAt(images.Path).Filesystem, Assert.IsType<RoomReading.Measured>(wsl.DiskImage).Disk.Filesystem);
        Assert.Null(ssh.DiskImage);

        var unnamed = Substitute.For<IWslDiskImages>();
        unnamed.DirectoryOf(Distro).Returns(string.Empty);
        using var unregistered = new Fixture(PlatformId.Windows, respond: HostThat(), diskImages: unnamed);

        var unread = await unregistered.InspectAsync(HostId.Wsl(Distro), room: new RoomQuestions("~/repo", []));

        Assert.True(unread.Available, unread.Reason);
        Assert.Equal(new RoomReading.Unmeasured("WSL names no directory holding its disk"), unread.DiskImage);
    }

    /// <summary>
    /// An ssh host answers its own settings file, which admits the legs sent to it; a WSL distribution runs on this machine,
    /// whose settings file admits its legs, so what the distribution answers of its own is never taken for it.
    /// </summary>
    [Fact]
    public async Task AnSshHostAnswersItsOwnSettingsFile_AndAWslDistributionIsGivenThisMachines()
    {
        using var fixture = new Fixture(PlatformId.Windows, respond: HostThat(agent: _ => HostResults.Ok(JsonSerializer.Serialize(
            new HostAgentInfo
            {
                Version = Root.Version,
                AssemblySha256 = "roothash",
                Os = "linux",
                Processor = "x86_64",
                MachineSettings = new MachineSettingsAnswer("~/.local/share/dssharness/settings-host.json", new AdmissionSettings { HeavyLegs = 9 }),
            },
            HostAgentProtocol.JsonOptions))));

        var ssh = await fixture.InspectAsync(HostId.Ssh(SshName));
        var wsl = await fixture.InspectAsync(HostId.Wsl(Distro));

        Assert.True(ssh.Available, ssh.Reason);
        Assert.True(wsl.Available, wsl.Reason);
        Assert.Equal(("~/.local/share/dssharness/settings-host.json", 9), (ssh.MachineSettings?.Path, ssh.MachineSettings?.Admission?.HeavyLegs));
        Assert.EndsWith(MachineSettingsFile.FileNameFor("tests"), wsl.MachineSettings?.Path, StringComparison.Ordinal);
        Assert.Null(wsl.MachineSettings?.Admission);
        Assert.Null(wsl.MachineSettings?.Problem);
    }

    /// <summary>
    /// The developer environments a host is asked about travel to it - the toolset one names with it, for the host's own
    /// survey to look for - what it found comes back under the names they were asked by, with the toolset it found, and
    /// the survey that carries them is waited for to its end, however long vswhere takes there.
    /// </summary>
    [Fact]
    public async Task DeveloperEnvironmentsTravelToTheHost_AndWhatItFoundComesBack()
    {
        var environments = new Dictionary<string, DeveloperEnvironmentConfig>(StringComparer.OrdinalIgnoreCase)
        {
            ["vs"] = new() { Kind = DeveloperEnvironmentKinds.VisualStudio, RequiresComponent = "Microsoft.VisualStudio.Component.VC.Tools.ARM64" },
            ["cuda"] = new() { Kind = DeveloperEnvironmentKinds.VisualStudio, ToolsVersion = "14.44" },
        };
        var budgets = new List<TimeSpan?>();

        using var fixture = new Fixture(PlatformId.Windows, respond: HostThat(agent: command =>
        {
            var request = JsonSerializer.Deserialize<HostAgentRequest>(command.StandardInput.Read(), HostAgentProtocol.JsonOptions);
            budgets.Add(command.Timeout);

            var checks = request!.DeveloperEnvironments.ToDictionary(
                pair => pair.Key,
                pair => pair.Value.ToolsVersion is { } toolsVersion
                    ? DeveloperEnvironmentCheck.Installed(@"C:\VS", "18.11.0", toolsVersion + ".35207")
                    : DeveloperEnvironmentCheck.Nowhere($"no Visual Studio instance there has the component '{pair.Value.RequiresComponent}'"),
                StringComparer.OrdinalIgnoreCase);

            return HostResults.Ok(JsonSerializer.Serialize(
                new HostAgentInfo { Version = Root.Version, AssemblySha256 = Root.AssemblySha256, Os = "linux", Processor = "x86_64", DeveloperEnvironments = checks },
                HostAgentProtocol.JsonOptions));
        }));

        var report = await fixture.InspectAsync(HostId.Wsl(Distro), environments: environments);
        await fixture.InspectAsync(HostId.Wsl(Distro));

        Assert.True(report.Available, report.Reason);
        Assert.Equal(
            "no Visual Studio instance there has the component 'Microsoft.VisualStudio.Component.VC.Tools.ARM64'",
            report.DeveloperEnvironments["VS"].Reason);
        Assert.Null(report.DeveloperEnvironments["vs"].ToolsVersion);
        Assert.Equal(DeveloperEnvironmentCheck.Installed(@"C:\VS", "18.11.0", "14.44.35207"), report.DeveloperEnvironments["cuda"]);
        Assert.All(budgets, budget => Assert.Null(budget));
    }

    /// <summary>
    /// A declared tool's minimum version travels to the host with the survey, which is waited for to its end however long
    /// its copies take to answer; the directories the host raised for it come back ahead of the PATH every leg there is given, and
    /// the appended ones after it.
    /// </summary>
    [Fact]
    public async Task ToolMinimumsTravelToTheHost_AndTheDirectoriesTheyRaisedComeBack()
    {
        var asked = new List<HostAgentRequest>();
        var budgets = new List<TimeSpan?>();

        using var fixture = new Fixture(PlatformId.Windows, respond: HostThat(agent: command =>
        {
            asked.Add(JsonSerializer.Deserialize<HostAgentRequest>(command.StandardInput.Read(), HostAgentProtocol.JsonOptions)!);
            budgets.Add(command.Timeout);

            return HostResults.Ok(JsonSerializer.Serialize(
                new HostAgentInfo
                {
                    Version = Root.Version,
                    AssemblySha256 = Root.AssemblySha256,
                    Os = "linux",
                    Processor = "x86_64",
                    RaisedDirectories = ["/opt/homebrew/opt/python@3.13/bin"],
                    AppendedDirectories = ["/opt/homebrew/bin"],
                },
                HostAgentProtocol.JsonOptions));
        }));

        await fixture.InspectAsync(HostId.Wsl(Distro));
        fixture.Config.Tools.Add(new ToolConfig { Name = "python3", MinVersion = "3.12.0", Probe = new ToolProbe { Args = ["--version"] }, Platforms = ["macos"] });
        var report = await fixture.InspectAsync(HostId.Wsl(Distro));

        Assert.True(report.Available, report.Reason);
        Assert.Empty(asked[0].Floors);
        var floor = Assert.Single(asked[1].Floors);
        Assert.Equal(("python3", "3.12.0", "macos"), (floor.Name, floor.MinVersion, Assert.Single(floor.Platforms!)));
        Assert.Equal(["--version"], floor.Args);
        Assert.All(budgets, budget => Assert.Null(budget));
        Assert.Equal(["/opt/homebrew/opt/python@3.13/bin"], report.ProgramDirectories.Raised);
        Assert.Equal(["/opt/homebrew/bin"], report.ProgramDirectories.Appended);
    }

    /// <summary>
    /// A look in a developer environment travels to the host with what the host declares under <c>env</c> for itself,
    /// which the environment is set up over there as a leg's is, waited for to its end however long setting it up and
    /// holding its programs to their minimums takes; what it found comes back as the host said it.
    /// </summary>
    [Fact]
    public async Task ALookInADeveloperEnvironment_TravelsWithTheHostsOwnEnvironment_AndWhatItFoundComesBack()
    {
        var asked = new List<HostAgentRequest>();
        var budgets = new List<TimeSpan?>();
        DeveloperEnvironmentPrograms[] found =
        [
            new() { Name = "vs", Processor = "x86_64", Programs = [new ProgramLocation("cl", ProgramFound.OnPath, "/vs/bin/cl")] },
            new() { Name = "vs", Processor = "arm64", Unestablished = "could not be set up: vcvarsall.bat x64_arm64 exited 1" },
        ];

        using var fixture = new Fixture(PlatformId.Windows, respond: HostThat(agent: command =>
        {
            asked.Add(JsonSerializer.Deserialize<HostAgentRequest>(command.StandardInput.Read(), HostAgentProtocol.JsonOptions)!);
            budgets.Add(command.Timeout);

            return HostResults.Ok(JsonSerializer.Serialize(
                new HostAgentInfo
                {
                    Version = Root.Version,
                    AssemblySha256 = Root.AssemblySha256,
                    Os = "linux",
                    Processor = "x86_64",
                    InDeveloperEnvironments = asked.Count == 1 ? [] : [.. found],
                },
                HostAgentProtocol.JsonOptions));
        }));
        fixture.Config.Hosts.Wsl[Distro].Env["VSCMD_SKIP_SENDTELEMETRY"] = "1";
        fixture.Config.Tools.Add(new ToolConfig { Name = "cl", MinVersion = "19.40", Probe = new ToolProbe { Args = ["/?"] } });

        await fixture.InspectAsync(HostId.Wsl(Distro));
        var report = await fixture.InspectAsync(
            HostId.Wsl(Distro),
            looks:
            [
                new DeveloperEnvironmentLook { Name = "vs", Processor = "x86_64", Programs = ["cl"] },
                new DeveloperEnvironmentLook { Name = "vs", Processor = "arm64", Programs = ["cl"] },
            ]);

        Assert.True(report.Available, report.Reason);
        Assert.Empty(asked[0].InDeveloperEnvironments);
        Assert.Collection(
            asked[1].InDeveloperEnvironments,
            look => Assert.Equal(("vs", "x86_64", "1"), (look.Name, look.Processor, look.Environment["VSCMD_SKIP_SENDTELEMETRY"])),
            look => Assert.Equal(("vs", "arm64", "1"), (look.Name, look.Processor, look.Environment["VSCMD_SKIP_SENDTELEMETRY"])));
        Assert.Equal(["cl"], asked[1].InDeveloperEnvironments[0].Programs);
        Assert.All(budgets, budget => Assert.Null(budget));
        Assert.Collection(
            report.InDeveloperEnvironments,
            look => Assert.Equal(("x86_64", "/vs/bin/cl", (string?)null), (look.Processor, Assert.Single(look.Programs).Path, look.Unestablished)),
            look => Assert.Equal(("arm64", "could not be set up: vcvarsall.bat x64_arm64 exited 1"), (look.Processor, look.Unestablished)));
    }

    [Fact]
    public async Task AnInstallThatFails_SaysAHostRunsOnlyPublishedVersions()
    {
        using var fixture = new Fixture(
            PlatformId.Windows,
            respond: HostThat(installed: null, install: HostResults.Failed(1, "error NU1101: Unable to find package DssHarness")));

        var report = await fixture.InspectAsync(HostId.Wsl(Distro));

        Assert.Contains("a host runs only a version published on nuget.org", report.Reason, StringComparison.Ordinal);
        Assert.Contains("NU1101", report.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnUpdateThatFails_SaysAHostRunsOnlyPublishedVersions()
    {
        // A machine running a beta asks for a version nuget.org never had; an update says why, as an install does.
        using var fixture = new Fixture(
            PlatformId.Windows,
            respond: HostThat(installed: "1.1.9", install: HostResults.Failed(1, "error NU1102: Unable to find package DssHarness with version (= 1.2.0)")));

        var report = await fixture.InspectAsync(HostId.Wsl(Distro));

        Assert.Contains("updating DssHarness 1.1.9 to 1.2.0 there failed", report.Reason, StringComparison.Ordinal);
        Assert.Contains("a host runs only a version published on nuget.org", report.Reason, StringComparison.Ordinal);
        Assert.Contains("NU1102", report.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Ssh_IsUnavailable_WithoutTheHostsOwnItem()
    {
        using var fixture = new Fixture(PlatformId.Linux, writeItems: false);

        var report = await fixture.InspectAsync(HostId.Ssh(SshName));

        Assert.Contains($".harness-config/sshItems/{SshName}' does not exist", report.Reason, StringComparison.Ordinal);
        Assert.Empty(fixture.Commands.ShellProbes);
    }

    [Fact]
    public async Task Ssh_IsUnavailable_WhenItIsNotDeclaredUnderHostsSsh()
    {
        using var fixture = new Fixture(PlatformId.Linux);

        var report = await fixture.InspectAsync(HostId.Ssh("another-box"));

        Assert.Equal("it is not declared under hosts.ssh", report.Reason);
        Assert.Empty(fixture.Commands.ShellProbes);
    }

    [Fact]
    public async Task Ssh_IsUnavailable_WhenOtherUsersCanReadItsKey_BeforeConnecting()
    {
        using var fixture = new Fixture(PlatformId.Linux);
        fixture.Permissions.IsPrivate(Arg.Any<string>()).Returns(false);

        var report = await fixture.InspectAsync(HostId.Ssh(SshName));

        Assert.Contains("so ssh ignores it", report.Reason, StringComparison.Ordinal);
        Assert.Contains("chmod 600", report.Reason, StringComparison.Ordinal);
        Assert.Empty(fixture.Commands.ShellProbes);
        Assert.Empty(fixture.Commands.Calls);
    }

    [Fact]
    public async Task Ssh_IsUnavailable_WhenItsNameResolvesToNothing()
    {
        using var fixture = new Fixture(PlatformId.Linux, resolves: false);

        var report = await fixture.InspectAsync(HostId.Ssh(SshName));

        Assert.Contains("'host.invalid' got no answer in 2 lookups", report.Reason, StringComparison.Ordinal);
        Assert.Contains("check that the machine is on", report.Reason, StringComparison.Ordinal);
        Assert.Empty(fixture.Commands.ShellProbes);
    }

    [Fact]
    public async Task Ssh_ReportsWhatSshSaid_WhenItCannotConnect()
    {
        using var fixture = new Fixture(PlatformId.Linux);
        fixture.Commands.ShellProbe = HostResults.Failed(255, "Host key verification failed.\n");

        var report = await fixture.InspectAsync(HostId.Ssh(SshName));

        Assert.StartsWith(
            "the host could not be reached: ssh said Host key verification failed.",
            report.Reason,
            StringComparison.Ordinal);

        // The client is named too. Which ssh ran is decided by PATH order and is invisible in the
        // failure otherwise: an old client that cannot agree a key exchange with a newer server
        // reads as an unreachable host until the reader is told which ssh was used.
        Assert.Contains("using ", report.Reason, StringComparison.Ordinal);
    }

    /// <summary>
    /// The ssh asked its version to name the client of a failed connection starts where the connection's ssh started, the
    /// repository root - so a PATH entry that is no whole path names the client that ran, never one this tool's own
    /// directory would find. Red where it starts wherever this process stands (HostConnector.SshClientAsync).
    /// </summary>
    [Fact]
    public async Task TheClientNamedForAFailedConnection_IsAskedWhereTheConnectionsSshStarted()
    {
        using var fixture = new Fixture(PlatformId.Linux);
        fixture.Commands.ShellProbe = HostResults.Failed(255, "Host key verification failed.\n");

        var report = await fixture.InspectAsync(HostId.Ssh(SshName));

        Assert.False(report.Available);
        await fixture.Processes.Received(1).RunAsync(
            Arg.Is<ProcessRequest>(request => request.Arguments.Count == 1 && request.Arguments[0] == "-V" && request.WorkingDirectory == fixture.Repository.Path),
            Arg.Any<CancellationToken>());
    }

    /// <summary>
    /// The client a failed connection names is the file the connection's start found: a PATH entry that is no whole path,
    /// ahead of a whole one, read from where the connection's ssh started - never the whole entry's copy a look that passes
    /// such an entry by finds - and that file is the one asked its version. Red where the client is found by that look
    /// (HostConnector.SshClientAsync).
    /// </summary>
    [Fact]
    public async Task TheClientNamedForAFailedConnection_IsTheOneItsStartFound()
    {
        using var fixture = new Fixture(PlatformId.Linux);
        var started = Path.Combine(fixture.Repository.Path, "tools", "openssh", "ssh");
        fixture.Commands.ShellProbe = HostResults.Failed(255, "Host key verification failed.\n");
        fixture.Processes.Locate(HostCommandRunner.SshProgram, fixture.Repository.Path).Returns(HostDoubles.Found(HostCommandRunner.SshProgram, started));
        fixture.Processes.RunAsync(Arg.Is<ProcessRequest>(request => request.FileName == started), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new ProcessResult(0, string.Empty, "OpenSSH_8.1p1, LibreSSL 2.7.3\n", TimeSpan.Zero, TimedOut: false)));

        var report = await fixture.InspectAsync(HostId.Ssh(SshName));

        Assert.Equal(
            (false, $"the host could not be reached: ssh said Host key verification failed. (using {started}: OpenSSH_8.1p1, LibreSSL 2.7.3)"),
            (report.Available, report.Reason));
    }

    /// <summary>
    /// ssh a look could not place is left to its start, never said missing: the host is asked over it, and a connection
    /// that fails names the client by the bare name a connection starts, asked its version - never "not found", nor "no
    /// ssh on PATH". Red where the look's not-established verdict is refused as missing, at the connection
    /// (HostConnector's precheck for ssh) or at the client named (HostConnector.SshClientAsync).
    /// </summary>
    [Fact]
    public async Task ASshALookCannotPlace_IsAsked_AndAFailedConnectionNamesTheClientByItsName()
    {
        using var fixture = new Fixture(PlatformId.Linux);
        fixture.Commands.ShellProbe = HostResults.Failed(255, "Host key verification failed.\n");
        fixture.Processes.Locate(HostCommandRunner.SshProgram).Returns(HostDoubles.Unplaced(HostCommandRunner.SshProgram));
        fixture.Processes.Locate(HostCommandRunner.SshProgram, Arg.Any<string>()).Returns(HostDoubles.Unplaced(HostCommandRunner.SshProgram));
        fixture.Processes.RunAsync(Arg.Is<ProcessRequest>(request => request.FileName == HostCommandRunner.SshProgram), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new ProcessResult(0, string.Empty, "OpenSSH_9.6p1, OpenSSL 3.0.13\n", TimeSpan.Zero, TimedOut: false)));

        var report = await fixture.InspectAsync(HostId.Ssh(SshName));

        Assert.Equal(
            (false, "the host could not be reached: ssh said Host key verification failed. (using ssh: OpenSSH_9.6p1, OpenSSL 3.0.13)"),
            (report.Available, report.Reason));
    }

    /// <summary>
    /// No reason names an address this machine resolved the host's name to: wherever ssh names one, the host is
    /// named as its item declares it. Measured shapes: the pinned link-local address timing out, a key refused,
    /// a banner that never came from the address as Linux's ssh spells it, another of the name's addresses -
    /// which ssh dials once the pin is dropped - and the host's own shell failing.
    /// </summary>
    [Theory]
    [InlineData("fe80::1c2b:3d4e:5f60:7182%12", 255, "ssh: connect to host fe80::1c2b:3d4e:5f60:7182%12 port 2222: Connection timed out", "the host could not be reached: ssh said ssh: connect to host host.invalid port 2222: Connection timed out")]
    [InlineData("192.0.2.10", 255, "harness@192.0.2.10: Permission denied (publickey).", "the host could not be reached: ssh said harness@host.invalid: Permission denied (publickey).")]
    [InlineData("fe80::1c2b:3d4e:5f60:7182%2", 255, "Connection timed out during banner exchange\nConnection to fe80::1c2b:3d4e:5f60:7182%eth0 port 2222 timed out", "the host could not be reached: ssh said Connection timed out during banner exchange / Connection to host.invalid port 2222 timed out")]
    [InlineData("192.0.2.10,fe80::1c2b:3d4e:5f60:7182%12", 255, "ssh: connect to host 192.0.2.10 port 2222: Connection timed out\nConnection timed out during banner exchange\nConnection to fe80::1c2b:3d4e:5f60:7182%12 port 2222 timed out", "the host could not be reached: ssh said ssh: connect to host host.invalid port 2222: Connection timed out / Connection timed out during banner exchange / Connection to host.invalid port 2222 timed out")]
    [InlineData("192.0.2.10", 1, "/etc/profile: line 3: 192.0.2.10: command not found", "its shell could not run echo (exit 1): /etc/profile: line 3: host.invalid: command not found")]
    public async Task Ssh_NamesTheHostAsDeclared_NeverByAnAddressItsNameResolvedTo(string resolvesTo, int exitCode, string said, string reason)
    {
        var addresses = resolvesTo.Split(',');
        using var fixture = new Fixture(PlatformId.Linux, resolvesTo: addresses);
        fixture.Commands.ShellProbe = HostResults.Failed(exitCode, said + "\n");

        var report = await fixture.InspectAsync(HostId.Ssh(SshName));

        Assert.False(report.Available);
        Assert.StartsWith(reason + " (using ", report.Reason, StringComparison.Ordinal);
        Assert.All(addresses, address => Assert.DoesNotContain(address.Split('%')[0], report.Reason, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// What a host found about itself is said under the name its item declares, never by an address its name
    /// resolved to: an emulator's witness and reason, a developer environment's reason, a program's and what each copy
    /// held to a minimum said, what a look in a developer environment found, and why its space, or a build directory's
    /// room, went unmeasured. The build directory's path, which is matched as it is,
    /// stays as it was.
    /// </summary>
    [Fact]
    public async Task WhatAHostFoundAboutItself_NamesItAsDeclared_NeverByAnAddressItsNameResolvedTo()
    {
        using var fixture = new Fixture(PlatformId.Linux, respond: HostThat(agent: _ => HostResults.Ok(JsonSerializer.Serialize(
            new HostAgentInfo
            {
                Version = Root.Version,
                AssemblySha256 = Root.AssemblySha256,
                Os = "linux",
                Processor = "x86_64",
                Emulators = new(StringComparer.OrdinalIgnoreCase) { ["qemu-arm64"] = new EmulatorCheck(false, "its witness printed '192.0.2.10'", "192.0.2.10") },
                DeveloperEnvironments = new(StringComparer.OrdinalIgnoreCase)
                {
                    ["vs"] = new DeveloperEnvironmentCheck(DeveloperEnvironmentFound.Unreadable, "vswhere could not reach 192.0.2.10", null, null),
                },
                Programs =
                [
                    new ProgramLocation("cmake", ProgramFound.Unreadable, Reason: "the share at 192.0.2.10 did not answer"),
                    new ProgramLocation("ninja", ProgramFound.FloorUnknown, "/usr/bin/ninja", "ninja on 192.0.2.10 printed nothing")
                    {
                        Judged = new FloorCopy("/usr/bin/ninja", null, "it printed 192.0.2.10"),
                        PassedOver = new FloorCopy("/opt/ninja", null, "it could not reach 192.0.2.10"),
                    },
                ],
                InDeveloperEnvironments =
                [
                    new DeveloperEnvironmentPrograms
                    {
                        Name = "vs",
                        Processor = "x86_64",
                        Programs = [new ProgramLocation("cl", ProgramFound.Unreadable, Reason: "the share at 192.0.2.10 did not answer")],
                        Unestablished = "vcvarsall.bat could not reach 192.0.2.10",
                    },
                ],
                Space = new RoomReading.Unmeasured("df could not reach 192.0.2.10"),
                Builds = [new BuildDirectoryRoom("/srv/repo/build", Exists: true, RecordedBytes: null, new RoomReading.Unmeasured("df could not reach 192.0.2.10"))],
            },
            HostAgentProtocol.JsonOptions))));

        var report = await fixture.InspectAsync(HostId.Ssh(SshName));

        Assert.True(report.Available, report.Reason);
        Assert.Equal("its witness printed 'host.invalid'", report.Emulators["qemu-arm64"].Reason);
        Assert.Equal("host.invalid", report.Emulators["qemu-arm64"].Witnessed);
        Assert.Equal("vswhere could not reach host.invalid", report.DeveloperEnvironments["vs"].Reason);
        Assert.Equal("the share at host.invalid did not answer", report.Programs["cmake"].Reason);
        Assert.Equal(
            ("ninja on host.invalid printed nothing", "it printed host.invalid", "it could not reach host.invalid"),
            (report.Programs["ninja"].Reason, report.Programs["ninja"].Judged?.Problem, report.Programs["ninja"].PassedOver?.Problem));
        var look = Assert.Single(report.InDeveloperEnvironments);
        Assert.Equal(
            ("the share at host.invalid did not answer", "vcvarsall.bat could not reach host.invalid"),
            (Assert.Single(look.Programs).Reason, look.Unestablished));
        Assert.Equal("df could not reach host.invalid", Assert.IsType<RoomReading.Unmeasured>(report.Space).Why);
        Assert.Equal("df could not reach host.invalid", Assert.IsType<RoomReading.Unmeasured>(Assert.Single(report.Builds).Room).Why);
        Assert.Equal("/srv/repo/build", Assert.Single(report.Builds).Path);
    }

    /// <summary>
    /// What a host printed is quoted with every address its name resolved to written as its item declares it,
    /// whatever printed it: an SDK listing this build cannot read, and an answer that holds no document.
    /// </summary>
    [Theory]
    [InlineData(true, "dotnet --list-sdks printed nothing this build can read as an SDK: Welcome to .NET on host.invalid!")]
    [InlineData(false, "answered with no document: Welcome to host.invalid")]
    public async Task WhatAHostPrinted_NamesItAsDeclared_NeverByAnAddressItsNameResolvedTo(bool inTheSdkListing, string quoted)
    {
        using var fixture = new Fixture(
            PlatformId.Linux,
            respond: inTheSdkListing
                ? HostThat(sdks: "Welcome to .NET on 192.0.2.10!\n")
                : HostThat(agent: _ => HostResults.Ok("Welcome to 192.0.2.10\n")));

        var report = await fixture.InspectAsync(HostId.Ssh(SshName));

        Assert.False(report.Available);
        Assert.Contains(quoted, report.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain("192.0.2.10", report.Reason, StringComparison.Ordinal);
    }

    /// <summary>
    /// Where a host's tool is, as its reason shows a reader, is one spelling whatever shell the host runs: <c>~/</c>, its
    /// names parted by <c>/</c>, with the extension the host's system needs - a Windows host behind cmd, whose command is
    /// spelt with backslashes, shown as a Linux host's is. Red where the reason was spelt as the shell runs it, or its names
    /// were joined otherwise.
    /// </summary>
    /// <param name="windows">Whether the host runs Windows behind cmd.</param>
    /// <param name="shown">Where its tool is shown to be.</param>
    [Theory]
    [InlineData(true, "~/.dotnet/tools/dssharness.exe")]
    [InlineData(false, "~/.dotnet/tools/dssharness")]
    public async Task WhereAHostsToolIs_IsShownOneWay_WhateverShellTheHostRuns(bool windows, string shown)
    {
        using var fixture = new Fixture(
            PlatformId.Linux,
            respond: windows
                ? HostThat(sdks: "11.0.100 [C:\\Program Files\\dotnet\\sdk]\n", answeredOs: "windows", agent: _ => HostResults.Ok("Welcome\n"))
                : HostThat(agent: _ => HostResults.Ok("Welcome\n")));

        if (windows)
        {
            fixture.Commands.ShellProbe = HostResults.Ok("C:\\WINDOWS\\system32\\cmd.exe\r\n");
        }

        var report = await fixture.InspectAsync(HostId.Ssh(SshName));

        Assert.False(report.Available);
        Assert.Equal(shown, ToolPackage.ShownFromHome(windows));
        Assert.Contains($"{ToolPackage.Id} at {shown} answered with no document: Welcome", report.Reason, StringComparison.Ordinal);
    }

    /// <summary>
    /// Every ssh call a connection makes is given, while the pin holds, the address this machine resolved the
    /// name ssh would look up to, so that name is looked up once, with retries, and not by ssh; the key is
    /// looked up under the name, off port 22 as known_hosts spells such a host. An address declared as one is
    /// dialled as it is, unpinned.
    /// </summary>
    [Theory]
    [InlineData("host.invalid", "192.0.2.10", "[host.invalid]:2222")]
    [InlineData("198.51.100.7", null, null)]
    public async Task Ssh_IsGivenTheAddressThisMachineResolved_ForEveryCall(string address, string? pinned, string? alias)
    {
        using var fixture = new Fixture(PlatformId.Linux, respond: HostThat(), address: address);

        var report = await fixture.InspectAsync(HostId.Ssh(SshName));

        Assert.True(report.Available, report.Reason);
        Assert.NotEmpty(fixture.Commands.Calls);
        Assert.All([.. fixture.Commands.ShellProbes, .. fixture.Commands.Calls.Select(call => call.Connection)], connection =>
        {
            Assert.Equal(address, connection.Address);
            Assert.Equal(pinned, connection.Pin?.Address);
            Assert.Equal(alias, connection.Pin?.KeyAlias);
        });
    }

    /// <summary>
    /// ssh's own configuration decides what is looked up here and what is pinned. A HostName it maps the name
    /// to is what is looked up, and names the key. Through a jump host or a command, which do their own
    /// lookup, nothing is looked up here and nothing pinned - "none" is ssh's word for neither. An
    /// alias of its own is kept; an address it dials anyway is not pinned; and where ssh cannot say what it
    /// would do, the name declared is looked up, and ssh left to itself. Every call carries the HostName ssh said, which
    /// its words of an address it could not reach are read by; none where ssh could not say. Red where a call carried none.
    /// </summary>
    [Theory]
    [InlineData("hostname real.example.test\n", "real.example.test", "192.0.2.10", "[real.example.test]:2222")]
    [InlineData("hostname host.invalid\nproxyjump bastion.test\n", null, null, null)]
    [InlineData("hostname host.invalid\nproxycommand nc %h %p\n", null, null, null)]
    [InlineData("hostname host.invalid\nproxyjump none\n", "host.invalid", "192.0.2.10", "[host.invalid]:2222")]
    [InlineData("hostname host.invalid\nhostkeyalias fixed-alias\n", "host.invalid", "192.0.2.10", "fixed-alias")]
    [InlineData("hostname 192.0.2.10\n", null, null, null)]
    [InlineData(null, "host.invalid", null, null)]
    public async Task WhatSshWouldDo_DecidesWhatIsLookedUp_AndWhatIsPinned(string? configured, string? lookedUp, string? pinned, string? alias)
    {
        using var fixture = new Fixture(PlatformId.Linux, respond: HostThat());
        fixture.Commands.SettingsPrinted = connection => configured is null
            ? HostResults.Failed(255, "ssh: /home/dev/.ssh/config line 3: Bad configuration option: nonsense")
            : HostResults.Ok(AsSshPrintsIt(configured, connection.Pin));

        var report = await fixture.InspectAsync(HostId.Ssh(SshName));

        Assert.True(report.Available, report.Reason);
        Assert.Equal(lookedUp is null ? [] : [lookedUp], fixture.LookedUp);
        Assert.All([.. fixture.Commands.ShellProbes, .. fixture.Commands.Calls.Select(call => call.Connection)], connection =>
        {
            Assert.Equal("host.invalid", connection.Address);
            Assert.Equal(pinned, connection.Pin?.Address);
            Assert.Equal(alias, connection.Pin?.KeyAlias);
            Assert.Equal(configured?.Split('\n')[0]["hostname ".Length..], connection.HostName);
        });
    }

    /// <summary>
    /// A pin that would change anything else ssh does is not made: measured, a Match block keyed by the
    /// address turned agent forwarding on for a connection pinned to an address it matched. The name is still
    /// looked up here, and a name that resolves to nothing still refused.
    /// </summary>
    [Fact]
    public async Task APinThatWouldChangeAnythingElseSshDoes_IsNotMade()
    {
        using var fixture = new Fixture(PlatformId.Linux, respond: HostThat());
        fixture.Commands.SettingsPrinted = connection => HostResults.Ok(connection.Pin is { Holds: true } pin
            ? $"hostname {pin.Address}\nhostkeyalias {pin.KeyAlias}\nforwardagent yes\n"
            : "hostname host.invalid\nforwardagent no\n");

        var report = await fixture.InspectAsync(HostId.Ssh(SshName));

        Assert.True(report.Available, report.Reason);
        Assert.Equal(["host.invalid"], fixture.LookedUp);
        Assert.Equal(2, fixture.Commands.SettingsReads.Count);
        Assert.All(fixture.Commands.Calls, call => Assert.Null(call.Connection.Pin));
    }

    /// <summary>
    /// A HostName ssh's own configuration maps the name to, and that resolves to nothing, is refused by that
    /// name, with the name declared beside it: the fix is in ssh's configuration, not in the host's item.
    /// </summary>
    [Fact]
    public async Task AHostNameThatResolvesToNothing_IsRefusedByThatName()
    {
        using var fixture = new Fixture(PlatformId.Linux, respond: HostThat(), resolves: false);
        fixture.Commands.SettingsPrinted = _ => HostResults.Ok("hostname real.example.test\n");

        var report = await fixture.InspectAsync(HostId.Ssh(SshName));

        Assert.False(report.Available);
        Assert.Contains("'real.example.test', the HostName ssh's own configuration gives 'host.invalid', got no answer in 2 lookups", report.Reason, StringComparison.Ordinal);
        Assert.Contains("the HostName is a name this machine's network answers for", report.Reason, StringComparison.Ordinal);
        Assert.Empty(fixture.Commands.ShellProbes);
    }

    /// <summary>What ssh -G prints over a connection: its own configuration's lines, a holding pin's address and alias in place of its own.</summary>
    private static string AsSshPrintsIt(string configured, SshPin? pin)
        => pin is not { Holds: true }
            ? configured
            : string.Join('\n', configured.Split('\n').Where(line => !line.StartsWith("hostkeyalias ", StringComparison.Ordinal))
                .Select(line => line.StartsWith("hostname ", StringComparison.Ordinal) ? $"hostname {pin.Address}" : line))
                + $"hostkeyalias {pin.KeyAlias}\n";

    [Fact]
    public async Task Ssh_ConnectsWithTheHostsOwnItem_AndTheHostsSettings()
    {
        using var fixture = new Fixture(PlatformId.Linux, respond: HostThat());

        var report = await fixture.InspectAsync(HostId.Ssh(SshName));

        Assert.True(report.Available, report.Reason);

        var connection = Assert.Single(fixture.Commands.ShellProbes);
        Assert.Equal("host.invalid", connection.Address);
        Assert.Equal("harness", connection.User);
        Assert.Equal(2222, connection.Port);
        PathAssert.Same(fixture.Repository.Combine(".harness-config", "sshItems", SshName, ".key"), connection.KeyFile!);
        PathAssert.Same(fixture.Repository.Combine(".harness-config", "sshItems", SshName, "known_hosts"), connection.KnownHostsFile!);
        PathAssert.Same(fixture.Repository.Path, connection.LocalDirectory!);
        Assert.Equal(5, connection.ConnectTimeoutSeconds);
        Assert.All(fixture.Commands.Calls, call => Assert.Equal(connection.Address, call.Connection.Address));
    }

    [Fact]
    public async Task Ssh_ToACmdShell_SpellsTheToolsPathWithBackslashes()
    {
        using var fixture = new Fixture(
            PlatformId.Linux,
            respond: HostThat(sdks: "11.0.100 [C:\\Program Files\\dotnet\\sdk]\n", answeredOs: "windows"));
        fixture.Commands.ShellProbe = HostResults.Ok("C:\\WINDOWS\\system32\\cmd.exe\r\n");

        var report = await fixture.InspectAsync(HostId.Ssh(SshName));

        Assert.True(report.Available, report.Reason);
        Assert.Equal(@".dotnet\tools\dssharness.exe", report.Session?.ToolPath);
        Assert.Equal(RemoteShell.Cmd, report.Session?.Connection.Shell);
        Assert.Equal("windows", report.Os);
    }

    /// <summary>
    /// cmd and PowerShell are Windows's own shells, whose installers put the SDK on the machine PATH,
    /// and no POSIX directory is one a Windows host has. So nothing was left unlooked: an SDK on no PATH
    /// there is missing, with the fix named, rather than unknown for directories that were never its.
    /// </summary>
    [Theory]
    [InlineData("C:\\WINDOWS\\system32\\cmd.exe C:\\WINDOWS\\system32\\cmd.exe\r\n")]
    [InlineData("%COMSPEC%\r\n%COMSPEC%\r\n")]
    public async Task Ssh_ToAWindowsShellWithoutDotnetOnItsPath_SaysTheSdkIsNotInstalled(string probe)
    {
        using var fixture = new Fixture(PlatformId.Linux, respond: HostThat(dotnet: Where.Nowhere, answeredOs: "windows"));
        fixture.Commands.ShellProbe = HostResults.Ok(probe);

        var report = await fixture.InspectAsync(HostId.Ssh(SshName));

        Assert.StartsWith("the .NET 11 SDK is not installed there", report.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Ssh_ToAWindowsHostWhoseShellIsNotCmd_IsStillTreatedAsWindows()
    {
        // PowerShell leaves %COMSPEC% unexpanded, as sh does, and writes each word echo is given on a line of its own,
        // which sh does not; and it runs on Windows all the same. Where the SDK is installed says what the host is; the
        // shell says only how a command line is written.
        using var fixture = new Fixture(
            PlatformId.Linux,
            respond: HostThat(installed: "1.1.9", sdks: "11.0.100 [C:\\Program Files\\dotnet\\sdk]\n", answeredOs: "windows"));
        fixture.Commands.ShellProbe = HostResults.Ok("%COMSPEC%\r\n%COMSPEC%\r\n");

        var report = await fixture.InspectAsync(HostId.Ssh(SshName));

        Assert.True(report.Available, report.Reason);
        Assert.Equal(RemoteShell.PowerShell, report.Session?.Connection.Shell);
        Assert.Equal(".dotnet/tools/dssharness.exe", report.Session?.ToolPath);

        // Before the update, and once more after the release was tried beside the installed one.
        Assert.Equal(
            ["tasklist", "tasklist"],
            fixture.Commands.Calls.Where(call => call.Command.Arguments.FirstOrDefault() == "/FO").Select(call => call.Command.Program));
    }

    /// <summary>
    /// A build of one's own is kept on a host beside the release it has: that one is neither asked for nor changed, though it is newer than this
    /// build, and every later call of the host starts this build by its own path.
    /// </summary>
    [Theory]
    [InlineData(false, ".dotnet/dssharness-own/1.2.0-0123456789ab-", "/dssharness")]
    [InlineData(true, @".dotnet\dssharness-own\1.2.0-0123456789ab-", @"\dssharness.exe")]
    public async Task ABuildOfOnesOwn_IsStartedFromItsOwnFolder_TheReleaseThereLeftAlone(bool windows, string starts, string ends)
    {
        var own = new OwnBuild("p.nupkg", Root.Version, "0123456789ab" + new string('c', 52));
        var host = HostThat(installed: "9.9.9", sdks: windows ? "11.0.100 [C:\\Program Files\\dotnet\\sdk]\n" : "11.0.100 [/usr/lib/dotnet/sdk]\n");
        using var fixture = new Fixture(
            PlatformId.Linux,
            respond: (connection, command) => command.Program is "sh" or "powershell" && Lookup(command) is null ? HostResults.Ok(OwnBuildPlace.There + "\n") : host(connection, command),
            package: new RunningPackage(own, null));
        fixture.Commands.ShellProbe = HostResults.Ok(windows ? "C:\\Windows\\system32\\cmd.exe C:\\Windows\\system32\\cmd.exe\r\n" : "%COMSPEC% %COMSPEC%\n");

        var report = await fixture.InspectAsync(HostId.Ssh(SshName));

        Assert.True(report.Available, report.Reason);
        Assert.StartsWith(starts, report.Session!.ToolPath, StringComparison.Ordinal);
        Assert.EndsWith(ends, report.Session.ToolPath, StringComparison.Ordinal);
        Assert.Empty(report.Actions);
        Assert.DoesNotContain(fixture.Commands.Calls, call => call.Command.Arguments.FirstOrDefault() == "tool");
    }

    /// <summary>A build no package was kept of is refused with what to do, before anything is changed on the host.</summary>
    [Fact]
    public async Task ABuildWithNoPackage_IsGivenToNoHost_SaidWithWhy()
    {
        using var fixture = new Fixture(PlatformId.Windows, respond: HostThat(installed: null), package: new RunningPackage(null, "pack it first"));

        var report = await fixture.InspectAsync(HostId.Wsl(Distro));

        Assert.Equal("pack it first", report.Reason);
        AssertToolUntouched(fixture);
    }

    /// <summary>Where a host keeps <c>dotnet</c>, which decides how a command there has to spell it.</summary>
    private enum Where
    {
        OnPath,
        OffPath,
        Nowhere,
    }

    /// <summary>A host with the .NET 11 SDK that answers each probe as scripted.</summary>
    private static Func<HostConnection, HostCommand, ProcessResult> HostThat(
        string? installed = "1.2.0",
        Where dotnet = Where.OnPath,
        ProcessResult? listSdks = null,
        string sdks = "11.0.100 [/usr/lib/dotnet/sdk]\n",
        ProcessResult? toolList = null,
        string processes = "bash\nsshd\n",
        ProcessResult? listProcesses = null,
        string answeredHash = "roothash",
        string answeredOs = "linux",
        ProcessResult? install = null,
        Func<HostCommand, ProcessResult>? agent = null,
        ProcessResult? put = null,
        ProcessResult? started = null)
    {
        var dotnetPath = dotnet == Where.OffPath ? $"{Home}/.dotnet/dotnet" : "dotnet";

        return (_, command) =>
        {
            // The lookup answers where dotnet is; every other program on these hosts is on the PATH.
            if (Lookup(command) is { } name)
            {
                return name != "dotnet" || dotnet == Where.OnPath
                    ? HostResults.Ok($"/usr/bin/{name}\n")
                    : HostResults.Failed(1, string.Empty);
            }

            if (command.Program == "pwd")
            {
                return HostResults.Ok(Home + "\n");
            }

            if (command.Program == "ls")
            {
                var present = dotnet == Where.OffPath ? command.Arguments.Where(path => path == dotnetPath) : [];
                return HostResults.Ok(string.Join('\n', present) + "\n");
            }

            var program = command.Program == dotnetPath ? "dotnet" : command.Program;

            // A release put in a directory of its own to be started there, before it replaces the one installed.
            if (program.Contains("dssharness-trial", StringComparison.Ordinal))
            {
                return started ?? HostResults.Ok(Root.Version + "\n");
            }

            if (command.Arguments.Any(argument => argument.Contains("dssharness-trial", StringComparison.Ordinal)))
            {
                return command.Arguments[1] == "uninstall" ? HostResults.Ok("done") : put ?? HostResults.Ok("done");
            }

            return (program, command.Arguments.FirstOrDefault()) switch
            {
                ("uname", _) => HostResults.Ok("Linux x86_64\n"),
                ("dotnet", "--list-sdks") => listSdks ?? HostResults.Ok(sdks),
                ("dotnet", "tool") when command.Arguments[1] == "list" => toolList ?? HostResults.Ok(ToolList(installed)),
                ("dotnet", "tool") when command.Arguments[1] is "install" or "update" => install ?? HostResults.Ok("done"),
                ("ps" or "tasklist", _) => listProcesses ?? HostResults.Ok(processes),
                (_, HostAgentProtocol.CommandName) => agent?.Invoke(command) ?? HostResults.Ok(JsonSerializer.Serialize(
                    new HostAgentInfo { Version = Root.Version, AssemblySha256 = answeredHash, Os = answeredOs, Processor = "x86_64" },
                    HostAgentProtocol.JsonOptions)),
                _ => throw HostResults.Unexpected(command),
            };
        };
    }

    /// <summary>
    /// A host whose DssHarness is <paramref name="installed"/>, with each of <paramref name="running"/> running there - its
    /// id, its user's and its command line, the user asking being 501 - and whose agent answers a request to end its hold as
    /// the released versions do: refused, unread, where it names another protocol than theirs, and otherwise with what
    /// <paramref name="ended"/> says went wrong, or nothing.
    /// </summary>
    private static Func<HostConnection, HostCommand, ProcessResult> HostRunning(
        string installed,
        Func<string[]> running,
        Func<string, string?> ended,
        string answeredOs = "linux",
        string sdks = "11.0.100 [/usr/share/dotnet/sdk]\n")
    {
        var host = HostThat(installed: installed, answeredOs: answeredOs, sdks: sdks);

        // The program of a line ends where its last one does, as ps names it apart from what it was asked.
        static string Column(string process, string columns)
        {
            var parts = process.Split(' ', 3);
            var end = parts[2].IndexOf("dssharness", StringComparison.Ordinal) + "dssharness".Length;

            return columns == "comm=" ? parts[2][..end] : columns == "pid= uid= comm=" ? $" {parts[0]}   {parts[1]} {parts[2][..end]}" : $" {parts[0]} {parts[2]}";
        }

        return (connection, command) =>
        {
            if (command.Program == "ps")
            {
                var columns = string.Join(' ', command.Arguments.Where(argument => argument.EndsWith('=')));

                return HostResults.Ok(string.Join('\n', ["bash", .. running().Select(process => Column(process, columns))]) + "\n");
            }

            if (command.Program == "id")
            {
                return HostResults.Ok("501\n");
            }

            // What its user's state says of the hold is read from its shell's standard input: nothing stands there.
            if (command.Program == "sh" && command.Arguments is ["-s"])
            {
                return HostResults.Ok(string.Empty);
            }

            if (command.Arguments.FirstOrDefault() == HostAgentProtocol.CommandName
                && command.StandardInput.Read() is var line
                && System.Text.Json.Nodes.JsonNode.Parse(line)!.AsObject() is var request
                && request["kind"]!.GetValue<string>() == "hold")
            {
                if (request.ContainsKey("protocol"))
                {
                    command.OnErrorLine?.Invoke("host-agent: FAIL - the request speaks protocol 34, and DssHarness 1.1.9 on this host speaks 16");
                    return HostResults.Failed(HarnessExit.UsageError, string.Empty);
                }

                var why = ended(line);
                var nonce = request["nonce"]!.GetValue<string>();

                if (why is not null)
                {
                    command.OnErrorLine?.Invoke($"host-agent: FAIL - {why}");
                }

                command.OnErrorLine?.Invoke(HostAgentProtocol.CompletionLine(nonce, why is null ? HarnessExit.Success : HarnessExit.HostUnavailable));
                return HostResults.Ok(string.Empty);
            }

            return host(connection, command);
        };
    }

    /// <summary>The program a PATH lookup asked about, or <see langword="null"/> when this is not one.</summary>
    private static string? Lookup(HostCommand command) => (command.Program, command.Arguments.FirstOrDefault()) switch
    {
        ("command", "-v") => command.Arguments[1],
        ("where" or "where.exe", not null) => command.Arguments[0],
        ("sh", "-c") => command.Arguments[1].Split(' ')[^1],
        _ => null,
    };

    private static string ToolList(string? installed) => installed is null
        ? """{"version":1,"data":[]}"""
        : $$"""{"version":1,"data":[{"packageId":"dssharness","version":"{{installed}}","commands":["DssHarness"]}]}""";

    /// <summary>Asserts that nothing installed or updated DssHarness on the host.</summary>
    private static void AssertToolUntouched(Fixture fixture)
        => Assert.DoesNotContain(
            fixture.Commands.Calls,
            call => Path.GetFileName(call.Command.Program) == "dotnet"
                && call.Command.Arguments.Count > 1
                && ToolChanges.Contains(call.Command.Arguments[1]));

    private sealed class Fixture : IDisposable
    {
        private readonly HarnessContext _context;
        private readonly HostInspector _inspector;
        private readonly FixedLookup _lookup;

        public Fixture(
            PlatformId platformId,
            Func<HostConnection, HostCommand, ProcessResult>? respond = null,
            bool writeItems = true,
            bool resolves = true,
            string address = "host.invalid",
            bool syncedCopy = false,
            int wakeWaitSeconds = 0,
            INameLookup? wakeLookup = null,
            int holdAwakeSeconds = 0,
            TimeSpan? wakePoll = null,
            TimeProvider? wakeClock = null,
            IWslDiskImages? diskImages = null,
            IReadOnlyList<string>? resolvesTo = null,
            IHarnessOutput? output = null,
            Func<IHostCommandRunner, IHostCommandRunner>? runs = null,
            TimeProvider? clock = null,
            bool second = false,
            RunningPackage? package = null)
        {
            Repository = new TempDirectory();

            if (syncedCopy)
            {
                Repository.WriteFile(Path.Combine(".harness-config", HarnessLayout.SyncedCopyMarkerName), """{"Adopted":false,"Completed":true}""");
            }

            var platform = HostDoubles.Platform(platformId);

            var processRunner = Substitute.For<IProcessRunner>();
            processRunner.Locate(Arg.Any<string>()).Returns(call => HostDoubles.Found(call.Arg<string>(), "/usr/bin/" + call.Arg<string>()));
            processRunner.Locate(Arg.Any<string>(), Arg.Any<string>()).Returns(call => HostDoubles.Found(call.ArgAt<string>(0), "/usr/bin/" + call.ArgAt<string>(0)));
            Processes = processRunner;

            Permissions = Substitute.For<IFilePermissions>();
            Permissions.IsPrivate(Arg.Any<string>()).Returns(true);

            var identity = Substitute.For<IToolIdentityProvider>();
            identity.Current.Returns(Root);

            // Each command is made the process that runs it, as the runner makes it: a word no line sent over ssh can carry
            // is refused here as it is there.
            Commands = new ScriptedHostCommands((connection, command) =>
            {
                _ = HostCommandRunner.BuildRequest(connection, command);

                return respond is null ? throw HostResults.Unexpected(command) : respond(connection, command);
            });

            if (writeItems)
            {
                Repository.WriteFile(Path.Combine(".harness-config", "wslDistros", Distro, ".env"), "DISTRO=Example-Linux\n");
                Repository.WriteFile(
                    Path.Combine(".harness-config", "sshItems", SshName, ".env"),
                    $"ADDRESS={address}\nUSER=harness\nPORT=2222\n");
                Repository.WriteFile(Path.Combine(".harness-config", "sshItems", SshName, ".key"), "not a real key");
                Repository.WriteFile(Path.Combine(".harness-config", "sshItems", SshName, "known_hosts"), "host.invalid ssh-ed25519 AAAA\n");
            }

            if (second)
            {
                foreach (var name in (string[])[".env", ".key", "known_hosts"])
                {
                    Repository.WriteFile(
                        Path.Combine(".harness-config", "sshItems", SecondName, name),
                        File.ReadAllText(Repository.Combine(Path.Combine(".harness-config", "sshItems", SshName, name))));
                }
            }

            var config = new HarnessConfig
            {
                SshItems = { SshName },
                WslDistros = { Distro },
                Hosts = new HostsConfig
                {
                    Wsl = { [Distro] = new WslHostConfig { RepositoryPath = "~/repo" } },
                    Ssh =
                    {
                        [SshName] = new SshHostConfig
                        {
                            RepositoryPath = "/srv/repo",
                            ConnectTimeoutSeconds = 5,
                            WakeWaitSeconds = wakeWaitSeconds,
                            HoldAwakeSeconds = holdAwakeSeconds,
                            KeepAwake = holdAwakeSeconds > 0 ? ["caffeinate", "-w", "{pid}"] : null,
                        },
                    },
                },
            };

            if (second)
            {
                config.SshItems.Add(SecondName);
                config.Hosts.Ssh[SecondName] = config.Hosts.Ssh[SshName];
            }

            _context = new HarnessContext(new HarnessLayout(Repository.Path, Repository.Path), config) { IsSyncedCopy = syncedCopy };

            var fileSystem = new PhysicalFileSystem(FilePermissionsFactory.Create());
            var agent = new HostAgentService(
                platform,
                identity,
                new EmulatorProbe(platform, processRunner, fileSystem),
                new DeveloperEnvironmentProbe(platform, processRunner, fileSystem),
                new DeveloperEnvironmentProvider(platform, processRunner, fileSystem, new ConsoleHarnessOutput(new StringWriter(), new StringWriter(), verbose: false)),
                fileSystem,
                HostDoubles.Floors(platform, processRunner),
                new KeepAwake(processRunner, new ConsoleHarnessOutput(new StringWriter(), new StringWriter(), verbose: false)),
                new HoldAwakeStore(new PhysicalFileSystem(FilePermissionsFactory.Create()), Path.Combine(TestHost.TemporaryRoot, "holds", Guid.NewGuid().ToString("N") + ".json")),
                new RecordingLauncher(),
                HomeShorthand.Of(platform, fileSystem), new RecordingLastResort(), HostDoubles.MachineSettings(fileSystem));
            var secrets = new HostSecretsStore(fileSystem, Permissions, platform);
            _lookup = new FixedLookup(resolves ? resolvesTo ?? ["192.0.2.10"] : []);
            var addresses = new HostAddressResolver(_lookup, TimeProvider.System, TimeSpan.FromTicks(1));
            var commands = runs?.Invoke(Commands) ?? Commands;
            var programs = new HostProgramResolver(new LocalProgramResolver(platform, FilePermissionsFactory.Create()), commands, output);
            CopyRefusals = new SyncedCopyRefusals(new ConsoleHarnessOutput(new StringWriter(), _copyNotices, verbose: false));
            var connector = new HostConnector(
                platform,
                processRunner,
                commands,
                secrets,
                addresses,
                programs,
                new SshWakeWindow(wakeLookup ?? Substitute.For<INameLookup>(), wakeClock ?? new ManualClock(), wakePoll ?? TimeSpan.Zero),
                CopyRefusals,
                output);

            Holds = new HoldAwakeRegistry(commands, new ConsoleHarnessOutput(new StringWriter(), new StringWriter(), verbose: false), stopsWithin: TimeSpan.Zero);
            _inspector = new HostInspector(commands, connector, programs, identity, agent, Holds, diskImages ?? Substitute.For<IWslDiskImages>(), fileSystem, output, clock, package is null ? null : new OwnBuildTests.Installed(package), new OwnBuildUses(fileSystem, new ProcessIdentity(new HostPlatform()), () => Repository.Combine("own-builds.json"), _ => false));
        }

        private readonly StringWriter _copyNotices = new();

        public TempDirectory Repository { get; }

        /// <summary>This machine's runner, which starts what a connection asks of this machine itself - ssh's version among it.</summary>
        public IProcessRunner Processes { get; }

        public ScriptedHostCommands Commands { get; }

        /// <summary>The hosts reached that are to be held awake between commands.</summary>
        public HoldAwakeRegistry Holds { get; }

        /// <summary>Whether a host was refused from a synced copy, which the command ends saying once.</summary>
        public SyncedCopyRefusals CopyRefusals { get; }

        /// <summary>What <see cref="CopyRefusals"/> has said.</summary>
        public string CopyNotices => _copyNotices.ToString();

        /// <summary>Every name this machine looked up, in order, each once: the resolver keeps its answers.</summary>
        public IReadOnlyList<string> LookedUp => _lookup.Names;

        public IFilePermissions Permissions { get; }

        /// <summary>The configuration the inspector reads, which a test may add to between two inspections.</summary>
        public HarnessConfig Config => _context.Config;

        public Task<HostReport> InspectAsync(
            HostId host,
            IReadOnlyDictionary<string, EmulatorConfig>? emulators = null,
            IReadOnlyList<string>? programs = null,
            IReadOnlyDictionary<string, DeveloperEnvironmentConfig>? environments = null,
            RoomQuestions? room = null,
            IReadOnlyList<DeveloperEnvironmentLook>? looks = null)
            => _inspector.InspectAsync(
                _context,
                host,
                emulators ?? new Dictionary<string, EmulatorConfig>(StringComparer.OrdinalIgnoreCase),
                environments ?? new Dictionary<string, DeveloperEnvironmentConfig>(StringComparer.OrdinalIgnoreCase),
                programs ?? [],
                room,
                looks,
                TestContext.Current.CancellationToken);

        public void Dispose() => Repository.Dispose();

        /// <summary>A resolver that answers every name with the same addresses, or none, with no network involved.</summary>
        private sealed class FixedLookup(IReadOnlyList<string> answer) : INameLookup
        {
            private readonly List<string> _names = [];

            public IReadOnlyList<string> Names
            {
                get
                {
                    lock (_names)
                    {
                        return [.. _names.Distinct(StringComparer.Ordinal)];
                    }
                }
            }

            public Task<IReadOnlyList<string>> LookupAsync(string name, CancellationToken cancellationToken = default)
            {
                lock (_names)
                {
                    _names.Add(name);
                }

                return Task.FromResult(answer);
            }
        }
    }
}
