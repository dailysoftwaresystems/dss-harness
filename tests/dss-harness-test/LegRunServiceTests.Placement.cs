using System.Text.Json;
using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.Hosts;
using DssHarness.Core.Legs;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;

namespace DssHarness.Tests;

/// <content>What a run remembers of the machine each of its legs ran on, for the commands after it.</content>
public sealed partial class LegRunServiceTests
{
    /// <summary>
    /// A build keeps which machine holds it before its work, so one that fails is still the newest, and how long it took only
    /// where it passed; a test of what is built then goes to that machine alone and is sent there, its line and <c>placed</c>
    /// saying why. Red where a run remembers nothing: the test is run here, on no build of the tree; and where a build made in
    /// another directory - a sweep's, one in place of a leg's copy - is taken for the tree's newest.
    /// </summary>
    [Fact]
    public async Task ATestOfWhatIsBuilt_GoesToTheMachineItWasBuiltOn_ItsLineSayingWhy()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var records = Path.Combine(temp.Path, "machine", "legs");
        var machines = new LegMachines(harness.FileSystem, harness.Output, () => records);
        var config = new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Hosts = new HostsConfig { Ssh = { [HostName] = new SshHostConfig { RepositoryPath = HostTree } } },
            Legs = { ["native"] = HostDoubles.Leg(harness.Platform.PlatformKey, harness.Platform.Processor) },
        };
        var variant = VariantKey.For(config, config.Legs["native"], harness.Platform.PlatformKey).DirectoryName;
        RecordingInspector Hosts() => new(host => new HostReport { Host = host, Os = harness.Platform.PlatformKey, Processor = harness.Platform.Processor, Session = host.Kind == HostKind.Local ? null : Session(host) });
        var sent = new List<string>();
        var hosts = new ScriptedHostCommands((_, command) =>
        {
            sent.Add(string.Join(' ', command.Arguments));
            ScriptedHostCommands.Answer(command, """{"legs": [{"leg": "native", "verdict": "passed", "durationSeconds": 1, "commandSeconds": 1}]}""");

            return HostResults.Finished(command, 0);
        });
        Task<CommandOutcome> RunAsync(LegWorkload workload, LegVerdict verdict, LocalTrees trees = LocalTrees.AsConfigured)
            => OutcomeAsync(
                temp,
                harness,
                config,
                Hosts(),
                new LegRunRequest(temp.Path, null, Json: true) { Workload = workload, LocalTrees = trees },
                work: leg => new LegEntry { Leg = leg.Leg.Name, Verdict = verdict, Detail = "ran" },
                hosts: hosts,
                machines: machines);

        // Kept here by an option, which weighs nothing: whether it built from nothing is not told, so no time of it is kept.
        _ = await RunAsync(LegWorkload.BuildOnly, LegVerdict.Passed, LocalTrees.InPlace);
        Assert.Null(machines.MinutesOf(temp.Path, "test", "native", "local", cold: false));

        // Built here, and red: the newest all the same, and no time of it kept.
        _ = await RunAsync(LegWorkload.BuildOnly, LegVerdict.Failed);
        Assert.Equal("local", machines.HomeOf(temp.Path, variant)?.NewestBuilt);
        Assert.Null(machines.MinutesOf(temp.Path, "test", "native", "local", cold: false));

        _ = await RunAsync(LegWorkload.BuildOnly, LegVerdict.Passed);
        Assert.NotNull(machines.MinutesOf(temp.Path, "test", "native", "local", cold: false));
        Assert.Empty(sent);

        // Another run built it on the host since.
        machines.Left(temp.Path, variant, HostId.Ssh(HostName).ToString(), builds: true);
        var tested = await RunAsync(new LegWorkload(Build: false, Test: true, []), LegVerdict.Poisoned);

        _ = Assert.Single(sent);

        // A sweep's workers and a run in place of a leg that works in a copy build nothing a later test here would find.
        _ = await RunAsync(LegWorkload.BuildOnly with { CopyOnHosts = true, AdmitsEachUnit = true }, LegVerdict.Passed, LocalTrees.InPlace);
        config.Legs["native"] = new LegConfig { Os = harness.Platform.PlatformKey, Processor = harness.Platform.Processor, Config = "debug", LocalCopy = true };
        _ = await RunAsync(LegWorkload.BuildOnly, LegVerdict.Passed, LocalTrees.InPlace);
        config.Legs["native"] = HostDoubles.Leg(harness.Platform.PlatformKey, harness.Platform.Processor);
        Assert.Equal("ssh pi", machines.HomeOf(temp.Path, variant)?.NewestBuilt);

        using var document = JsonDocument.Parse(Assert.Single(tested.Data));
        var placed = Assert.Single(document.RootElement.GetProperty("legs").EnumerateArray()).GetProperty("placed");
        Assert.Equal(("ssh pi", "which holds its newest build; local holds an older one"), (placed.GetProperty("host").GetString(), placed.GetProperty("because").GetString()));

        // Read back as it was written, for a report of a run that ended.
        var line = LedgerDocument.Read(tested.Data[0])!.Report(text => text, durationWarningFactor: 0).Lines.Single();
        Assert.Equal("placed on ssh pi, which holds its newest build; local holds an older one", line.Chosen?.Describe());
    }
}
