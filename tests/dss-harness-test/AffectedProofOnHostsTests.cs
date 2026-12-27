using System.Text.Json;
using DssHarness.Core.Build;
using DssHarness.Core.Codebase;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.Hosts;
using DssHarness.Core.Legs;
using DssHarness.Core.Mutations;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;
using DssHarness.Core.Sync;
using DssHarness.Core.Testing;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>
/// prove-affected-tests over a leg another machine runs, its host a double: the host's own tool is asked for the proof, in a
/// copy of the leg's own there, and what it answers is this run's. What that tool does there, given such a leg, is
/// <see cref="AffectedProofTests"/>' to hold, over a real build.
/// </summary>
public sealed class AffectedProofOnHostsTests
{
    /// <summary>The run the host proves the leg under, as its ledger names it.</summary>
    private const string HostRun = "20261227-101112-0a1b2c3d";

    /// <summary>What the host answers: an arm caught and one missed, each with where the host keeps its records.</summary>
    private const string Answered = $$"""
        {"runId": "{{HostRun}}", "runDirectory": "~/repo/.legs/v/.harness-config/runs/{{HostRun}}", "verdict": "failed",
         "legs": [{"leg": "pi", "verdict": "failed", "detail": "1 arm(s) caught, 1 missed, 0 not judged", "durationSeconds": 9, "commandSeconds": 8,
          "proofs": [
           {"arm": "charge", "verdict": "caught", "detail": "1 test(s) reddened, each run by the selection", "listed": 4, "selected": ["Fixture"],
            "red": ["Fixture.Charge"], "missed": [], "reached": [], "selectedSeconds": 1, "wholeSeconds": 4, "records": "~/proof/pi/charge"},
           {"arm": "depth", "verdict": "missed", "detail": "1 red test(s) the selection did not run", "listed": 4, "selected": ["Fixture"],
            "red": ["Other.Depth"], "missed": [{"test": "Other.Depth", "known": "'tests/other.cpp' line 7"}],
            "reached": [{"test": "Fixture.Charge", "path": ["charge changed", "Fixture.Charge calls it"]}], "selectedSeconds": 1, "wholeSeconds": 4, "records": "~/proof/pi/depth"}]}]}
        """;

    /// <summary>
    /// A leg an ssh host runs is proved there, as a sweep's leg is swept there: the host's tool is given the command, the leg,
    /// who it is and the arms as they were given, in a copy of the leg's own kept in the host's copy of the tree - never that
    /// copy, which other variants build in while an arm stands in it - and nothing is built, tested or asked of a graph here.
    /// Its line is the leg's: each arm's proof as the host wrote it, in this run's ledger too, and a missed arm fails the run.
    /// </summary>
    [Fact]
    public async Task ALegAnotherMachineRuns_IsProvedThere_InACopyOfItsOwn_AndItsProofsAreItsLines()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = OnPi();
        var hosts = new ScriptedHostCommands((_, command) =>
        {
            ScriptedHostCommands.Answer(command, Answered);

            return HostResults.Finished(command, HarnessExit.CommandFailed);
        });
        var here = new Here();

        var result = await Proof(temp, harness, config, hosts, here).ExecuteAsync(
            new AffectedProofRequest { Directory = temp.Path, LegNames = ["pi"], ArmNames = ["charge,depth"], Json = true },
            RunId.New(),
            TestContext.Current.CancellationToken);
        var outcome = result.ToOutcome(json: true, harness.Output.Shown);

        var sent = Assert.Single(hosts.Calls.Select(call => HostResults.Sent(call.Command)), request => request.Kind == HostAgentRequestKind.Run);
        var copy = LegCopies.PathOf("/home/pi/repo", VariantKey.For(config, config.Legs["pi"], "linux"));

        Assert.Equal($"prove-affected-tests --legs=pi --json --here={HostId.Ssh("pi")} --arms=charge,depth", string.Join(' ', sent.Arguments));
        Assert.Equal(copy, sent.Directory);
        Assert.Contains(
            here.Sync.ReceivedCalls(),
            call => call.GetMethodInfo().Name == nameof(ISyncService.SyncAsync) && Equals(call.GetArguments()[2], copy) && ((SyncOptions)call.GetArguments()[3]!).KeptIn == "/home/pi/repo");
        Assert.Empty(here.Builds.ReceivedCalls());
        Assert.Empty(here.Tests.ReceivedCalls());
        Assert.Empty(here.Graphs.ReceivedCalls());

        Assert.Equal(HarnessExit.CommandFailed, outcome.ExitCode);

        using var document = JsonDocument.Parse(Assert.Single(outcome.Data));
        var leg = Assert.Single(document.RootElement.GetProperty("legs").EnumerateArray());
        using var answered = JsonDocument.Parse(Answered);

        Assert.Equal(("failed", HostRun), (leg.GetProperty("verdict").GetString(), leg.GetProperty("hostRunId").GetString()));
        Assert.True(
            JsonElement.DeepEquals(answered.RootElement.GetProperty("legs")[0].GetProperty("proofs"), leg.GetProperty("proofs")),
            leg.GetProperty("proofs").GetRawText());
    }

    /// <summary>
    /// A host lost under the proof, and on every try after it, leaves the leg unavailable and the run incomplete: each try on
    /// the leg's line, and nothing of the proof said to have failed.
    /// </summary>
    [Fact]
    public async Task AHostLostUnderTheProof_LeavesTheRunIncomplete_EachTryToldOnTheLegsLine()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var clock = new JumpingClock();
        var hosts = new ScriptedHostCommands((_, command) => HostResults.Sent(command).Kind == HostAgentRequestKind.Run
            ? HostResults.Lost()
            : HostResults.Failed(HostProbes.SshFailed, "ssh: connect to host 192.0.2.10 port 22: Connection refused\n"));

        var result = await Proof(temp, harness, OnPi(), hosts, new Here(), clock).ExecuteAsync(
            new AffectedProofRequest { Directory = temp.Path, LegNames = ["pi"], Json = true },
            RunId.New(),
            TestContext.Current.CancellationToken);
        var outcome = result.ToOutcome(json: true, harness.Output.Shown);

        Assert.Equal(HarnessExit.Incomplete, outcome.ExitCode);
        Assert.Equal(HostOutages.Schedule, clock.Waits);

        using var document = JsonDocument.Parse(Assert.Single(outcome.Data));
        var leg = Assert.Single(document.RootElement.GetProperty("legs").EnumerateArray());

        Assert.Equal("skipped-unavailable", leg.GetProperty("verdict").GetString());
        Assert.False(leg.TryGetProperty("proofs", out _));
        Assert.Equal(
            ["1 lost", "2 lost-again", "3 lost-again", "4 lost-again", "4 spent"],
            leg.GetProperty("outages").EnumerateArray().Select(outage => $"{outage.GetProperty("try").GetInt32()} {outage.GetProperty("came").GetString()}"));
    }

    /// <summary>What this machine would prove a leg of its own by, each a double that is asked nothing for a host's.</summary>
    private sealed class Here
    {
        public ISyncService Sync { get; } = SyncKit.ServiceDouble();

        public IBuildService Builds { get; } = Substitute.For<IBuildService>();

        public ITestService Tests { get; } = Substitute.For<ITestService>();

        public ICodebaseGraphService Graphs { get; } = Substitute.For<ICodebaseGraphService>();
    }

    /// <summary>The configuration a sweep's rows use, with a leg an ssh host runs.</summary>
    private static HarnessConfig OnPi()
    {
        var config = MutationServiceTests.Sweepable();

        config.Hosts.Ssh["pi"] = new SshHostConfig { RepositoryPath = "/home/pi/repo" };
        config.Legs["pi"] = new LegConfig { Os = "linux", Processor = "arm64", Config = "debug", Toolchain = "gcc", Project = "app", Ssh = "pi" };

        return config;
    }

    /// <summary>The proof as the command builds it, over a repository in <paramref name="temp"/> holding a registry of two arms, its one host reached through <paramref name="hosts"/>.</summary>
    private static AffectedProof Proof(TempDirectory temp, HarnessFactory harness, HarnessConfig config, ScriptedHostCommands hosts, Here here, TimeProvider? clock = null)
    {
        MutationServiceTests.WriteRepository(temp);

        var loader = HostDoubles.Loader(config, temp.Path, temp.Path);
        var inspector = new RecordingInspector(host => host.Kind == HostKind.Local
            ? new HostReport { Host = host, Os = "windows", Processor = "x86_64" }
            : new HostReport { Host = host, Os = "linux", Processor = "arm64", Session = new HostSession(new HostConnection { Host = host, Address = "192.0.2.10" }, ".dotnet/tools/dssharness") });

        return new AffectedProof(
            loader,
            new ArmListingReader(SyncKit.Service(harness, loader), harness.FileSystem, harness.Platform),
            MutationServiceTests.LegRuns(harness, temp, loader, inspector, here.Sync, hosts, clock: clock),
            here.Builds,
            here.Tests,
            new CMakeToolchainReader(harness.FileSystem, harness.Platform),
            here.Graphs,
            harness.FileSystem,
            harness.Platform,
            harness.Output);
    }
}
