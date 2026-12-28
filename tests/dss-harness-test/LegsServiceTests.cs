using System.Text.Json;
using System.Text.RegularExpressions;
using NSubstitute;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Legs;
using DssHarness.Core.Mutations;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runners;
using DssHarness.Core.Secrets;
using DssHarness.Core.Worktrees;

namespace DssHarness.Tests;

/// <summary>
/// Which hosts are measured for a selection, and what a measurement that fails does to the check. Reaching a
/// remote host costs a connection, one that is switched off costs its whole connect timeout, and measuring
/// one can install software there, so nothing is measured that no leg needs.
/// </summary>
public sealed class LegsServiceTests
{
    private static readonly string Root = TestHost.TemporaryRoot;

    private static readonly Dictionary<HostId, HostReport> Measurements = new()
    {
        [HostId.Local] = new() { Host = HostId.Local, Os = "linux", Processor = "x86_64" },
        [HostId.Wsl("Ubuntu")] = new() { Host = HostId.Wsl("Ubuntu"), Os = "linux", Processor = "x86_64" },
        [HostId.Ssh("pi")] = new() { Host = HostId.Ssh("pi"), Os = "linux", Processor = "arm64" },
    };

    [Fact]
    public async Task LegsThisMachineCanRun_MeasureNoOtherHost()
    {
        var fixture = Create(new() { ["a"] = HostDoubles.Leg("linux", "x86_64"), ["b"] = HostDoubles.Leg("linux", "x86_64") });

        var report = await fixture.Service.CheckAsync(Root, null, LegWorkload.BuildAndTest, here: null, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(report.Passed);
        Assert.Equal([HostId.Local], fixture.Inspector.Inspected);
    }

    /// <summary>
    /// A machine that has the Flutter SDK and no Dart of its own - whose <c>dart</c> and <c>flutter</c> are batch files on
    /// Windows - builds a package that takes Flutter and names no targets, whose build starts <c>flutter</c> alone; it is
    /// asked for <c>dart</c> where a target is to be compiled, and where the package takes no Flutter.
    /// </summary>
    /// <param name="os">The machine's system.</param>
    /// <param name="flutter">Whether the package takes the Flutter SDK.</param>
    /// <param name="target">The target it names; none where it names none.</param>
    /// <param name="wanted">The program its build starts.</param>
    [Theory]
    [InlineData("windows", true, null, "flutter.bat")]
    [InlineData("linux", true, null, "flutter")]
    [InlineData("macos", true, null, "flutter")]
    [InlineData("windows", true, "bin/app.dart", "dart")]
    [InlineData("windows", false, null, "dart")]
    public async Task ADartLeg_IsAskedForTheProgramItsBuildStarts(string os, bool flutter, string? target, string wanted)
    {
        using var temp = new TempDirectory();

        temp.WriteFile("pubspec.yaml", $"name: units\n{(flutter ? "dependencies:\n  flutter:\n    sdk: flutter\n" : string.Empty)}");

        var fixture = Create(
            new() { ["a"] = HostDoubles.Leg(os, "x86_64") },
            config => config.Projects.Add(new ProjectConfig { Name = "app", Type = "dart", Path = ".", Targets = target is null ? null : [target] }),
            host => new HostReport
            {
                Host = host,
                Os = os,
                Processor = "x86_64",
                Programs = new Dictionary<string, ProgramLocation>(StringComparer.Ordinal)
                {
                    [wanted] = new(wanted, ProgramFound.OnPath, $"/sdk/{wanted}"),
                    [wanted == "dart" ? "flutter" : "dart"] = new(wanted == "dart" ? "flutter" : "dart", ProgramFound.Nowhere),
                },
            },
            root: temp.Path);

        var report = await fixture.Service.CheckAsync(temp.Path, null, LegWorkload.BuildOnly, here: null, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Null(Assert.Single(report.Placements).Reason);
        Assert.Contains(wanted, Assert.Single(fixture.Inspector.ProgramsAsked));
    }

    /// <summary>
    /// A pubspec that cannot be read holds the legs of its own project alone, by name and saying why, where its build would be
    /// chosen by it: every other leg is placed. It is not read where no leg asked for builds that project, nor where the
    /// project names a target.
    /// </summary>
    /// <param name="legs">The legs asked for.</param>
    /// <param name="target">The target the project names; none where it names none.</param>
    /// <param name="build">Whether the command builds its legs.</param>
    /// <param name="held">Whether the leg of that project is held.</param>
    [Theory]
    [InlineData("other,dart", null, true, true)]
    [InlineData("other", null, true, false)]
    [InlineData("other,dart", "bin/app.dart", true, false)]
    [InlineData("other,dart", null, false, false)]
    public async Task APubspecThatCannotBeRead_HoldsItsOwnLegsAlone(string legs, string? target, bool build, bool held)
    {
        using var temp = new TempDirectory();
        var pubspec = temp.WriteFile("app/pubspec.yaml", "name: units\n");

        var fixture = Create(
            new() { ["dart"] = OfProject("app"), ["other"] = OfProject("lib") },
            config =>
            {
                config.Projects.Add(new ProjectConfig { Name = "app", Type = "dart", Path = "app", Targets = target is null ? null : [target] });
                config.Projects.Add(new ProjectConfig { Name = "lib", Type = "dotnet", Path = "Lib.csproj" });
            },
            root: temp.Path,
            files: new UnreadableFileSystem(new PhysicalFileSystem(FilePermissionsFactory.Create()), pubspec));

        var report = await fixture.Service.CheckAsync(
            temp.Path, legs.Split(','), build ? LegWorkload.BuildOnly : LegWorkload.Copy, here: null, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(report.Placements.Single(placement => placement.Leg.Name == "other").Runnable);

        if (report.Placements.SingleOrDefault(placement => placement.Leg.Name == "dart") is { } dart)
        {
            Assert.Equal(!held, dart.Runnable);

            if (held)
            {
                Assert.Equal(LegVerdict.Unmeasured, dart.Verdict);
                Assert.StartsWith("which program builds its project 'app', dart or flutter, is not known, for its pubspec.yaml could not be read: ", dart.Reason, StringComparison.Ordinal);
            }
        }

        static LegConfig OfProject(string project) => new() { Os = "linux", Processor = "x86_64", Config = "debug", Project = project };
    }

    [Fact]
    public async Task LegsThisMachineCannotRun_HaveTheirCandidatesMeasured_EachOnce()
    {
        var fixture = Create(new() { ["arm-a"] = HostDoubles.Leg("linux", "arm64"), ["arm-b"] = HostDoubles.Leg("linux", "arm64") });

        var report = await fixture.Service.CheckAsync(Root, null, LegWorkload.BuildAndTest, here: null, cancellationToken: TestContext.Current.CancellationToken);

        Assert.All(report.Placements, placement => Assert.Equal(HostId.Ssh("pi"), placement.Host?.Host));
        Assert.Equal(3, fixture.Inspector.Inspected.Count);
        Assert.Equal(fixture.Inspector.Inspected.Count, fixture.Inspector.Inspected.Distinct().Count());
    }

    [Fact]
    public async Task ALegNoHostCanRun_IsAWarning_ThatNamesItAndSaysWhy()
    {
        var fixture = Create(new() { ["mac"] = HostDoubles.Leg("macos", "arm64"), ["native"] = HostDoubles.Leg("linux", "x86_64") });

        var report = await fixture.Service.CheckAsync(Root, null, LegWorkload.BuildAndTest, here: null, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(report.Passed);
        Assert.Contains(
            "legs: WARN - leg 'mac' cannot run: local: it runs linux, and the leg needs macos",
            fixture.Error.ToString(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task ALegThatIsNotLinux_NeverHasAWslDistributionMeasured()
    {
        // A distribution runs Linux only, and measuring one installs DssHarness there, for a leg it can never run.
        var fixture = Create(new() { ["mac"] = HostDoubles.Leg("macos", "arm64") });

        await fixture.Service.CheckAsync(Root, null, LegWorkload.BuildAndTest, here: null, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal([HostId.Local, HostId.Ssh("pi")], fixture.Inspector.Inspected);
    }

    [Fact]
    public async Task ALegThatNamesItsHost_MeasuresOnlyThatHost()
    {
        var fixture = Create(new()
        {
            ["pinned"] = new LegConfig { Os = "linux", Processor = "arm64", Config = "debug", Ssh = "pi" },
        });

        await fixture.Service.CheckAsync(Root, null, LegWorkload.BuildAndTest, here: null, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal([HostId.Ssh("pi")], fixture.Inspector.Inspected);
    }

    [Fact]
    public async Task AnUnknownName_IsRefused_BeforeAnyHostIsMeasured()
    {
        // Measuring can install software on a host, so a typo must never get that far.
        var fixture = Create(new() { ["a"] = HostDoubles.Leg("linux", "x86_64") });

        var exception = await Assert.ThrowsAsync<HarnessException>(
            () => fixture.Service.CheckAsync(Root, ["nope"], LegWorkload.BuildAndTest, here: null, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.UsageError, exception.ExitCode);
        Assert.Empty(fixture.Inspector.Inspected);
    }

    /// <summary>
    /// Each host is asked only about the developer environments the selected legs start their work
    /// in - never one no selected leg names, and none at all for a copy, which starts nothing.
    /// </summary>
    [Fact]
    public async Task EachHost_IsAskedOnlyAboutTheDeveloperEnvironmentsTheSelectedLegsStartIn()
    {
        var fixture = Create(
            new()
            {
                ["msvc"] = new LegConfig { Os = "windows", Processor = "x86_64", Config = "debug", Toolchain = "msvc" },
                ["mingw"] = new LegConfig { Os = "windows", Processor = "x86_64", Config = "debug", Toolchain = "mingw" },
            },
            configure: config =>
            {
                config.DeveloperEnvironments["vs"] = new DeveloperEnvironmentConfig { Kind = DeveloperEnvironmentKinds.VisualStudio };
                config.DeveloperEnvironments["unused"] = new DeveloperEnvironmentConfig { Kind = DeveloperEnvironmentKinds.VisualStudio };
                config.Toolchains["msvc"] = new ToolchainConfig { Platforms = ["windows"], Env = { ["CC"] = "cl" }, DeveloperEnvironment = "vs" };
                config.Toolchains["mingw"] = new ToolchainConfig { Platforms = ["windows"], Env = { ["CC"] = "gcc" } };
            });

        await fixture.Service.CheckAsync(Root, null, LegWorkload.BuildAndTest, here: null, cancellationToken: TestContext.Current.CancellationToken);

        Assert.NotEmpty(fixture.Inspector.DeveloperEnvironmentsAsked);
        Assert.All(fixture.Inspector.DeveloperEnvironmentsAsked, asked => Assert.Equal(["vs"], asked.Keys));

        var copying = Create(
            new() { ["msvc"] = new LegConfig { Os = "windows", Processor = "x86_64", Config = "debug", Toolchain = "msvc" } },
            configure: config =>
            {
                config.DeveloperEnvironments["vs"] = new DeveloperEnvironmentConfig { Kind = DeveloperEnvironmentKinds.VisualStudio };
                config.Toolchains["msvc"] = new ToolchainConfig { Platforms = ["windows"], Env = { ["CC"] = "cl" }, DeveloperEnvironment = "vs" };
            });

        await copying.Service.CheckAsync(Root, null, LegWorkload.Copy, here: null, cancellationToken: TestContext.Current.CancellationToken);

        Assert.NotEmpty(copying.Inspector.DeveloperEnvironmentsAsked);
        Assert.All(copying.Inspector.DeveloperEnvironmentsAsked, Assert.Empty);
    }

    [Fact]
    public async Task EachHost_ChecksOnlyTheEmulatorsTheSelectedLegsUse()
    {
        var fixture = Create(
            new()
            {
                ["emulated"] = new LegConfig { Os = "linux", Processor = "arm64", Emulator = "qemu-arm64", Config = "debug" },
                ["native"] = HostDoubles.Leg("linux", "x86_64"),
            },
            configure: config =>
            {
                config.Emulators["qemu-arm64"] = Emulator();
                config.Emulators["unused"] = Emulator();
            });

        await fixture.Service.CheckAsync(Root, null, LegWorkload.BuildAndTest, here: null, cancellationToken: TestContext.Current.CancellationToken);

        Assert.NotEmpty(fixture.Inspector.EmulatorsAsked);
        Assert.All(fixture.Inspector.EmulatorsAsked, asked => Assert.Equal(["qemu-arm64"], asked.Keys));
    }

    [Fact]
    public async Task AHostThatRefusesTheRun_StopsTheCheck_AfterWhatTheOtherHostsDidIsReported()
    {
        // Hosts are measured together, so one can be updated while another refuses; that update happened all the same.
        var refusal = new HarnessException(HarnessExit.Refused, "ssh pi has DssHarness 1.3.0, newer than this machine's 1.2.0");

        var fixture = Create(
            new() { ["arm"] = HostDoubles.Leg("linux", "arm64") },
            inspect: host => host.Kind switch
            {
                HostKind.Ssh => throw refusal,
                HostKind.Wsl => Measurements[host] with { Actions = ["updated DssHarness 1.1.9 to 1.2.0"] },
                _ => Measurements[host],
            });

        var exception = await Assert.ThrowsAsync<HarnessException>(
            () => fixture.Service.CheckAsync(Root, null, LegWorkload.BuildAndTest, here: null, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Same(refusal, exception);
        Assert.Contains("legs: wsl Ubuntu: updated DssHarness 1.1.9 to 1.2.0", fixture.Output.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// Of two hosts measured together, the first refusing the run and the second's measuring meeting a defect, the check raises
    /// the defect as it came and warns of the refusal, naming its host: never the refusal raised, the defect said as a warning
    /// alone. Red where the first refusal is raised whatever the others met.
    /// </summary>
    [Fact]
    public async Task ADefectMeasuringOneHost_IsRaisedBeforeAnothersRefusal_WhichIsWarned()
    {
        var refusal = new HarnessException(HarnessExit.Refused, "it has DssHarness 1.3.0, newer than this machine's 1.2.0");
        var defect = new InvalidOperationException("the measuring's defect");
        var failing = new List<HostId>();

        var fixture = Create(
            new() { ["arm"] = HostDoubles.Leg("linux", "arm64") },
            inspect: host =>
            {
                if (host.Kind == HostKind.Local)
                {
                    return Measurements[host];
                }

                failing.Add(host);
                throw failing.Count == 1 ? refusal : defect;
            });

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => fixture.Service.CheckAsync(Root, null, LegWorkload.BuildAndTest, here: null, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Same(defect, exception);
        Assert.Equal(2, failing.Count);
        Assert.Equal(
            $"legs: WARN - {failing[0]} could not be measured: it has DssHarness 1.3.0, newer than this machine's 1.2.0.",
            fixture.Error.ToString().TrimEnd());
    }

    /// <summary>
    /// A host whose measuring the system aborts - a cancellation nobody gave, on no token - could not be measured: the check
    /// raises what its measuring raised, never a stop made up in its place, which would end the command as interrupted.
    /// </summary>
    [Fact]
    public async Task AHostWhoseMeasuringTheSystemAborts_RaisesWhatItsMeasuringRaised_NeverAStop()
    {
        var aborted = new OperationCanceledException("the system ended the read.");

        var fixture = Create(
            new() { ["arm"] = HostDoubles.Leg("linux", "arm64") },
            inspect: host => host.Kind == HostKind.Ssh ? throw aborted : Measurements[host]);

        var exception = await Assert.ThrowsAsync<OperationCanceledException>(
            () => fixture.Service.CheckAsync(Root, null, LegWorkload.BuildAndTest, here: null, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Same(aborted, exception);
    }

    /// <summary>
    /// A leg no host MATCHES is a complete answer: the survey looked and says so. A host that could
    /// not be REACHED is not, and 'OK - 6 of 8' differs from 'OK - 8 of 8' only by a number
    /// somebody has to parse out of prose. Incomplete is the code the run verbs already use for
    /// exactly this shape.
    /// </summary>
    [Fact]
    public void AHostThatDidNotAnswer_MakesTheSurveyIncomplete_NotAnOk()
    {
        var report = new LegsReport(
            [new LegPlacement(new SelectedLeg("a", HostDoubles.Leg("linux", "x86_64")), Reachable, Reason: null)],
            [
                new HostReport { Host = HostId.Local, Os = "linux", Processor = "x86_64" },
                new HostReport { Host = HostId.Ssh("vps"), Reason = "the connection was refused" },
            ],
            Named: false);

        var outcome = LegsReports.Render(report, json: false);

        Assert.Equal(HarnessExit.Incomplete, outcome.ExitCode);
        Assert.Contains("ssh vps (the connection was refused)", outcome.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A leg none can run is 1, as a machine that is off makes it; where a host of its was left lost as it was asked, whether that one
    /// takes it was never established, so the survey is incomplete, whatever another host says of the leg.
    /// </summary>
    [Theory]
    [InlineData(HostOutageCame.LostAgain, HarnessExit.Incomplete)]
    [InlineData(HostOutageCame.StartedAgain, LegsExit.Unavailable)]
    public void ALegWhoseHostWasLeftLost_LeavesTheSurveyIncomplete(HostOutageCame came, int exitCode)
    {
        var lost = new HostReport
        {
            Host = HostId.Ssh("pi"),
            Reason = "the host was lost",
            Outages = [new(HostOutageStage.Ask, 1, null, "reset", HostOutageCame.Lost), new(HostOutageStage.Ask, 2, 5, came == HostOutageCame.StartedAgain ? null : "reset", came)],
        };
        var here = new HostReport { Host = HostId.Local, Os = "windows", Processor = "x86_64" };
        var config = new HarnessConfig { Hosts = new HostsConfig { Ssh = { ["pi"] = new SshHostConfig { RepositoryPath = "/home/pi/repo" } } } };
        var placed = LegPlacement.Place(
            config,
            new SelectedLeg("a", HostDoubles.Leg("linux", "x86_64")),
            LegWorkload.Copy,
            new Dictionary<HostId, HostReport> { [HostId.Local] = here, [lost.Host] = lost });

        Assert.Equal((false, exitCode == HarnessExit.Incomplete), (placed.Runnable, placed.LeftLost));
        Assert.Equal(exitCode, LegsReports.Render(new LegsReport([placed], [here, lost], Named: true), json: false).ExitCode);
    }

    /// <summary>
    /// A host that answered and turned out unable to run legs is named with what it answered, and
    /// never said to have been silent. One verb for every host with a reason is how a host busy
    /// with a run read as unreachable in the one line a log reader sees, while the reason that
    /// said otherwise sat on a line of its own further up.
    /// </summary>
    [Fact]
    public void AHostThatAnsweredButCannotRunLegs_IsNamedWithItsOwnReason_NotAsSilent()
    {
        var report = new LegsReport(
            [new LegPlacement(new SelectedLeg("a", HostDoubles.Leg("linux", "x86_64")), Reachable, Reason: null)],
            [
                new HostReport { Host = HostId.Local, Os = "linux", Processor = "x86_64" },
                new HostReport
                {
                    Host = HostId.Wsl("Ubuntu"),
                    Reason = "DssHarness needs the .NET 11 SDK there, and it has 8.0.100",
                },
            ],
            Named: false);

        var outcome = LegsReports.Render(report, json: false);

        Assert.Equal(HarnessExit.Incomplete, outcome.ExitCode);
        Assert.Contains(
            "wsl Ubuntu (DssHarness needs the .NET 11 SDK there, and it has 8.0.100)",
            outcome.Message,
            StringComparison.Ordinal);
        Assert.DoesNotContain("did not answer", outcome.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// legs names, for each host, what config.json never says of it: where it keeps the copy of the tree the command was
    /// typed in for this machine and what set that - an item's REPOSITORY_PATH over config.json's repositoryPath - and a
    /// WSL host's distribution, from its item, on WSL hosts alone; in text, and in --json.
    /// </summary>
    [Fact]
    public async Task EachHost_IsNamedWithWhereItKeepsTheCopyAndWhatSetIt_AndAWslHostWithItsDistribution()
    {
        var secrets = Substitute.For<IHostSecretsStore>();
        secrets.ReadFacts(Arg.Any<HarnessLayout>(), HostId.Wsl("Ubuntu")).Returns(new ItemFacts
        {
            File = ".harness-config/wslDistros/Ubuntu/.env",
            Present = true,
            Distribution = "Example-Linux",
            RepositoryPath = "~/mine/repo",
        });
        secrets.ReadFacts(Arg.Any<HarnessLayout>(), HostId.Ssh("pi")).Returns(new ItemFacts { File = ".harness-config/sshItems/pi/.env", Present = true });
        var fixture = Create(
            new()
            {
                ["x64"] = new LegConfig { Os = "linux", Processor = "x86_64", Config = "debug", Wsl = "Ubuntu" },
                ["arm"] = HostDoubles.Leg("linux", "arm64"),
            },
            items: HostItems.Reading(secrets, new HarnessLayout(Root, Root)));

        var report = await fixture.Service.CheckAsync(Root, null, LegWorkload.BuildAndTest, here: null, cancellationToken: TestContext.Current.CancellationToken);
        var text = LegsReports.Render(report, json: false).Details!;
        using var json = JsonDocument.Parse(Assert.Single(LegsReports.Render(report, json: true).Data!));
        var hosts = json.RootElement.GetProperty("hosts").EnumerateArray().ToDictionary(host => host.GetProperty("host").GetString()!);

        Assert.Contains("wsl Ubuntu: distribution 'Example-Linux'", text);
        Assert.Contains("wsl Ubuntu: keeps this tree's copy at '~/mine/repo', as REPOSITORY_PATH in '.harness-config/wslDistros/Ubuntu/.env' sets", text);
        Assert.Contains("ssh pi: keeps this tree's copy at '/home/pi/repo', as repositoryPath in '.harness-config/config.json' sets", text);
        Assert.DoesNotContain(text, line => line.StartsWith("ssh pi: distribution", StringComparison.Ordinal));

        Assert.Equal("Example-Linux", hosts["wsl Ubuntu"].GetProperty("distribution").GetString());
        Assert.Equal("~/mine/repo", hosts["wsl Ubuntu"].GetProperty("copy").GetString());
        Assert.Equal("~/mine/repo", hosts["wsl Ubuntu"].GetProperty("repositoryPath").GetString());
        Assert.Equal("REPOSITORY_PATH in '.harness-config/wslDistros/Ubuntu/.env'", hosts["wsl Ubuntu"].GetProperty("repositoryPathFrom").GetString());
        Assert.False(hosts["ssh pi"].TryGetProperty("distribution", out _));
        Assert.Equal("repositoryPath in '.harness-config/config.json'", hosts["ssh pi"].GetProperty("repositoryPathFrom").GetString());
        Assert.False(hosts["local"].TryGetProperty("copy", out _));
    }

    /// <summary>
    /// A host whose item cannot be read is never said to keep its copies where config.json says: legs says why where it
    /// keeps them is not known, in text and as copyUnplaced in --json.
    /// </summary>
    [Fact]
    public async Task AHostWhoseItemCannotBeRead_IsSaidNotToHaveItsCopyKnown_NeverPlacedWhereConfigJsonSays()
    {
        var secrets = Substitute.For<IHostSecretsStore>();
        secrets.ReadFacts(Arg.Any<HarnessLayout>(), Arg.Any<HostId>()).Returns(new ItemFacts
        {
            File = ".harness-config/sshItems/pi/.env",
            Present = true,
            Problem = "REPOSITORY_PATH 'src/repo' in '.harness-config/sshItems/pi/.env' must be absolute, or start with ~/ for the home directory",
        });
        var fixture = Create(new() { ["arm"] = HostDoubles.Leg("linux", "arm64") }, items: HostItems.Reading(secrets, new HarnessLayout(Root, Root)));

        var report = await fixture.Service.CheckAsync(Root, null, LegWorkload.BuildAndTest, here: null, cancellationToken: TestContext.Current.CancellationToken);
        var unplaced = "Where host ssh pi keeps its copies for this machine is not known, since its item cannot be read: "
            + "REPOSITORY_PATH 'src/repo' in '.harness-config/sshItems/pi/.env' must be absolute, or start with ~/ for the home directory";
        using var json = JsonDocument.Parse(Assert.Single(LegsReports.Render(report, json: true).Data!));
        var pi = json.RootElement.GetProperty("hosts").EnumerateArray().Single(host => host.GetProperty("host").GetString() == "ssh pi");

        Assert.Contains($"ssh pi: {unplaced}", LegsReports.Render(report, json: false).Details!);
        Assert.Equal(unplaced, pi.GetProperty("copyUnplaced").GetString());
        Assert.False(pi.TryGetProperty("copy", out _));
    }

    /// <summary>Every host answering is an unqualified OK, which is the whole point of the other one.</summary>
    [Fact]
    public void EveryHostAnswering_IsStillSuccess()
    {
        var report = new LegsReport(
            [new LegPlacement(new SelectedLeg("a", HostDoubles.Leg("linux", "x86_64")), Reachable, Reason: null)],
            [new HostReport { Host = HostId.Local, Os = "linux", Processor = "x86_64" }],
            Named: false);

        Assert.Equal(HarnessExit.Success, LegsReports.Render(report, json: false).ExitCode);
    }

    /// <summary>A host a leg can be placed on, which is what makes a placement runnable.</summary>
    private static HostReport Reachable { get; } = new() { Host = HostId.Local, Os = "linux", Processor = "x86_64" };

    private static EmulatorConfig Emulator() => new()
    {
        HostOs = "linux",
        HostProcessor = "x86_64",
        Processor = "arm64",
        Witness = new EmulatorWitness { Command = ["/opt/arm64/uname"], Pattern = "aarch64" },
    };

    /// <summary>
    /// A leg whose host lacks the room its build needs is turned away before it starts, skipped-unavailable,
    /// saying what is free there and what it needs: started, it died with the disk full half way through.
    /// </summary>
    [Fact]
    public async Task ALegWhoseHostLacksTheRoomItsBuildNeeds_IsTurnedAway_SayingWhatIsFreeAndWhatItNeeds()
    {
        var fixture = Create(
            new() { ["arm"] = new LegConfig { Os = "linux", Processor = "arm64", Config = "debug", BuildSpaceGiB = 8 } },
            rooms: (_, path) => Room(path, exists: false, recorded: null, free: 3));

        var report = await fixture.Service.CheckAsync(Root, null, LegWorkload.BuildAndTest, here: null, cancellationToken: TestContext.Current.CancellationToken);
        var placement = Assert.Single(report.Placements);

        Assert.False(placement.Runnable);
        Assert.Equal(LegVerdict.SkippedUnavailable, placement.Verdict);
        Assert.Equal("ssh pi: this leg needs ~8 GiB, as its buildSpaceGiB, 8, declares; 3 GiB free on '/'", placement.Reason);
    }

    /// <summary>
    /// A leg placed where its build fits carries what that build still needs of the room on the machine that admits it:
    /// a leg here, its build directory's filesystem; a WSL distribution's leg, the drive where WSL keeps its disk, or why
    /// that could not be measured. A leg an ssh host runs carries none here - the host places and admits it - nor does one
    /// whose need nothing says, or whose directory already holds what its build comes to.
    /// </summary>
    [Fact]
    public async Task ALegPlacedWhereItsBuildFits_CarriesTheRoomItNeedsOnTheMachineThatAdmitsIt()
    {
        var fixture = Create(
            new()
            {
                ["here"] = new LegConfig { Os = "linux", Processor = "x86_64", Config = "debug", BuildSpaceGiB = 8 },
                ["again"] = new LegConfig { Os = "linux", Processor = "x86_64", Config = "release" },
                ["arm"] = new LegConfig { Os = "linux", Processor = "arm64", Config = "debug", BuildSpaceGiB = 8 },
                ["distro"] = new LegConfig { Os = "linux", Processor = "x86_64", Config = "debug", BuildSpaceGiB = 4, Wsl = "Ubuntu" },
            },
            configure: config => config.BuildConfigs["release"] = new BuildConfiguration(),
            inspect: host => host.Kind == HostKind.Wsl
                ? Measurements[host] with { DiskImage = new RoomReading.Measured(new DiskSpace(100L << 30, 200L << 30, "D:\\")) }
                : Measurements[host],
            rooms: (_, path) => path.Contains("release", StringComparison.Ordinal)
                ? Room(path, exists: true, recorded: 5L << 30, free: 30)
                : Room(path, exists: false, recorded: null, free: 30));

        var report = await fixture.Service.CheckAsync(Root, null, LegWorkload.BuildAndTest, here: null, cancellationToken: TestContext.Current.CancellationToken);

        RoomNeed? NeedOf(string leg) => report.Placements.Single(placement => placement.Leg.Name == leg).Need;

        var here = NeedOf("here");
        Assert.NotNull(here);
        Assert.Equal((8L << 30, "as its buildSpaceGiB, 8, declares", string.Empty), (here.Bytes, here.Source, here.Where));
        Assert.NotNull(here.At);

        Assert.Equal(new RoomNeed(4L << 30, "as its buildSpaceGiB, 4, declares", "D:\\", ", where WSL keeps its disk"), NeedOf("distro"));
        Assert.Null(NeedOf("again"));
        Assert.Null(NeedOf("arm"));
    }

    /// <summary>
    /// The room a leg needs is reckoned for the tree its build is in: where the leg's key, the repository's default or
    /// the command's option puts it in a copy, the copy's build directory is what the room is asked about - never the
    /// tree's own, whose warm build says nothing of what the copy's first one will need.
    /// </summary>
    [Fact]
    public async Task TheRoomALegNeeds_IsReckonedForTheCopyItsConfigurationPutsItIn()
    {
        var asked = new List<string>();

        var fixture = Create(
            new() { ["here"] = new LegConfig { Os = "linux", Processor = "x86_64", Config = "debug", LocalCopy = true, BuildSpaceGiB = 8 } },
            rooms: (_, path) =>
            {
                asked.Add(path);
                return Room(path, exists: false, recorded: null, free: 30);
            });

        var report = await fixture.Service.CheckAsync(Root, null, LegWorkload.BuildAndTest, here: null, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(Assert.Single(report.Placements).Runnable);
        Assert.NotEmpty(asked);

        var slot = Root.TrimEnd('/', '\\') + Path.DirectorySeparatorChar + HarnessLayout.LegsDirectoryName + Path.DirectorySeparatorChar;

        Assert.Contains(asked, path => path.StartsWith(slot, StringComparison.Ordinal));

        asked.Clear();

        var inPlace = await fixture.Service.CheckAsync(Root, null, LegWorkload.BuildAndTest, here: null, local: LocalTrees.InPlace, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(Assert.Single(inPlace.Placements).Runnable);
        Assert.All(asked, path => Assert.DoesNotContain(HarnessLayout.LegsDirectoryName, path, StringComparison.Ordinal));
    }

    /// <summary>
    /// A WSL distribution's leg whose drive this machine could not measure carries no path to read again, and why, so its
    /// admission says the room was unread rather than claiming nothing and saying nothing - and is placed, said to be
    /// unchecked there, with why.
    /// </summary>
    [Fact]
    public async Task AWslLegWhoseDriveWasNotMeasured_CarriesWhyToItsAdmission()
    {
        var fixture = Create(
            new() { ["distro"] = new LegConfig { Os = "linux", Processor = "x86_64", Config = "debug", BuildSpaceGiB = 4, Wsl = "Ubuntu" } },
            inspect: host => host.Kind == HostKind.Wsl
                ? Measurements[host] with { DiskImage = new RoomReading.Unmeasured("wsl.exe did not say where the disk is") }
                : Measurements[host],
            rooms: (_, path) => Room(path, exists: false, recorded: null, free: 30));

        var report = await fixture.Service.CheckAsync(Root, null, LegWorkload.BuildAndTest, here: null, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(
            new RoomNeed(4L << 30, "as its buildSpaceGiB, 4, declares", null, ", where WSL keeps its disk", "wsl.exe did not say where the disk is"),
            Assert.Single(report.Placements).Need);
        Assert.True(Assert.Single(report.Placements).Runnable);
        Assert.Contains(
            "leg 'distro' was placed on wsl Ubuntu without the room checked on this machine's drive where WSL keeps its disk, which could not be measured: wsl.exe did not say where the disk is",
            fixture.Error.ToString(),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A host running a leg another machine sent it measures a worktree copy's first build against the main checkout's copy
    /// there, the one its copy is kept beside: its own tree is a repository of its own, whose main checkout is itself, and
    /// measured against itself the build needed nothing anyone said, and claimed no room. Never where config.json's
    /// repositoryPath says - the machine that sent the leg may keep its copies where its own item's .env says.
    /// </summary>
    [Fact]
    public async Task AHostRunningALegItWasSent_MeasuresItAgainstTheMainCopyThere()
    {
        var main = Path.Combine(Root, "repo");
        var copy = main + ".worktree-o1--xa";
        var fixture = Create(
            new() { ["leg"] = new LegConfig { Os = "linux", Processor = "x86_64", Config = "debug", Ssh = "pi" } },
            rooms: (_, path) => path.StartsWith(main, StringComparison.Ordinal) && !path.StartsWith(copy, StringComparison.Ordinal)
                ? Room(path, exists: true, recorded: 6L << 30, free: 30)
                : Room(path, exists: false, recorded: null, free: 30),
            root: copy);

        var report = await fixture.Service.CheckAsync(Root, null, LegWorkload.BuildAndTest, here: HostId.Ssh("pi"), cancellationToken: TestContext.Current.CancellationToken);

        var need = Assert.Single(report.Placements).Need;
        Assert.NotNull(need);
        Assert.Equal((6L << 30, "what the main checkout's copy of the same variant came to there"), (need.Bytes, need.Source));
    }

    /// <summary>
    /// Legs building on one filesystem of one host are counted together, in the order they were selected,
    /// because every build directory stays once built: a leg that does not fit beside those before it is turned
    /// away, naming them, and they are kept.
    /// </summary>
    [Fact]
    public async Task LegsSharingAHostsRoom_AreCountedTogether_AndTheOneThatNoLongerFitsIsTurnedAway()
    {
        var fixture = Create(
            new()
            {
                ["arm-debug"] = new LegConfig { Os = "linux", Processor = "arm64", Config = "debug", BuildSpaceGiB = 5 },
                ["arm-release"] = new LegConfig { Os = "linux", Processor = "arm64", Config = "release", BuildSpaceGiB = 5 },
            },
            configure: config => config.BuildConfigs["release"] = new BuildConfiguration(),
            rooms: (_, path) => Room(path, exists: false, recorded: null, free: 8));

        var report = await fixture.Service.CheckAsync(Root, null, LegWorkload.BuildAndTest, here: null, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(report.Placements.Single(placement => placement.Leg.Name == "arm-debug").Runnable);

        var turned = report.Placements.Single(placement => placement.Leg.Name == "arm-release");
        Assert.False(turned.Runnable);
        Assert.EndsWith(", beside the ~5 GiB 'arm-debug' need there", turned.Reason, StringComparison.Ordinal);
    }

    /// <summary>
    /// A worktree's first build of a variant needs what the main checkout's copy of that variant came to on the
    /// same host - what a consumer's first builds of a new worktree's copy needed, and did not have.
    /// </summary>
    [Fact]
    public async Task AWorktreesFirstBuild_NeedsWhatTheMainCheckoutsCopyOfTheVariantCameTo()
    {
        var fixture = Create(
            new() { ["arm"] = new LegConfig { Os = "linux", Processor = "arm64", Config = "debug", Worktree = "feature" } },
            rooms: (_, path) => path.Contains(".worktree-", StringComparison.Ordinal)
                ? Room(path, exists: false, recorded: null, free: 6)
                : Room(path, exists: true, recorded: 7L << 30, free: 6));

        var report = await fixture.Service.CheckAsync(Root, null, LegWorkload.BuildAndTest, here: null, cancellationToken: TestContext.Current.CancellationToken);
        var placement = Assert.Single(report.Placements);

        Assert.False(placement.Runnable);
        Assert.Equal(
            "ssh pi: this leg needs ~7 GiB, what the main checkout's copy of the same variant came to there; 6 GiB free on '/'",
            placement.Reason);
    }

    /// <summary>
    /// A worktree's first build of a variant the main checkout's copy never built there either needs the largest of what
    /// the other worktrees' copies of that variant came to on the same host, naming whose: a consumer's leg was placed on
    /// a host whose disk could not hold its build while three sibling copies there had each recorded about 11.4 GiB, and
    /// filled the disk under two other legs.
    /// </summary>
    [Fact]
    public async Task AWorktreesFirstBuild_NeedsTheLargestOfWhatItsSiblingsCopiesOfTheVariantCameTo_NamingWhose()
    {
        var fixture = Create(
            new() { ["arm"] = new LegConfig { Os = "linux", Processor = "arm64", Config = "debug", Worktree = "feature" } },
            rooms: (_, path) => path.StartsWith("/home/pi/repo.worktree-plain/", StringComparison.Ordinal)
                ? Room(path, exists: true, recorded: 5L << 30, free: 6)
                : path.StartsWith("/home/pi/repo.worktree-o1--xa/", StringComparison.Ordinal)
                    ? Room(path, exists: true, recorded: 7L << 30, free: 6)
                    : Room(path, exists: false, recorded: null, free: 6),
            trees: new KnownTrees
            {
                Beside = host => host == HostId.Ssh("pi")
                    ? [new RepositoryTree("/home/pi/repo.worktree-plain", "worktree plain"), new RepositoryTree("/home/pi/repo.worktree-o1--xa", "worktree o1/xa")]
                    : [],
            });

        var report = await fixture.Service.CheckAsync(Root, null, LegWorkload.BuildAndTest, here: null, cancellationToken: TestContext.Current.CancellationToken);
        var placement = Assert.Single(report.Placements);

        Assert.False(placement.Runnable);
        Assert.Equal("ssh pi: this leg needs ~7 GiB, what worktree o1/xa's copy of the same variant came to there; 6 GiB free on '/'", placement.Reason);
        Assert.Contains("/home/pi/repo.worktree-plain/build/arm64-none-debug", fixture.Inspector.RoomAsked.Last(entry => entry.Host == HostId.Ssh("pi")).Room.Builds);
    }

    /// <summary>
    /// A host running a leg another machine sent it measures the leg's first build against the worktrees' copies it keeps
    /// beside its main copy too: the room its admission there claims is what keeps the other legs building on that disk
    /// from being filled under.
    /// </summary>
    [Fact]
    public async Task AHostRunningALegItWasSent_MeasuresItAgainstTheWorktreesCopiesThere()
    {
        var fixture = Create(
            new() { ["leg"] = new LegConfig { Os = "linux", Processor = "x86_64", Config = "debug", Ssh = "pi" } },
            rooms: (_, path) => path.StartsWith("/home/pi/repo.worktree-o1--xa", StringComparison.Ordinal)
                ? Room(path, exists: true, recorded: 9L << 30, free: 30)
                : Room(path, exists: false, recorded: null, free: 30),
            trees: new KnownTrees { Beside = host => host == HostId.Local ? [new RepositoryTree("/home/pi/repo.worktree-o1--xa", "worktree o1/xa")] : [] });

        var report = await fixture.Service.CheckAsync(Root, null, LegWorkload.BuildAndTest, here: HostId.Ssh("pi"), cancellationToken: TestContext.Current.CancellationToken);

        var need = Assert.Single(report.Placements).Need;
        Assert.NotNull(need);
        Assert.Equal((9L << 30, "what worktree o1/xa's copy of the same variant came to there"), (need.Bytes, need.Source));
    }

    /// <summary>
    /// A command told it runs here as this machine's own host, <c>local</c>, measures its legs against this machine's own
    /// trees, as one typed here does: this machine keeps no copy, so a first build here needs what a worktree's build of
    /// the variant came to, never nothing for want of copies it does not keep.
    /// </summary>
    [Fact]
    public async Task ACommandToldItRunsHereAsTheLocalHost_MeasuresItsLegsAgainstThisMachinesOwnTrees()
    {
        var feature = Path.Combine(Root, ".worktrees", "feature");
        var fixture = Create(
            new() { ["leg"] = new LegConfig { Os = "linux", Processor = "x86_64", Config = "debug" } },
            rooms: (_, path) => path.StartsWith(feature, StringComparison.Ordinal)
                ? Room(path, exists: true, recorded: 9L << 30, free: 30)
                : Room(path, exists: false, recorded: null, free: 30),
            trees: new KnownTrees { Beside = host => host == HostId.Local ? [new RepositoryTree(feature, "worktree feature")] : [] });

        var report = await fixture.Service.CheckAsync(Root, null, LegWorkload.BuildAndTest, here: HostId.Local, cancellationToken: TestContext.Current.CancellationToken);

        var need = Assert.Single(report.Placements).Need;
        Assert.NotNull(need);
        Assert.Equal((9L << 30, "what worktree feature's copy of the same variant came to there"), (need.Bytes, need.Source));
        Assert.DoesNotContain("could not be listed", fixture.Error.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A leg naming a worktree, in a command told it runs here as this machine's own host, is that worktree's leg, as in
    /// one typed here: the worktree's first build of its variant needs what the main checkout's build of it came to. Only
    /// on a host another machine sent it to is its tree the copy it was sent, whatever worktree it names.
    /// </summary>
    [Fact]
    public async Task ALegNamingAWorktree_InACommandToldItRunsHereAsTheLocalHost_IsThatWorktreesLeg()
    {
        var feature = Path.Combine(Root, ".harness-config", "worktrees", "feature");
        var fixture = Create(
            new() { ["leg"] = new LegConfig { Os = "linux", Processor = "x86_64", Config = "debug", Worktree = "feature" } },
            rooms: (_, path) => path.StartsWith(feature, StringComparison.Ordinal)
                ? Room(path, exists: false, recorded: null, free: 30)
                : Room(path, exists: true, recorded: 7L << 30, free: 30));

        var report = await fixture.Service.CheckAsync(Root, null, LegWorkload.BuildAndTest, here: HostId.Local, cancellationToken: TestContext.Current.CancellationToken);

        var need = Assert.Single(report.Placements).Need;
        Assert.NotNull(need);
        Assert.Equal((7L << 30, "what the main checkout's copy of the same variant came to there"), (need.Bytes, need.Source));
    }

    /// <summary>
    /// A host the configuration declares no copy for holds none of the repository's trees, and is never looked at for
    /// them: nothing says its trees could not be listed, since it has none to list.
    /// </summary>
    [Fact]
    public async Task AHostKeepingNoCopy_IsNeverLookedAtForItsTrees()
    {
        var fixture = Create(
            new() { ["arm"] = new LegConfig { Os = "linux", Processor = "arm64", Config = "debug", Ssh = "nas" } },
            inspect: host => new HostReport { Host = host, Os = "linux", Processor = "arm64" });

        await fixture.Service.CheckAsync(Root, null, LegWorkload.BuildAndTest, here: null, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal([HostId.Ssh("nas")], fixture.Inspector.Inspected);
        Assert.DoesNotContain("could not be listed", fixture.Error.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// Where not every tree beside the main checkout's could be listed, that is said, with why, rather than taken for none: a
    /// leg whose own tree never built its variant there is then measured by the listed trees' builds alone.
    /// </summary>
    [Fact]
    public async Task TreesThatCouldNotBeListed_AreSaid_AndTheMainCheckoutsBuildStillCounts()
    {
        var fixture = Create(
            new() { ["arm"] = new LegConfig { Os = "linux", Processor = "arm64", Config = "debug", Worktree = "feature" } },
            rooms: (_, path) => path.Contains(".worktree-", StringComparison.Ordinal)
                ? Room(path, exists: false, recorded: null, free: 6)
                : Room(path, exists: true, recorded: 7L << 30, free: 6),
            trees: new KnownTrees { Unlisted = "the record cannot be read" });

        var report = await fixture.Service.CheckAsync(Root, null, LegWorkload.BuildAndTest, here: null, cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(Assert.Single(report.Placements).Runnable);
        Assert.Contains(
            "ssh pi: not every tree beside the main checkout could be listed, so a leg whose own tree never built its variant there is "
            + "measured by the listed trees' builds alone: the record cannot be read",
            fixture.Error.ToString(),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// What a build directory already holds counts against its need: one its own last build recorded needs no
    /// more room than it has, and one no build of this version recorded holds an amount nothing measured, so
    /// both are placed as they always were, however little is free.
    /// </summary>
    [Theory]
    [InlineData(8L << 30, null)]
    [InlineData(null, 100.0)]
    public async Task ABuildDirectoryAlreadyThere_CountsAgainstItsNeed_OrLeavesItUnknown(long? recorded, double? declared)
    {
        var fixture = Create(
            new() { ["arm"] = new LegConfig { Os = "linux", Processor = "arm64", Config = "debug", BuildSpaceGiB = declared } },
            rooms: (_, path) => Room(path, exists: true, recorded: recorded, free: 1));

        var report = await fixture.Service.CheckAsync(Root, null, LegWorkload.BuildAndTest, here: null, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(Assert.Single(report.Placements).Runnable);
    }

    /// <summary>
    /// Two hosts are two disks, though each names its filesystem '/': legs on each are counted apart, and both
    /// fit where either alone does.
    /// </summary>
    [Fact]
    public async Task LegsOnTwoHosts_AreCountedApart_ThoughTheirFilesystemsShareAName()
    {
        var fixture = Create(
            new()
            {
                ["arm"] = new LegConfig { Os = "linux", Processor = "arm64", Config = "debug", BuildSpaceGiB = 5 },
                ["x64"] = new LegConfig { Os = "linux", Processor = "x86_64", Config = "debug", Wsl = "Ubuntu", BuildSpaceGiB = 5 },
            },
            rooms: (_, path) => Room(path, exists: false, recorded: null, free: 8));

        var report = await fixture.Service.CheckAsync(Root, null, LegWorkload.BuildAndTest, here: null, cancellationToken: TestContext.Current.CancellationToken);

        Assert.All(report.Placements, placement => Assert.True(placement.Runnable, placement.Reason));
        Assert.Equal(["ssh pi", "wsl Ubuntu"], report.Placements.Select(placement => placement.Host!.Host.ToString()).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// What a leg declares is its need before anything recorded; what its own copy's build recorded is before
    /// the main checkout's copy's.
    /// </summary>
    [Theory]
    [InlineData(2.0, null, true)]
    [InlineData(null, 3L << 30, true)]
    [InlineData(null, null, false)]
    public async Task ALegsNeed_IsWhatItDeclares_ThenWhatItsOwnCopyRecorded_ThenTheMainCheckouts(double? declared, long? own, bool fits)
    {
        var fixture = Create(
            new() { ["arm"] = new LegConfig { Os = "linux", Processor = "arm64", Config = "debug", Worktree = "feature", BuildSpaceGiB = declared } },
            rooms: (_, path) => path.Contains(".worktree-", StringComparison.Ordinal)
                ? Room(path, exists: own is not null, recorded: own, free: 5)
                : Room(path, exists: true, recorded: 10L << 30, free: 5));

        var report = await fixture.Service.CheckAsync(Root, null, LegWorkload.BuildAndTest, here: null, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(fits, Assert.Single(report.Placements).Runnable);
    }

    /// <summary>
    /// Two legs that name one build directory need its room once: planning the run refuses them as sharing it,
    /// which a refusal for room the second never takes would otherwise hide.
    /// </summary>
    [Fact]
    public async Task TwoLegsNamingOneBuildDirectory_NeedItsRoomOnce()
    {
        var fixture = Create(
            new()
            {
                ["a"] = new LegConfig { Os = "linux", Processor = "arm64", Config = "debug", BuildSpaceGiB = 5 },
                ["b"] = new LegConfig { Os = "linux", Processor = "arm64", Config = "debug", BuildSpaceGiB = 5 },
            },
            rooms: (_, path) => Room(path, exists: false, recorded: null, free: 8));

        var report = await fixture.Service.CheckAsync(Root, null, LegWorkload.BuildAndTest, here: null, cancellationToken: TestContext.Current.CancellationToken);

        Assert.All(report.Placements, placement => Assert.True(placement.Runnable, placement.Reason));
    }

    /// <summary>
    /// A WSL leg needs its room on this machine's drive where WSL keeps the distribution's disk as well as on the
    /// disk itself, and shares that drive with this machine's own legs: turned away where the drive lacks it,
    /// however much the virtual disk says it has.
    /// </summary>
    [Fact]
    public async Task AWslLeg_NeedsItsRoomOnTheDriveWhereWslKeepsItsDisk_BesideThisMachinesOwnLegs()
    {
        var drive = new DiskSpace(8L << 30, 500L << 30, "C:\\");
        var fixture = Create(
            new()
            {
                ["native"] = new LegConfig { Os = "linux", Processor = "x86_64", Config = "debug", BuildSpaceGiB = 5 },
                ["wsl"] = new LegConfig { Os = "linux", Processor = "x86_64", Config = "release", Wsl = "Ubuntu", BuildSpaceGiB = 5 },
            },
            configure: config => config.BuildConfigs["release"] = new BuildConfiguration(),
            inspect: host => host.Kind == HostKind.Wsl
                ? Measurements[host] with { DiskImage = new RoomReading.Measured(drive) }
                : Measurements[host],
            rooms: (host, path) => host.Kind == HostKind.Local
                ? new ReportedBuildRoom(path, false, null, new RoomReading.Measured(drive))
                : Room(path, exists: false, recorded: null, free: 800));

        var report = await fixture.Service.CheckAsync(Root, null, LegWorkload.BuildAndTest, here: null, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(report.Placements.Single(placement => placement.Leg.Name == "native").Runnable);

        var turned = report.Placements.Single(placement => placement.Leg.Name == "wsl");
        Assert.False(turned.Runnable);
        Assert.Equal(
            "wsl Ubuntu: this leg needs ~5 GiB, as its buildSpaceGiB, 5, declares; 8 GiB free on 'C:\\', where WSL keeps its disk, beside the ~5 GiB 'native' need there",
            turned.Reason);
    }

    /// <summary>
    /// A leg whose need is known, on a host whose room could not be measured, is placed - nothing says it will
    /// not fit - and said to be unchecked, with why, rather than placed as though it had been checked.
    /// </summary>
    [Fact]
    public async Task ALegWhoseRoomCouldNotBeMeasured_IsPlaced_AndSaidToBeUnchecked()
    {
        var fixture = Create(
            new() { ["arm"] = new LegConfig { Os = "linux", Processor = "arm64", Config = "debug", BuildSpaceGiB = 5 } },
            rooms: (_, path) => new ReportedBuildRoom(path, false, null, new RoomReading.Unmeasured("the drive of a UNC path cannot be measured")));

        var report = await fixture.Service.CheckAsync(Root, null, LegWorkload.BuildAndTest, here: null, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(Assert.Single(report.Placements).Runnable);
        Assert.Contains(
            "leg 'arm' was placed on ssh pi without its room checked, which could not be measured there: the drive of a UNC path cannot be measured",
            fixture.Error.ToString(),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A host is asked the room where its copies are kept and each build directory a leg would fill there; a
    /// command that builds nothing asks about none, and turns nothing away for room: clean is how room is made.
    /// </summary>
    [Fact]
    public async Task ACommandThatBuildsNothing_AsksAboutNoBuildDirectory_AndTurnsNothingAwayForRoom()
    {
        var fixture = Create(
            new() { ["arm"] = new LegConfig { Os = "linux", Processor = "arm64", Config = "debug", BuildSpaceGiB = 100 } },
            rooms: (_, path) => Room(path, exists: false, recorded: null, free: 1));

        var copying = await fixture.Service.CheckAsync(Root, null, LegWorkload.Copy, here: null, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(Assert.Single(copying.Placements).Runnable);

        var asked = fixture.Inspector.RoomAsked.Single(entry => entry.Host == HostId.Ssh("pi")).Room;
        Assert.Equal("/home/pi/repo", asked.SpaceAt);
        Assert.Empty(asked.Builds);

        await fixture.Service.CheckAsync(Root, null, LegWorkload.BuildAndTest, here: null, cancellationToken: TestContext.Current.CancellationToken);

        var building = fixture.Inspector.RoomAsked.Last(entry => entry.Host == HostId.Ssh("pi")).Room;
        Assert.Equal("/home/pi/repo/build/arm64-none-debug", Assert.Single(building.Builds));
    }

    /// <summary>
    /// A command whose legs on a host work in a copy of their own there - a sweep - asks that host about the build
    /// directories in that copy, kept in the .legs of the host's copy, never about the host's copy's own: the room is
    /// reckoned for the tree the build is in.
    /// </summary>
    [Fact]
    public async Task ACommandWhoseHostLegsWorkInACopyOfTheirOwn_AsksAboutTheBuildDirectoriesInThatCopy()
    {
        var fixture = Create(
            new() { ["arm"] = new LegConfig { Os = "linux", Processor = "arm64", Config = "debug", BuildSpaceGiB = 1 } },
            rooms: (_, path) => Room(path, exists: false, recorded: null, free: 8));

        var report = await fixture.Service.CheckAsync(Root, null, MutationService.Workload, here: null, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(report.CopyOnHosts);
        Assert.True(Assert.Single(report.Placements).Runnable);

        var asked = fixture.Inspector.RoomAsked.Single(entry => entry.Host == HostId.Ssh("pi")).Room;

        // The leg's own build, and its first worker's - named by the variant's key, as the worker is - in its copy; the
        // host's copy's build of the variant is asked only as what a build of it came to there.
        Assert.Contains(asked.Builds, build => Regex.IsMatch(build, @"^/home/pi/repo/\.legs/[0-9a-f]{7}/build/arm64-none-debug$"));
        Assert.Contains(asked.Builds, build => Regex.IsMatch(build, @"^/home/pi/repo/\.legs/[0-9a-f]{7}/\.m/(?<key>[0-9a-f]{7})w-1/build/\k<key>$"));
    }

    /// <summary>
    /// A command that builds the legs of some systems alone - a step naming {buildDir} limited by runOn - asks about the
    /// build directory of a leg of those systems, and of no other: a leg it does not build needs no room. The system is
    /// matched ignoring case, as a leg's os is everywhere else.
    /// </summary>
    [Fact]
    public async Task ACommandBuildingOnlySomeSystems_AsksAboutTheBuildDirectoriesOfTheirLegsAlone()
    {
        var fixture = Create(
            new() { ["arm"] = new LegConfig { Os = "linux", Processor = "arm64", Config = "debug", BuildSpaceGiB = 1 } },
            rooms: (_, path) => Room(path, exists: false, recorded: null, free: 8));

        static BuildCause Deps(string os) => BuildCause.Of(new ActionStep { Name = "deps", WorkingDirectory = "{buildDir}", RunOn = [os] });

        var elsewhere = new LegWorkload(Build: false, Test: false, ["python3"]) { BuiltBy = [Deps("windows")] };
        await fixture.Service.CheckAsync(Root, null, elsewhere, here: null, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Empty(fixture.Inspector.RoomAsked.Last(entry => entry.Host == HostId.Ssh("pi")).Room.Builds);

        var linux = elsewhere with { BuiltBy = [Deps("Linux")] };
        await fixture.Service.CheckAsync(Root, null, linux, here: null, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(
            "/home/pi/repo/build/arm64-none-debug",
            Assert.Single(fixture.Inspector.RoomAsked.Last(entry => entry.Host == HostId.Ssh("pi")).Room.Builds));
    }

    /// <summary>
    /// A sweep of a leg's mutation arms fills its first worker's build directory, never the leg's own: the host is asked
    /// about that one too, and the leg is placed by the room its build still needs - the least a sweep runs with - where
    /// the leg's own build, which needs it all, is turned away.
    /// </summary>
    [Fact]
    public async Task ASweep_IsPlacedByTheRoomItsFirstWorkersBuildStillNeeds()
    {
        // Kept in the copy of its own the sweep works in on the host, in the .legs of the host's copy.
        const string Worker = "/home/pi/repo/.legs/aa1fa54/.m/aa1fa54w-1/build/aa1fa54";

        var fixture = Create(
            new() { ["arm"] = new LegConfig { Os = "linux", Processor = "arm64", Config = "debug", Ssh = "pi", BuildSpaceGiB = 6 } },
            rooms: (_, path) => path == Worker ? Room(path, exists: true, recorded: 4L << 30, free: 3) : Room(path, exists: false, recorded: null, free: 3));

        var sweeping = await fixture.Service.CheckAsync(Root, null, MutationService.Workload, here: null, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Contains(Worker, fixture.Inspector.RoomAsked.Last(entry => entry.Host == HostId.Ssh("pi")).Room.Builds);
        Assert.True(Assert.Single(sweeping.Placements).Runnable, Assert.Single(sweeping.Placements).Reason);

        // The 2 GiB that worker's build still needs, which a host with 1 GiB free has not.
        var cramped = Create(
            new() { ["arm"] = new LegConfig { Os = "linux", Processor = "arm64", Config = "debug", Ssh = "pi", BuildSpaceGiB = 6 } },
            rooms: (_, path) => path == Worker ? Room(path, exists: true, recorded: 4L << 30, free: 1) : Room(path, exists: false, recorded: null, free: 1));
        var refused = await cramped.Service.CheckAsync(Root, null, MutationService.Workload, here: null, cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(Assert.Single(refused.Placements).Runnable);

        var building = await fixture.Service.CheckAsync(Root, null, LegWorkload.BuildAndTest, here: null, cancellationToken: TestContext.Current.CancellationToken);

        Assert.DoesNotContain(Worker, fixture.Inspector.RoomAsked.Last(entry => entry.Host == HostId.Ssh("pi")).Room.Builds);
        Assert.False(Assert.Single(building.Placements).Runnable);
    }

    /// <summary>
    /// A self-test of the sweep builds the fixture this tool carries, never the leg's tree: no host is asked about a build
    /// directory of the leg's, and a leg whose own build would not fit is placed, with no room carried to its admission.
    /// </summary>
    [Fact]
    public async Task ASelfTest_IsPlacedByNoRoomABuildOfTheLegsTreeNeeds()
    {
        var fixture = Create(
            new() { ["arm"] = new LegConfig { Os = "linux", Processor = "arm64", Config = "debug", Ssh = "pi", BuildSpaceGiB = 6 } },
            rooms: (_, path) => Room(path, exists: false, recorded: null, free: 3));

        var testing = await fixture.Service.CheckAsync(Root, null, MutationService.SelfTestWorkload, here: null, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Empty(fixture.Inspector.RoomAsked.Last(entry => entry.Host == HostId.Ssh("pi")).Room.Builds);
        Assert.True(Assert.Single(testing.Placements).Runnable, testing.Placements[0].Reason);
        Assert.Null(testing.Placements[0].Need);
    }

    /// <summary>
    /// The survey reads, for each host it reaches, the rule its heavy legs are admitted by from the settings file of the
    /// machine that admits them as that machine answered - this one's for itself and for its WSL distribution, an ssh
    /// host's own for it - over config.json's section for that machine and its defaults, saying where each field came
    /// from; a host whose settings file could not be read is said to be, and each placed leg's host carries what was read.
    /// </summary>
    [Fact]
    public async Task TheSurvey_ReadsEachHostsAdmission_FromTheSettingsFileOfTheMachineThatAdmitsIt_OverConfigJson()
    {
        var unread = "This machine's settings file '~/settings.json' could not be read: the disk is unwell.";
        var fixture = Create(
            new() { ["arm"] = HostDoubles.Leg("linux", "arm64") },
            defaultsAdmission: new AdmissionSettings { MaxMemoryPercent = 80 },
            localAdmission: new AdmissionSettings { HeavyLegs = 2, MinFreeGiB = 4 },
            inspect: host => Measurements[host] with
            {
                MachineSettings = host.Kind == HostKind.Ssh
                    ? new MachineSettingsAnswer("~/settings.json", Problem: unread)
                    : new MachineSettingsAnswer("/u/settings.json", new AdmissionSettings { HeavyLegs = 3 }),
            });

        var report = await fixture.Service.CheckAsync(Root, null, LegWorkload.BuildAndTest, here: null, cancellationToken: TestContext.Current.CancellationToken);
        var hosts = report.Hosts.ToDictionary(host => host.Host);
        var local = "heavyLegs 3 from the machine's settings file '/u/settings.json'; maxMemoryPercent 80 from config.json's defaults.admission; "
            + "settleSeconds [15, 90], pollSeconds 30, maxWaitMinutes 60, reclaimIdleBuilds false, processes the machine's logical processors, agents 8, "
            + "ageAfterMinutes 10 built in; minFreeGiB 4 from config.json's hosts.local admission";

        Assert.Equal(local, hosts[HostId.Local].Admission?.Describe());
        Assert.Equal(local, hosts[HostId.Wsl("Ubuntu")].Admission?.Describe());
        Assert.Null(hosts[HostId.Ssh("pi")].Admission);
        Assert.Equal(unread, hosts[HostId.Ssh("pi")].AdmissionUnread);
        Assert.Equal(unread, Assert.Single(report.Placements).Host?.AdmissionUnread);
    }

    /// <summary>
    /// In a WSL distribution running legs another machine sent it, the rule this machine's legs are admitted by is the one a
    /// run there admits them by: the sending machine's settings file, carried with them, under hosts.local - never the
    /// distribution's own file, which is another machine's to them, unreadable or not.
    /// </summary>
    [Fact]
    public async Task InADistributionServingSentLegs_TheRuleIsTheSendersSettingsFiles_AsTheRunAdmitsBy()
    {
        var fixture = Create(
            new() { ["arm"] = HostDoubles.Leg("linux", "arm64") },
            defaultsAdmission: new AdmissionSettings { MaxMemoryPercent = 80 },
            localAdmission: new AdmissionSettings { MinFreeGiB = 4 },
            inspect: host => Measurements[host] with
            {
                MachineSettings = new MachineSettingsAnswer("/home/dev/.local/share/dssharness/settings-d.json", Problem: "the distribution's own file is unwell"),
            },
            origin: CommandOrigin.Served(Dispatch.Of(new HostAgentRequest
            {
                Kind = HostAgentRequestKind.Run,
                MachineAdmission = new AdmissionSettings { HeavyLegs = 4 },
            })));

        var report = await fixture.Service.CheckAsync(Root, null, LegWorkload.BuildAndTest, here: HostId.Wsl("Ubuntu"), cancellationToken: TestContext.Current.CancellationToken);
        var local = report.Hosts.Single(host => host.Host == HostId.Local);

        Assert.Null(local.AdmissionUnread);
        Assert.Equal(
            "heavyLegs 4 from the settings file of the machine that sent the leg; maxMemoryPercent 80 from config.json's defaults.admission; "
                + "settleSeconds [15, 90], pollSeconds 30, maxWaitMinutes 60, reclaimIdleBuilds false, processes the machine's logical processors, agents 8, "
                + "ageAfterMinutes 10 built in; minFreeGiB 4 from config.json's hosts.local admission",
            local.Admission?.Describe());
    }

    /// <summary>What a host answers about a build directory: whether it is there, what it recorded, the room on '/'.</summary>
    private static ReportedBuildRoom Room(string path, bool exists, long? recorded, long free)
        => new(path, exists, recorded, new RoomReading.Measured(new DiskSpace(free << 30, 48L << 30, "/")));

    private static Fixture Create(
        Dictionary<string, LegConfig> legs,
        Action<HarnessConfig>? configure = null,
        Func<HostId, HostReport>? inspect = null,
        Func<HostId, string, ReportedBuildRoom>? rooms = null,
        KnownTrees? trees = null,
        AdmissionSettings? defaultsAdmission = null,
        AdmissionSettings? localAdmission = null,
        string? root = null,
        HostItems? items = null,
        CommandOrigin? origin = null,
        IFileSystem? files = null)
    {
        var config = new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Defaults = new HarnessDefaults { Admission = defaultsAdmission },
            Hosts = new HostsConfig
            {
                Local = new LocalHostConfig { Admission = localAdmission },
                Wsl = { ["Ubuntu"] = new WslHostConfig { RepositoryPath = "/home/dev/repo" } },
                Ssh = { ["pi"] = new SshHostConfig { RepositoryPath = "/home/pi/repo" } },
            },
        };

        foreach (var (name, leg) in legs)
        {
            config.Legs[name] = leg;
        }

        configure?.Invoke(config);

        var inspector = new RecordingInspector(inspect ?? (host => Measurements[host])) { BuildRooms = rooms };
        var output = new StringWriter();
        var error = new StringWriter();

        var service = new LegsService(
            HostDoubles.Loader(config, root ?? Root, items: items),
            inspector,
            trees ?? new KnownTrees(),
            HostDoubles.Platform(),
            new ConsoleHarnessOutput(output, error, verbose: false),
            files ?? new PhysicalFileSystem(FilePermissionsFactory.Create()),
            origin);

        return new Fixture(service, inspector, output, error);
    }

    private sealed record Fixture(LegsService Service, RecordingInspector Inspector, StringWriter Output, StringWriter Error);
}
