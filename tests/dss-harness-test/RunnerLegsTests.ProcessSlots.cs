using DssHarness.Core.Application;
using DssHarness.Core.Application.Legs;
using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Runners;
using DssHarness.Core.Runs;

namespace DssHarness.Tests;

public sealed partial class RunnerLegsTests
{
    /// <summary>
    /// A runner's run on a leg asks the leg's machine for each heavy step's process slot as every unit of the leg's work is
    /// asked: the run is given the work's own way to ask.
    /// </summary>
    [Fact]
    public async Task ARunnersRun_AsksForItsStepsSlots_AsItsLegsWorkAsks()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = Config(harness);

        config.PredefinedRunners["a"] = new RunnerConfig { Phases = [new RunnerPhase { Name = "compile", Command = ["dotnet", "build"] }] };

        var leg = config.Legs["native"];
        var variant = VariantKey.For(config, leg, harness.Platform.PlatformKey);
        var host = new HostReport { Host = HostId.Local, Os = harness.Platform.PlatformKey, Processor = harness.Platform.Processor };
        Func<UnitAdmission, CancellationToken, Task<Admission?>> admit = (_, _) => Task.FromResult<Admission?>(null);
        var work = new LegWork(
            new PlacedLeg("native", leg, host, null, variant, temp.Path, temp.Path, variant.DirectoryUnder(temp.Path), new LocalHostConfig(), Emulated: false),
            new HarnessContext(new HarnessLayout(temp.Path, temp.Path), config),
            RunId.New(),
            temp.Combine("runs", "r1"),
            Time: false)
        {
            AdmitUnit = admit,
        };
        var runs = new ChainedRuns(new Dictionary<string, string>(StringComparer.Ordinal));
        var toolchains = new CMakeToolchainReader(new PhysicalFileSystem(FilePermissionsFactory.Create()), new HostPlatform());

        var confirmed = await RunnerLegs.ConfirmAsync(runs, toolchains, config, work, new RunCheckCall("a", "a"), built: true, [new RunCheckCall("probe", "probe")], InputsGiven.None, Token);

        Assert.True(confirmed.Success);
        Assert.Same(admit, Assert.Single(runs.Ran).AdmitUnit);
    }
}
