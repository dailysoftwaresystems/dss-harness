using System.Text.Json;
using DssHarness.Core.Application.Legs;
using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Legs;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Affected;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary><c>test --affected</c> over legs placed here, in a WSL distribution and on an ssh host.</summary>
public sealed partial class LegRunServiceTests
{
    /// <summary>
    /// A leg on another machine is sent the ask made here, as the bytes it is kept as, and never the option a person typed,
    /// which its host would ask again of its copy; and what chose is kept whole in the run's records here.
    /// </summary>
    /// <param name="wsl">Whether the leg runs in a WSL distribution, rather than on an ssh host.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ALegOnAnotherMachine_IsSentWhatWasChosenBy_NeverTheQuestion(bool wsl)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        HostCommand? sent = null;
        LegRunResult? came = null;
        var ask = new AffectedAsk(
            CheckoutAffected.Item,
            "what changed since 'main'",
            [],
            AffectedAnswer.None with { Tests = [new AffectedReach(new AffectedTest("t:A", "A", "tests/A.cs", 1, 1, ["xunit"]) { Name = "A" }, [], [])] });
        var hosts = new ScriptedHostCommands((_, command) =>
        {
            sent = command;
            ScriptedHostCommands.Answer(command, """{"legs": [{"leg": "remote", "verdict": "passed", "durationSeconds": 1, "commandSeconds": 1}]}""");

            return HostResults.Finished(command, 0);
        });
        var config = new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Hosts = new HostsConfig
            {
                Wsl = { ["Ubuntu"] = new WslHostConfig { RepositoryPath = "/home/dev/repo" } },
                Ssh = { [HostName] = new SshHostConfig { RepositoryPath = HostTree } },
            },
            Legs =
            {
                ["remote"] = wsl
                    ? new LegConfig { Os = "linux", Processor = "x86_64", Config = "debug", Wsl = "Ubuntu" }
                    : new LegConfig { Os = "linux", Processor = "arm64", Config = "debug", Ssh = HostName },
            },
        };
        var inspector = new RecordingInspector(host => new HostReport
        {
            Host = host,
            Os = host.Kind == HostKind.Local ? harness.Platform.PlatformKey : "linux",
            Processor = host.Kind == HostKind.Ssh ? "arm64" : "x86_64",
            Session = host.Kind == HostKind.Local ? null : Session(host),
        });

        await OutcomeAsync(
            temp,
            harness,
            config,
            inspector,
            new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.Copy },
            hosts: hosts,
            reached: result => came = result,
            through: (runs, loader, run, stop) => Affected(harness, Substitute.For<IBuildService>(), runs, loader, ask)
                .RunAsync(new TestLegsRequest { Directory = temp.Path, Json = true, SkipBuild = true, Since = new AffectedSince("main") }, run, stop));

        var arguments = JsonSerializer.Deserialize<HostAgentRequest>(sent!.StandardInput.Read(), HostAgentProtocol.JsonOptions)!.Arguments;
        var at = arguments.IndexOf(HostArgument.Of(AffectedAsk.Option));

        Assert.Equal(HostArgument.Carrying(ask.Carried()), arguments[at + 1]);
        Assert.DoesNotContain(HostArgument.Of(AffectedSince.Option), arguments);

        var kept = JsonStateFile.Read<AffectedAsk>(harness.FileSystem, Path.Combine(came!.RunDirectory!, OrchestratorLayout.AffectedAskFileName))!;
        Assert.Equal(ask.Carried(), kept.Carried());
        Assert.Contains($"test: what chose the tests: {Path.Combine(came.RunDirectory!, OrchestratorLayout.AffectedAskFileName)}", harness.StandardOutput.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A leg whose changes reach no test ends skipped, nothing of it built or tested, its line saying so, and the command ends
    /// 0, as a work item's test step that selects nothing is skipped.
    /// </summary>
    [Fact]
    public async Task ALegWhoseChangesReachNoTest_IsSkipped_NothingOfItBuilt()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var builds = Substitute.For<IBuildService>();
        LegRunResult? came = null;

        var outcome = await OutcomeAsync(
            temp,
            harness,
            OneLeg(harness),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.Copy },
            reached: result => came = result,
            through: (runs, loader, run, stop) => Affected(harness, builds, runs, loader, new AffectedAsk(CheckoutAffected.Item, "what changed", [], AffectedAnswer.None))
                .RunAsync(new TestLegsRequest { Directory = temp.Path, Json = true, Since = new AffectedSince(null) }, run, stop));

        using var document = JsonDocument.Parse(Assert.Single(outcome.Data));
        var leg = Assert.Single(document.RootElement.GetProperty("legs").EnumerateArray());

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal(("skipped-not-selected", "it was not built"), (leg.GetProperty("verdict").GetString(), leg.GetProperty("detail").GetString()));
        Assert.True(leg.GetProperty("affected").GetProperty("reachedNothing").GetBoolean());
        Assert.Empty(builds.ReceivedCalls());
        Assert.NotNull(came!.RunDirectory);
    }

    /// <summary>
    /// A leg an ask names to be built is built though its changes reach no test of it: a failure of that build is what the work is there to mend, and
    /// nothing else says whether it is gone. Red where it is passed over as any other leg nothing is chosen on.
    /// </summary>
    [Fact]
    public async Task ALegItsAskNamesToBuild_IsBuilt_ThoughItsChangesReachNoTest()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var builds = Substitute.For<IBuildService>();
        var config = OneLeg(harness);
        config.Projects.Add(new ProjectConfig { Name = "shop", Type = "dotnet", Path = "Shop.csproj" });

        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.Copy },
            through: (runs, loader, run, stop) => Affected(harness, builds, runs, loader, new AffectedAsk(CheckoutAffected.Item, "what changed", [], AffectedAnswer.None) { Builds = ["native"] })
                .RunAsync(new TestLegsRequest { Directory = temp.Path, Json = true, Since = new AffectedSince(null) }, run, stop));

        Assert.True(builds.ReceivedCalls().Any(), $"{outcome.ExitCode}: {outcome.Message} {string.Join(' ', outcome.Data)} {harness.StandardError}");
    }

    /// <summary>The test use case over <paramref name="runs"/>, what the checkout changed being <paramref name="ask"/>.</summary>
    private static TestLegs Affected(HarnessFactory harness, IBuildService builds, LegRunService runs, IHarnessContextLoader loader, AffectedAsk ask)
    {
        var affected = Substitute.For<ICheckoutAffected>();
        affected.AskAsync(Arg.Any<string>(), Arg.Any<AffectedSince>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(new CheckoutAsk(ask, "main", "c0", 1));

        return new TestLegs(
            builds,
            Substitute.For<ITestService>(),
            new CMakeToolchainReader(harness.FileSystem, harness.Platform),
            runs,
            new AffectedByLeg(loader, affected, harness.FileSystem, harness.Platform, harness.Output));
    }
}
