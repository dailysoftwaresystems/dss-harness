using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Hosts;
using DssHarness.Core.Legs;
using DssHarness.Core.Mutations;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runners;
using DssHarness.Core.Runs;
using DssHarness.Core.SetUps;
using DssHarness.Core.Space;
using DssHarness.Core.Sync;
using DssHarness.Core.Testing.Affected;
using DssHarness.Core.Testing.Shards;
using DssHarness.Core.Tools;
using DssHarness.Core.Worktrees;

namespace DssHarness.Tests;

/// <summary>
/// What becomes of a leg whose host's copy cannot be brought up to date before it runs, and where a
/// leg goes. Each copy problem is about one tree at one moment, so the legs on that tree say so under
/// their own verdict and every other leg still reports. A tree another run held ended the whole run,
/// and a transport that would not start failed every leg on the tree, as though its code had.
/// </summary>
public sealed partial class LegRunServiceTests
{
    private const string HostName = "pi";

    private const string HostTree = "/home/pi/repo";

    /// <summary>
    /// A tree another run is building on cannot be replaced, so the legs that need it are
    /// refused-locked, naming the run in the way, and nothing is carried there. Their own variant's
    /// lock is free - another run holds another variant - so it is the refused sync alone that keeps
    /// them off a copy this run never brought up to date.
    /// </summary>
    [Fact]
    public async Task ATreeAnotherRunIsUsing_RefusesItsLegs_AndTheOtherLegsStillReport()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var sync = SyncKit.ServiceDouble();
        var runLock = new RunLock(harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord);

        await using var held = await runLock.AcquireAsync(
            new HarnessLayout(temp.Path, temp.Path),
            new LockRequest
            {
                Host = HostId.Ssh(HostName).ToString(),
                Tree = HostTree,
                Variant = "arm64-other-release",
                Scope = LockScope.TreeShared,
                RunId = RunId.New(),
                Command = "build",
            },
            TestContext.Current.CancellationToken);

        var verdicts = await RunAsync(temp, harness, TwoLegs(harness), SshAndLocal(harness), new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.Copy }, runLock, sync);

        Assert.Equal("passed", verdicts["native"].Verdict);
        Assert.Equal("refused-locked", verdicts["arm"].Verdict);
        Assert.Contains(held.Entry.Holder.RunId, verdicts["arm"].Detail, StringComparison.Ordinal);
        await sync.DidNotReceiveWithAnyArgs().SyncAsync(default!, default!, default!, default!, TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// A leg of a command whose legs on a host work in a copy of their own there - a sweep - is synced from this run's
    /// reading into that copy, kept in the .legs of the host's copy, and works there: a run building in the host's copy,
    /// of its own variant even, holds none of it off, and the host's copy is made where it is not there yet.
    /// </summary>
    [Fact]
    public async Task ALegThatWorksInACopyOfItsOwnOnAHost_IsNotHeldOffByARunInTheHostsCopy()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var sync = SyncKit.ServiceDouble();
        var runLock = new RunLock(harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord);
        var config = TwoLegs(harness);
        var variant = VariantKey.For(config, config.Legs["arm"], "linux");
        var copy = LegCopies.PathOf(HostTree, variant);

        await using var held = await runLock.AcquireAsync(
            new HarnessLayout(temp.Path, temp.Path),
            PlacedLeg.BuildLock(HostId.Ssh(HostName), HostTree, variant, RunId.New(), "test"),
            TestContext.Current.CancellationToken);

        HostCommand? sent = null;
        var hosts = new ScriptedHostCommands((_, command) =>
        {
            sent = command;
            ScriptedHostCommands.Answer(command, """{"legs": [{"leg": "arm", "verdict": "passed", "durationSeconds": 1, "commandSeconds": 1}]}""");

            return HostResults.Finished(command, 0);
        });

        var verdicts = Verdicts(await OutcomeAsync(
            temp,
            harness,
            config,
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, ["arm"], Json: true) { Workload = LegWorkload.Copy with { CopyOnHosts = true } },
            runLock,
            sync,
            hosts: hosts));

        Assert.True(verdicts["arm"].Verdict == "passed", $"{verdicts["arm"].Verdict}: {verdicts["arm"].Detail}");
        Assert.StartsWith(HostTree + "/.legs/", copy, StringComparison.Ordinal);
        Assert.Equal(copy, JsonSerializer.Deserialize<HostAgentRequest>(sent!.StandardInput.Read(), HostAgentProtocol.JsonOptions)!.Directory);
        await sync.Received(1).SyncAsync(
            Arg.Any<SyncSource>(),
            Arg.Any<ISyncTransport>(),
            copy,
            Arg.Is<SyncOptions>(options => options.KeptIn == HostTree && !options.Adoptable),
            Arg.Any<CancellationToken>());
    }

    /// <summary>
    /// The host's copy of the tree that legs keep their own copies in has the tree synced to it first where it is not there
    /// yet as a copy this tool finished - not there, part-made, or a directory this tool did not make, which the sync
    /// refuses as any sync does - once a run, however many legs keep theirs in it, so every command working in the
    /// host's copy finds the tree there; each leg's own copy is synced as kept in it.
    /// </summary>
    [Theory]
    [InlineData(false, CopyMark.None, "is not there yet")]
    [InlineData(true, CopyMark.Unfinished, "is a copy whose last sync did not finish")]
    [InlineData(true, CopyMark.None, null)]
    public async Task TheHostsCopyLegsKeepTheirCopiesIn_IsSyncedFirst_OnceARun_WhereItIsNotThereYet(bool there, CopyMark mark, string? said)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var sync = SyncKit.ServiceDouble();
        var config = TwoLegs(harness);

        config.BuildConfigs["release"] = new BuildConfiguration();
        config.Legs["arm-release"] = new LegConfig { Os = "linux", Processor = "arm64", Config = "release", Ssh = HostName };

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            var arguments = JsonSerializer.Deserialize<HostAgentRequest>(command.StandardInput.Read(), HostAgentProtocol.JsonOptions)!.Arguments;
            var leg = HostRunRequested.LegOf([.. arguments.Select(argument => argument.Text)]);

            ScriptedHostCommands.Answer(command, $$"""{"legs": [{"leg": "{{leg}}", "verdict": "passed", "durationSeconds": 1, "commandSeconds": 1}]}""");

            return HostResults.Finished(command, 0);
        });

        // The host's copy found not there by every leg that asks, as legs asking at once each would find it: synced once all
        // the same. Each leg's own copy holds this run's reading once synced.
        var copy = Substitute.For<ISyncTransport>();
        var transports = Substitute.For<ISyncTransportFactory>();
        var run = RunId.New();

        copy.InspectAsync(Arg.Any<string>(), Arg.Any<GitHistoryWanted?>(), Arg.Any<CancellationToken>())
            .Returns(call => call.ArgAt<string>(0) == HostTree
                ? new SyncInspectAnswer(there, mark)
                : new SyncInspectAnswer(true, CopyMark.Complete) { Reading = new CopyReading(run.Value, null, 0) });
        transports.For(Arg.Any<HostReport>()).Returns(copy);

        var verdicts = Verdicts(await OutcomeAsync(
            temp,
            harness,
            config,
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, ["arm", "arm-release"], Json: true) { Workload = LegWorkload.Copy with { CopyOnHosts = true } },
            sync: sync,
            hosts: hosts,
            transports: transports,
            runId: run));

        Assert.All(verdicts.Values, verdict => Assert.True(verdict.Verdict == "passed", $"{verdict.Verdict}: {verdict.Detail}"));
        // Said only where the sync goes on to write: one it refuses says why itself.
        var output = harness.StandardOutput.ToString() + harness.StandardError.ToString();

        if (said is null)
        {
            Assert.DoesNotContain("so the tree is synced to it first", output, StringComparison.Ordinal);
        }
        else
        {
            Assert.Contains($"'{HostTree}' {said}, so the tree is synced to it first", output, StringComparison.Ordinal);
        }
        await sync.Received(1).SyncAsync(
            Arg.Any<SyncSource>(),
            Arg.Any<ISyncTransport>(),
            HostTree,
            Arg.Is<SyncOptions>(options => options.KeptIn == null && options.Adoptable),
            Arg.Any<CancellationToken>());
        await sync.Received(2).SyncAsync(
            Arg.Any<SyncSource>(),
            Arg.Any<ISyncTransport>(),
            Arg.Is<string>(root => root.StartsWith(HostTree + "/.legs/", StringComparison.Ordinal)),
            Arg.Is<SyncOptions>(options => options.KeptIn == HostTree),
            Arg.Any<CancellationToken>());
    }

    /// <summary>
    /// The host's copy legs keep their own copies in, not there yet while another run holds it - syncing it - refuses
    /// those legs, naming that run, and nothing is synced under it.
    /// </summary>
    [Fact]
    public async Task TheHostsCopyLegsKeepTheirCopiesIn_NotThereYet_WhileAnotherRunHoldsIt_RefusesThoseLegs()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var sync = SyncKit.ServiceDouble();
        var runLock = new RunLock(harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord);

        await using var held = await runLock.AcquireAsync(
            new HarnessLayout(temp.Path, temp.Path),
            new LockRequest
            {
                Host = HostId.Ssh(HostName).ToString(),
                Tree = HostTree,
                Scope = LockScope.TreeExclusive,
                RunId = RunId.New(),
                Command = SyncService.CommandName,
            },
            TestContext.Current.CancellationToken);

        var verdicts = await RunAsync(
            temp,
            harness,
            TwoLegs(harness),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.Copy with { CopyOnHosts = true } },
            runLock,
            sync,
            transports: SyncKit.CopiesSyncedBy(sync));

        Assert.Equal("passed", verdicts["native"].Verdict);
        Assert.Equal("refused-locked", verdicts["arm"].Verdict);
        Assert.Contains(held.Entry.Holder.RunId, verdicts["arm"].Detail, StringComparison.Ordinal);
        await sync.DidNotReceiveWithAnyArgs().SyncAsync(default!, default!, default!, default!, TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// A leg's locks - the host's copy its legs keep their copies in, and the lock a leg builds under - held by a run on another
    /// machine, which this process cannot ask after, refuse those legs naming the way out the asking command has, carried
    /// with each lock it takes (<see cref="LegRunRequest.ForceLock"/>, <see cref="RunLock.TryAcquireAsync(HarnessLayout, LockRequest, LockForcing, CancellationToken)"/>): <c>--force-lock</c>
    /// to a build, which has the option, never the lock file to remove; and that file to a flow's leg step or an agent's
    /// <c>build_leg</c>, whose leg runs ask with nothing offered, never an option they lack. The host's tree is the one its
    /// copy is synced into, or the copy the legs keep theirs in where they each have one.
    /// </summary>
    /// <param name="copyOnHosts">Whether the legs keep a copy of their own on their host.</param>
    /// <param name="offered">Whether the asking command has <c>--force-lock</c>, as a build does and a flow's leg step does not.</param>
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public async Task ALegsLocksHeldByAnotherMachinesRun_RefuseItsLegs_NamingTheWayOutTheAskingCommandHas(bool copyOnHosts, bool offered)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var sync = SyncKit.ServiceDouble();
        var runLock = new RunLock(harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord);
        var elsewhere = Substitute.For<IProcessIdentity>();

        elsewhere.CurrentMachine.Returns("another-machine");
        elsewhere.CurrentSystem.Returns("another-machine");
        elsewhere.CurrentId.Returns(7);
        elsewhere.Current.Returns("seven");

        var layout = new HarnessLayout(temp.Path, temp.Path);
        var other = new RunLock(harness.FileSystem, harness.Output, elsewhere, harness.HostCopyRecord);
        await using var hostCopy = await other.AcquireAsync(
            layout,
            new LockRequest { Host = HostId.Ssh(HostName).ToString(), Tree = HostTree, Scope = LockScope.TreeExclusive, RunId = RunId.New(), Command = SyncService.CommandName },
            TestContext.Current.CancellationToken);
        LockRequest Built(RunId runId, string command) => new() { Host = HostId.Local.ToString(), Tree = temp.Path, Scope = LockScope.TreeExclusive, RunId = runId, Command = command };
        await using var tree = await other.AcquireAsync(layout, Built(RunId.New(), "build"), TestContext.Current.CancellationToken);

        var verdicts = await RunAsync(
            temp,
            harness,
            TwoLegs(harness),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, offered ? LockForcing.Offered : LockForcing.Unoffered, Json: true)
            {
                Workload = LegWorkload.Copy with { CopyOnHosts = copyOnHosts },
                Lock = (_, runId, command) => Built(runId, command),
            },
            runLock,
            sync,
            transports: SyncKit.CopiesSyncedBy(sync));
        var removal = "may be removed: removing it forgets every hold it records, so remove it only once no run of either system is using it)";

        foreach (var leg in new[] { "arm", "native" })
        {
            Assert.Equal("refused-locked", verdicts[leg].Verdict);
            Assert.Equal(offered, verdicts[leg].Detail!.Contains("; --force-lock takes it)", StringComparison.Ordinal));
            Assert.Equal(!offered, verdicts[leg].Detail!.Contains(removal, StringComparison.Ordinal));
        }
    }

    /// <summary>
    /// The host's copy legs keep their own copies in, not there yet while another run holds it, is taken with
    /// --force-lock, as any lock of a tree is, and synced.
    /// </summary>
    [Fact]
    public async Task TheHostsCopyLegsKeepTheirCopiesIn_NotThereYet_WhileAnotherRunHoldsIt_IsTakenWithForceLock()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var sync = SyncKit.ServiceDouble();
        var runLock = new RunLock(harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord);

        await using var held = await runLock.AcquireAsync(
            new HarnessLayout(temp.Path, temp.Path),
            new LockRequest
            {
                Host = HostId.Ssh(HostName).ToString(),
                Tree = HostTree,
                Scope = LockScope.TreeExclusive,
                RunId = RunId.New(),
                Command = SyncService.CommandName,
            },
            TestContext.Current.CancellationToken);

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            ScriptedHostCommands.Answer(command, """{"legs": [{"leg": "arm", "verdict": "passed", "durationSeconds": 1, "commandSeconds": 1}]}""");
            return HostResults.Finished(command, 0);
        });

        var verdicts = Verdicts(await OutcomeAsync(
            temp,
            harness,
            TwoLegs(harness),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, ["arm"], Json: true, ForceLock: LockForceKit.Now(LockForce.Given, runLock, new HarnessLayout(temp.Path, temp.Path))) { Workload = LegWorkload.Copy with { CopyOnHosts = true } },
            runLock,
            sync,
            hosts: hosts,
            transports: SyncKit.CopiesSyncedBy(sync)));

        Assert.True(verdicts["arm"].Verdict == "passed", $"{verdicts["arm"].Verdict}: {verdicts["arm"].Detail}");
        await sync.Received(1).SyncAsync(
            Arg.Any<SyncSource>(),
            Arg.Any<ISyncTransport>(),
            HostTree,
            Arg.Is<SyncOptions>(options => options.KeptIn == null && options.Adoptable),
            Arg.Any<CancellationToken>());
    }

    /// <summary>
    /// A sync of the host's copy legs keep their own copies in that fails ends those legs with its failure, and no leg's
    /// own copy is synced into a copy that never became one.
    /// </summary>
    [Fact]
    public async Task TheHostsCopyLegsKeepTheirCopiesIn_ThatCannotBeSynced_EndsThoseLegs_NoCopyOfTheirsMade()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var sync = SyncKit.ServiceDouble();

        sync.SyncAsync(Arg.Any<SyncSource>(), Arg.Any<ISyncTransport>(), HostTree, Arg.Any<SyncOptions>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new HarnessException(HarnessExit.CommandFailed, "the host's disk is full"));

        var verdicts = await RunAsync(
            temp,
            harness,
            TwoLegs(harness),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.Copy with { CopyOnHosts = true } },
            sync: sync,
            transports: SyncKit.CopiesSyncedBy(sync));

        Assert.Equal("passed", verdicts["native"].Verdict);
        Assert.NotEqual("passed", verdicts["arm"].Verdict);
        Assert.Contains("the host's disk is full", verdicts["arm"].Detail, StringComparison.Ordinal);
        await sync.DidNotReceive().SyncAsync(
            Arg.Any<SyncSource>(),
            Arg.Any<ISyncTransport>(),
            Arg.Is<string>(root => root.StartsWith(HostTree + "/.legs/", StringComparison.Ordinal)),
            Arg.Any<SyncOptions>(),
            Arg.Any<CancellationToken>());
    }

    /// <summary>
    /// A sync whose ssh host was lost under it, with no report, is made again whole on the schedule - from the run's one
    /// reading of the tree, through the one transport, so each try waits for the request the one before it lost to end on
    /// the host - each wait said for the legs on that copy, and the leg runs once its copy is made. Each try is on the leg's
    /// line in the data, and in its records as the data has it, which the data names.
    /// </summary>
    [Fact]
    public async Task ASyncThatLostItsHost_IsMadeAgainOnTheSchedule_ThroughOneTransport()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var clock = new JumpingClock();
        var sync = SyncKit.ServiceDouble();
        var run = RunId.New();
        var tries = 0;

        sync.SyncAsync(Arg.Any<SyncSource>(), Arg.Any<ISyncTransport>(), HostTree, Arg.Any<SyncOptions>(), Arg.Any<CancellationToken>())
            .Returns(_ => ++tries == 1 ? Task.FromException<SyncResult>(LostHost(SyncServe.WriteMany)) : Task.FromResult<SyncResult>(null!));

        var outcome = await OutcomeAsync(
            temp,
            harness,
            TwoLegs(harness),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.Copy },
            sync: sync,
            hosts: Passing("arm", _ => Task.CompletedTask),
            transports: FreshCopiesHolding(new CopyReading(run.Value, null, 0)),
            runId: run,
            clock: clock);

        var verdicts = Verdicts(outcome);

        Assert.Equal((HarnessExit.Success, "passed", "passed"), (outcome.ExitCode, verdicts["native"].Verdict, verdicts["arm"].Verdict));
        Assert.Equal([TimeSpan.FromSeconds(5)], clock.Waits);

        var synced = sync.ReceivedCalls().Where(call => call.GetMethodInfo().Name == nameof(ISyncService.SyncAsync)).ToList();

        Assert.Equal(2, synced.Count);
        Assert.Single(synced.Select(call => call.GetArguments()[1]).Distinct());
        Assert.Single(synced.Select(call => call.GetArguments()[0]).Distinct());
        Assert.Equal(
            [
                $"test: WARN - arm: waits for the sync of '{HostTree}' to ssh {HostName}: {LostCause}; tries again in 5s",
                $"test: WARN - arm: the sync of '{HostTree}' to ssh {HostName} is made again from its start, once the request lost before has ended on the host",
            ],
            Said(harness, $"the sync of '{HostTree}' to ssh {HostName}"));

        var record = new LegRecords(RunDirectoryOf(outcome, json: true), "arm").Outages;
        HostOutage[] tried =
        [
            new(HostOutageStage.Sync, 1, null, LostCause, HostOutageCame.Lost),
            new(HostOutageStage.Sync, 2, 5, null, HostOutageCame.StartedAgain),
        ];

        Assert.Equal(tried, Outages(outcome, "arm"));
        Assert.Empty(Outages(outcome, "native"));
        Assert.Equal(tried.Select(LedgerReport.OutageJson), File.ReadAllLines(record));
        Assert.Equal([$"arm: {record}"], OutagesKept(outcome));
    }

    /// <summary>
    /// The tries made of a host whose connection was lost as it was asked before any leg's work are on the line of the leg placed there, and
    /// in its records, once it answered; a leg placed elsewhere has none.
    /// </summary>
    [Fact]
    public async Task AHostLostAsItWasAsked_AndAnsweringAgain_HasItsTriesOnTheLineOfTheLegPlacedThere()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var run = RunId.New();
        HostOutage[] tried =
        [
            new(HostOutageStage.Ask, 1, null, LostCause, HostOutageCame.Lost),
            new(HostOutageStage.Ask, 2, 5, null, HostOutageCame.StartedAgain),
        ];
        var inspector = new RecordingInspector(host => new HostReport
        {
            Host = host,
            Os = host.Kind == HostKind.Local ? harness.Platform.PlatformKey : "linux",
            Processor = host.Kind == HostKind.Local ? harness.Platform.Processor : "arm64",
            Session = host.Kind == HostKind.Local ? null : Session(host),
            Outages = host.Kind == HostKind.Local ? [] : tried,
        });

        var outcome = await OutcomeAsync(
            temp,
            harness,
            TwoLegs(harness),
            inspector,
            new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.Copy },
            sync: SyncKit.ServiceDouble(),
            hosts: Passing("arm", _ => Task.CompletedTask),
            transports: FreshCopiesHolding(new CopyReading(run.Value, null, 0)),
            runId: run);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal(tried, Outages(outcome, "arm"));
        Assert.Empty(Outages(outcome, "native"));
        Assert.Equal(tried.Select(LedgerReport.OutageJson), File.ReadAllLines(new LegRecords(RunDirectoryOf(outcome, json: true), "arm").Outages));
    }

    /// <summary>
    /// A sync whose ssh host was lost under it is recorded on every leg that works in that copy - each its own record of
    /// every try, the one wait said once for them all - and each runs once the copy is made.
    /// </summary>
    [Fact]
    public async Task ASyncThatLostItsHost_IsRecordedForEveryLegOnItsCopy()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var clock = new JumpingClock();
        var sync = SyncKit.ServiceDouble();
        var run = RunId.New();
        var config = TwoLegs(harness);
        var tries = 0;

        config.BuildConfigs["release"] = new BuildConfiguration();
        config.Legs["arm-release"] = new LegConfig { Os = "linux", Processor = "arm64", Config = "release", Ssh = HostName };
        sync.SyncAsync(Arg.Any<SyncSource>(), Arg.Any<ISyncTransport>(), HostTree, Arg.Any<SyncOptions>(), Arg.Any<CancellationToken>())
            .Returns(_ => ++tries == 1 ? Task.FromException<SyncResult>(LostHost(SyncServe.WriteMany)) : Task.FromResult<SyncResult>(null!));

        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.Copy },
            sync: sync,
            hosts: PassingAsAsked(_ => Task.CompletedTask),
            transports: FreshCopiesHolding(new CopyReading(run.Value, null, 0)),
            runId: run,
            clock: clock);

        var verdicts = Verdicts(outcome);
        var runDirectory = RunDirectoryOf(outcome, json: true);
        HostOutage[] tried =
        [
            new(HostOutageStage.Sync, 1, null, LostCause, HostOutageCame.Lost),
            new(HostOutageStage.Sync, 2, 5, null, HostOutageCame.StartedAgain),
        ];

        Assert.Equal((HarnessExit.Success, "passed", "passed"), (outcome.ExitCode, verdicts["arm"].Verdict, verdicts["arm-release"].Verdict));
        Assert.Equal([TimeSpan.FromSeconds(5)], clock.Waits);
        await sync.Received(2).SyncAsync(Arg.Any<SyncSource>(), Arg.Any<ISyncTransport>(), HostTree, Arg.Any<SyncOptions>(), Arg.Any<CancellationToken>());
        foreach (var leg in new[] { "arm", "arm-release" })
        {
            Assert.Equal(tried, Outages(outcome, leg));
            Assert.Equal(tried.Select(LedgerReport.OutageJson), File.ReadAllLines(new LegRecords(runDirectory, leg).Outages));
        }

        Assert.Equal(
            [$"arm: {new LegRecords(runDirectory, "arm").Outages}", $"arm-release: {new LegRecords(runDirectory, "arm-release").Outages}"],
            OutagesKept(outcome));
        Assert.Equal(
            [$"test: WARN - arm, arm-release: waits for the sync of '{HostTree}' to ssh {HostName}: {LostCause}; tries again in 5s"],
            Said(harness, "waits for the sync of"));
    }

    /// <summary>
    /// A leg whose work lost its host says so in the text a person reads: as it ends, and on its row - how many times, what
    /// each stage came to, and where every try is kept - and the run's closing lines name that file beside the leg's logs.
    /// </summary>
    [Fact]
    public async Task ALegWhoseWorkLostItsHost_SaysItsTriesAndWhereTheyAreKept_InText()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var clock = new JumpingClock();
        var sync = SyncKit.ServiceDouble();
        var run = RunId.New();
        var tries = 0;

        sync.SyncAsync(Arg.Any<SyncSource>(), Arg.Any<ISyncTransport>(), HostTree, Arg.Any<SyncOptions>(), Arg.Any<CancellationToken>())
            .Returns(_ => ++tries == 1 ? Task.FromException<SyncResult>(LostHost(SyncServe.WriteMany)) : Task.FromResult<SyncResult>(null!));

        var outcome = await OutcomeAsync(
            temp,
            harness,
            TwoLegs(harness),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null) { Workload = LegWorkload.Copy },
            sync: sync,
            hosts: Passing("arm", _ => Task.CompletedTask),
            transports: FreshCopiesHolding(new CopyReading(run.Value, null, 0)),
            runId: run,
            clock: clock);

        var record = new LegRecords(RunDirectoryOf(outcome, json: false, temp.Path), "arm").Outages;
        var lost = $"lost the host once (sync started-again), its tries in '{record}'";

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Single(outcome.Details ?? [], line => line.EndsWith(lost, StringComparison.Ordinal));
        Assert.Contains($"outages of arm: {record}", outcome.Details ?? []);
        Assert.Single(Said(harness, "test: arm: passed ("), line => line.EndsWith($"{lost})", StringComparison.Ordinal));
    }

    /// <summary>
    /// A run stopped while a leg waits to try its lost host again ends with no line for that leg, and still tells where the
    /// tries it made are kept - in the text and in the data - and they are there, the stop last: the try it ended, its wait
    /// as far as it went.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARunStoppedWhileALegWaitsForItsHost_TellsWhereItsTriesAreKept(bool json)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var clock = new JumpingClock();
        var sync = SyncKit.ServiceDouble();
        var config = TwoLegs(harness);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        config.Legs.Remove("native");
        sync.SyncAsync(Arg.Any<SyncSource>(), Arg.Any<ISyncTransport>(), HostTree, Arg.Any<SyncOptions>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                // Stopped as the host is lost: the wait before the next try is where the stop is met.
                stop.Cancel();
                return Task.FromException<SyncResult>(LostHost(SyncServe.WriteMany));
            });

        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: json) { Workload = LegWorkload.Copy },
            sync: sync,
            cancellationToken: stop.Token,
            clock: clock);

        var record = new LegRecords(RunDirectoryOf(outcome, json, temp.Path), "arm").Outages;

        Assert.Equal(HarnessExit.Cancelled, outcome.ExitCode);
        Assert.Equal(
            [
                LedgerReport.OutageJson(new HostOutage(HostOutageStage.Sync, 1, null, LostCause, HostOutageCame.Lost)),
                LedgerReport.OutageJson(new HostOutage(HostOutageStage.Sync, 2, 0, null, HostOutageCame.Stopped)),
            ],
            File.ReadAllLines(record));

        if (json)
        {
            Assert.Empty(Verdicts(outcome));
            Assert.Equal([$"arm: {record}"], OutagesKept(outcome));
        }
        else
        {
            Assert.Contains($"outages of arm: {record}", outcome.Details ?? []);
        }
    }

    /// <summary>
    /// A sync whose ssh host is lost on every try the schedule gives leaves the legs on its copy unavailable, every try said,
    /// and the run incomplete; the leg on this machine still runs.
    /// </summary>
    [Fact]
    public async Task ASyncThatLostItsHostOnEveryTry_LeavesItsLegsUnavailable_EveryTrySaid()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var clock = new JumpingClock();
        var sync = SyncKit.ServiceDouble();

        sync.SyncAsync(Arg.Any<SyncSource>(), Arg.Any<ISyncTransport>(), HostTree, Arg.Any<SyncOptions>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromException<SyncResult>(LostHost(SyncServe.WriteMany)));

        var outcome = await OutcomeAsync(
            temp,
            harness,
            TwoLegs(harness),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.Copy },
            sync: sync,
            clock: clock);

        var verdicts = Verdicts(outcome);

        Assert.Equal(HarnessExit.Incomplete, outcome.ExitCode);
        Assert.Equal("passed", verdicts["native"].Verdict);
        Assert.Equal(
            ("skipped-unavailable",
                $"ssh {HostName}: the host was lost 4 times - {LostCause}; tried again after 5s: {LostCause}; tried again after 10s: "
                + $"{LostCause}; tried again after 30s: {LostCause}"),
            verdicts["arm"]);
        Assert.Equal([TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30)], clock.Waits);
        await sync.Received(4).SyncAsync(Arg.Any<SyncSource>(), Arg.Any<ISyncTransport>(), HostTree, Arg.Any<SyncOptions>(), Arg.Any<CancellationToken>());

        HostOutage[] tried =
        [
            new(HostOutageStage.Sync, 1, null, LostCause, HostOutageCame.Lost),
            new(HostOutageStage.Sync, 2, 5, LostCause, HostOutageCame.LostAgain),
            new(HostOutageStage.Sync, 3, 10, LostCause, HostOutageCame.LostAgain),
            new(HostOutageStage.Sync, 4, 30, LostCause, HostOutageCame.LostAgain),
            new(HostOutageStage.Sync, 4, null, null, HostOutageCame.Spent),
        ];

        Assert.Equal(tried, Outages(outcome, "arm"));
        Assert.Equal(tried.Select(LedgerReport.OutageJson), File.ReadAllLines(new LegRecords(RunDirectoryOf(outcome, json: true), "arm").Outages));
    }

    /// <summary>
    /// A sync whose later try's request met an end no waiting changes - ssh refused the host's key - ends its legs as that end
    /// always did, unavailable in its words, the try recorded final with what ended it, never as a sync made again nor a
    /// time the host was lost.
    /// </summary>
    [Fact]
    public async Task ASyncWhoseLaterTryMetAnEndNoWaitingChanges_IsRecordedFinal_WithWhatEndedIt()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var clock = new JumpingClock();
        var sync = SyncKit.ServiceDouble();
        var tries = 0;

        sync.SyncAsync(Arg.Any<SyncSource>(), Arg.Any<ISyncTransport>(), HostTree, Arg.Any<SyncOptions>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromException<SyncResult>(++tries == 1 ? LostHost(SyncServe.WriteMany) : EndedHost(SyncServe.WriteMany)));

        var outcome = await OutcomeAsync(
            temp,
            harness,
            TwoLegs(harness),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.Copy },
            sync: sync,
            clock: clock);

        var verdicts = Verdicts(outcome);
        HostOutage[] tried =
        [
            new(HostOutageStage.Sync, 1, null, LostCause, HostOutageCame.Lost),
            new(HostOutageStage.Sync, 2, 5, EndedCause, HostOutageCame.Final),
        ];

        Assert.Equal(HarnessExit.Incomplete, outcome.ExitCode);
        Assert.Equal("passed", verdicts["native"].Verdict);
        Assert.Equal(("skipped-unavailable", EndedSaid(SyncServe.WriteMany)), verdicts["arm"]);
        Assert.Equal([TimeSpan.FromSeconds(5)], clock.Waits);
        await sync.Received(2).SyncAsync(Arg.Any<SyncSource>(), Arg.Any<ISyncTransport>(), HostTree, Arg.Any<SyncOptions>(), Arg.Any<CancellationToken>());
        Assert.Equal(tried, Outages(outcome, "arm"));
        Assert.Equal(tried.Select(LedgerReport.OutageJson), File.ReadAllLines(new LegRecords(RunDirectoryOf(outcome, json: true), "arm").Outages));
    }

    /// <summary>
    /// A sync of the host's copy legs keep their own copies in, whose ssh host was lost under it, is looked at and made again
    /// whole on the schedule under the hold of that copy it took once - never taken again by the run that holds it - and
    /// the leg's own copy is made in it once it is there.
    /// </summary>
    [Fact]
    public async Task TheHostsCopyLegsKeepTheirCopiesIn_ThatLostItsHost_IsMadeAgainUnderOneHold()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var clock = new JumpingClock();
        var sync = SyncKit.ServiceDouble();
        var tries = 0;

        sync.SyncAsync(Arg.Any<SyncSource>(), Arg.Any<ISyncTransport>(), HostTree, Arg.Any<SyncOptions>(), Arg.Any<CancellationToken>())
            .Returns(_ => ++tries == 1 ? Task.FromException<SyncResult>(LostHost(SyncServe.WriteMany)) : Task.FromResult<SyncResult>(null!));

        var outcome = await OutcomeAsync(
            temp,
            harness,
            TwoLegs(harness),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.Copy with { CopyOnHosts = true } },
            sync: sync,
            hosts: Passing("arm", _ => Task.CompletedTask),
            transports: SyncKit.CopiesSyncedBy(sync, finished: root => root != HostTree || tries > 1),
            clock: clock);

        var verdicts = Verdicts(outcome);

        Assert.Equal((HarnessExit.Success, "passed"), (outcome.ExitCode, verdicts["arm"].Verdict));
        Assert.Equal([TimeSpan.FromSeconds(5)], clock.Waits);
        await sync.Received(2).SyncAsync(Arg.Any<SyncSource>(), Arg.Any<ISyncTransport>(), HostTree, Arg.Any<SyncOptions>(), Arg.Any<CancellationToken>());
        await sync.Received(1).SyncAsync(
            Arg.Any<SyncSource>(),
            Arg.Any<ISyncTransport>(),
            Arg.Is<string>(root => root.StartsWith(HostTree + "/.legs/", StringComparison.Ordinal)),
            Arg.Any<SyncOptions>(),
            Arg.Any<CancellationToken>());
        Assert.Equal(
            [
                $"test: WARN - arm: waits for the sync of '{HostTree}' to ssh {HostName}: {LostCause}; tries again in 5s",
                $"test: WARN - arm: the sync of '{HostTree}' to ssh {HostName} is made again from its start, once the request lost before has ended on the host",
            ],
            Said(harness, $"the sync of '{HostTree}' to ssh {HostName}"));
    }

    /// <summary>
    /// A sync of the host's copy legs keep their own copies in, whose later try's request met an end no waiting changes,
    /// ends the leg as that end always did, unavailable in its words, the try recorded final with what ended it - and no
    /// copy of the leg's own is made in it.
    /// </summary>
    [Fact]
    public async Task TheHostsCopyLegsKeepTheirCopiesIn_WhoseLaterTryMetAnEndNoWaitingChanges_IsRecordedFinal()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var clock = new JumpingClock();
        var sync = SyncKit.ServiceDouble();
        var tries = 0;

        sync.SyncAsync(Arg.Any<SyncSource>(), Arg.Any<ISyncTransport>(), HostTree, Arg.Any<SyncOptions>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromException<SyncResult>(++tries == 1 ? LostHost(SyncServe.WriteMany) : EndedHost(SyncServe.WriteMany)));

        var outcome = await OutcomeAsync(
            temp,
            harness,
            TwoLegs(harness),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.Copy with { CopyOnHosts = true } },
            sync: sync,
            hosts: Passing("arm", _ => Task.CompletedTask),
            transports: SyncKit.CopiesSyncedBy(sync, finished: root => root != HostTree),
            clock: clock);

        var verdicts = Verdicts(outcome);

        Assert.Equal((HarnessExit.Incomplete, "passed"), (outcome.ExitCode, verdicts["native"].Verdict));
        Assert.Equal(("skipped-unavailable", EndedSaid(SyncServe.WriteMany)), verdicts["arm"]);
        Assert.Equal([TimeSpan.FromSeconds(5)], clock.Waits);
        Assert.Equal(
            [
                new HostOutage(HostOutageStage.HolderSync, 1, null, LostCause, HostOutageCame.Lost),
                new HostOutage(HostOutageStage.HolderSync, 2, 5, EndedCause, HostOutageCame.Final),
            ],
            Outages(outcome, "arm"));
        await sync.DidNotReceive().SyncAsync(
            Arg.Any<SyncSource>(),
            Arg.Any<ISyncTransport>(),
            Arg.Is<string>(root => root.StartsWith(HostTree + "/.legs/", StringComparison.Ordinal)),
            Arg.Any<SyncOptions>(),
            Arg.Any<CancellationToken>());
    }

    /// <summary>
    /// A second run of a variant whose leg works in a copy of its own on a host, while the first holds that copy - a
    /// sweep still running - is refused-locked before its sync rewrites the copy, naming the run holding it.
    /// </summary>
    [Fact]
    public async Task ACopyOfItsOwnOnAHostThatARunHolds_RefusesTheLeg_BeforeItsSyncRewritesIt()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var sync = SyncKit.ServiceDouble();
        var runLock = new RunLock(harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord);
        var config = TwoLegs(harness);
        var copy = LegCopies.PathOf(HostTree, VariantKey.For(config, config.Legs["arm"], "linux"));

        await using var held = await runLock.AcquireAsync(
            new HarnessLayout(temp.Path, temp.Path),
            LegCopies.Whole(copy, MutationService.CommandName, HostId.Ssh(HostName)),
            TestContext.Current.CancellationToken);

        var verdicts = await RunAsync(temp, harness, config, SshAndLocal(harness), new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.Copy with { CopyOnHosts = true } }, runLock, sync);

        Assert.Equal("passed", verdicts["native"].Verdict);
        Assert.Equal("refused-locked", verdicts["arm"].Verdict);
        Assert.Contains(held.Entry.Holder.RunId, verdicts["arm"].Detail, StringComparison.Ordinal);
        await sync.DidNotReceiveWithAnyArgs().SyncAsync(default!, default!, default!, default!, TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// ssh or wsl.exe that would not start on this machine never reached the host - which the runner
    /// that starts it says, as that host being unavailable: the legs on that tree are unavailable
    /// there, saying why, and no verdict is claimed about code that never ran.
    /// </summary>
    [Fact]
    public async Task ATransportThatWouldNotStart_LeavesItsLegsUnavailable_AndTheOtherLegsStillReport()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var sync = SyncKit.ServiceDouble();

        // The copy starts ssh through the runner every host command goes through, so what reaches the
        // run is what that runner makes of ssh not starting - never a refusal written for the test.
        var processes = Substitute.For<IProcessRunner>();
        processes.RunAsync(Arg.Any<ProcessRequest>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new ProgramStartException("ssh", "'ssh' could not be started: No such file or directory"));
        var hosts = new HostCommandRunner(processes);
        var pi = new HostConnection
        {
            Host = HostId.Ssh(HostName),
            Address = "192.0.2.10",
            User = "harness",
            Port = 22,
            KeyFile = temp.Combine(".harness-config", "sshItems", HostName, ".key"),
            KnownHostsFile = temp.Combine(".harness-config", "sshItems", HostName, "known_hosts"),
            ConnectTimeoutSeconds = 10,
            KeepAliveSeconds = 15,
            LocalDirectory = temp.Path,
        };

        var unreached = await Assert.ThrowsAnyAsync<Exception>(
            () => hosts.RunAsync(pi, new HostCommand { Program = "true" }, TestContext.Current.CancellationToken));

        sync.SyncAsync(default!, default!, default!, default!, TestContext.Current.CancellationToken)
            .ThrowsAsyncForAnyArgs(unreached);

        var verdicts = await RunAsync(temp, harness, TwoLegs(harness), SshAndLocal(harness), new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.Copy }, sync: sync);

        Assert.Equal("passed", verdicts["native"].Verdict);
        Assert.Equal("skipped-unavailable", verdicts["arm"].Verdict);
        Assert.Equal($"ssh {HostName} could not be reached: 'ssh' could not be started: No such file or directory.", verdicts["arm"].Detail);
    }

    /// <summary>
    /// A program of this machine's own that will not start while a tree is read for its hosts' copies - git, in the
    /// middle of an upgrade - is no host being unavailable: the legs on that tree have begun, so they fail, naming the
    /// program, as any leg whose program will not start once it is running does, and nothing is carried for them.
    /// </summary>
    [Fact]
    public async Task AProgramOfThisMachinesThatWouldNotStartWhileItsTreeWasRead_FailsItsLegs()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var sync = Substitute.For<ISyncService>();

        sync.ReadSourceAsync(default!, TestContext.Current.CancellationToken)
            .ThrowsAsyncForAnyArgs(new ProgramStartException("/usr/bin/git", "'/usr/bin/git' could not be started: Text file busy"));

        var verdicts = await RunAsync(temp, harness, TwoLegs(harness), SshAndLocal(harness), new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.Copy }, sync: sync);

        Assert.Equal("passed", verdicts["native"].Verdict);
        Assert.Equal("failed", verdicts["arm"].Verdict);
        Assert.Contains("'/usr/bin/git' could not be started", verdicts["arm"].Detail, StringComparison.Ordinal);
        await sync.DidNotReceiveWithAnyArgs().SyncAsync(default!, default!, default!, default!, TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// The reading a run's copies on other machines are made from is let go with the run, and with it what was packed
    /// of the tree's history for them: a pack is the size of what it carries, and nothing else removes it.
    /// </summary>
    [Fact]
    public async Task TheReadingARunsCopiesAreMadeFrom_IsLetGoWithTheRun()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var sync = Substitute.For<ISyncService>();
        var reading = MutationFixture.Reading(temp.Path);

        sync.ReadSourceAsync(default!, TestContext.Current.CancellationToken).ReturnsForAnyArgs(reading);

        await RunAsync(temp, harness, TwoLegs(harness), SshAndLocal(harness), new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.Copy }, sync: sync);

        await sync.ReceivedWithAnyArgs(1).ReadSourceAsync(default!, TestContext.Current.CancellationToken);
        Assert.True(reading.Disposed);
    }

    /// <summary>
    /// A tree that could not be read for its hosts' copies as the run began gives the legs on it their verdict, and only
    /// them: the leg on this machine still runs, and the run still names where its records are. Read ahead of the
    /// legs, outside them, its failure ended the whole run, with no ledger and no records named.
    /// </summary>
    [Theory]
    [InlineData(HarnessExit.CommandFailed, false, "failed", "git could not list what the tree ignores")]
    [InlineData(LegExit.InputsMoved, false, "inputs-moved", "'/src/repo' changed while it was read: 'src/a.c' was written. Let it settle, then run again.")]
    [InlineData(LegExit.InputsMoved, true, "unmeasured", "'src/a.c' could not be read in '/src/repo': Access to the path is denied. Run again once it can be read.")]
    public async Task ATreeThatCouldNotBeRead_GivesItsOwnLegsTheirVerdict_AndTheOtherLegsStillRun(int exit, bool unmeasured, string verdict, string why)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var sync = Substitute.For<ISyncService>();
        var ran = new List<string>();

        sync.ReadSourceAsync(default!, TestContext.Current.CancellationToken)
            .ThrowsAsyncForAnyArgs(new HarnessException(exit, why) { Unmeasured = unmeasured });

        var outcome = await OutcomeAsync(
            temp,
            harness,
            TwoLegs(harness),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.Copy },
            sync: sync,
            ran: leg => ran.Add(leg.Name));

        var legs = Verdicts(outcome);

        Assert.Equal("passed", legs["native"].Verdict);
        Assert.Equal(verdict, legs["arm"].Verdict);
        Assert.Equal(why, legs["arm"].Detail);
        Assert.Equal(["native"], ran);
        Assert.NotEmpty(RunDirectoryOf(outcome, json: true));
    }

    /// <summary>
    /// A run on what is staged reads, on the machine that would have synced each copy, whether a sync or a takeover began
    /// there and did not finish: where one did, that copy holds part of one tree and part of another, so its legs are
    /// inputs-moved, naming it and what to do, and its host is never asked to test it; the legs elsewhere run. A copy that
    /// is not there, or that no sync of this tool marked, holds nothing current either. A host asked to run on what it
    /// holds was never told by the dispatcher that what it holds is staged, so it could not refuse.
    /// </summary>
    [Theory]
    [InlineData(CopyMark.Unfinished, true, "is a copy whose sync began and did not finish", "Run without --use-staged, which syncs it first.")]
    [InlineData(CopyMark.AdoptionStopped, true, "was being taken over and the run stopped before it finished", "sync --adopt \"ssh pi\"', and run again.")]
    [InlineData(CopyMark.Complete, true, null, null)]
    [InlineData(CopyMark.None, true, "holds no copy this tool made", "Run without --use-staged, which syncs it first.")]
    [InlineData(CopyMark.Complete, false, "holds no copy this tool made", "Run without --use-staged, which syncs it first.")]
    public async Task ARunOnWhatIsStaged_MakesInputsMovedTheLegsOfACopyLeftPartMade(CopyMark mark, bool exists, string? partMade, string? remedy)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var asked = 0;

        var copy = Substitute.For<ISyncTransport>();
        copy.InspectAsync(Arg.Any<string>(), Arg.Any<GitHistoryWanted?>(), Arg.Any<CancellationToken>())
            .Returns(new SyncInspectAnswer(exists, mark) { Reading = mark == CopyMark.Complete ? Staged : null });

        var transports = Substitute.For<ISyncTransportFactory>();
        transports.For(Arg.Any<HostReport>()).Returns(copy);

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            Interlocked.Increment(ref asked);
            ScriptedHostCommands.Answer(command, """{"legs": [{"leg": "arm", "verdict": "passed", "durationSeconds": 1, "commandSeconds": 1}]}""");

            return HostResults.Finished(command, 0);
        });

        var outcome = await OutcomeAsync(
            temp,
            harness,
            TwoLegs(harness),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true, UseStaged: true) { Workload = LegWorkload.Copy },
            hosts: hosts,
            transports: transports);

        var legs = Verdicts(outcome);

        Assert.Equal("passed", legs["native"].Verdict);
        await copy.Received(1).InspectAsync(HostTree, Arg.Any<GitHistoryWanted?>(), Arg.Any<CancellationToken>());

        if (partMade is null)
        {
            Assert.Equal("passed", legs["arm"].Verdict);
            Assert.Contains(
                "test: arm: passed (tree staged at 0123456789abcdef0123 with 2 uncommitted change(s) by run 20260101-000000-0a1b2c3d)",
                harness.StandardError.ToString() + harness.StandardOutput.ToString(),
                StringComparison.Ordinal);
            Assert.Equal(1, asked);
        }
        else
        {
            Assert.Equal("inputs-moved", legs["arm"].Verdict);
            Assert.StartsWith($"ssh {HostName}: '{HostTree}' {partMade}", legs["arm"].Detail, StringComparison.Ordinal);
            Assert.Contains("--use-staged has nothing current to run there", legs["arm"].Detail, StringComparison.Ordinal);
            Assert.EndsWith(remedy!, legs["arm"].Detail, StringComparison.Ordinal);
            Assert.Equal(LegExit.InputsMoved, outcome.ExitCode);
            Assert.Equal(0, asked);
        }
    }

    /// <summary>
    /// A leg that takes its host's copy once its run has synced it, and finds there the reading of another command's
    /// sync made in between, tests nothing there: it is inputs-moved, naming the copy and the run that synced it again -
    /// or none, for a sync typed by hand, which keeps no run - and its host is never asked to run it. A copy that holds
    /// this run's reading runs, and the leg's line, its detail and its tree say which reading it tested.
    /// </summary>
    [Theory]
    [InlineData(true, null)]
    [InlineData(false, "20260101-000000-0a1b2c3d")]
    [InlineData(false, null)]
    public async Task ACopyAnotherRunSyncedAfterThisRunsSync_EndsThisRunsLegInputsMoved_NamingThatRun(bool ours, string? another)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var run = RunId.New();
        var asked = 0;

        var copy = Substitute.For<ISyncTransport>();
        copy.InspectAsync(Arg.Any<string>(), Arg.Any<GitHistoryWanted?>(), Arg.Any<CancellationToken>())
            .Returns(new SyncInspectAnswer(true, CopyMark.Complete) { Reading = new CopyReading(ours ? run.Value : another, "0123456789abcdef", 0) });

        var transports = Substitute.For<ISyncTransportFactory>();
        transports.For(Arg.Any<HostReport>()).Returns(copy);

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            Interlocked.Increment(ref asked);
            ScriptedHostCommands.Answer(command, """{"legs": [{"leg": "arm", "verdict": "passed", "durationSeconds": 1, "commandSeconds": 1}]}""");

            return HostResults.Finished(command, 0);
        });

        var outcome = await OutcomeAsync(
            temp,
            harness,
            TwoLegs(harness),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.Copy },
            hosts: hosts,
            transports: transports,
            runId: run);

        using var document = JsonDocument.Parse(Assert.Single(outcome.Data));
        var arm = document.RootElement.GetProperty("legs").EnumerateArray().Single(leg => leg.GetProperty("leg").GetString() == "arm");
        var tree = arm.GetProperty("tree");

        Assert.Equal(HostTree, tree.GetProperty("path").GetString());
        Assert.Equal(temp.Path, tree.GetProperty("copyOf").GetString());

        if (ours)
        {
            Assert.Equal("passed", arm.GetProperty("verdict").GetString());
            Assert.Equal(string.Empty, arm.GetProperty("detail").GetString());
            Assert.Contains("test: arm: passed (tree read at 0123456789abcdef)", harness.StandardError.ToString() + harness.StandardOutput.ToString(), StringComparison.Ordinal);
            Assert.Equal(run.Value, tree.GetProperty("readBy").GetString());
            Assert.Equal("0123456789abcdef", tree.GetProperty("commit").GetString());
            Assert.Equal(0, tree.GetProperty("uncommittedChanges").GetInt32());
            Assert.Equal(1, asked);
        }
        else
        {
            Assert.Equal("inputs-moved", arm.GetProperty("verdict").GetString());
            Assert.Equal(
                $"'{HostTree}' on ssh {HostName} was synced again{(another is null ? string.Empty : $" by run {another}")} after this run "
                + "made it the tree it read, so it no longer holds that tree.",
                arm.GetProperty("detail").GetString());
            Assert.False(tree.TryGetProperty("readBy", out _));
            Assert.Equal(0, asked);
        }

        var native = document.RootElement.GetProperty("legs").EnumerateArray().Single(leg => leg.GetProperty("leg").GetString() == "native");

        Assert.Equal(temp.Path, native.GetProperty("tree").GetProperty("path").GetString());
        Assert.False(native.GetProperty("tree").TryGetProperty("copyOf", out _));
        Assert.False(native.GetProperty("tree").TryGetProperty("commit", out _));
    }

    /// <summary>
    /// A leg that takes its host's copy once its run has synced it, and finds it gone, left part made by a sync or a
    /// takeover that began and did not finish, or marked by no sync of this tool, tests nothing there: it is inputs-moved,
    /// naming the copy and which, and its host is never asked to run it - never a build in a directory that is not there,
    /// said as failed. The legs elsewhere run.
    /// </summary>
    [Theory]
    [InlineData(false, CopyMark.None, "it is not there, or no sync of this tool finished it.")]
    [InlineData(true, CopyMark.None, "it is not there, or no sync of this tool finished it.")]
    [InlineData(true, CopyMark.Unfinished, "it is a copy whose sync began and did not finish, so it holds part of one tree and part of another.")]
    [InlineData(
        true,
        CopyMark.AdoptionStopped,
        "it was being taken over and the run stopped before it finished, so it is neither the checkout it was nor a copy of this tree.")]
    public async Task ACopyGoneOrLeftPartMadeAfterThisRunsSync_EndsThisRunsLegInputsMoved_SayingWhich(bool exists, CopyMark mark, string why)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var asked = 0;

        var copy = Substitute.For<ISyncTransport>();
        copy.InspectAsync(Arg.Any<string>(), Arg.Any<GitHistoryWanted?>(), Arg.Any<CancellationToken>())
            .Returns(new SyncInspectAnswer(exists, mark));

        var transports = Substitute.For<ISyncTransportFactory>();
        transports.For(Arg.Any<HostReport>()).Returns(copy);

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            Interlocked.Increment(ref asked);
            ScriptedHostCommands.Answer(command, """{"legs": [{"leg": "arm", "verdict": "passed", "durationSeconds": 1, "commandSeconds": 1}]}""");

            return HostResults.Finished(command, 0);
        });

        var outcome = await OutcomeAsync(
            temp,
            harness,
            TwoLegs(harness),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.Copy },
            hosts: hosts,
            transports: transports);

        var legs = Verdicts(outcome);

        Assert.Equal("passed", legs["native"].Verdict);
        Assert.Equal("inputs-moved", legs["arm"].Verdict);
        Assert.Equal($"'{HostTree}' on ssh {HostName} no longer holds the tree this run read into it: {why}", legs["arm"].Detail);
        Assert.Equal(LegExit.InputsMoved, outcome.ExitCode);
        Assert.Equal(0, asked);
    }

    /// <summary>
    /// A run reads the tree its copies are made of once, says so without naming other machines, and then says the commit
    /// it was read at and how many of the paths it carries git calls changed - a path a sync withholds, never - or that it
    /// has no commit yet, on one line per tree.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public async Task ARunsReadingOfATree_SaysTheCommitItWasReadAt_AndHowManyOfItsPathsChanged(int changes)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var copy = SyncKit.CopyPath(temp);
        var config = new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Hosts = new HostsConfig { Ssh = { [HostName] = new SshHostConfig { RepositoryPath = copy } } },
            Legs = { ["arm"] = new LegConfig { Os = "linux", Processor = "arm64", Config = "debug", Ssh = HostName } },
        };

        config.Sync.Exclude.Add("notes/draft.txt");

        await harness.InitializeHarnessAsync(temp.Path, token, config);
        await harness.CommitAllAsync(temp.Path, "initial", token);

        // Changed, and carried to no copy.
        temp.WriteFile("notes/draft.txt", "kept here\n");

        for (var change = 0; change < changes; change++)
        {
            temp.WriteFile($"src/new{change}.c", "int x;\n");
        }

        var transports = Substitute.For<ISyncTransportFactory>();
        transports.For(Arg.Any<HostReport>()).Returns(call => new RecordingTransport(SyncKit.Transport(harness), reports: call.Arg<HostReport>().Host));

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            ScriptedHostCommands.Answer(command, """{"legs": [{"leg": "arm", "verdict": "passed", "durationSeconds": 1, "commandSeconds": 1}]}""");

            return HostResults.Finished(command, 0);
        });

        try
        {
            var outcome = await OutcomeAsync(
                temp,
                harness,
                config,
                SshAndLocal(harness),
                new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.Copy },
                sync: SyncKit.Service(harness, loader: HostDoubles.Loader(config, temp.Path, temp.Path), transports: transports),
                hosts: hosts,
                transports: transports);

            var commit = (await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", token))!;
            var uncommitted = changes > 0 ? $" with {changes} uncommitted change(s)" : string.Empty;
            var lines = (harness.StandardOutput.ToString() + harness.StandardError.ToString()).Split('\n').Select(line => line.TrimEnd('\r')).ToList();

            Assert.Equal("passed", Verdicts(outcome)["arm"].Verdict);
            Assert.Contains($"test: reading '{temp.Path}' for its copies", lines);
            Assert.Contains($"test: '{temp.Path}' was read at commit {commit}{uncommitted}", lines);
            Assert.Contains($"test: arm: passed (tree read at {commit}{uncommitted})", lines);
            Assert.DoesNotContain(lines, line => line.Contains("on other machines", StringComparison.Ordinal));
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A run on what each host already holds reads nothing for carrying and carries nothing: --use-staged says the copies
    /// are current, and its legs test them as they are.
    /// </summary>
    [Fact]
    public async Task ARunOnWhatIsStaged_ReadsNothingForCarrying_AndCarriesNothing()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var sync = SyncKit.ServiceDouble();

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            ScriptedHostCommands.Answer(command, """{"legs": [{"leg": "arm", "verdict": "passed", "durationSeconds": 1, "commandSeconds": 1}]}""");

            return HostResults.Finished(command, 0);
        });

        var outcome = await OutcomeAsync(
            temp,
            harness,
            TwoLegs(harness),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true, UseStaged: true) { Workload = LegWorkload.Copy },
            sync: sync,
            hosts: hosts,
            transports: SyncKit.CopiesHolding(Staged));

        var legs = Verdicts(outcome);

        Assert.Equal("passed", legs["native"].Verdict);
        Assert.Equal("passed", legs["arm"].Verdict);
        await sync.DidNotReceiveWithAnyArgs().ReadSourceAsync(default!, TestContext.Current.CancellationToken);
        await sync.DidNotReceiveWithAnyArgs().SyncAsync(default!, default!, default!, default!, TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// A leg placed on a host is sent under the run that placed it, beside its command: the legs of one command there ask
    /// the host's heavy-leg slots under one run, and wait for each other's without that wait counting.
    /// </summary>
    [Fact]
    public async Task ALegPlacedOnAHost_IsSentUnderTheRunThatPlacedIt()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var run = RunId.New();
        HostCommand? sent = null;

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            sent = command;
            ScriptedHostCommands.Answer(command, """{"legs": [{"leg": "arm", "verdict": "passed", "durationSeconds": 1, "commandSeconds": 1}]}""");

            return HostResults.Finished(command, 0);
        });

        var outcome = await OutcomeAsync(
            temp,
            harness,
            TwoLegs(harness),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true, UseStaged: true) { Workload = LegWorkload.Copy },
            hosts: hosts,
            runId: run);

        Assert.Equal("passed", Verdicts(outcome)["arm"].Verdict);
        Assert.NotNull(sent);
        Assert.Equal(run.Value, JsonSerializer.Deserialize<HostAgentRequest>(sent.StandardInput.Read(), HostAgentProtocol.JsonOptions)!.RunId);
    }

    /// <summary>
    /// A lock file nobody can use is no lock another run holds: it stops every run on every tree
    /// alike, so it ends this one as the refusal it is, rather than turning each leg away as locked
    /// and sending the reader to wait for a run that does not exist.
    /// </summary>
    [Fact]
    public async Task ALockFileThatCannotBeRead_EndsTheRun_RatherThanLockingEachLeg()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        temp.WriteFile(Path.Combine(".harness-config", "lock.json"), "not a lock file");

        var outcome = await OutcomeAsync(
            temp,
            harness,
            TwoLegs(harness),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.Copy });

        Assert.Equal(HarnessExit.Refused, outcome.ExitCode);
        Assert.Contains("lock.json", outcome.Message, StringComparison.Ordinal);

        // A lock file nobody can read is no run to wait for: its 13 tells no caller to try again.
        Assert.Equal(OutcomeCause.None, outcome.Cause);

        using var document = JsonDocument.Parse(Assert.Single(outcome.Data));

        Assert.DoesNotContain(
            document.RootElement.GetProperty("legs").EnumerateArray(),
            leg => leg.GetProperty("verdict").GetString() == "refused-locked");
    }

    /// <summary>
    /// A lock file the disk would not write - a full disk, a directory left to root - stops every run on every tree alike:
    /// it ends this one in the code of a file failure the harness met (16), naming the file, as the end of the run it is -
    /// never each leg recorded failed, which would exit as the wrapped command failing (20), nor turned away as locked.
    /// </summary>
    [Fact]
    public async Task ALockFileTheDiskWouldNotWrite_EndsTheRunInTheCodeOfAFileFailure_NoLegRecordedFailed()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var lockFile = Path.GetFullPath(temp.Combine(".harness-config", "lock.json"));
        var full = new FullDiskFileSystem(harness.FileSystem) { Full = true, Only = lockFile };

        var outcome = await OutcomeAsync(
            temp,
            harness,
            TwoLegs(harness),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.Copy },
            runLock: new RunLock(full, harness.Output, harness.Identity, harness.HostCopyRecord));

        Assert.Equal(
            (HarnessExit.FileFailed, $"The run lock '{lockFile}' could not be written: {FullDiskFileSystem.Why} Until it can be, one run cannot be told from another."),
            (outcome.ExitCode, outcome.Message));

        using var document = JsonDocument.Parse(Assert.Single(outcome.Data));

        // One fact for every leg: no leg's line says it failed, or was locked out, for it.
        Assert.DoesNotContain(
            document.RootElement.GetProperty("legs").EnumerateArray(),
            leg => leg.GetProperty("verdict").GetString() is "failed" or "refused-locked");
    }

    /// <summary>
    /// A leg whose lock, as it is given back, leaves the claim its change was made under keeps the line it finished with -
    /// its verdict, its words and its digest - recorded first, and the claim then ends the run (16), in text and as a document
    /// alike. Red where the claim is raised over the line: the run ended 16 with nothing said of a leg that had passed, or of
    /// why one had failed.
    /// </summary>
    /// <param name="verdict">What the leg's work came to.</param>
    /// <param name="json">Whether the run is asked for as a document.</param>
    [Theory]
    [InlineData(LegVerdict.Passed, false)]
    [InlineData(LegVerdict.Passed, true)]
    [InlineData(LegVerdict.Failed, false)]
    [InlineData(LegVerdict.Failed, true)]
    public async Task ALegWhoseLockLeavesAClaim_KeepsItsLine_ThenTheClaimEndsTheRun(LegVerdict verdict, bool json)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var claims = new SystemsClaimTests.Unremoved(harness.FileSystem) { LeavesFrom = int.MaxValue };
        var config = TwoLegs(harness);
        config.Legs.Remove("arm");
        LegRunResult? reached = null;

        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: json) { Workload = LegWorkload.Copy },
            runLock: new RunLock(claims, harness.Output, harness.Identity, harness.HostCopyRecord),
            work: leg =>
            {
                // Its lock is held by now: the next claim is its give-back's.
                claims.LeavesFrom = 1;
                return new LegEntry { Leg = leg.Leg.Name, Verdict = verdict, Detail = "what the leg came to" };
            },
            reached: result => reached = result);

        var left = SystemsClaimTests.LeftSaid(Path.GetFullPath(temp.Combine(".harness-config", "lock.json")));
        var line = Assert.Single(reached!.Report.Lines);

        Assert.Equal((HarnessExit.FileFailed, left), (outcome.ExitCode, outcome.Message));
        Assert.Equal(("native", verdict, "what the leg came to"), (line.Leg, line.Verdict, line.Detail));

        if (json)
        {
            using var document = JsonDocument.Parse(Assert.Single(outcome.Data));
            var leg = Assert.Single(document.RootElement.GetProperty("legs").EnumerateArray());

            Assert.Equal(HarnessExit.FileFailed, document.RootElement.GetProperty("exitCode").GetInt32());
            Assert.Equal((Core.Execution.Verdicts.Describe(verdict).Display, "what the leg came to"), (leg.GetProperty("verdict").GetString(), leg.GetProperty("detail").GetString()));
        }
        else
        {
            Assert.Contains(outcome.Details!, said => said.Contains("native", StringComparison.Ordinal) && said.Contains("what the leg came to", StringComparison.Ordinal));
        }
    }

    /// <summary>
    /// A leg whose lock cannot be given back - the lock file not written - and whose line saying so cannot be told keeps its
    /// verdict and says on its line what kept that from being told: it ends no run, so nothing else would. Red where a leg's
    /// line takes only what ends the run (RunLockHandle.Beside): the leg passed, and its lock still recorded was said by
    /// nothing.
    /// </summary>
    [Fact]
    public async Task ALegWhoseLockCannotBeGivenBack_AndWhoseLineSayingSoCannotBeTold_SaysOnItsLineWhatKeptIt()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var lockFile = new HarnessLayout(temp.Path, temp.Path).LockFile;
        var told = new UntellableOutput(
            harness.Output, line => line.Contains(" could not be released: ", StringComparison.Ordinal), new IOException("The pipe is being closed."));
        var config = TwoLegs(harness);
        config.Legs.Remove("arm");
        LegRunResult? reached = null;

        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null) { Workload = LegWorkload.Copy },
            runLock: new RunLock(new SystemsClaimTests.UnwrittenAt(harness.FileSystem, lockFile) { From = 2 }, told, harness.Identity, harness.HostCopyRecord),
            work: leg => new LegEntry { Leg = leg.Leg.Name, Verdict = LegVerdict.Passed, Detail = "what the leg came to" },
            reached: result => reached = result);

        var line = Assert.Single(reached!.Report.Lines);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal(
            ("native", LegVerdict.Passed, "what the leg came to. Then, met beside it: The pipe is being closed."),
            (line.Leg, line.Verdict, line.Detail));
        Assert.Single(told.Untold);
    }

    /// <summary>
    /// A leg whose lock another run holds - its own, its host's tree's, or the host's copy its own is kept in - and whose
    /// refused take leaves the claim it was decided under is recorded refused-locked naming that run, and the claim then ends
    /// the run (16), in text and as a document alike. Red where what is met once the lock file is let go is raised over a take
    /// a run refused (RunLock.Take), the run then ending with nothing said of the leg; or where the leg's line drops it
    /// (LegRunService), the claim left and nothing naming it.
    /// </summary>
    /// <param name="held">What the other run holds.</param>
    /// <param name="json">Whether the run is asked for as a document.</param>
    [Theory]
    [InlineData("its own lock", false)]
    [InlineData("its own lock", true)]
    [InlineData("its host's tree", false)]
    [InlineData("the copy its own is kept in", false)]
    public async Task ALegRefusedForALock_WhoseTakeLeavesItsClaim_IsRecordedRefusedLocked_ThenTheClaimEndsTheRun(string held, bool json)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var sync = SyncKit.ServiceDouble();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var here = held == "its own lock";
        var claims = 0;
        var files = new SystemsClaimTests.Unremoved(harness.FileSystem) { Leaves = () => ++claims == 1 };
        var config = TwoLegs(harness);
        config.Legs.Remove(here ? "arm" : "native");
        LockRequest Built(RunId runId, string command) => new() { Host = HostId.Local.ToString(), Tree = temp.Path, Scope = LockScope.TreeExclusive, RunId = runId, Command = command };
        var asked = here ? Built(RunId.New(), "build") : LegCopies.Whole(HostTree, SyncService.CommandName, HostId.Ssh(HostName));
        await using var other = await harness.RunLock.AcquireAsync(layout, asked with { RunId = RunId.New() }, TestContext.Current.CancellationToken);
        var holder = harness.RunLock.HeldBy(layout, asked);
        LegRunResult? reached = null;

        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: json)
            {
                Workload = LegWorkload.Copy with { CopyOnHosts = held == "the copy its own is kept in" },
                Lock = (_, runId, command) => Built(runId, command),
            },
            runLock: new RunLock(files, harness.Output, harness.Identity, harness.HostCopyRecord),
            sync: sync,
            transports: SyncKit.CopiesSyncedBy(sync),
            reached: result => reached = result);

        var left = SystemsClaimTests.LeftSaid(layout.LockFile);
        var line = Assert.Single(reached!.Report.Lines);

        Assert.NotNull(holder);
        Assert.Equal((HarnessExit.FileFailed, left), (outcome.ExitCode, outcome.Message));
        Assert.Equal((here ? "native" : "arm", LegVerdict.RefusedLocked, holder), (line.Leg, line.Verdict, line.Detail));

        // One take: a hold on a host is decided in this machine's record of them, and in the lock file inside its change, whose
        // claim is the first let go (RunLock.KeptFor).
        Assert.Equal(here ? 1 : 2, claims);
        await sync.DidNotReceiveWithAnyArgs().SyncAsync(default!, default!, default!, default!, TestContext.Current.CancellationToken);

        if (json)
        {
            using var document = JsonDocument.Parse(Assert.Single(outcome.Data));
            var leg = Assert.Single(document.RootElement.GetProperty("legs").EnumerateArray());

            Assert.Equal(HarnessExit.FileFailed, document.RootElement.GetProperty("exitCode").GetInt32());
            Assert.Equal(("refused-locked", holder), (leg.GetProperty("verdict").GetString(), leg.GetProperty("detail").GetString()));
        }
        else
        {
            Assert.Contains(outcome.Details!, said => said.Contains(holder, StringComparison.Ordinal));
        }
    }

    /// <summary>
    /// A lock file the disk would not give - another process holds it - stops every run on every tree alike, as one it would
    /// not write does: it ends this run in the code of a file failure the harness met (16), naming the file, as the end of the
    /// run it is (KnownCauses.InAFileEveryRunDecidesBy) - never each leg recorded failed, nor turned away as locked.
    /// </summary>
    [Fact]
    public async Task ALockFileTheDiskWouldNotGive_EndsTheRunInTheCodeOfAFileFailure_NoLegRecordedFailed()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var lockFile = Path.GetFullPath(temp.Combine(".harness-config", "lock.json"));
        temp.WriteFile(Path.Combine(".harness-config", "lock.json"), "[]\n");

        var outcome = await OutcomeAsync(
            temp,
            harness,
            TwoLegs(harness),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.Copy },
            runLock: new RunLock(new Held(harness.FileSystem, lockFile), harness.Output, harness.Identity, harness.HostCopyRecord));

        Assert.Equal(
            (HarnessExit.FileFailed, $"The run lock '{lockFile}' could not be read: {Held.Why}. Until it can be, one run cannot be told from another."),
            (outcome.ExitCode, outcome.Message));

        using var document = JsonDocument.Parse(Assert.Single(outcome.Data));

        // One fact for every leg: no leg's line says it failed, or was locked out, for it.
        Assert.DoesNotContain(
            document.RootElement.GetProperty("legs").EnumerateArray(),
            leg => leg.GetProperty("verdict").GetString() is "failed" or "refused-locked");
    }

    /// <summary>
    /// A tree the lock holds on this machine whose walk the disk would not give - a link on its way it would not read - leaves
    /// the lock unable to tell whether a leg's tree here is that one by another spelling, for every run alike: it ends this run
    /// in the code of a file failure the harness met (16), naming the tree, as the end of the run it is
    /// (KnownCauses.InAFileEveryRunDecidesBy, through KnownCauses.Unwalked) - never the leg recorded failed. The leg on a host,
    /// whose copy no tree of this machine can be, runs and keeps its line.
    /// </summary>
    [Fact]
    public async Task ALockedTreeWhoseWalkTheDiskWouldNotGive_EndsTheRunInTheCodeOfAFileFailure_NoLegRecordedFailed()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var elsewhere = temp.Combine("elsewhere");
        Directory.CreateDirectory(elsewhere);

        await using var held = await new RunLock(harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord).AcquireAsync(
            new HarnessLayout(temp.Path, temp.Path),
            new LockRequest
            {
                Host = HostId.Local.ToString(),
                Tree = elsewhere,
                Variant = "other-release",
                Scope = LockScope.TreeShared,
                RunId = RunId.New(),
                Command = "build",
            },
            TestContext.Current.CancellationToken);

        var outcome = await OutcomeAsync(
            temp,
            harness,
            TwoLegs(harness),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.Copy },
            runLock: new RunLock(new RunLockTests.WalkFails(harness.FileSystem, elsewhere), harness.Output, harness.Identity, harness.HostCopyRecord),
            hosts: PassingAsAsked(_ => Task.CompletedTask));

        Assert.Equal(
            (HarnessExit.FileFailed, $"The run lock keys '{elsewhere}' by where it leads, and that cannot be told: {RunLockTests.WalkFails.Why} Until it can "
                + "be, a run holding it by another spelling cannot be told from none."),
            (outcome.ExitCode, outcome.Message));

        using var document = JsonDocument.Parse(Assert.Single(outcome.Data));
        var legs = document.RootElement.GetProperty("legs").EnumerateArray().ToDictionary(leg => leg.GetProperty("leg").GetString()!, leg => leg.GetProperty("verdict").GetString());

        Assert.Equal("passed", legs["arm"]);
        Assert.DoesNotContain(legs.Values, verdict => verdict is "failed" or "refused-locked");
    }

    /// <summary>
    /// A host running a leg another machine dispatched to it runs it with the settings that machine's
    /// configuration gives it - its cores and its environment - and under its name wherever a reader
    /// sees one. Read as 'local', it ran with those of the machine that dispatched it.
    /// </summary>
    [Fact]
    public async Task ALegDispatchedHere_RunsWithTheSettingsOfTheHostItWasSentTo()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var platform = harness.Platform;

        var config = new HarnessConfig
        {
            Toolchains = { ["gcc"] = new ToolchainConfig { Platforms = [platform.PlatformKey] } },
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Projects = { new ProjectConfig { Name = "app", Type = "cmake", Path = "." } },
            Hosts = new HostsConfig
            {
                Local = new LocalHostConfig { BuildCores = 7, Env = { ["RH_HOST"] = "local" } },
                Ssh = { [HostName] = new SshHostConfig { RepositoryPath = HostTree, BuildCores = 3, Env = { ["RH_HOST"] = "pi" } } },
            },
            Legs =
            {
                ["arm"] = new LegConfig { Os = platform.PlatformKey, Processor = platform.Processor, Config = "debug", Toolchain = "gcc", Ssh = HostName },
            },
        };

        PlacedLeg? ran = null;

        var verdicts = await RunAsync(
            temp,
            harness,
            config,
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true, Here: HostId.Ssh(HostName)) { Workload = LegWorkload.Copy },
            ran: leg => ran = leg);

        Assert.Equal("passed", verdicts["arm"].Verdict);
        Assert.NotNull(ran);

        // Run here, on this machine, and locked and scheduled as it - but read, and named, as the
        // host the machine that dispatched it knows.
        Assert.Equal(HostId.Local, ran.Host.Host);
        Assert.Equal(HostId.Ssh(HostName), ran.Named);
        Assert.Equal(3, ran.HostSettings.BuildCores);
        Assert.Equal($"ssh {HostName}", ran.IdentityFor("run").Host);
        Assert.Equal($"ssh {HostName}", ran.ToPlan().Host);

        var build = ran.BuildRequestFor(config, temp.Path);

        Assert.Equal(3, build.Cores);
        Assert.Equal("pi", build.LegEnvironment.Whole["RH_HOST"]);
    }

    /// <summary>
    /// A refusal is read by whoever typed the command, so it names the host as they know it: on a
    /// host running legs another machine dispatched to it, two legs sharing a build directory share
    /// it on that host, never on 'local' - which, to that reader, is their own machine.
    /// </summary>
    [Fact]
    public async Task ARefusalOnAHostSentLegs_NamesItAsTheMachineThatSentThemKnowsIt()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var platform = harness.Platform;

        var config = new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Hosts = new HostsConfig { Ssh = { [HostName] = new SshHostConfig { RepositoryPath = HostTree } } },
            Legs =
            {
                ["one"] = HostDoubles.Leg(platform.PlatformKey, platform.Processor),
                ["two"] = HostDoubles.Leg(platform.PlatformKey, platform.Processor),
            },
        };

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => OutcomeAsync(
            temp,
            harness,
            config,
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true, Here: HostId.Ssh(HostName)) { Workload = LegWorkload.Copy }));

        Assert.Contains($"on ssh {HostName}", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A leg's own work is held awake by the command its host declares, for exactly as long as the
    /// work runs - and on a host running a leg another machine dispatched to it, by that host's own
    /// command, never by the one 'local' declares for the machine that dispatched it.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ALegsOwnWork_IsHeldAwake_ByItsHostsCommand_UntilItEnds(bool sentHere)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var platform = harness.Platform;
        var held = new HeldProcesses();

        var config = new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Hosts = new HostsConfig
            {
                Local = new LocalHostConfig { KeepAwake = ["local-awake", "-w", "{pid}"] },
                Ssh = { [HostName] = new SshHostConfig { RepositoryPath = HostTree, KeepAwake = ["pi-awake", "-w", "{pid}"] } },
            },
            Legs = { ["native"] = HostDoubles.Leg(platform.PlatformKey, platform.Processor) },
        };

        bool? stoppedDuringTheWork = null;

        var verdicts = await RunAsync(
            temp,
            harness,
            config,
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true, Here: sentHere ? HostId.Ssh(HostName) : null) { Workload = LegWorkload.Copy },
            ran: _ => stoppedDuringTheWork = Assert.Single(held.Started).Stopping.IsCancellationRequested,
            keepAwake: held);

        Assert.Equal("passed", verdicts["native"].Verdict);
        Assert.False(stoppedDuringTheWork);

        var (request, stopping) = Assert.Single(held.Started);

        Assert.Equal(sentHere ? "pi-awake" : "local-awake", request.FileName);
        Assert.True(stopping.IsCancellationRequested);
    }

    /// <summary>
    /// A leg goes where a sync puts its tree whether or not the run syncs, and a program that host
    /// lacks turns it away there. Moved by what each command starts, a run on what a build had staged
    /// went to a host that had the program and never had the tree.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ALegIsTurnedAwayWhereItsTreeGoes_NeverMovedToAHostThatHasTheProgram(bool useStaged)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var platform = harness.Platform;

        var config = new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Hosts = new HostsConfig { Ssh = { [HostName] = new SshHostConfig { RepositoryPath = HostTree } } },
            Legs = { ["here"] = HostDoubles.Leg(platform.PlatformKey, platform.Processor) },
        };

        // This machine lacks what the command starts; the ssh host, which is the same kind of
        // machine, has it.
        var inspector = new RecordingInspector(host => new HostReport
        {
            Host = host,
            Os = platform.PlatformKey,
            Processor = platform.Processor,
            Programs = new Dictionary<string, ProgramLocation>(StringComparer.Ordinal)
            {
                ["dh-probe"] = new("dh-probe", host.Kind == HostKind.Local ? ProgramFound.Nowhere : ProgramFound.OnPath, "/usr/bin/dh-probe"),
            },
            Session = host.Kind == HostKind.Local ? null : Session(host),
        });

        var verdicts = await RunAsync(
            temp,
            harness,
            config,
            inspector,
            new LegRunRequest(temp.Path, null, Json: true, UseStaged: useStaged) { Workload = new LegWorkload(Build: false, Test: false, ["dh-probe"]) });

        Assert.Equal("skipped-tool-missing", verdicts["here"].Verdict);
        Assert.StartsWith("local: 'dh-probe' is not installed there", verdicts["here"].Detail, StringComparison.Ordinal);
    }

    /// <summary>
    /// A run names where its records are - as 'logs:' in the text, as runDirectory in --json - so a
    /// caller never works out which tree a run wrote into. Run in a worktree, they are in the
    /// worktree: kept in the main checkout, a worktree's records were out of its reach.
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task ARun_NamesWhereItsRecordsAre_InTheTreeThatRanIt(bool json, bool inWorktree)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var tree = inWorktree ? temp.Combine("feature") : temp.Path;

        var outcome = await OutcomeAsync(
            temp,
            harness,
            OneLeg(harness),
            SshAndLocal(harness),
            new LegRunRequest(tree, null, Json: json) { Workload = LegWorkload.Copy },
            tree: tree);

        var directory = RunDirectoryOf(outcome, json, temp.Path);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.StartsWith(Path.Combine(tree, ".harness-config", "runs") + Path.DirectorySeparatorChar, directory, StringComparison.Ordinal);
        Assert.True(Directory.Exists(directory), $"the run named '{directory}', which it never made");
    }

    /// <summary>
    /// The records of a run are named from the tree's top where the command was typed there, and whole where it was typed in a
    /// directory since removed, which cannot be read: the run ends as it would anywhere else.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARunsRecords_AreNamedWhole_WhereTheDirectoryItWasTypedInIsGone(bool stands)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();

        var outcome = await OutcomeAsync(
            temp,
            harness,
            OneLeg(harness),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: false) { Workload = LegWorkload.Copy },
            process: stands ? new FixedProcessContext { Fixed = temp.Path } : new UnreadableProcessContext());

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Contains(stands ? ", .harness-config/runs/" : $", {temp.Combine(".harness-config", "runs")}", outcome.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// The work of a leg this machine runs holds, for every phase it starts, the isolation its run's step decides for it -
    /// asked of the tree it works in and the run's directory; a leg whose isolation is refused is skipped saying why,
    /// nothing of its work run; and one that runs with none under preferred says so on its line.
    /// </summary>
    [Fact]
    public async Task ALegsWork_HoldsTheIsolationItsStepDecides_IsSkippedWhereRefused_AndSaysWhereItRunsWithout()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var mechanism = new PassThroughMechanism();
        var held = new LegIsolationAnswer(new ExecutionIsolation(IsolatedExecution.Legs, AgentIsolationMode.Required, mechanism, IsolationProfile.Nothing, null, null));
        ProcessIsolation? inside = null;

        var outcome = await OutcomeAsync(
            temp,
            harness,
            OneLeg(harness),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.Copy, Isolation = held },
            work: work =>
            {
                inside = PhaseIsolation.Current;
                return new LegEntry { Leg = work.Leg.Name, Verdict = LegVerdict.Passed };
            });

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);

        // The step's own, neither built again nor another's: beside them it holds what its leg says of a command's line.
        Assert.Same(mechanism, inside?.Mechanism);
        Assert.Same(IsolationProfile.Nothing, inside?.Profile);
        Assert.Equal([temp.Path], held.Asked);
        Assert.Equal([[]], held.Writes);
        Assert.Null(PhaseIsolation.Current);

        var refused = new LegIsolationAnswer(new ExecutionIsolation(IsolatedExecution.Legs, AgentIsolationMode.Required, null, null, "git could not say where it keeps its own files", "make sure git answers"));
        var ran = false;
        var skipped = Verdicts(await OutcomeAsync(
            temp,
            harness,
            OneLeg(harness),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.Copy, Isolation = refused },
            work: work =>
            {
                ran = true;
                return new LegEntry { Leg = work.Leg.Name, Verdict = LegVerdict.Passed };
            }));

        Assert.False(ran);
        Assert.Equal(
            ("skipped-unavailable", "leg 'native' is refused: agentPolicy.isolation is \"required\" and git could not say where it keeps its own files, so nothing the agents wrote is built, tested or run here; make sure git answers"),
            skipped["native"]);

        var sink = new RecordingSink();
        var without = new LegIsolationAnswer(new ExecutionIsolation(IsolatedExecution.Legs, AgentIsolationMode.Preferred, null, null, "bubblewrap is not here", "install it"));

        using (var output = new EventHarnessOutput(sink, OperationId.New()))
        {
            _ = await OutcomeAsync(temp, harness, OneLeg(harness), SshAndLocal(harness), new LegRunRequest(temp.Path, null) { Workload = LegWorkload.Copy, Isolation = without }, output: output);
        }

        Assert.Contains(
            "agentPolicy.isolation is \"preferred\" and bubblewrap is not here, so what the agents wrote is built, tested and run here with no isolation of the operating system's; install it",
            sink.Seen.OfType<LegProgressed>().Where(@event => @event.Leg == "native").Select(@event => @event.Message));
    }

    /// <summary>
    /// A leg whose work failed names what of the tool's environment it ran without, beside the work's own words; one that passed says nothing of it.
    /// </summary>
    [Theory]
    [InlineData("failed", "the work's words; what the agents wrote ran without NPM_TOKEN, which this tool's environment holds: where the work needs one, name it in agentPolicy.keepEnvironment")]
    [InlineData("passed", "the work's words")]
    public async Task ALegThatFailed_NamesWhatItRanWithout(string verdict, string said)
    {
        IReadOnlyList<string>? inside = null;
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var held = new LegIsolationAnswer(new ExecutionIsolation(IsolatedExecution.Legs, AgentIsolationMode.Preferred, null, null, "none here", "install one") { Withheld = ["NPM_TOKEN"] });

        var verdicts = Verdicts(await OutcomeAsync(
            temp,
            harness,
            OneLeg(harness),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.Copy, Isolation = held },
            work: work =>
            {
                inside = PhaseIsolation.Withheld;
                return new LegEntry { Leg = work.Leg.Name, Verdict = verdict == "failed" ? LegVerdict.Failed : LegVerdict.Passed, Detail = "the work's words" };
            }));

        Assert.Equal(["NPM_TOKEN"], inside);
        Assert.Empty(PhaseIsolation.Withheld);

        Assert.Equal((verdict, said), verdicts["native"]);
    }

    /// <summary>
    /// A leg whose ground writes one of git's linked worktrees says so on its line, as a launch over one says it at its
    /// start: inside the isolation git add and git fetch fail there.
    /// </summary>
    [Fact]
    public async Task ALegOverALinkedWorktree_SaysOnItsLine_ThatGitAddAndFetchFailInside()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        const string Legacy = "'C:/repo/.worktrees/a1' is one of git's linked worktrees: git add and git fetch fail there inside the isolation";
        var legacy = new LegIsolationAnswer(new ExecutionIsolation(IsolatedExecution.Legs, AgentIsolationMode.Required, new PassThroughMechanism(), IsolationProfile.Nothing, null, null) { LinkedWorktrees = [Legacy] });
        var sink = new RecordingSink();

        using (var output = new EventHarnessOutput(sink, OperationId.New()))
        {
            _ = await OutcomeAsync(temp, harness, OneLeg(harness), SshAndLocal(harness), new LegRunRequest(temp.Path, null) { Workload = LegWorkload.Copy, Isolation = legacy }, output: output);
        }

        Assert.Contains(Legacy, sink.Seen.OfType<LegProgressed>().Where(@event => @event.Leg == "native").Select(@event => @event.Message));
    }

    /// <summary>
    /// The isolation of a leg whose work runs actions - its runner's, and each run check's runner's - is asked with what
    /// that work writes in the tree's configuration directory: each action's build directory for this run and this leg,
    /// once, and nothing else of it - and, on Windows, whose container does not run every program, with what the leg starts.
    /// </summary>
    [Fact]
    public async Task ALegRunningActions_AsksItsIsolationForEachActionsBuildDirectoryOfTheRun()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var held = new LegIsolationAnswer(new ExecutionIsolation(IsolatedExecution.Legs, AgentIsolationMode.Required, new PassThroughMechanism(), IsolationProfile.Nothing, null, null));
        var run = RunId.New();
        ActionFile Action(string directory) => new($"{directory}/x.yml", "x", null, [], []) { Directory = directory };
        var workload = LegWorkload.ForRunner(
            new RunnerConfig { Action = "corpus/x.yml" },
            Action("corpus"),
            [("check", new RunnerConfig { Action = "group/check/x.yml" }, Action("group/check"), false), ("again", new RunnerConfig { Action = "corpus/x.yml" }, Action("corpus"), false), ("unread", new RunnerConfig { Action = "u/x.yml" }, null, true)]);

        _ = await OutcomeAsync(
            temp,
            harness,
            OneLeg(harness),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.Copy with { Actions = workload.Actions, Programs = ["git"] }, Isolation = held },
            work: work => new LegEntry { Leg = work.Leg.Name, Verdict = LegVerdict.Passed },
            runId: run);

        Assert.Equal(["corpus", "group/check"], workload.Actions);
        Assert.Equal(
            [[Path.Combine(temp.Path, HarnessLayout.ActionBuildRelative("corpus", run.Value, "native")), Path.Combine(temp.Path, HarnessLayout.ActionBuildRelative("group/check", run.Value, "native"))]],
            held.Writes);
        Assert.Equal(OperatingSystem.IsWindows() ? [new IsolatedStart("git", "the leg starts 'git'")] : [], Assert.Single(held.Starts));
    }

    /// <summary>
    /// A leg whose work ran inside a mechanism that leaves something reached says so on its line; and one whose work made
    /// what no git may go on over in the trees' git directories fails, saying it, whatever its work answered.
    /// </summary>
    [Fact]
    public async Task ALegInsideAMechanismThatLeavesSomething_SaysIt_AndOneWhoseWorkMadeAPointer_Fails()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        const string Made = "'x' was made while it ran";
        var leaving = new LegIsolationAnswer(new ExecutionIsolation(IsolatedExecution.Legs, AgentIsolationMode.Required, new PassThroughMechanism("bubblewrap", "0.9.0") { Leaves = "abstract Unix sockets" }, IsolationProfile.Nothing, null, null) { After = (_, _) => Task.FromResult<string?>(Made) });
        var sink = new RecordingSink();
        Dictionary<string, (string? Verdict, string? Detail)> verdicts;

        using (var output = new EventHarnessOutput(sink, OperationId.New()))
        {
            verdicts = Verdicts(await OutcomeAsync(temp, harness, OneLeg(harness), SshAndLocal(harness), new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.Copy, Isolation = leaving }, output: output));
        }

        Assert.Equal(("failed", Made), verdicts["native"]);
        Assert.Contains(
            "what the agents wrote is built, tested and run inside bubblewrap, which leaves abstract Unix sockets reached",
            sink.Seen.OfType<LegProgressed>().Where(@event => @event.Leg == "native").Select(@event => @event.Message));
    }

    /// <summary>An answer of a test's for the isolation of every leg's work, kept with what each leg asked.</summary>
    private sealed class LegIsolationAnswer(ExecutionIsolation answer) : ILegIsolation
    {
        /// <summary>The tree each leg works in, as each asked.</summary>
        public List<string> Asked { get; } = [];

        /// <summary>What each leg's work said it writes in its tree's configuration directory, as each asked.</summary>
        public List<IReadOnlyList<string>> Writes { get; } = [];

        /// <summary>What each leg's work said it starts, as each asked.</summary>
        public List<IReadOnlyList<IsolatedStart>> Starts { get; } = [];

        public Task<ExecutionIsolation> ForLegAsync(string legTree, IReadOnlyList<string> writes, IReadOnlyList<IsolatedStart> starts, CancellationToken cancellationToken)
        {
            lock (Asked)
            {
                Asked.Add(legTree);
                Writes.Add(writes);
                Starts.Add(starts);
            }

            return Task.FromResult(answer);
        }

        public ExecutionIsolation ForDistribution(string distribution) => ExecutionIsolation.InDistribution(answer.Mode, distribution);
    }

    /// <summary>
    /// A leg placed in a WSL distribution - on this machine, outside its isolation, reaching its drives under /mnt - is
    /// skipped where its run's step holds its legs' work inside the isolation under required, its host never asked to run
    /// it, and runs there under preferred, its line saying so; a leg of an ssh host runs under either.
    /// </summary>
    [Theory]
    [InlineData("wsl", AgentIsolationMode.Required)]
    [InlineData("wsl", AgentIsolationMode.Preferred)]
    [InlineData("ssh", AgentIsolationMode.Required)]
    public async Task AWslLeg_IsSkippedUnderRequired_AndRunsSayingSoUnderPreferred(string kind, string mode)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var asked = false;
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
                ["remote"] = kind == "wsl"
                    ? new LegConfig { Os = "linux", Processor = "x86_64", Config = "debug", Wsl = "Ubuntu" }
                    : new LegConfig { Os = "linux", Processor = "x86_64", Config = "debug", Ssh = HostName },
            },
        };

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            asked = true;
            ScriptedHostCommands.Answer(command, """{"legs": [{"leg": "remote", "verdict": "passed", "durationSeconds": 1, "commandSeconds": 1}]}""");

            return HostResults.Finished(command, 0);
        });

        var inspector = new RecordingInspector(host => new HostReport
        {
            Host = host,
            Os = host.Kind == HostKind.Local ? harness.Platform.PlatformKey : "linux",
            Processor = host.Kind == HostKind.Local ? harness.Platform.Processor : "x86_64",
            Session = host.Kind == HostKind.Local ? null : Session(host),
        });

        var isolation = new LegIsolationAnswer(new ExecutionIsolation(IsolatedExecution.Legs, mode, new PassThroughMechanism(), IsolationProfile.Nothing, null, null));
        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
            inspector,
            new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.Copy, Isolation = isolation },
            hosts: hosts);

        using var document = JsonDocument.Parse(Assert.Single(outcome.Data));
        var leg = Assert.Single(document.RootElement.GetProperty("legs").EnumerateArray());
        var printed = harness.StandardOutput.ToString() + harness.StandardError.ToString();
        const string Without = "the leg runs in the WSL distribution 'Ubuntu', which this machine's isolation does not hold and which reaches this machine's drives under /mnt";

        Assert.Empty(isolation.Asked);

        if (kind == "wsl" && mode == AgentIsolationMode.Required)
        {
            Assert.False(asked);
            Assert.Equal(
                ("skipped-unavailable", $"leg 'remote' is refused: agentPolicy.isolation is \"required\" and {Without}, so nothing the agents wrote is built, tested or run here; place the leg on this machine, or on another machine reached over ssh"),
                (leg.GetProperty("verdict").GetString(), leg.GetProperty("detail").GetString()));
        }
        else
        {
            Assert.True(asked);
            Assert.Equal("passed", leg.GetProperty("verdict").GetString());
            Assert.Equal(
                kind == "wsl",
                printed.Contains(
                    $"remote: agentPolicy.isolation is \"preferred\" and {Without}, so what the agents wrote is built, tested and run here with no isolation of the operating system's; place the leg on this machine, or on another machine reached over ssh",
                    StringComparison.Ordinal));
        }
    }

    /// <summary>
    /// A run tells a front end its directory as it is made - what it is, and its own path - so one following the run
    /// reads its records where it is handed them and puts no path together; and that is the one record it is told of.
    /// </summary>
    [Fact]
    public async Task ARun_TellsAFrontEndItsDirectory_AsItIsMade()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var sink = new RecordingSink();
        var run = RunId.New();
        CommandOutcome outcome;

        using (var output = new EventHarnessOutput(sink, OperationId.New()))
        {
            outcome = await OutcomeAsync(
                temp,
                harness,
                OneLeg(harness),
                SshAndLocal(harness),
                new LegRunRequest(temp.Path, null) { Workload = LegWorkload.Copy },
                runId: run,
                output: output);
        }

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal(
            [new RecordWritten("run directory", new HarnessLayout(temp.Path, temp.Path).RunDirectory(run.Value))],
            sink.Seen.OfType<RecordWritten>().Select(@event => @event with { Operation = null, Sequence = 0, At = default }));
    }

    /// <summary>
    /// A leg's work here is given the repository's other trees on this machine - every tree but its own, the main
    /// checkout among them for a worktree's leg - by which whose build directory a process found beside it works in is
    /// told; and why they could not be listed, where they could not. Its own is told however the listing spells it - here
    /// with a separator after it - as this platform compares paths: given as another tree, its own build directory would
    /// be another tree's leg's.
    /// </summary>
    [Theory]
    [InlineData(false, null, false)]
    [InlineData(true, null, false)]
    [InlineData(true, null, true)]
    [InlineData(false, "git worktree list exited 128", false)]
    public async Task ALegsWorkHere_IsGivenTheRepositorysOtherTreesOnThisMachine(bool inWorktree, string? unlisted, bool spelledOtherwise)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var feature = new RepositoryTree(temp.Combine("feature"), "worktree feature");
        var other = new RepositoryTree(temp.Combine("other"), "worktree other");
        var tree = inWorktree ? feature.Root : temp.Path;
        var listedFeature = spelledOtherwise ? feature with { Root = feature.Root + Path.DirectorySeparatorChar } : feature;
        RepositoryTreesFound? beside = null;
        var config = OneLeg(harness);

        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
            SshAndLocal(harness),
            new LegRunRequest(tree, null) { Workload = LegWorkload.Copy },
            ran: leg => beside = leg.BuildRequestFor(config, temp.Path, new ProjectConfig { Name = "app", Type = "cmake" }).Beside,
            tree: tree,
            trees: new KnownTrees { Beside = _ => [listedFeature, other], Unlisted = unlisted });

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.NotNull(beside);
        Assert.Equal(inWorktree ? [new RepositoryTree(temp.Path, RepositoryTree.MainCheckout), other] : [feature, other], beside.Trees);
        Assert.Equal(unlisted, beside.Unlisted);
    }

    /// <summary>
    /// The repository's other trees here are listed as each leg's work begins, never once for the run: a worktree made
    /// while the run's first leg worked - an agent's, made by its orchestrator - is known to every leg that begins after.
    /// </summary>
    [Fact]
    public async Task TheOtherTreesHere_AreListedAsEachLegsWorkBegins()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var feature = new RepositoryTree(temp.Combine("feature"), "worktree feature");
        var listed = new List<RepositoryTree> { feature };
        var besides = new List<string>();
        var config = new HarnessConfig
        {
            Defaults = new HarnessDefaults { MaxParallelLegs = 1 },
            BuildConfigs = { ["debug"] = new BuildConfiguration(), ["release"] = new BuildConfiguration() },
            Legs =
            {
                ["native"] = HostDoubles.Leg(harness.Platform.PlatformKey, harness.Platform.Processor),
                ["native-release"] = new LegConfig { Os = harness.Platform.PlatformKey, Processor = harness.Platform.Processor, Config = "release" },
            },
        };

        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null) { Workload = LegWorkload.Copy },
            ran: leg =>
            {
                besides.Add(string.Join(", ", leg.Beside!.Trees.Select(tree => tree.Name)));
                listed.Add(new RepositoryTree(temp.Combine("o1", "xa"), "worktree o1/xa"));
            },
            trees: new KnownTrees { Beside = _ => [.. listed.Distinct()] });

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal(["worktree feature", "worktree feature, worktree o1/xa"], besides);
    }

    /// <summary>
    /// A run ended by a refusal after it made its directory still names it, and so does one refused
    /// because another run owns its log path: the text form of that one named nowhere at all.
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task ARunStoppedAfterItHadADirectory_StillNamesIt(bool json, bool logHeld)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();

        var outcome = await OutcomeAsync(
            temp,
            harness,
            OneLeg(harness),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: json) { Workload = LegWorkload.Copy },
            work: _ => throw new HarnessException(HarnessExit.Refused, "the leg's configuration cannot be satisfied"),
            logs: logHeld ? new LogOwnership(new LogsOwnedElsewhere(harness.FileSystem), harness.Output, harness.Identity) : null);

        Assert.Equal(logHeld ? LegExit.LogHeld : HarnessExit.Refused, outcome.ExitCode);

        // A run whose logs another owns is pointed elsewhere, never waited out as a lock is, and a refusal of the leg's
        // configuration is put right: neither tells a caller to try again.
        Assert.Equal(OutcomeCause.None, outcome.Cause);
        Assert.StartsWith(Path.Combine(temp.Path, ".harness-config", "runs") + Path.DirectorySeparatorChar, RunDirectoryOf(outcome, json, temp.Path), StringComparison.Ordinal);
    }

    /// <summary>
    /// A run a refusal raised by a leg's work ended keeps that refusal as it was raised beside its code and its words, for
    /// whoever composes the run into an answer of its own to read what it carries - a place, what a stop left - never off
    /// its words alone. Red where the run keeps its words alone, or a refusal made again from them (LegRunResult.EndedBy):
    /// the very object raised is kept.
    /// </summary>
    [Fact]
    public async Task ARunARefusalEnded_KeepsTheRefusalAsItWasRaised()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        LegRunResult? reached = null;
        var raised = new HarnessException(HarnessExit.Refused, "the leg's configuration cannot be satisfied");

        var outcome = await OutcomeAsync(
            temp,
            harness,
            OneLeg(harness),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: false) { Workload = LegWorkload.Copy },
            work: _ => throw raised,
            reached: result => reached = result);

        Assert.Equal(HarnessExit.Refused, outcome.ExitCode);

        // The very refusal the leg's work raised, never one made again from its code and its words: what it carries beside
        // them - its cause, a place, what a stop left - is read off it by whoever composes the run.
        Assert.Same(raised, reached!.EndedBy);
    }

    /// <summary>
    /// A run one leg of which ended in a defect - poisoned - while another leg's refusal ended the run, nothing stopping it,
    /// ends as its ledger does, 70: a defect is never hidden behind another leg's refusal, which is said beside the ledger's
    /// summary, and no refusal is what ended the run. Red where the run ends in the refusal's 13, the poisoned line read
    /// past (LegRunService.ExecuteAsync).
    /// </summary>
    [Fact]
    public async Task ARunWithAPoisonedLeg_ThatAnotherLegsRefusalEnded_Ends70_TheRefusalSaidBeside()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration(), ["release"] = new BuildConfiguration() },
            Legs =
            {
                ["native"] = HostDoubles.Leg(harness.Platform.PlatformKey, harness.Platform.Processor),
                ["other"] = new LegConfig { Os = harness.Platform.PlatformKey, Processor = harness.Platform.Processor, Config = "release" },
            },
        };
        var refused = new HarnessException(HarnessExit.Refused, "the leg's configuration cannot be satisfied");
        var poisoned = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        LegRunResult? reached = null;

        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null) { Workload = LegWorkload.Copy },
            workAsync: async (work, token) =>
            {
                if (work.Leg.Name == "native")
                {
                    poisoned.TrySetResult();
                    throw new InvalidOperationException("the leg's holds were disposed.");
                }

                // The refusal comes once the other leg's work has met its defect, so its line is in the ledger either way.
                await poisoned.Task.WaitAsync(token);
                throw refused;
            },
            reached: result => reached = result);

        Assert.Equal(LegVerdict.Poisoned, reached!.Report.Lines.Single(line => line.Leg == "native").Verdict);
        Assert.Equal(
            (HarnessExit.InternalError, KnownCauses.Then(reached.Report.Summarize(cancelled: false, unfinished: []), refused.Message)),
            (outcome.ExitCode, outcome.Message));
        Assert.Null(reached.EndedBy);
    }

    /// <summary>
    /// What a work item's changes chose of a leg's tests, kept by its work as it is chosen, is on the leg's line however that
    /// line is made - here from the exception its work threw after the choice - in the ledger the run answers with.
    /// </summary>
    [Fact]
    public async Task AChoiceKeptByALegsWork_IsOnItsLine_ThoughItsWorkThenThrew()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var chosen = new AffectedLeg("native", 2, [new AffectedUnit("Shop.CartTests", AffectedSources.Named, [], [], [])], [], false);

        var outcome = await OutcomeAsync(
            temp,
            harness,
            OneLeg(harness),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.Copy },
            work: work =>
            {
                work.Chose(chosen);
                throw new InvalidOperationException("the leg's tests could not be given what was chosen");
            });

        var line = Assert.Single(LedgerDocument.Read(Assert.Single(outcome.Data))!.Legs!).Entry(said => said);

        Assert.Equal(("native", LegVerdict.Poisoned), (line.Leg, line.Verdict));
        Assert.Equivalent(chosen, line.Affected, strict: true);
    }

    /// <summary>
    /// Where a command runs a run's work items together, a leg they kept nothing on and left whole nowhere ends not
    /// selected, nothing of its work started, saying so; and one they left whole has that, and why, on its line, however
    /// its work then ends.
    /// </summary>
    [Fact]
    public async Task ALegTheWorkItemsKeptNothingOn_EndsNotSelected_AndOneTheyLeftWholeSaysSoOnItsLine()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var worked = 0;

        var nothing = await OutcomeAsync(
            temp,
            harness,
            OneLeg(harness),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.Copy, Together = _ => new AffectedTogether([], [], null) },
            work: work =>
            {
                worked++;
                return new LegEntry { Leg = work.Leg.Name, Verdict = LegVerdict.Passed };
            });

        var skipped = Assert.Single(LedgerDocument.Read(Assert.Single(nothing.Data))!.Legs!).Entry(said => said);

        Assert.Equal(("native", LegVerdict.SkippedNotSelected, AffectedTogether.Nothing), (skipped.Leg, skipped.Verdict, skipped.Detail));
        Assert.Equal(0, worked);

        using var other = new TempDirectory();
        var again = new HarnessFactory();
        const string why = "work item 'a' (items[0]) ran it whole: the run graphs no codebase";

        var whole = await OutcomeAsync(
            other,
            again,
            OneLeg(again),
            SshAndLocal(again),
            new LegRunRequest(other.Path, null, Json: true) { Workload = LegWorkload.Copy, Together = _ => new AffectedTogether([], [], why) },
            work: _ => throw new InvalidOperationException("the leg's tests could not run"));

        var line = Assert.Single(LedgerDocument.Read(Assert.Single(whole.Data))!.Legs!).Entry(said => said);

        Assert.Equal(("native", LegVerdict.Poisoned), (line.Leg, line.Verdict));
        Assert.Equal((true, why), (line.Affected!.Whole, line.Affected.WholeBecause));
        Assert.Equal($"ran whole for the run's work items: {why}", line.Affected.Describe());
    }

    /// <summary>
    /// A host running a leg for another machine names its records from its home, as <c>~</c>, in the ledger it
    /// answers with - where it keeps them, and why a run that owns them stopped it - and the same run typed on
    /// the machine itself names them in full. The machine that asked puts the host's words in its own output,
    /// and the home names the account the host was reached as.
    /// </summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task AHostAnsweringAnotherMachine_NamesItsRecordsFromItsHome(bool servesAnotherMachine, bool logHeld)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory(home: servesAnotherMachine ? HostDoubles.HomeAt(temp.Path) : null);

        var outcome = await OutcomeAsync(
            temp,
            harness,
            OneLeg(harness),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.Copy },
            logs: logHeld ? new LogOwnership(new LogsOwnedElsewhere(harness.FileSystem), harness.Output, harness.Identity) : null);

        using var document = JsonDocument.Parse(Assert.Single(outcome.Data));
        var runs = Path.Combine(servesAnotherMachine ? "~" : temp.Path, ".harness-config", "runs") + Path.DirectorySeparatorChar;

        Assert.StartsWith(runs, document.RootElement.GetProperty("runDirectory").GetString(), StringComparison.Ordinal);

        if (logHeld)
        {
            var leg = Assert.Single(document.RootElement.GetProperty("legs").EnumerateArray());

            Assert.StartsWith($"another run owns '{runs}", document.RootElement.GetProperty("summary").GetString(), StringComparison.Ordinal);
            Assert.StartsWith($"another run owns '{runs}", leg.GetProperty("detail").GetString(), StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// A leg another host ran was run there under a run of its own: its own directory of records and the logs in it are
    /// named beside the run's - as the host spelled them - with the run the host named as it began, in the text and on
    /// the leg's JSON line.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ALegAnotherHostRan_NamesItsOwnRecordsAndTheRunTheHostRanItUnder(bool json)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        const string There = HostTree + "/.harness-config/runs/20260919-101500-0a1b2c3d";
        const string Records = There + "/arm";

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            ScriptedHostCommands.Answer(
                command,
                $$"""{"runDirectory": "{{There}}", "runId": "20260919-101500-0a1b2c3d", "legs": [{"leg": "arm", "verdict": "passed", "durationSeconds": 1, "commandSeconds": 1, "records": "{{Records}}", "logs": [{"phase": "build", "file": "{{Records}}/build.log"}, {"phase": "test", "file": "{{Records}}/test.log"}]}]}""");

            return HostResults.Finished(command, 0);
        });

        var outcome = await OutcomeAsync(
            temp,
            harness,
            TwoLegs(harness),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: json) { Workload = LegWorkload.Copy },
            hosts: hosts);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);

        if (json)
        {
            using var document = JsonDocument.Parse(Assert.Single(outcome.Data));
            var arm = document.RootElement.GetProperty("legs").EnumerateArray().Single(leg => leg.GetProperty("leg").GetString() == "arm");

            Assert.Equal(There, arm.GetProperty("runDirectory").GetString());
            Assert.Equal("20260919-101500-0a1b2c3d", arm.GetProperty("hostRunId").GetString());
            Assert.Equal(Records, arm.GetProperty("records").GetString());
            Assert.Equal(
                [("build", Records + "/build.log"), ("test", Records + "/test.log")],
                arm.GetProperty("logs").EnumerateArray().Select(log => (log.GetProperty("phase").GetString(), log.GetProperty("file").GetString())));
        }
        else
        {
            // The closing block names the leg's records, and the line said as its verdict is names them the same way,
            // with the host that ran the leg before them.
            Assert.Contains($"logs of arm on ssh {HostName}: {Records} (build.log, test.log)", outcome.Details ?? [], StringComparer.Ordinal);
            Assert.Contains(
                $"test: arm: logs of arm on ssh {HostName}: {Records} (build.log, test.log)",
                (harness.StandardOutput.ToString() + harness.StandardError.ToString()).Split('\n').Select(line => line.TrimEnd('\r')),
                StringComparer.Ordinal);
        }

        // However it was asked for, the line the host answered is kept in this run's records - the tree the run was issued
        // in - as a ledger of the one leg, naming where its records and logs are on the host as the host spelled them; the
        // leg's line names it in JSON, and the closing lines in the text.
        var kept = Assert.Single(Directory.GetFiles(temp.Path, LegRecords.HostLedgerFile, SearchOption.AllDirectories));
        var line = Assert.Single(LedgerDocument.Read(File.ReadAllText(kept))!.Legs!).Entry(text => text);

        Assert.Equal(new LegRecords(Path.GetDirectoryName(Path.GetDirectoryName(kept))!, "arm").HostLedger, kept);
        Assert.Equal(("arm", LegVerdict.Passed, There, Records), (line.Leg, line.Verdict, line.RunDirectory, line.Records));
        Assert.Equal([new PhaseLogFile("build", Records + "/build.log"), new PhaseLogFile("test", Records + "/test.log")], line.Logs!);

        if (json)
        {
            using var document = JsonDocument.Parse(Assert.Single(outcome.Data));

            Assert.Equal(kept, document.RootElement.GetProperty("legs").EnumerateArray().Single(leg => leg.GetProperty("leg").GetString() == "arm").GetProperty("hostLedger").GetString());
        }
        else
        {
            Assert.Contains($"ledger of arm from ssh {HostName}: {kept}", outcome.Details ?? [], StringComparer.Ordinal);
        }
    }

    /// <summary>
    /// The log of the phase a leg another host ran did not pass is brought back to this machine as the leg ends - read
    /// through the host's copy of the tree, where the host's run keeps its records - and kept in this run's records as a
    /// local leg's own log is, its line naming it: the whole of what the phase printed, which its last lines and its digest
    /// stand for, one read away here. The stamps of its lines come back beside it; where the host kept none, none stand there,
    /// an earlier log's among them.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARedLegAnotherHostRan_HasItsFailingLogBroughtBack_IntoThisRunsRecords(bool stamped)
    {
        using var temp = new TempDirectory();
        using var there = new TempDirectory();
        var harness = new HarnessFactory();
        var run = RunId.New();
        var hostRun = RunId.New();
        const string Assertion = "check.c:9: expected 2 records, found 3";
        var whole = $"    Start 3: folds_duplicates\n3/3 Test #3: folds_duplicates ***Failed\n{Assertion}\n";
        there.WriteFile($".harness-config/runs/{hostRun.Value}/arm/test.log", whole);
        temp.WriteFile($".harness-config/runs/{run.Value}/arm/test.clock", "an earlier log's");

        if (stamped)
        {
            there.WriteFile($".harness-config/runs/{hostRun.Value}/arm/test.clock", "its stamps");
        }

        var outcome = await OutcomeAsync(
            temp,
            harness,
            TwoLegs(harness),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.Copy },
            hosts: RedOnTheHost(hostRun, Assertion),
            sync: BringingBack(harness),
            transports: HostCopyAt(harness, there.Path, run),
            runId: run);

        Assert.Equal(HarnessExit.CommandFailed, outcome.ExitCode);

        using var document = JsonDocument.Parse(Assert.Single(outcome.Data));
        var arm = document.RootElement.GetProperty("legs").EnumerateArray().Single(leg => leg.GetProperty("leg").GetString() == "arm");
        var kept = new LegRecords(document.RootElement.GetProperty("runDirectory").GetString()!, "arm").PhaseLog("test");

        Assert.Equal(kept, arm.GetProperty("logBroughtBack").GetString());
        Assert.Equal(whole, File.ReadAllText(kept));
        Assert.Equal(stamped ? "its stamps" : null, File.Exists(PhaseLogs.ClockOf(kept)) ? File.ReadAllText(PhaseLogs.ClockOf(kept)) : null);

        // The host's own records are named as the host spelled them, beside the copy kept here.
        Assert.Equal($"{HostTree}/.harness-config/runs/{hostRun.Value}/arm/test.log", arm.GetProperty("logs")[0].GetProperty("file").GetString());
    }

    /// <summary>
    /// The list of what a host's build directory holds, where its build is unwitnessed for outputs nobody declared, comes back
    /// into this run's records as a failed phase's log does, and the line says what it lacks as the host's said it.
    /// </summary>
    [Fact]
    public async Task ABuildAnotherHostLeftUndeclared_HasItsListBroughtBack_AndSaysWhatItLacks()
    {
        using var temp = new TempDirectory();
        using var there = new TempDirectory();
        var harness = new HarnessFactory();
        var run = RunId.New();
        var hostRun = RunId.New();
        var records = $"{HostTree}/.harness-config/runs/{hostRun.Value}/arm";
        const string List = "1\twritten\tbin/app\n";
        there.WriteFile($".harness-config/runs/{hostRun.Value}/arm/outputs.log", List);

        var outcome = await OutcomeAsync(
            temp,
            harness,
            TwoLegs(harness),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.Copy },
            hosts: new ScriptedHostCommands((_, command) =>
            {
                ScriptedHostCommands.Answer(
                    command,
                    $$"""
                    {"verdict": "unwitnessed", "runDirectory": "{{HostTree}}/.harness-config/runs/{{hostRun.Value}}", "runId": "{{hostRun.Value}}", "legs": [{"leg": "arm",
                    "verdict": "unwitnessed", "detail": "it declares no buildOutputs", "unwitnessed": "undeclared", "durationSeconds": 1, "commandSeconds": 1, "records": "{{records}}",
                    "logs": [{"phase": "outputs", "file": "{{records}}/outputs.log"}]}]}
                    """.ReplaceLineEndings(" "));
                return HostResults.Finished(command, LegExit.Unwitnessed);
            }),
            sync: BringingBack(harness),
            transports: HostCopyAt(harness, there.Path, run),
            runId: run);

        using var document = JsonDocument.Parse(Assert.Single(outcome.Data));
        var arm = document.RootElement.GetProperty("legs").EnumerateArray().Single(leg => leg.GetProperty("leg").GetString() == "arm");

        Assert.Equal(("unwitnessed", "undeclared"), (arm.GetProperty("verdict").GetString(), arm.GetProperty("unwitnessed").GetString()));
        Assert.Equal(List, File.ReadAllText(new LegRecords(document.RootElement.GetProperty("runDirectory").GetString()!, "arm").PhaseLog("outputs")));
    }

    /// <summary>
    /// The log of each shard that did not pass on another host is brought back too, each named on its shard - the one that
    /// stands for the leg once - and one the host lists no log of, or cannot be brought back, is named on none.
    /// </summary>
    [Fact]
    public async Task EachRedShardsLog_OfALegAnotherHostRan_IsBroughtBack_AndNamedOnItsShard()
    {
        using var temp = new TempDirectory();
        using var there = new TempDirectory();
        var harness = new HarnessFactory();
        var run = RunId.New();
        var hostRun = RunId.New();
        var records = $"{HostTree}/.harness-config/runs/{hostRun.Value}/arm";

        foreach (var shard in (int[])[1, 2])
        {
            there.WriteFile($".harness-config/runs/{hostRun.Value}/arm/test.s{shard}of4.log", $"shard {shard} failed\n");
        }

        string Shard(int index, string verdict, string phase)
            => $$"""{"index": {{index}}, "count": 4, "units": 1, "tests": 1, "seconds": 1, "verdict": "{{verdict}}", "detail": "why"{{phase}}}""";

        var outcome = await OutcomeAsync(
            temp,
            harness,
            TwoLegs(harness),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.Copy },
            hosts: new ScriptedHostCommands((_, command) =>
            {
                ScriptedHostCommands.Answer(
                    command,
                    $$"""
                    {"verdict": "failed", "runDirectory": "{{HostTree}}/.harness-config/runs/{{hostRun.Value}}", "runId": "{{hostRun.Value}}", "legs": [{"leg": "arm",
                    "verdict": "failed", "detail": "1 test failed", "durationSeconds": 1, "commandSeconds": 1, "records": "{{records}}", "tailPhase": "test.s2of4", "logTail": ["boom"],
                    "logs": [{"phase": "test.s1of4", "file": "{{records}}/test.s1of4.log"}, {"phase": "test.s2of4", "file": "{{records}}/test.s2of4.log"}, {"phase": "test.s3of4", "file": "{{records}}/test.s3of4.log"}],
                    "shards": {"asked": 4, "units": 4, "listing": "94631fb7167375ad", "ran": [{{Shard(1, "failed", ", \"phase\": \"test.s1of4\"")}}, {{Shard(2, "failed", ", \"phase\": \"test.s2of4\"")}}, {{Shard(3, "failed", ", \"phase\": \"test.s3of4\"")}}, {{Shard(4, "not-admitted", string.Empty)}}]} }]}
                    """.ReplaceLineEndings(" "));

                return HostResults.Finished(command, HarnessExit.CommandFailed);
            }),
            sync: BringingBack(harness),
            transports: HostCopyAt(harness, there.Path, run),
            runId: run);

        using var document = JsonDocument.Parse(Assert.Single(outcome.Data));
        var arm = document.RootElement.GetProperty("legs").EnumerateArray().Single(leg => leg.GetProperty("leg").GetString() == "arm");
        var kept = new LegRecords(document.RootElement.GetProperty("runDirectory").GetString()!, "arm");

        Assert.Equal(kept.PhaseLog("test.s2of4"), arm.GetProperty("logBroughtBack").GetString());
        Assert.Equal(
            [kept.PhaseLog("test.s1of4"), kept.PhaseLog("test.s2of4"), null, null],
            arm.GetProperty("shards").GetProperty("ran").EnumerateArray().Select(shard => shard.TryGetProperty("logBroughtBack", out var brought) ? brought.GetString() : null));
        Assert.Equal("shard 1 failed\n", File.ReadAllText(kept.PhaseLog("test.s1of4")));
        Assert.Equal("shard 2 failed\n", File.ReadAllText(kept.PhaseLog("test.s2of4")));
        Assert.Single(
            (harness.StandardOutput.ToString() + harness.StandardError.ToString()).Split('\n'),
            line => line.Contains("could not be brought back", StringComparison.Ordinal) && line.StartsWith("test: arm: its log of test.s3of4 ", StringComparison.Ordinal));
    }

    /// <summary>
    /// The log of the whole command a leg's shards were held to on another host is brought back where it did not pass, and
    /// named on it, whether it stands for the leg or something else decided the leg.
    /// </summary>
    [Theory]
    [InlineData("failed", "\"tailPhase\": \"test.whole\", ")]
    [InlineData("inputs-moved", "")]
    public async Task TheWholeCommandsLog_OfALegAnotherHostRan_IsBroughtBack_AndNamedOnIt(string verdict, string tail)
    {
        using var temp = new TempDirectory();
        using var there = new TempDirectory();
        var harness = new HarnessFactory();
        var run = RunId.New();
        var hostRun = RunId.New();
        var records = $"{HostTree}/.harness-config/runs/{hostRun.Value}/arm";

        there.WriteFile($".harness-config/runs/{hostRun.Value}/arm/test.whole.log", "the whole command failed\n");

        var outcome = await OutcomeAsync(
            temp,
            harness,
            TwoLegs(harness),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.Copy },
            hosts: new ScriptedHostCommands((_, command) =>
            {
                ScriptedHostCommands.Answer(
                    command,
                    $$"""
                    {"verdict": "failed", "runDirectory": "{{HostTree}}/.harness-config/runs/{{hostRun.Value}}", "runId": "{{hostRun.Value}}", "legs": [{"leg": "arm",
                    "verdict": "{{verdict}}", "detail": "why", "durationSeconds": 1, "commandSeconds": 1, "records": "{{records}}", {{tail}}"logTail": [],
                    "logs": [{"phase": "test.whole", "file": "{{records}}/test.whole.log"}],
                    "shards": {"asked": 2, "units": 2, "listing": "94631fb7167375ad", "ran": [{"index": 1, "count": 2, "units": 1, "seconds": 1, "verdict": "passed"}, {"index": 2, "count": 2, "units": 1, "seconds": 1, "verdict": "passed"}],
                    "whole": {"tests": 3, "seconds": 1, "verdict": "failed", "detail": "why", "missed": ["Late"], "phase": "test.whole"} } }]}
                    """.ReplaceLineEndings(" "));

                return HostResults.Finished(command, HarnessExit.CommandFailed);
            }),
            sync: BringingBack(harness),
            transports: HostCopyAt(harness, there.Path, run),
            runId: run);

        using var document = JsonDocument.Parse(Assert.Single(outcome.Data));
        var arm = document.RootElement.GetProperty("legs").EnumerateArray().Single(leg => leg.GetProperty("leg").GetString() == "arm");
        var kept = new LegRecords(document.RootElement.GetProperty("runDirectory").GetString()!, "arm").PhaseLog("test.whole");

        Assert.Equal(kept, arm.GetProperty("shards").GetProperty("whole").GetProperty("logBroughtBack").GetString());
        Assert.Equal("the whole command failed\n", File.ReadAllText(kept));
    }

    /// <summary>
    /// A host's log that cannot be brought back - not at its path in the host's copy, or the host stopped answering - is
    /// said on the leg's progress, why, from which host, and where it stays there, and its line names none: the leg's
    /// verdict stands, and its last lines stay the first thing a reader has.
    /// </summary>
    [Fact]
    public async Task AHostsLogThatCannotBeBroughtBack_IsSaid_AndNamedOnNoLine()
    {
        using var temp = new TempDirectory();
        using var there = new TempDirectory();
        var harness = new HarnessFactory();
        var run = RunId.New();
        var hostRun = RunId.New();

        var outcome = await OutcomeAsync(
            temp,
            harness,
            TwoLegs(harness),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.Copy },
            hosts: RedOnTheHost(hostRun, "check.c:9: expected 2 records, found 3"),
            sync: BringingBack(harness),
            transports: HostCopyAt(harness, there.Path, run),
            runId: run);

        Assert.Equal(HarnessExit.CommandFailed, outcome.ExitCode);

        using var document = JsonDocument.Parse(Assert.Single(outcome.Data));
        var arm = document.RootElement.GetProperty("legs").EnumerateArray().Single(leg => leg.GetProperty("leg").GetString() == "arm");

        Assert.False(arm.TryGetProperty("logBroughtBack", out var brought) && brought.ValueKind != JsonValueKind.Null);
        Assert.Equal(["check.c:9: expected 2 records, found 3"], arm.GetProperty("logTail").EnumerateArray().Select(line => line.GetString()));

        var said = (harness.StandardOutput.ToString() + harness.StandardError.ToString()).Split('\n').Select(line => line.TrimEnd('\r'));

        Assert.Single(said, line => line.StartsWith($"test: arm: its log of test could not be brought back from ssh {HostName}: ", StringComparison.Ordinal)
            && line.EndsWith(
                $"; it stays on ssh {HostName} as '{HostTree}/.harness-config/runs/{hostRun.Value}/arm/test.log', and its last lines on its line",
                StringComparison.Ordinal));
    }

    /// <summary>
    /// A leg whose host's agent ends in a defect's code (70) as its log is read back keeps the verdict its host gave it, its
    /// last lines and the host's line kept in this run's records: the leg's progress says why the log is not here, in the
    /// host's words, and where it stays, and the run ends in the leg's code. Red where a host's 70 is read as a defect of this
    /// process's own: the leg was poisoned, its verdict and its host's line lost.
    /// </summary>
    [Fact]
    public async Task ALegWhoseHostsAgentMeetsADefectAsItsLogIsRead_KeepsItsVerdict_AndItsHostsLine()
    {
        using var temp = new TempDirectory();
        using var there = new TempDirectory();
        var harness = new HarnessFactory();
        var run = RunId.New();
        var hostRun = RunId.New();
        const string Assertion = "check.c:9: expected 2 records, found 3";
        var host = HostId.Ssh(HostName);

        var outcome = await OutcomeAsync(
            temp,
            harness,
            TwoLegs(harness),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.Copy },
            hosts: RedOnTheHost(hostRun, Assertion),
            sync: BringingBack(harness),
            transports: HostCopyAt(harness, there.Path, run, OneHostsAgentMeetsADefect.To(host)),
            runId: run);

        using var document = JsonDocument.Parse(Assert.Single(outcome.Data));
        var arm = document.RootElement.GetProperty("legs").EnumerateArray().Single(leg => leg.GetProperty("leg").GetString() == "arm");

        Assert.Equal((HarnessExit.CommandFailed, "failed"), (outcome.ExitCode, arm.GetProperty("verdict").GetString()));
        Assert.False(arm.TryGetProperty("logBroughtBack", out var brought) && brought.ValueKind != JsonValueKind.Null);
        Assert.Equal([Assertion], arm.GetProperty("logTail").EnumerateArray().Select(line => line.GetString()));
        Assert.Equal(Assert.Single(Directory.GetFiles(temp.Path, LegRecords.HostLedgerFile, SearchOption.AllDirectories)), arm.GetProperty("hostLedger").GetString());
        Assert.Contains(
            $"test: arm: its log of test could not be brought back from {host}: {OneHostsAgentMeetsADefect.Said(host, SyncServe.Read).TrimEnd('.')}; "
            + $"it stays on {host} as '{HostTree}/.harness-config/runs/{hostRun.Value}/arm/test.log', and its last lines on its line",
            Said(harness, "its log of test"));
    }

    /// <summary>
    /// A host's log whose ssh host was lost while it was brought back is read again whole on the schedule, each wait said;
    /// lost on every try, it is said on the leg's progress, every try with it, and where it stays on the host - and the leg's
    /// verdict, its host's, stands either way.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AHostsLogLostWithItsHost_IsBroughtBackAgain_AndTheVerdictStandsEitherWay(bool spent)
    {
        using var temp = new TempDirectory();
        using var there = new TempDirectory();
        var harness = new HarnessFactory();
        var clock = new JumpingClock();
        var run = RunId.New();
        var hostRun = RunId.New();
        var real = SyncKit.Service(harness);
        var sync = SyncKit.ServiceDouble();
        var tries = 0;

        there.WriteFile($".harness-config/runs/{hostRun.Value}/arm/test.log", "check.c:9: expected 2 records, found 3\n");
        sync.BringBackAsync(Arg.Any<ISyncTransport>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => ++tries == 1 || spent
                ? Task.FromException(LostHost(SyncServe.Read))
                : real.BringBackAsync(call.ArgAt<ISyncTransport>(0), call.ArgAt<string>(1), call.ArgAt<string>(2), call.ArgAt<string>(3), call.ArgAt<CancellationToken>(4)));

        var outcome = await OutcomeAsync(
            temp,
            harness,
            TwoLegs(harness),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.Copy },
            hosts: RedOnTheHost(hostRun, "check.c:9: expected 2 records, found 3"),
            sync: sync,
            transports: HostCopyAt(harness, there.Path, run),
            runId: run,
            clock: clock);

        using var document = JsonDocument.Parse(Assert.Single(outcome.Data));
        var arm = document.RootElement.GetProperty("legs").EnumerateArray().Single(leg => leg.GetProperty("leg").GetString() == "arm");
        var kept = new LegRecords(document.RootElement.GetProperty("runDirectory").GetString()!, "arm").PhaseLog("test");
        var waited = $"test: WARN - arm: waits for the read of its log of test from ssh {HostName}: {LostCause}; tries again in 5s";

        HostOutage[] spentTries =
        [
            new(HostOutageStage.BringBack, 1, null, LostCause, HostOutageCame.Lost),
            new(HostOutageStage.BringBack, 2, 5, LostCause, HostOutageCame.LostAgain),
            new(HostOutageStage.BringBack, 3, 10, LostCause, HostOutageCame.LostAgain),
            new(HostOutageStage.BringBack, 4, 30, LostCause, HostOutageCame.LostAgain),
            new(HostOutageStage.BringBack, 4, null, null, HostOutageCame.Spent),
        ];
        HostOutage[] broughtBack =
        [
            new(HostOutageStage.BringBack, 1, null, LostCause, HostOutageCame.Lost),
            new(HostOutageStage.BringBack, 2, 5, null, HostOutageCame.StartedAgain),
        ];

        Assert.Equal((HarnessExit.CommandFailed, "failed"), (outcome.ExitCode, arm.GetProperty("verdict").GetString()));
        Assert.Equal(spent ? spentTries : broughtBack, Outages(outcome, "arm"));

        if (spent)
        {
            Assert.False(arm.TryGetProperty("logBroughtBack", out var brought) && brought.ValueKind != JsonValueKind.Null);
            Assert.Equal([TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30)], clock.Waits);
            Assert.Contains(
                $"test: arm: its log of test could not be brought back from ssh {HostName}: ssh {HostName}: the host was lost 4 times - "
                + $"{LostCause}; tried again after 5s: {LostCause}; tried again after 10s: {LostCause}; tried again after 30s: {LostCause}; "
                + $"it stays on ssh {HostName} as '{HostTree}/.harness-config/runs/{hostRun.Value}/arm/test.log', and its last lines on its line",
                Said(harness, "its log of test"));
            Assert.Contains(waited, Said(harness, "its log of test"));
        }
        else
        {
            Assert.Equal(kept, arm.GetProperty("logBroughtBack").GetString());
            Assert.Equal("check.c:9: expected 2 records, found 3\n", File.ReadAllText(kept));
            Assert.Equal([TimeSpan.FromSeconds(5)], clock.Waits);
            Assert.Equal(
                [waited, $"test: WARN - arm: the read of its log of test from ssh {HostName} is made again from its start, once the request lost before has ended on the host"],
                Said(harness, "its log of test"));
        }
    }

    /// <summary>
    /// A host's log whose later read met an end no waiting changes is not brought back, said on the leg's progress in that
    /// end's words with where it stays on the host, the try recorded final with what ended it - and the leg's verdict, its
    /// host's, stands.
    /// </summary>
    [Fact]
    public async Task AHostsLogWhoseLaterReadMetAnEndNoWaitingChanges_IsRecordedFinal_AndTheVerdictStands()
    {
        using var temp = new TempDirectory();
        using var there = new TempDirectory();
        var harness = new HarnessFactory();
        var clock = new JumpingClock();
        var run = RunId.New();
        var hostRun = RunId.New();
        var sync = SyncKit.ServiceDouble();
        var tries = 0;

        there.WriteFile($".harness-config/runs/{hostRun.Value}/arm/test.log", "check.c:9: expected 2 records, found 3\n");
        sync.BringBackAsync(Arg.Any<ISyncTransport>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromException(++tries == 1 ? LostHost(SyncServe.Read) : EndedHost(SyncServe.Read)));

        var outcome = await OutcomeAsync(
            temp,
            harness,
            TwoLegs(harness),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.Copy },
            hosts: RedOnTheHost(hostRun, "check.c:9: expected 2 records, found 3"),
            sync: sync,
            transports: HostCopyAt(harness, there.Path, run),
            runId: run,
            clock: clock);

        using var document = JsonDocument.Parse(Assert.Single(outcome.Data));
        var arm = document.RootElement.GetProperty("legs").EnumerateArray().Single(leg => leg.GetProperty("leg").GetString() == "arm");

        Assert.Equal((HarnessExit.CommandFailed, "failed"), (outcome.ExitCode, arm.GetProperty("verdict").GetString()));
        Assert.False(arm.TryGetProperty("logBroughtBack", out var brought) && brought.ValueKind != JsonValueKind.Null);
        Assert.Equal([TimeSpan.FromSeconds(5)], clock.Waits);
        Assert.Equal(
            [
                new HostOutage(HostOutageStage.BringBack, 1, null, LostCause, HostOutageCame.Lost),
                new HostOutage(HostOutageStage.BringBack, 2, 5, EndedCause, HostOutageCame.Final),
            ],
            Outages(outcome, "arm"));
        Assert.Contains(
            $"test: arm: its log of test could not be brought back from ssh {HostName}: {EndedSaid(SyncServe.Read).TrimEnd('.')}; "
            + $"it stays on ssh {HostName} as '{HostTree}/.harness-config/runs/{hostRun.Value}/arm/test.log', and its last lines on its line",
            Said(harness, "its log of test"));
    }

    /// <summary>A host that runs leg 'arm' under run <paramref name="hostRun"/> and fails its tests, its log of them listed among its records.</summary>
    private static ScriptedHostCommands RedOnTheHost(RunId hostRun, string assertion)
    {
        var records = $"{HostTree}/.harness-config/runs/{hostRun.Value}/arm";

        return new ScriptedHostCommands((_, command) =>
        {
            ScriptedHostCommands.Answer(
                command,
                $$"""{"verdict": "failed", "runDirectory": "{{HostTree}}/.harness-config/runs/{{hostRun.Value}}", "runId": "{{hostRun.Value}}", "legs": [{"leg": "arm", "verdict": "failed", "detail": "1 test failed", "durationSeconds": 1, "commandSeconds": 1, "records": "{{records}}", "logs": [{"phase": "test", "file": "{{records}}/test.log"}], "tailPhase": "test", "logTail": ["{{assertion}}"]}]}""");

            return HostResults.Finished(command, HarnessExit.CommandFailed);
        });
    }

    /// <summary>
    /// A leg stopped while a host ran its tests leaves what it had come to: its host is asked of its own run once that has
    /// ended there, the log of what it was in is brought back into this run's records, and the answer says how many tests had
    /// ended and which were red by then. None of it is a verdict: the leg has no line, the run is neither complete nor passed,
    /// and a reader of its ledger finds no leg in it. A host that does not answer, or whose log cannot be read, leaves that
    /// said with where it stays. Red where the leg is named as unfinished and nothing more is told, and where a green count is
    /// read as a pass.
    /// </summary>
    /// <param name="how">What the host does as it is asked.</param>
    /// <param name="said">What is said of the leg, after its host.</param>
    [Theory]
    [InlineData("answers", "stopped after 20m03s in test: 412 test(s) had ended; none red by then; log '")]
    [InlineData("ends late", "stopped after 20m03s in test: 412 test(s) had ended; none red by then; log '")]
    [InlineData("keeps no log", "stopped after 20m03s in test: 412 test(s) had ended; none red by then; its log of test could not be brought back from ssh pi: ")]
    [InlineData("is gone", "the run ended with no line of it; ")]
    public async Task ALegStoppedOnAHost_LeavesHowFarItHadCome_AndIsNoVerdict(string how, string said)
    {
        using var temp = new TempDirectory();
        using var there = new TempDirectory();
        using var stop = new CancellationTokenSource();
        var harness = new HarnessFactory();
        var run = RunId.New();
        var hostRun = RunId.New();
        const string Whole = "running... 412 completed, 0 failed | active: 2 tests running\n";
        var asked = 0;
        LegRunResult? reached = null;

        if (how != "keeps no log")
        {
            there.WriteFile($".harness-config/runs/{hostRun.Value}/arm/test.log", Whole);
        }

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            if (!HostResults.Carried(command)!.Arguments.Contains(RunStateService.CommandName))
            {
                command.OnErrorLine?.Invoke($"test: {RunLine.Message(hostRun)}");
                stop.Cancel();
                throw new OperationCanceledException(stop.Token);
            }

            // The run's own record is closed before any host is asked, so a second interrupt while one is leaves it whole.
            Assert.Equal(RunStanding.Ended, harness.RunStates().Read(temp.Combine(".harness-config", "runs", run.Value)).State);

            if (how == "is gone")
            {
                return HostResults.Lost(command);
            }

            var state = how == "ends late" && ++asked == 1 ? "running" : "ended";

            ScriptedHostCommands.Answer(
                command,
                $$$"""{"exitCode":0,"summary":"told","raw":null,"run":{"run":"{{{hostRun.Value}}}","runDirectory":"r","state":"{{{state}}}","runExitCode":130,"legs":[{"leg":"arm","state":"unfinished","tests":{"failed":0,"ended":412},"phases":[{"phase":"test","state":"ended","stop":"cut","seconds":1203}]}]}}""");

            return HostResults.Finished(command, HarnessExit.Success);
        });

        var outcome = await OutcomeAsync(
            temp,
            harness,
            TwoLegs(harness),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, ["arm"], Json: true) { Workload = LegWorkload.Copy, BringsLeftBack = true },
            hosts: hosts,
            sync: BringingBack(harness),
            transports: HostCopyAt(harness, there.Path, run),
            runId: run,
            cancellationToken: stop.Token,
            reached: result => reached = result);

        var line = Assert.Single(reached!.Details, one => one.StartsWith("arm on ssh pi: ", StringComparison.Ordinal));

        Assert.StartsWith($"arm on ssh pi: {said}", line, StringComparison.Ordinal);

        if (how is "keeps no log" or "is gone")
        {
            Assert.Contains($"what it had come to stays there, in '{HostTree}/.harness-config/runs/{hostRun.Value}'", line, StringComparison.Ordinal);
        }
        else
        {
            Assert.Equal(Whole, File.ReadAllText(new LegRecords(reached.RunDirectory!, "arm").PhaseLog("test")));
        }

        // No verdict of it stands anywhere a leg, or the run, is read as passed, or proven.
        Assert.Null(harness.RunStates().Read(reached.RunDirectory!).Verdict);
        var document = LedgerDocument.Read(Assert.Single(outcome.Data))!;
        using var json = JsonDocument.Parse(Assert.Single(outcome.Data));

        Assert.Equal(HarnessExit.Cancelled, outcome.ExitCode);
        Assert.False(json.RootElement.TryGetProperty("verdict", out _));
        Assert.Empty(document.Legs!);
        Assert.Equal((false, false, true), (json.RootElement.GetProperty("passed").GetBoolean(), json.RootElement.GetProperty("complete").GetBoolean(), json.RootElement.GetProperty("cancelled").GetBoolean()));
        Assert.Equal(["arm"], json.RootElement.GetProperty("unfinished").EnumerateArray().Select(leg => leg.GetString()));
        Assert.False(json.RootElement.GetProperty("legsLeft")[0].TryGetProperty("verdict", out _));
        Assert.Null(harness.RunStates().Choices(reached.RunDirectory!).Single().Choice);
    }

    /// <summary>
    /// A run whose asker does not say it brings back what it left - a workflow's step, waited for so long and no longer once it is
    /// stopped - answers as soon as its legs have ended, however long the host's run of one lasts: no host is asked, and the leg
    /// names the command that asks it. Red where every stopped run asks.
    /// </summary>
    [Fact]
    public async Task AStoppedStepsLegOnAHost_AsksNoHost_AndNamesWhatDoes()
    {
        using var temp = new TempDirectory();
        using var stop = new CancellationTokenSource();
        var harness = new HarnessFactory();
        var run = RunId.New();
        var asked = 0;
        LegRunResult? reached = null;

        var outcome = await OutcomeAsync(
            temp,
            harness,
            TwoLegs(harness),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, ["arm"], Json: true) { Workload = LegWorkload.Copy },
            hosts: new ScriptedHostCommands((_, command) =>
            {
                if (HostResults.Carried(command)!.Arguments.Contains(RunStateService.CommandName))
                {
                    asked++;
                    return HostResults.Lost(command);
                }

                command.OnErrorLine?.Invoke($"test: {RunLine.Message(RunId.New())}");
                stop.Cancel();
                throw new OperationCanceledException(stop.Token);
            }),
            runId: run,
            cancellationToken: stop.Token,
            reached: result => reached = result);

        Assert.Equal((0, HarnessExit.Cancelled), (asked, outcome.ExitCode));
        Assert.Contains(
            $"arm on ssh pi: the run ended with no line of it; its phases are kept by ssh pi, which ran them: 'dssharness read-run-state {run.Value} --hosts' reads them there",
            reached!.Details);
    }

    /// <summary>
    /// A host that named its run of a leg and then ended with no line of it has the leg's line name the command that asks it how
    /// far that run had come. Red where the run it named is known to the run's record alone.
    /// </summary>
    [Fact]
    public async Task AHostThatNamedItsRun_AndHandedNoLineBack_HasTheLegSayHowToAskIt()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var run = RunId.New();
        LegRunResult? reached = null;

        await OutcomeAsync(
            temp,
            harness,
            TwoLegs(harness),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, ["arm"], Json: true) { Workload = LegWorkload.Copy },
            hosts: new ScriptedHostCommands((_, command) =>
            {
                command.OnErrorLine?.Invoke($"test: {RunLine.Message(RunId.New())}");

                return HostResults.Finished(command, HarnessExit.CommandFailed);
            }),
            runId: run,
            reached: result => reached = result);

        var line = Assert.Single(reached!.Report.Lines);

        Assert.Equal(LegVerdict.SkippedUnavailable, line.Verdict);
        Assert.EndsWith($"'dssharness read-run-state {run.Value} --hosts' tells once the host answers", line.Detail, StringComparison.Ordinal);
    }

    /// <summary>What lost the host under a request to ssh pi, in ssh's words: the cause the tries say.</summary>
    private const string LostCause = $"the connection to ssh {HostName} ended while the work ran (exit 255): Connection to 192.0.2.10 closed by remote host";

    /// <summary>
    /// What a request of the sync named <paramref name="operation"/> ends with where its ssh host was lost after its agent
    /// said it serves it, with no report: the host unavailable, carrying the loss and what lost it.
    /// </summary>
    private static HarnessException LostHost(string operation) => HostOutages.Unreported(
        $"ssh {HostName}: '{operation}' never reported how it finished, so it may not have run, or run only in part; the connection "
            + "ended with exit 255: Connection to 192.0.2.10 closed by remote host.",
        HostAgentProtocol.NewNonce(),
        new HostCallEnd.Lost(LostCause, Unreached: false));

    /// <summary>What ended a request to ssh pi some way no waiting changes, in ssh's words: its key refused.</summary>
    private const string EndedCause = $"the key ssh {HostName} showed is not the one known for it, so ssh refused it (exit 255): Host key verification failed";

    /// <summary>How a request of the sync named <paramref name="operation"/> whose ssh host's key was refused is said.</summary>
    private static string EndedSaid(string operation)
        => $"ssh {HostName}: '{operation}' never reported how it finished, so it may not have run, or run only in part; the connection "
            + "ended with exit 255: Host key verification failed.";

    /// <summary>
    /// What a request of the sync named <paramref name="operation"/> ends with where ssh refused its host's key - an end no
    /// waiting changes: the host unavailable, carrying that end and what ended it.
    /// </summary>
    private static HarnessException EndedHost(string operation)
        => HostOutages.Unreported(EndedSaid(operation), HostAgentProtocol.NewNonce(), new HostCallEnd.Ended(EndedCause));

    /// <summary>Each try <paramref name="leg"/>'s work made of a host lost under it, as the ledger a script reads gives them.</summary>
    private static IReadOnlyList<HostOutage> Outages(CommandOutcome outcome, string leg)
        => Assert.Single(LedgerDocument.Read(Assert.Single(outcome.Data))!.Legs!, line => line.Leg == leg).Entry(said => said).Outages;

    /// <summary>Where each leg's tries of a lost host are kept, as the ledger a script reads names them: <c>leg: file</c>.</summary>
    private static List<string> OutagesKept(CommandOutcome outcome)
    {
        using var document = JsonDocument.Parse(Assert.Single(outcome.Data));

        return document.RootElement.TryGetProperty("outageRecords", out var kept)
            ? [.. kept.EnumerateArray().Select(one => $"{one.GetProperty("leg").GetString()}: {one.GetProperty("record").GetString()}")]
            : [];
    }

    /// <summary>Each line the run said, on either stream, that names <paramref name="subject"/>, in order.</summary>
    private static List<string> Said(HarnessFactory harness, string subject)
        => [.. (harness.StandardOutput.ToString() + harness.StandardError.ToString())
            .Split('\n')
            .Select(line => line.TrimEnd('\r'))
            .Where(line => line.Contains(subject, StringComparison.Ordinal))];

    /// <summary>
    /// Hosts' copies that each hold <paramref name="reading"/>, finished, through a transport of its own for each that is
    /// asked for - so a test tells which requests one transport carried.
    /// </summary>
    private static ISyncTransportFactory FreshCopiesHolding(CopyReading reading)
    {
        var transports = Substitute.For<ISyncTransportFactory>();

        transports.For(Arg.Any<HostReport>()).Returns(_ =>
        {
            var copy = Substitute.For<ISyncTransport>();

            copy.InspectAsync(Arg.Any<string>(), Arg.Any<GitHistoryWanted?>(), Arg.Any<CancellationToken>())
                .Returns(new SyncInspectAnswer(true, CopyMark.Complete) { Reading = reading });

            return copy;
        });

        return transports;
    }

    /// <summary>A sync that reads any tree as a reading that packs nothing, and brings a file back as the sync service does.</summary>
    private static ISyncService BringingBack(HarnessFactory harness)
    {
        var real = SyncKit.Service(harness);
        var sync = SyncKit.ServiceDouble();

        sync.BringBackAsync(Arg.Any<ISyncTransport>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => real.BringBackAsync(call.ArgAt<ISyncTransport>(0), call.ArgAt<string>(1), call.ArgAt<string>(2), call.ArgAt<string>(3), call.ArgAt<CancellationToken>(4)));

        return sync;
    }

    /// <summary>
    /// Every host's copy as this run's sync leaves it, holding <paramref name="run"/>'s reading, its files read from
    /// <paramref name="there"/> on this machine wherever the host keeps the copy: what reading a file of a host's copy reaches -
    /// through <paramref name="reads"/>, where one is given.
    /// </summary>
    private static ISyncTransportFactory HostCopyAt(HarnessFactory harness, string there, RunId run, ISyncTransport? reads = null)
    {
        var local = reads ?? SyncKit.Transport(harness);
        var copy = Substitute.For<ISyncTransport>();

        copy.Host.Returns(HostId.Ssh(HostName));
        copy.PieceBytes.Returns(local.PieceBytes);
        copy.InspectAsync(Arg.Any<string>(), Arg.Any<GitHistoryWanted?>(), Arg.Any<CancellationToken>())
            .Returns(new SyncInspectAnswer(true, CopyMark.Complete) { Reading = new CopyReading(run.Value, null, 0) });
        copy.ReadFileAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<long>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(call => local.ReadFileAsync(there, call.ArgAt<string>(1), call.ArgAt<long>(2), call.ArgAt<int>(3), call.ArgAt<CancellationToken>(4)));

        var transports = Substitute.For<ISyncTransportFactory>();

        transports.For(Arg.Any<HostReport>()).Returns(copy);

        return transports;
    }

    /// <summary>A run no leg could be placed for made no directory, and names none.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARunNoLegCanTake_NamesNoDirectory(bool json)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var elsewhere = harness.Platform.PlatformKey == "linux" ? "macos" : "linux";
        var config = new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Legs = { ["elsewhere"] = HostDoubles.Leg(elsewhere, "x86_64") },
        };

        var outcome = await OutcomeAsync(
            temp, harness, config, SshAndLocal(harness), new LegRunRequest(temp.Path, null, Json: json) { Workload = LegWorkload.Copy });

        Assert.NotEqual(HarnessExit.Success, outcome.ExitCode);

        if (json)
        {
            using var document = JsonDocument.Parse(Assert.Single(outcome.Data));
            Assert.False(document.RootElement.TryGetProperty("runDirectory", out _));
        }
        else
        {
            Assert.DoesNotContain(outcome.Details ?? [], line => line.StartsWith("logs:", StringComparison.Ordinal));
        }
    }

    /// <summary>
    /// A run says, once it owns its own directory, each earlier run in its tree on this machine that ended holding one -
    /// most likely killed, or stopped with its machine, so it may have written no verdict - and releases it: nothing
    /// else would ever claim that directory again. The run's own verdict is untouched.
    /// </summary>
    [Fact]
    public async Task ARun_SaysAndReleases_AnEarlierRunThatEndedHoldingItsDirectory()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var dead = temp.Combine(".harness-config", "runs", "20250101-120000-deadbeef");

        Directory.CreateDirectory(dead);
        File.WriteAllText(
            LogOwnership.OwnerFile(dead),
            "{ \"machine\": \"" + Environment.MachineName + "\", \"processId\": " + (int.MaxValue - 1).ToString(CultureInfo.InvariantCulture)
            + ", \"processStamp\": \"a-process-that-has-gone\", \"runId\": \"20250101-120000-deadbeef\", \"takenUtc\": \"2025-01-01T12:00:00+00:00\" }");

        var outcome = await OutcomeAsync(
            temp, harness, OneLeg(harness), SshAndLocal(harness), new LegRunRequest(temp.Path, null) { Workload = LegWorkload.Copy });

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.False(File.Exists(LogOwnership.OwnerFile(dead)));
        Assert.Contains(
            $"logs: WARN - An earlier run was abandoned: pid {int.MaxValue - 1}, run 20250101-120000-deadbeef, since 2025-01-01 12:00:00Z",
            harness.StandardError.ToString(),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A stop another process asks of a run (stop-run) is taken at the run's next look and stops it as an interrupt does:
    /// the leg at work stopped where it stands, the run ended interrupted, its line naming who asked - its claim given up,
    /// the request gone, and the stop recorded taken among the run's records for every process that asked.
    /// </summary>
    [Fact]
    public async Task AStopAskedOfARun_StopsItAsAnInterruptDoes_AndRecordsItTakenAmongItsRecords()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var stops = new RunStops(harness.FileSystem, harness.Identity, harness.Output, new LogOwnership(harness.FileSystem, harness.Output, harness.Identity));
        string? asked = null;

        var outcome = await OutcomeAsync(
            temp,
            harness,
            OneLeg(harness),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.Copy },
            stops: stops,
            workAsync: async (work, token) =>
            {
                stops.Ask(asked = work.RunDirectory);
                await Task.Delay(Timeout.InfiniteTimeSpan, token);

                throw new InvalidOperationException("the leg's work outlived the stop asked of its run");
            });

        using var document = JsonDocument.Parse(Assert.Single(outcome.Data));

        Assert.Equal(HarnessExit.Cancelled, outcome.ExitCode);
        Assert.True(document.RootElement.GetProperty("cancelled").GetBoolean());
        Assert.Contains(
            $"test: WARN - pid {Environment.ProcessId} asked this run to stop ({RunStopService.CommandName}): its legs are stopped where they stand, as an interrupt stops them.",
            harness.StandardError.ToString(),
            StringComparison.Ordinal);
        Assert.False(File.Exists(RunStops.FileOf(asked!)), "the request the run took stayed asked");
        Assert.True(stops.TakenBack(asked!, "test", TestContext.Current.CancellationToken), "the run's records did not say it took the stop");
        Assert.False(File.Exists(LogOwnership.OwnerFile(asked!)), "the run's claim was left behind it");
    }

    /// <summary>
    /// A run's watch for a stop ends before its directory is given up: a stop asked as the run gives its directory up is
    /// never taken by the run that ended, and is left, untaken, for the process that asked to take back - never removed by
    /// a watch that ended after the directory was given up.
    /// </summary>
    [Fact]
    public async Task AStopAskedAsARunGivesItsDirectoryUp_IsNeverTakenByIt_AndIsLeftForItsAsker()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var stops = new RunStops(harness.FileSystem, harness.Identity, harness.Output, new LogOwnership(harness.FileSystem, harness.Output, harness.Identity));
        string? runDirectory = null;
        var givingUp = new AskingAsTheOwnerGoes(harness.FileSystem, path => runDirectory is { } run && path == LogOwnership.OwnerFile(run), () => stops.Ask(runDirectory!));

        var outcome = await OutcomeAsync(
            temp,
            harness,
            OneLeg(harness),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null) { Workload = LegWorkload.Copy },
            logs: new LogOwnership(givingUp, harness.Output, harness.Identity),
            stops: stops,
            work: leg =>
            {
                runDirectory = leg.RunDirectory;
                return new LegEntry { Leg = leg.Leg.Name, Verdict = LegVerdict.Passed };
            });

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.True(File.Exists(RunStops.FileOf(runDirectory!)), "a stop asked as the run gave its directory up was removed after the giving up");
        Assert.False(stops.TakenBack(runDirectory!, "test", TestContext.Current.CancellationToken), "a stop asked as the run gave its directory up was taken by the run that ended");
        Assert.False(File.Exists(RunStops.FileOf(runDirectory!)), "the process that asked left its untaken stop behind the run");
    }

    /// <summary>
    /// A stop the run's watch takes once every leg has ended and the run's end is raised - a leg's refusal, the run's token
    /// seen for the last time before it - stopped nothing: the run ends in the refusal's own code and words, or 70 where
    /// another leg is poisoned, the refusal said beside it; its records name no stop taken, and the stop-run that asked is
    /// told nothing was stopped, 13. Red where the record of the stop stays, stop-run then saying the run stopped, and where
    /// the defect is asked of the watch's own token, the poisoned leg hidden behind the refusal.
    /// </summary>
    /// <param name="poisoned">Whether another leg of the run ends poisoned before the refusal comes.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AStopTakenAsALegsRefusalIsRaised_StopsNothing_AndWhoeverAskedHearsSo(bool poisoned)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = OneLeg(harness);
        var clock = new TimerClock();
        var claims = new LogOwnership(harness.FileSystem, harness.Output, harness.Identity);
        var stops = new RunStops(harness.FileSystem, harness.Identity, harness.Output, claims, clock);
        var stopRun = new RunStopService(HostDoubles.Loader(new HarnessConfig(), temp.Path), claims, stops, harness.Identity, harness.FileSystem, harness.RunStates());
        var refused = new HarnessException(HarnessExit.Refused, "the leg's configuration cannot be satisfied");
        var othersEnded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var run = RunId.New();
        Task<CommandOutcome>? asked = null;
        string? directory = null;
        LegRunResult? reached = null;

        if (poisoned)
        {
            config.BuildConfigs["release"] = new BuildConfiguration();
            config.Legs["other"] = new LegConfig { Os = harness.Platform.PlatformKey, Processor = harness.Platform.Processor, Config = "release" };
        }
        else
        {
            othersEnded.SetResult();
        }

        CommandOutcome outcome;

        using (new AsTheExecutorRaises(refused, () =>
        {
            asked = Task.Run(() => stopRun.StopAsync(temp.Path, run.Value, now: false, json: false, TestContext.Current.CancellationToken), TestContext.Current.CancellationToken);
            TakenByTheWatch(clock, directory!);
        }))
        {
            outcome = await OutcomeAsync(
                temp,
                harness,
                config,
                SshAndLocal(harness),
                new LegRunRequest(temp.Path, null) { Workload = LegWorkload.Copy },
                logs: claims,
                stops: stops,
                runId: run,
                workAsync: async (work, token) =>
                {
                    directory = work.RunDirectory;

                    if (work.Leg.Name == "other")
                    {
                        othersEnded.TrySetResult();
                        throw new InvalidOperationException("the leg's holds were disposed.");
                    }

                    await othersEnded.Task.WaitAsync(token);
                    throw refused;
                },
                reached: result => reached = result);
        }

        Assert.True(asked is not null, "the stop was never asked: the executor raised no end");

        var told = await asked;

        Assert.Equal(
            poisoned
                ? (HarnessExit.InternalError, KnownCauses.Then(reached!.Report.Summarize(cancelled: false, unfinished: []), refused.Message))
                : (HarnessExit.Refused, refused.Message),
            (outcome.ExitCode, outcome.Message));
        Assert.Same(poisoned ? null : refused, reached!.EndedBy);
        Assert.False(File.Exists(RunStops.TakenFileOf(directory!)), "the record of a stop no leg saw was left among the run's records");
        Assert.Equal(HarnessExit.Refused, told.ExitCode);
        Assert.EndsWith(") stopped nothing; the stop was taken back", told.Message, StringComparison.Ordinal);
        Assert.Contains(" ended on its own, so the stop asked of its dispatcher (", told.Message, StringComparison.Ordinal);
        Assert.Contains(
            "test: WARN - The run ended on its own as the stop was taken: nothing was stopped, and the run's record of the stop is taken back.",
            harness.StandardError.ToString(),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A run refused before any leg began - what it holds of its tree could not be taken - with a stop its watch had taken by
    /// then ends in that refusal, and the stop is taken back: it stopped nothing. Red where the record stays because no leg's
    /// end was raised.
    /// </summary>
    [Fact]
    public async Task ARunRefusedBeforeAnyLegBegan_TakesBackTheStopItHadTaken()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var clock = new TimerClock();
        var claims = new LogOwnership(harness.FileSystem, harness.Output, harness.Identity);
        var stops = new RunStops(harness.FileSystem, harness.Identity, harness.Output, claims, clock);
        var refused = new HarnessException(HarnessExit.Refused, "the tree's lock does not read");
        var run = RunId.New();
        var directory = temp.Combine(".harness-config", "runs", run.Value);
        var config = new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Hosts = new HostsConfig { Ssh = { [HostName] = new SshHostConfig { RepositoryPath = HostTree } } },
            Legs = { ["arm"] = new LegConfig { Os = "linux", Processor = "arm64", Config = "debug", Ssh = HostName } },
        };

        var raised = await Assert.ThrowsAsync<HarnessException>(() => OutcomeAsync(
            temp,
            harness,
            config,
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null)
            {
                Workload = LegWorkload.Copy,
                TreeHold = _ =>
                {
                    stops.Ask(directory);
                    TakenByTheWatch(clock, directory);
                    return Task.FromException<IDisposable?>(refused);
                },
            },
            logs: claims,
            stops: stops,
            runId: run));

        Assert.Same(refused, raised);
        Assert.False(File.Exists(RunStops.TakenFileOf(directory)), "the record of a stop that stopped nothing was left among the run's records");
        Assert.Contains("The run ended on its own as the stop was taken: nothing was stopped", harness.StandardError.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// Moves the watch's clock to its next look once the run at <paramref name="directory"/> has been asked to stop, and
    /// returns once the watch has recorded the stop taken and removed the request. It waits where it stands, for the end the
    /// run meets must not go on before that.
    /// </summary>
    private static void TakenByTheWatch(TimerClock clock, string directory)
    {
        TestWaits.Until(() => File.Exists(RunStops.FileOf(directory)));
        clock.Advance(StopCadence.PollEvery);
        TestWaits.Until(() => File.Exists(RunStops.TakenFileOf(directory)) && !File.Exists(RunStops.FileOf(directory)));
    }

    /// <summary>
    /// Runs what it is given once, as the legs' executor raises the end it is given - each leg ended, and the run's
    /// token seen for the last time - before anything above it meets the end: the one moment a stop can be taken that no leg
    /// saw. Told apart from the leg's own raising of the same end by the executor's method that raises it.
    /// </summary>
    private sealed class AsTheExecutorRaises : IDisposable
    {
        private readonly EventHandler<System.Runtime.ExceptionServices.FirstChanceExceptionEventArgs> _seen;

        private int _ran;

        public AsTheExecutorRaises(Exception end, Action then)
        {
            _seen = (_, raised) =>
            {
                if (ReferenceEquals(raised.Exception, end) && ByTheExecutor() && Interlocked.Exchange(ref _ran, 1) == 0)
                {
                    then();
                }
            };

            AppDomain.CurrentDomain.FirstChanceException += _seen;
        }

        /// <summary>Whether what raises here is the executor's own run of every leg, and no one leg's work.</summary>
        private static bool ByTheExecutor()
            => new System.Diagnostics.StackTrace().GetFrames()
                .Select(frame => frame.GetMethod()?.DeclaringType?.FullName)
                .FirstOrDefault(type => type?.StartsWith(typeof(LegExecutor).FullName!, StringComparison.Ordinal) == true)
                ?.StartsWith($"{typeof(LegExecutor).FullName}+<{nameof(LegExecutor.RunAsync)}>", StringComparison.Ordinal) == true;

        public void Dispose() => AppDomain.CurrentDomain.FirstChanceException -= _seen;
    }

    /// <summary>The file system, but that it runs <paramref name="then"/> just before a file <paramref name="owner"/> picks out is removed.</summary>
    private sealed class AskingAsTheOwnerGoes(IFileSystem inner, Func<string, bool> owner, Action then) : PassThroughFileSystem(inner)
    {
        public override void DeleteFile(string path)
        {
            if (owner(path))
            {
                then();
            }

            base.DeleteFile(path);
        }
    }

    /// <summary>
    /// A stop asked of a run that ended without taking it - killed before its next look - goes with the run's claim when
    /// the next run in its tree finds it abandoned: nothing would ever take it.
    /// </summary>
    [Fact]
    public async Task AStopAskedOfAnAbandonedRun_GoesWithItsClaim()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var dead = temp.Combine(".harness-config", "runs", "20250101-120000-deadbeef");

        Directory.CreateDirectory(dead);
        File.WriteAllText(
            LogOwnership.OwnerFile(dead),
            "{ \"machine\": \"" + Environment.MachineName + "\", \"processId\": " + (int.MaxValue - 1).ToString(CultureInfo.InvariantCulture)
            + ", \"processStamp\": \"a-process-that-has-gone\", \"runId\": \"20250101-120000-deadbeef\", \"takenUtc\": \"2025-01-01T12:00:00+00:00\" }");
        new RunStops(harness.FileSystem, harness.Identity, harness.Output, new LogOwnership(harness.FileSystem, harness.Output, harness.Identity)).Ask(dead);

        var outcome = await OutcomeAsync(
            temp,
            harness,
            OneLeg(harness),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null) { Workload = LegWorkload.Copy },
            stops: new RunStops(harness.FileSystem, harness.Identity, harness.Output, new LogOwnership(harness.FileSystem, harness.Output, harness.Identity)));

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.False(File.Exists(RunStops.FileOf(dead)), "the stop asked of the abandoned run was left behind it");
    }

    /// <summary>
    /// A run another machine dispatched here leaves that machine the lines it says for itself - that the legs are
    /// starting, where each starts, and each one's verdict - since it relays every line said here, and each was said
    /// twice. A run typed here says them all.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARunDispatchedHere_LeavesTheDispatchingMachineTheLinesItSays(bool dispatched)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();

        var outcome = await OutcomeAsync(
            temp,
            harness,
            OneLeg(harness),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true, Here: dispatched ? HostId.Local : null) { Workload = LegWorkload.Copy });

        var said = harness.StandardOutput.ToString() + harness.StandardError.ToString();

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal(
            [!dispatched, !dispatched],
            new[] { "test: native: starting on", "test: native: passed" }.Select(line => said.Contains(line, StringComparison.Ordinal)));
    }

    /// <summary>
    /// A run whose runs directory cannot be listed says so, and runs: nothing it decides depends on the runs beside its
    /// own directory, which it still gives up at the end.
    /// </summary>
    [Fact]
    public async Task ARun_WhoseRunsDirectoryCannotBeListed_SaysSo_AndRuns()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var runs = temp.Combine(".harness-config", "runs");
        var logs = new LogOwnership(
            new UnlistableDirectory(harness.FileSystem, runs, () => new IOException("The network path was not found.")),
            harness.Output,
            harness.Identity);

        var outcome = await OutcomeAsync(
            temp, harness, OneLeg(harness), SshAndLocal(harness), new LegRunRequest(temp.Path, null) { Workload = LegWorkload.Copy }, logs: logs);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Contains("logs: WARN - The runs beside '", harness.StandardError.ToString(), StringComparison.Ordinal);
        Assert.Empty(Directory.GetFiles(runs, "*" + LogOwnership.OwnerSuffix));
    }

    /// <summary>
    /// Whatever goes wrong once a run owns its directory, the run gives it up: a failure nobody expected, while it looks
    /// beside that directory for runs that were abandoned, leaves no claim behind for the next run to call abandoned.
    /// </summary>
    [Fact]
    public async Task ARun_GivesUpItsDirectory_ThoughLookingBesideItFailedUnexpectedly()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var runs = temp.Combine(".harness-config", "runs");
        var logs = new LogOwnership(
            new UnlistableDirectory(harness.FileSystem, runs, () => new InvalidOperationException("a failure nobody expected")),
            harness.Output,
            harness.Identity);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => OutcomeAsync(
                temp, harness, OneLeg(harness), SshAndLocal(harness), new LegRunRequest(temp.Path, null) { Workload = LegWorkload.Copy }, logs: logs));

        Assert.Empty(Directory.GetFiles(runs, "*" + LogOwnership.OwnerSuffix));
    }

    /// <summary>
    /// The claim on a run's directory is followed at once by what gives it up: a failure in what the caller's watch is told
    /// as the run begins - that it claimed its directory, or where its legs are placed - leaves no claim behind for the
    /// next run to call abandoned.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARun_GivesUpItsDirectory_ThoughItsWatchFailedAsItBegan(bool asItClaimed)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var runs = temp.Combine(".harness-config", "runs");

        var failed = await Assert.ThrowsAsync<InvalidOperationException>(
            () => OutcomeAsync(
                temp,
                harness,
                OneLeg(harness),
                SshAndLocal(harness),
                new LegRunRequest(temp.Path, null) { Workload = LegWorkload.Copy, Watch = new FailingAsItBegins(asItClaimed) }));

        Assert.Equal(FailingAsItBegins.Why, failed.Message);
        Assert.Empty(Directory.GetFiles(runs, "*" + LogOwnership.OwnerSuffix));
    }

    /// <summary>A watch that fails as the run tells it that it claimed its directory, or else as it places its legs.</summary>
    private sealed class FailingAsItBegins(bool asItClaimed) : ILegRunWatch
    {
        /// <summary>Why it fails, as its failure says.</summary>
        public const string Why = "a watch that failed as the run began";

        public void Began(RunId run, string runDirectory)
        {
            if (asItClaimed)
            {
                throw new InvalidOperationException(Why);
            }
        }

        public void Placed(IReadOnlyList<LegPlace> legs) => throw new InvalidOperationException(Why);

        public void CopyMade(string leg)
        {
        }

        public void Ended(LegEntry line)
        {
        }

        public void OutagesKept(string leg, string record)
        {
        }

        public void Admitting(string leg, string asking, AdmissionTold told)
        {
        }
    }

    /// <summary>
    /// A step's ledger is written as its legs' run begins, naming the run and its directory with no leg, and whole at its end,
    /// and never between: what a leg reached and where its tries of a lost host are kept are the run's own record's, a line
    /// each, so many legs cost their lines and never the ledger again at each.
    /// </summary>
    [Fact]
    public async Task TheStepsLedger_IsWrittenAtItsRunsBeginAndEnd_Only()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration(), ["release"] = new BuildConfiguration() },
            Legs =
            {
                ["native"] = HostDoubles.Leg(harness.Platform.PlatformKey, harness.Platform.Processor),
                ["other"] = new LegConfig { Os = harness.Platform.PlatformKey, Processor = harness.Platform.Processor, Config = "release" },
            },
        };
        var step = temp.Combine("step");
        var files = new LedgerWrites(harness.FileSystem, Path.Combine(step, OrchestratorLayout.StepLedgerFileName));
        var kept = temp.Combine("runs", "r1", "pi", "outages.jsonl");

        var ran = await new FlowStepLegs(files, harness.Output, harness.ChildSessions, new TestIsolation()).RunAsync(
            new FlowStepLegsRequest(config, temp.Path, temp.Path, step, step, RedLogs: false, "'checks'", "test") { Attempt = 2 },
            watch: null,
            async (_, watch) =>
            {
                watch.OutagesKept("pi", kept);
                LegRunResult? reached = null;

                await OutcomeAsync(
                    temp,
                    harness,
                    config,
                    SshAndLocal(harness),
                    new LegRunRequest(temp.Path, null) { Workload = LegWorkload.Copy, Watch = watch },
                    work: leg => new LegEntry { Leg = leg.Leg.Name, Verdict = LegVerdict.Passed },
                    reached: result => reached = result);

                return reached!;
            },
            TestContext.Current.CancellationToken);

        Assert.Equal(2, files.Written.Count);
        Assert.All(files.Written, written => Assert.Equal(2, LedgerDocument.Read(written)!.Attempt));

        var begun = LedgerDocument.Read(files.Written[0])!;

        Assert.Empty(begun.Legs!);
        Assert.Null(begun.Verdict);
        PathAssert.Same(ran.Result!.RunDirectory!, begun.RunDirectory!);
        Assert.Equal(["native", "other"], LedgerDocument.Read(files.Written[1])!.Legs!.Select(leg => leg.Leg).Order(StringComparer.Ordinal));
        Assert.Equal(
            ["native", "other"],
            RunLog.Read(harness.FileSystem, begun.RunDirectory!).Lines.Where(line => line.Kind == RunLogKind.Ended).Select(line => line.Leg!).Order(StringComparer.Ordinal));
    }

    /// <summary>The file system, keeping what each write of <paramref name="ledger"/> held.</summary>
    private sealed class LedgerWrites(IFileSystem inner, string ledger) : PassThroughFileSystem(inner)
    {
        /// <summary>What each write held, in order.</summary>
        public List<string> Written { get; } = [];

        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            var (text, again) = WrittenText(write);

            if (string.Equals(Path.GetFullPath(path), Path.GetFullPath(ledger), StringComparison.Ordinal))
            {
                Written.Add(text);
            }

            base.WriteAtomic(path, again, cancellationToken);
        }
    }

    /// <summary>
    /// A step's ledger written as its legs' run begins is never a reason to lose the run: where the file system refuses it,
    /// the legs work on, every leg's verdict is kept, the claim on the run's directory is given up, the refusal is said on the
    /// run's output, and the run's end writes the ledger whole.
    /// </summary>
    [Fact]
    public async Task AStepsLedgerRefusedAsItsLegsRunBegins_LosesNothingOfTheRun_AndIsSaid()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration(), ["release"] = new BuildConfiguration() },
            Legs =
            {
                ["native"] = HostDoubles.Leg(harness.Platform.PlatformKey, harness.Platform.Processor),
                ["other"] = new LegConfig { Os = harness.Platform.PlatformKey, Processor = harness.Platform.Processor, Config = "release" },
            },
        };
        var step = temp.Combine("step");
        var ledger = Path.Combine(step, OrchestratorLayout.StepLedgerFileName);
        var refusing = new LedgerRefusedAsTheRunGoes(harness.FileSystem, ledger);

        var ran = await new FlowStepLegs(refusing, harness.Output, harness.ChildSessions, new TestIsolation()).RunAsync(
            new FlowStepLegsRequest(config, temp.Path, temp.Path, step, step, RedLogs: false, "'checks'", "test"),
            watch: null,
            async (_, kept) =>
            {
                LegRunResult? reached = null;

                await OutcomeAsync(
                    temp,
                    harness,
                    config,
                    SshAndLocal(harness),
                    new LegRunRequest(temp.Path, null) { Workload = LegWorkload.Copy, Watch = kept },
                    work: leg => new LegEntry { Leg = leg.Leg.Name, Verdict = leg.Leg.Name == "other" ? LegVerdict.Failed : LegVerdict.Passed },
                    reached: result => reached = result);

                return reached!;
            },
            TestContext.Current.CancellationToken);

        var result = ran.Result!;

        Assert.Equal(
            [("native", LegVerdict.Passed), ("other", LegVerdict.Failed)],
            result.Report.Lines.Select(line => (line.Leg, line.Verdict)).OrderBy(line => line.Leg, StringComparer.Ordinal));

        // As the run claimed its directory.
        Assert.Equal(1, refusing.Refused);

        var whole = LedgerDocument.Read(File.ReadAllText(ledger))!;

        Assert.Equal(["native", "other"], whole.Legs!.Select(leg => leg.Leg).Order(StringComparer.Ordinal));
        Assert.Equal("failed", whole.Verdict);
        Assert.False(File.Exists(LogOwnership.OwnerFile(result.RunDirectory!)), "the run's claim was left behind it");
        Assert.Equal(
            [$"test: WARN - the ledger '{ledger}' was not written as the legs' run began: {LedgerRefusedAsTheRunGoes.Why.TrimEnd('.')}. The legs work on; a crash before their run ends leaves no account of them, and their run's end writes it whole."],
            harness.StandardError.ToString().Split('\n').Select(line => line.TrimEnd('\r')).Where(line => line.Contains("was not written as the legs' run began", StringComparison.Ordinal)));
    }

    /// <summary>
    /// The file system, save that it refuses, as a full disk refuses it, each write of <paramref name="ledger"/> made before
    /// the legs' run ends - the ledger saying its legs were still running - counting them; the write at the run's end passes.
    /// </summary>
    private sealed class LedgerRefusedAsTheRunGoes(IFileSystem inner, string ledger) : PassThroughFileSystem(inner)
    {
        /// <summary>Why a write is refused, as the refusal says.</summary>
        public const string Why = "There is not enough space on the disk.";

        /// <summary>How many writes were refused.</summary>
        public int Refused { get; private set; }

        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            var (text, again) = WrittenText(write);

            if (string.Equals(Path.GetFullPath(path), Path.GetFullPath(ledger), StringComparison.Ordinal) && text.Contains("its legs were still running", StringComparison.Ordinal))
            {
                Refused++;
                throw new IOException(Why);
            }

            base.WriteAtomic(path, again, cancellationToken);
        }
    }

    /// <summary>
    /// A run makes the runs directory it writes into ignore itself, whatever the tree's own .gitignore
    /// says: a tree with no rule for it - a worktree of a branch that predates the harness - showed a
    /// run's records in git status, where the next 'git add -A' committed them.
    /// </summary>
    [Fact]
    public async Task ARun_KeepsItsRecordsOutOfGit_WhereTheTreeHasNoRuleForThem()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;

        await harness.RunGitAsync(temp.Path, ["init", "--quiet", "."], token);

        var outcome = await OutcomeAsync(temp, harness, OneLeg(harness), SshAndLocal(harness), new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.Copy });
        var status = await harness.RunGitAsync(temp.Path, ["status", "--porcelain", "--untracked-files=all", "--", ".harness-config/runs"], token);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.True(Directory.Exists(RunDirectoryOf(outcome, json: true)));
        Assert.Equal(string.Empty, status.StandardOutput.Trim());
        Assert.Equal(HarnessLayout.SelfIgnoreRule, File.ReadAllText(temp.Combine(".harness-config", "runs", ".gitignore")));
    }

    /// <summary>
    /// A leg whose toolchain names a developer environment runs in it: every process it starts is
    /// given what Visual Studio set up, over what the host declares - the host's own PATH kept behind
    /// Visual Studio's tools, its other variables untouched - its build is told which environment that is, and what of it
    /// the host declares, and its line names the environment.
    /// </summary>
    [Fact]
    public async Task ALegWhoseToolchainNamesADeveloperEnvironment_RunsInIt_AndNamesIt()
    {
        using var temp = new TempDirectory();
        using var visualStudio = new ScriptedVisualStudio().Carrying("x64", "cl", "cmake");
        var harness = new HarnessFactory();
        IReadOnlyDictionary<string, string>? given = null;
        BuildRequest? built = null;
        DeveloperEnvironmentFact? handed = null;

        var outcome = await OutcomeAsync(
            temp,
            harness,
            MsvcLeg(),
            WindowsHere(visualStudio),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.BuildOnly },
            work: leg =>
            {
                given = leg.Leg.Environment;
                built = leg.Leg.BuildRequestFor(leg.Context.Config, leg.RunDirectory);
                handed = leg.DeveloperEnvironment;
                return new LegEntry { Leg = leg.Leg.Name, Verdict = LegVerdict.Passed };
            },
            developerEnvironments: visualStudio.Provider());

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);

        // The work is handed what was set up, as a sweep's key holds it.
        Assert.Equal(("vs", visualStudio.InstallationPath, ScriptedVisualStudio.ToolsVersion, "amd64"), (handed?.Name, handed?.InstallationPath, handed?.ToolsVersion, handed?.Architecture));
        Assert.NotNull(given);
        Assert.Equal(visualStudio.BinFor("x64") + Path.PathSeparator + HostTools, given["PATH"]);
        Assert.Equal(visualStudio.Include, given["INCLUDE"]);
        Assert.Equal(@"D:\cache", given["CCACHE_DIR"]);
        Assert.Equal(given, built!.LegEnvironment.Whole);
        Assert.Equal(handed, built.DeveloperEnvironment);
        Assert.Equal([("CCACHE_DIR", @"D:\cache"), ("Path", HostTools)], built.LegEnvironment.Configured.Select(set => (set.Key, set.Value)).Order());

        using var document = JsonDocument.Parse(Assert.Single(outcome.Data));
        var environment = Assert.Single(document.RootElement.GetProperty("legs").EnumerateArray()).GetProperty("developerEnvironment");

        Assert.Equal("vs", environment.GetProperty("name").GetString());
        Assert.Equal(visualStudio.InstallationPath, environment.GetProperty("installationPath").GetString());
        Assert.Equal(ScriptedVisualStudio.ToolsVersion, environment.GetProperty("toolsVersion").GetString());
        Assert.Equal("amd64", environment.GetProperty("architecture").GetString());
        Assert.Contains("native: setting up developer environment 'vs'", harness.StandardOutput.ToString(), StringComparison.Ordinal);
        Assert.Contains(
            $"native: passed (developer environment: vs (Visual Studio {ScriptedVisualStudio.InstallationVersion}, MSVC {ScriptedVisualStudio.ToolsVersion}, amd64))",
            harness.StandardOutput.ToString(),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The toolset the survey found for a developer environment that names one is the one the leg is set up in: vcvarsall.bat
    /// is asked for it, and the leg is handed it and names it.
    /// </summary>
    [Fact]
    public async Task ALegWhoseDeveloperEnvironmentNamesAToolset_IsSetUpInTheToolsetTheSurveyFound()
    {
        using var temp = new TempDirectory();
        using var visualStudio = new ScriptedVisualStudio().Carrying("x64", "cl", "cmake");
        var harness = new HarnessFactory();
        var pinned = DeveloperEnvironmentCheck.Installed(visualStudio.InstallationPath, ScriptedVisualStudio.InstallationVersion, "14.44.35207");
        DeveloperEnvironmentFact? handed = null;

        var outcome = await OutcomeAsync(
            temp,
            harness,
            MsvcLeg(),
            new RecordingInspector(host => new HostReport
            {
                Host = host,
                Os = "windows",
                Processor = "x86_64",
                DeveloperEnvironments = new Dictionary<string, DeveloperEnvironmentCheck>(StringComparer.OrdinalIgnoreCase) { ["vs"] = pinned },
            }),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.BuildOnly },
            work: leg =>
            {
                handed = leg.DeveloperEnvironment;
                return new LegEntry { Leg = leg.Leg.Name, Verdict = LegVerdict.Passed };
            },
            developerEnvironments: visualStudio.Provider());

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal(
            "amd64 -vcvars_ver=14.44.35207",
            Assert.Single(visualStudio.Captures).Environment[DeveloperEnvironmentProvider.ArgumentsVariable]);
        Assert.Equal("14.44.35207", handed?.ToolsVersion);
        Assert.Contains(
            $"native: passed (developer environment: vs (Visual Studio {ScriptedVisualStudio.InstallationVersion}, MSVC 14.44.35207, amd64))",
            harness.StandardOutput.ToString(),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A developer environment the survey found that will not set up where the leg runs fails the leg,
    /// saying why, before anything of it starts: as a program that will not start once a leg began
    /// does, never as a skip a gate accepting an incomplete run would pass.
    /// </summary>
    [Fact]
    public async Task ADeveloperEnvironmentThatWillNotSetUp_FailsItsLeg_BeforeAnythingOfItStarts()
    {
        using var temp = new TempDirectory();
        using var visualStudio = new ScriptedVisualStudio
        {
            ExitCode = "1",
            Log = System.Text.Encoding.Unicode.GetBytes("[ERROR:vcvarsall.bat] Invalid argument found : amd64\r\n"),
        };
        var harness = new HarnessFactory();
        var ran = new List<string>();

        var verdicts = await OutcomeAsync(
            temp,
            harness,
            MsvcLeg(),
            WindowsHere(visualStudio),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.BuildOnly },
            ran: leg => ran.Add(leg.Name),
            developerEnvironments: visualStudio.Provider());

        using var document = JsonDocument.Parse(Assert.Single(verdicts.Data));
        var leg = Assert.Single(document.RootElement.GetProperty("legs").EnumerateArray());

        Assert.Equal("failed", leg.GetProperty("verdict").GetString());
        Assert.Equal(
            "developer environment 'vs': vcvarsall.bat amd64 exited 1: [ERROR:vcvarsall.bat] Invalid argument found : amd64",
            leg.GetProperty("detail").GetString());
        Assert.Empty(ran);
    }

    /// <summary>
    /// A program the leg starts that the PATH its developer environment set up does not hold - CMake,
    /// where Visual Studio's CMake component is not installed - skips the leg as a tool missing, named,
    /// before anything of it starts: the survey could not require it, and the run finds it missing then
    /// rather than halfway through a build. So it does where the host's own env sets a PATH, which the
    /// environment is set up over. Its line still names the environment it looked in.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AProgramTheDeveloperEnvironmentLacks_SkipsItsLeg_NamingIt_BeforeAnythingOfItStarts(bool hostSetsPath)
    {
        using var temp = new TempDirectory();
        using var visualStudio = new ScriptedVisualStudio().Carrying("x64", "cl");
        var harness = new HarnessFactory();
        var ran = new List<string>();

        var outcome = await OutcomeAsync(
            temp,
            harness,
            MsvcLeg(hostSetsPath),
            WindowsHere(visualStudio),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.BuildOnly },
            ran: leg => ran.Add(leg.Name),
            developerEnvironments: visualStudio.Provider());

        using var document = JsonDocument.Parse(Assert.Single(outcome.Data));
        var leg = Assert.Single(document.RootElement.GetProperty("legs").EnumerateArray());

        Assert.Equal("skipped-tool-missing", leg.GetProperty("verdict").GetString());
        Assert.StartsWith(
            "'cmake' is not installed there: neither on the PATH developer environment 'vs' sets up nor in any directory searched for programs",
            leg.GetProperty("detail").GetString(),
            StringComparison.Ordinal);
        Assert.Equal("vs", leg.GetProperty("developerEnvironment").GetProperty("name").GetString());
        Assert.Empty(ran);
    }

    /// <summary>
    /// A declared tool the PATH a developer environment set up names is held to its minimum version there, before
    /// anything of the leg starts: the copy Visual Studio carries is the one the leg starts, and one older than the
    /// configuration needs skips the leg as a tool missing, named with what it said, as the survey names one it can see.
    /// </summary>
    [Fact]
    public async Task AToolTheDeveloperEnvironmentCarriesBelowItsMinimum_SkipsItsLeg_NamingIt_BeforeAnythingOfItStarts()
    {
        using var temp = new TempDirectory();
        using var visualStudio = new ScriptedVisualStudio().Carrying("x64", "cl", "cmake");
        var harness = new HarnessFactory();
        var ran = new List<string>();
        var config = MsvcLeg(hostSetsPath: false);
        config.Tools.Add(new ToolConfig { Name = "cmake", Probe = new ToolProbe { Args = ["--version"], Regex = @"(\d+\.\d+\.\d+)" }, MinVersion = "3.28.0" });
        var probes = Substitute.For<IProcessRunner>();
        probes.RunAsync(Arg.Any<ProcessRequest>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(HostResults.Ok("cmake version 3.25.1\n")));

        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
            WindowsHere(visualStudio),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.BuildOnly },
            ran: leg => ran.Add(leg.Name),
            developerEnvironments: visualStudio.Provider(),
            versionProbes: probes);

        using var document = JsonDocument.Parse(Assert.Single(outcome.Data));
        var leg = Assert.Single(document.RootElement.GetProperty("legs").EnumerateArray());
        var cmake = Assert.Single(probes.ReceivedCalls()).GetArguments()[0] as ProcessRequest;

        Assert.Equal("skipped-tool-missing", leg.GetProperty("verdict").GetString());
        Assert.Equal(
            $"no copy of 'cmake' there is at least 3.28.0, the minVersion it is declared with: {cmake!.FileName} is 3.25.1; put a copy of at "
            + "least that version where a leg there finds programs: on the PATH, or in a directory searched for programs",
            leg.GetProperty("detail").GetString());
        Assert.StartsWith(visualStudio.InstallationPath, cmake.FileName, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(ran);
    }

    /// <summary>A copy starts nothing on the host, so the leg's developer environment is never set up for it.</summary>
    [Fact]
    public async Task ACopy_SetsUpNoDeveloperEnvironment()
    {
        using var temp = new TempDirectory();
        using var visualStudio = new ScriptedVisualStudio();
        var harness = new HarnessFactory();
        var inspector = WindowsHere(visualStudio);

        var verdicts = await RunAsync(
            temp,
            harness,
            MsvcLeg(),
            inspector,
            new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.Copy },
            developerEnvironments: visualStudio.Provider());

        Assert.Equal("passed", verdicts["native"].Verdict);
        Assert.Empty(visualStudio.Probes);
        Assert.Empty(visualStudio.Captures);
        Assert.Empty(Assert.Single(inspector.DeveloperEnvironmentsAsked));
    }

    /// <summary>
    /// A heavy leg on a machine that declares admission waits for one of its slots before any of its work, and one that
    /// waited as long as the machine allows is not-admitted - exit 7, never failed - naming what held the slots, with
    /// nothing of it run.
    /// </summary>
    [Fact]
    public async Task AHeavyLegThatWaitedAsLongAsItsMachineAllows_IsNotAdmitted_NamingTheHolders_AndNothingOfItRuns()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = AdmissionRecord(temp);
        var ran = false;

        AdmissionKit.Write(record, AdmissionKit.Holder(harness, "other"));

        var outcome = await OutcomeAsync(
            temp,
            harness,
            Admitting(OneLeg(harness), defaults: new AdmissionSettings { HeavyLegs = 1, MaxWaitMinutes = 1 }),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = Heavy },
            ran: _ => ran = true);

        Assert.Equal(LegExit.NotAdmitted, outcome.ExitCode);
        Assert.False(ran);

        using var document = JsonDocument.Parse(Assert.Single(outcome.Data));
        var leg = Assert.Single(document.RootElement.GetProperty("legs").EnumerateArray());

        Assert.Equal("not-admitted", leg.GetProperty("verdict").GetString());
        Assert.StartsWith(
            "not admitted after 1m00s waiting for one of this machine's 1 heavy-leg slot(s), held by '/src/other'",
            leg.GetProperty("detail").GetString(),
            StringComparison.Ordinal);
        Assert.False(leg.GetProperty("admission").GetProperty("admitted").GetBoolean());
        Assert.Single(leg.GetProperty("admission").GetProperty("holders").EnumerateArray());
        Assert.Equal(["other"], AdmissionKit.Read(record).Select(entry => entry.Leg));
    }

    /// <summary>
    /// A heavy leg its machine took holds its slot while its work runs, gives it back as the work ends, and names on its
    /// line how long it waited and the memory it started at in --json; the text of a run of one leg taken at once says neither.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AHeavyLegTaken_HoldsItsSlotWhileItsWorkRuns_AndNamesTheWaitAndTheMemory(bool json)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = AdmissionRecord(temp);
        IReadOnlyList<SlotEntry>? during = null;

        var outcome = await OutcomeAsync(
            temp,
            harness,
            Admitting(OneLeg(harness), local: new AdmissionSettings { HeavyLegs = 2 }),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: json) { Workload = Heavy },
            ran: _ => during = AdmissionKit.Read(record),
            admission: AdmissionKit.Admission(harness, record, new ScriptedGauge(12.5), new ManualClock()));

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal("native", Assert.Single(during!).Leg);
        Assert.Empty(AdmissionKit.Read(record));

        if (json)
        {
            using var document = JsonDocument.Parse(Assert.Single(outcome.Data));
            var admission = Assert.Single(document.RootElement.GetProperty("legs").EnumerateArray()).GetProperty("admission");

            Assert.True(admission.GetProperty("admitted").GetBoolean());
            Assert.Equal(0, admission.GetProperty("waitedSeconds").GetDouble());
            Assert.Equal(12.5, admission.GetProperty("memoryPercent").GetDouble());
            Assert.Equal("12.5% in use (12.5 of 100 by the test)", admission.GetProperty("memory").GetString());
        }
        else
        {
            // Of a run of one leg taken at once the text says nothing of it: it is no news, and the document holds it.
            Assert.StartsWith("native passed", outcome.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("admitted", string.Join('\n', [.. outcome.Details ?? [], outcome.Message]), StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// A leg whose request says it waits for a held lock - a run's step's, an agent's tool's - waits for the run that holds
    /// what it builds in, saying whose it is, and passes once that run lets go; one whose request says nothing is refused at
    /// once, whoever watches it, as a typed <c>test --affected</c> is.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ALegWhoseBuildAnotherRunHolds_WaitsForIt_WhereItsRequestSaysSo_AndPasses(bool waits)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = OneLeg(harness);
        var said = new SaidWatch();
        var held = await harness.RunLock.AcquireAsync(new HarnessLayout(temp.Path, temp.Path), BuildOf(harness, config, temp), TestContext.Current.CancellationToken);
        var running = OutcomeAsync(temp, harness, config, SshAndLocal(harness), new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.Copy, Watch = said, WaitsForLocks = waits });

        if (!waits)
        {
            Assert.Equal("refused-locked", Verdicts(await running)["native"].Verdict);
            await held.DisposeAsync();
            return;
        }

        try
        {
            await SaidAsync(said, "native of native: Lock");
            Assert.False(running.IsCompleted);
        }
        finally
        {
            await held.DisposeAsync();
        }

        Assert.Equal("passed", Verdicts(await running)["native"].Verdict);
        Assert.Contains("native of native: Ended", said.Said);
        Assert.Contains($"native: waits for what the leg builds in: '{temp.Path}' variant", $"{harness.StandardOutput}{harness.StandardError}", StringComparison.Ordinal);
        Assert.Contains(held.Entry.Holder.RunId, $"{harness.StandardOutput}{harness.StandardError}", StringComparison.Ordinal);
    }

    /// <summary>
    /// A host that runs a leg of an orchestrator run for another machine is told so, and waits for the run that holds the leg's
    /// lock there, telling that machine the wait and its end by the notes its admission is told by; told nothing, as a typed
    /// command's leg is, it refuses it.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ALegAHostRuns_WaitsForTheRunThatHoldsItThere_WhereItIsTold(bool told)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = OneLeg(harness);
        var watch = new SaidWatch();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var held = (await harness.RunLock.TryAcquireAsync(layout, BuildOf(harness, config, temp), TestContext.Current.CancellationToken)).Handle!;
        config.Hosts.Wsl["Ubuntu"] = new WslHostConfig { RepositoryPath = "/home/dev/repo" };

        var origin = CommandOrigin.Served(Dispatch.Of(new HostAgentRequest { Kind = HostAgentRequestKind.Run, Nonce = "nonce", WaitsForLocks = told }));
        var running = OutcomeAsync(
            temp,
            harness,
            config,
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true, Here: HostId.Wsl("Ubuntu")) { Workload = LegWorkload.Copy, Watch = watch },
            origin: origin);

        if (told)
        {
            await SaidAsync(watch, "native of native: Lock");
            Assert.False(running.IsCompleted);
            RunLockHandle.ReleaseTogether([held]);
        }

        Assert.Equal(told ? "passed" : "refused-locked", Verdicts(await running)["native"].Verdict);
        Assert.Equal(told, watch.Said.Contains("native of native: Ended"));
        RunLockHandle.ReleaseTogether([held]);
    }

    /// <summary>A leg sent to a host is said to wait for a lock there where its run is an orchestrator's, and never for a typed command.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AHost_IsToldItsLegWaitsForALock_ForARunAlone(bool ofARun)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var sent = new List<bool>();
        var (config, inspector) = InWsl(harness, admission: null);

        _ = await OutcomeAsync(
            temp,
            harness,
            config,
            inspector,
            new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.Copy, Watch = new SaidWatch(), WaitsForLocks = ofARun },
            hosts: Passing("remote", command =>
            {
                sent.Add(new AskingHost(command).Request.WaitsForLocks);
                return Task.CompletedTask;
            }));

        Assert.Equal([ofARun], sent);
    }

    /// <summary>
    /// A WSL leg this machine holds a slot for never waits in its distribution for a lock another run holds there: told of no
    /// wait, the distribution refuses it, and the leg gives its slot back, waits here, and is asked again - passed once that
    /// run let go, its line saying so and nothing of the refusal.
    /// </summary>
    [Fact]
    public async Task AWslLegWhoseBuildAnotherRunHoldsThere_GivesItsSlotBack_AndIsAskedAgain()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var (config, inspector) = InWsl(harness, new AdmissionSettings { HeavyLegs = 1, PollSeconds = 2 });
        var record = AdmissionRecord(temp);
        var sent = new List<bool>();
        var said = new SaidWatch();

        var running = OutcomeAsync(
            temp,
            harness,
            config,
            inspector,
            new LegRunRequest(temp.Path, null, Json: true) { Workload = Heavy, Watch = said, WaitsForLocks = true },
            hosts: new ScriptedHostCommands((_, command) =>
            {
                sent.Add(new AskingHost(command).Request.WaitsForLocks);
                ScriptedHostCommands.Answer(command, sent.Count == 1
                    ? """{"legs": [{"leg": "remote", "verdict": "refused-locked", "detail": "held there by another run", "durationSeconds": 0, "commandSeconds": 0}]}"""
                    : """{"legs": [{"leg": "remote", "verdict": "passed", "durationSeconds": 1, "commandSeconds": 1}]}""");

                return HostResults.Finished(command, 0);
            }));

        await SaidAsync(said, "remote of remote: Lock");

        Assert.Empty(AdmissionKit.ReadWhileAsked(record).Slots);
        Assert.Equal("passed", Verdicts(await running)["remote"].Verdict);
        Assert.Equal([false, false], sent);
        Assert.Contains("waits for what the leg builds in on ", $"{harness.StandardOutput}{harness.StandardError}", StringComparison.Ordinal);
        Assert.Contains("held there by another run", $"{harness.StandardOutput}{harness.StandardError}", StringComparison.Ordinal);
        Assert.Empty(AdmissionKit.Read(record));
    }

    /// <summary>What a leg takes of the memory is counted for its next run, and nothing of a leg asked for its listing.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhatALegTakes_IsCounted_WhereItsRunSaysSo(bool counts)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        bool? counted = null;

        var verdicts = Verdicts(await OutcomeAsync(
            temp,
            harness,
            Admitting(OneLeg(harness), local: new AdmissionSettings { HeavyLegs = 1 }),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = Heavy, CountsMemory = counts },
            ran: _ => counted = DssHarness.Core.Processes.ChildrenTake.Current is not null));

        Assert.Equal("passed", verdicts["native"].Verdict);
        Assert.Equal(counts, counted);
    }

    /// <summary>
    /// A tree removed while its leg, which held nothing of it, waited to be let start ends the leg inputs-moved, nothing of it
    /// run: the worktree the leg names, for the run keeps its own ledger open in the tree it was started in, which Windows
    /// removes from under no run.
    /// </summary>
    [Fact]
    public async Task ATreeRemovedWhileItsLegWaitsToBeLetStart_EndsTheLegInputsMoved()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = AdmissionRecord(temp);
        var config = new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Legs = { ["native"] = new LegConfig { Os = harness.Platform.PlatformKey, Processor = harness.Platform.Processor, Config = "debug", Worktree = "rel" } },
        };
        var tree = new HarnessLayout(temp.Path, temp.Path).WorktreePathUnder(config.Worktrees.Root, "rel");
        var ran = false;

        Directory.CreateDirectory(tree);
        AdmissionKit.Write(record, AdmissionKit.Holder(harness, "other"));

        var verdicts = Verdicts(await OutcomeAsync(
            temp,
            harness,
            Admitting(config, local: new AdmissionSettings { HeavyLegs = 1 }),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = Heavy },
            ran: _ => ran = true,
            admission: AdmissionKit.Admission(harness, record, new ScriptedGauge(10), new ManualClock(), onWait: () =>
            {
                if (Directory.Exists(tree))
                {
                    Directory.Delete(tree, recursive: true);
                    AdmissionKit.Write(record);
                }
            })));

        Assert.Equal(("inputs-moved", $"'{tree}' was removed while the leg waited to be let start: nothing of it ran"), (verdicts["native"].Verdict, verdicts["native"].Detail));
        Assert.False(ran);
    }

    /// <summary>
    /// A leg in its tree itself holds no lock while it waits for a slot: another run takes its build directory meanwhile, and
    /// the leg, let start then, gives its slot back, waits for that run and starts once it has let go. Red where the lock is kept through the wait, or the slot through the
    /// run's, and where <c>--force-lock</c>, given before that run began, takes its hold.
    /// </summary>
    [Theory]
    [InlineData(LockForce.Offered)]
    [InlineData(LockForce.Given)]
    public async Task ALegThatOnlyWaitsForItsSlot_HoldsNoLock_AndNoSlotWhileAnotherRunHasItsBuild(LockForce force)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = AdmissionRecord(temp);
        var config = Admitting(OneLeg(harness), local: new AdmissionSettings { HeavyLegs = 1 });
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var building = BuildOf(harness, config, temp);
        Task<LoneLockAttempt>? taken = null;
        var said = new SaidWatch();

        AdmissionKit.Write(record, AdmissionKit.Holder(harness, "other"));

        var running = OutcomeAsync(
            temp,
            harness,
            config,
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, LockForceKit.Now(force, harness.RunLock, layout), Json: true) { Workload = Heavy, Watch = said },
            admission: AdmissionKit.Admission(harness, record, new ScriptedGauge(10), new ManualClock(), onWait: () =>
            {
                if (taken is null)
                {
                    taken = harness.RunLock.TryAcquireAsync(layout, building, LockForce.Offered, TestContext.Current.CancellationToken);
                    AdmissionKit.Write(record);
                }
            }));

        await SaidAsync(said, "native of native: Lock");

        Assert.NotNull(taken);
        Assert.True((await taken).Taken);
        Assert.False(running.IsCompleted);
        Assert.Empty(AdmissionKit.Read(record));
        Assert.NotNull(harness.RunLock.HeldBy(layout, building));

        RunLockHandle.ReleaseTogether([(await taken).Handle!]);

        Assert.Equal("passed", Verdicts(await running)["native"].Verdict);
        Assert.Empty(AdmissionKit.Read(record));
        Assert.Null(harness.RunLock.HeldBy(layout, building));
    }

    /// <summary>The lock another run's build of the one leg of <paramref name="config"/> takes, in <paramref name="temp"/> itself.</summary>
    private static LockRequest BuildOf(HarnessFactory harness, HarnessConfig config, TempDirectory temp)
        => PlacedLeg.BuildLock(HostId.Local, temp.Path, VariantKey.For(config, config.Legs["native"], harness.Platform.PlatformKey), RunId.New(), "test");

    /// <summary>Waits until <paramref name="watch"/> was told <paramref name="word"/>.</summary>
    private static Task SaidAsync(SaidWatch watch, string word)
        => TestWaits.UntilAsync(() => watch.Said.Contains(word), TestContext.Current.CancellationToken, seen: () => $"it was told '{string.Join("', '", watch.Said)}', and never '{word}'");

    /// <summary>
    /// What a run holds of its tree - a side-task's leg tool call's hold of the main tree's write lock - is taken once its
    /// leg that works in the tree is admitted, and never while the leg waits for its slot: a fold that takes the lock while
    /// the leg waits behind a busy slot takes it at once, and one that tries while the leg works is held off until the work
    /// ends. Counted: asked once, and let go with the run.
    /// </summary>
    [Fact]
    public async Task WhatARunHoldsOfItsTree_IsTakenOnceItsLegIsAdmitted_NeverWhileItWaitsForItsSlot()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = AdmissionRecord(temp);
        var seen = new List<string>();
        var asked = 0;

        AdmissionKit.Write(record, AdmissionKit.Holder(harness, "other"));

        var outcome = await OutcomeAsync(
            temp,
            harness,
            Admitting(OneLeg(harness), local: new AdmissionSettings { HeavyLegs = 1 }),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true)
            {
                Workload = Heavy,
                TreeHold = async stop =>
                {
                    asked++;
                    return await MainTreeWriteLock.HoldAsync(temp.Path, stop);
                },
            },
            ran: _ => seen.Add(
                $"working: asked {asked}, a fold's take {FoldsTake(temp.Path)}, slots held by "
                + string.Join(", ", AdmissionKit.Read(record).Select(entry => entry.Leg))),
            admission: AdmissionKit.Admission(
                harness,
                record,
                new ScriptedGauge(10),
                new ManualClock(),
                onWait: () =>
                {
                    seen.Add($"waiting: asked {asked}, a fold's take {FoldsTake(temp.Path)}");

                    // The busy slot freed: the leg is admitted at its next look.
                    AdmissionKit.Write(record);
                }));

        Assert.True(HarnessExit.Success == outcome.ExitCode, $"the run ended {outcome.ExitCode}: {outcome.Message}");
        Assert.Equal(["waiting: asked 0, a fold's take taken"], seen.SkipLast(1).Distinct());
        Assert.Equal("working: asked 1, a fold's take held off, slots held by native", seen[^1]);
        Assert.Equal(1, asked);
        Assert.Equal("taken", FoldsTake(temp.Path));
    }

    /// <summary>
    /// What follows a run's writes of its tree - an agent's graph synced after a runner that writes the tree - runs as the
    /// last leg that worked in the tree leaves it, still inside what the run holds of it: a fold that came to wait for the
    /// main tree's write lock while the leg worked takes it only once the follow has read the tree. Counted: the hold asked
    /// once, the follow run once while the hold was still held, and the hold let go once, before the fold took the tree.
    /// </summary>
    [Fact]
    public async Task WhatFollowsARunsWritesOfItsTree_RunsInsideItsHold_BeforeAFoldWaitingForTheTreeTakesIt()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var seen = new ConcurrentQueue<string>();
        var (asked, followed, letGo) = (0, 0, 0);
        Task? fold = null;

        var outcome = await OutcomeAsync(
            temp,
            harness,
            OneLeg(harness),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true)
            {
                Workload = LegWorkload.Copy,
                TreeHold = async stop =>
                {
                    asked++;
                    return new CountedLetGo(await MainTreeWriteLock.HoldAsync(temp.Path, stop), () => letGo++);
                },
                TreeWritten = () =>
                {
                    followed++;
                    seen.Enqueue($"followed: let go {letGo}, the fold {(fold is { IsCompleted: true } ? "has the tree" : "waits")}");
                    return Task.CompletedTask;
                },
            },
            ran: _ =>
            {
                seen.Enqueue($"working: asked {asked}");

                // A fold comes to write the tree while the leg works in it: it waits for the main tree's lock.
                fold = Task.Run(
                    async () =>
                    {
                        using var taken = await MainTreeWriteLock.HoldAsync(temp.Path, token);
                        seen.Enqueue($"the fold has the tree: let go {letGo}, followed {followed}");
                    },
                    token);
            });

        await fold!;

        Assert.True(HarnessExit.Success == outcome.ExitCode, $"the run ended {outcome.ExitCode}: {outcome.Message}");
        Assert.Equal(["working: asked 1", "followed: let go 0, the fold waits", "the fold has the tree: let go 1, followed 1"], seen.ToList());
        Assert.Equal((1, 1, 1), (asked, followed, letGo));
    }

    /// <summary>
    /// A run of a runner that writes the tree hands its leg run what its caller says follows the tree's writes, run once as
    /// its leg in the tree leaves it; a run of one that writes nothing hands none, so what its caller says follows never
    /// runs, though its leg works in the tree too.
    /// </summary>
    /// <param name="runner">The runner run.</param>
    /// <param name="follows">How many times what follows the writes runs.</param>
    [Theory]
    [InlineData("writer", 1)]
    [InlineData("look", 0)]
    public async Task ARunOfARunnerThatWritesTheTree_FollowsItsWrites_OneThatWritesNothingNever(string runner, int follows)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var builds = Substitute.For<IBuildService>();
        var runners = Substitute.For<IRunnerRunService>();
        var followed = 0;
        var config = new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Projects = { new ProjectConfig { Name = "app", Type = "dotnet", Path = "." } },
            Toolchains = { ["gcc"] = new ToolchainConfig { Platforms = [harness.Platform.PlatformKey] } },
            Legs = { ["native"] = new LegConfig { Os = harness.Platform.PlatformKey, Processor = harness.Platform.Processor, Config = "debug", Project = "app", Toolchain = "gcc" } },
            PredefinedRunners =
            {
                ["look"] = new RunnerConfig { Phases = [new RunnerPhase { Name = "look", Command = ["look"] }] },
                ["writer"] = new RunnerConfig { WritesTree = true, Phases = [new RunnerPhase { Name = "write", Command = ["write"] }] },
            },
        };

        runners.RunAsync(default!, default!, TestContext.Current.CancellationToken).ReturnsForAnyArgs(new RunnerLegResult(
            ReachedVerdict.Of(LegVerdict.Passed),
            RunOutcome.Ok("ran"),
            new LegEntry { Leg = "native", Verdict = LegVerdict.Passed },
            [],
            new Dictionary<string, RunOutcome>(StringComparer.Ordinal),
            ExpectedException: null,
            Gate: null,
            PerformedActions: []));

        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.Copy },
            through: (runs, loader, run, stop) => new DssHarness.Core.Application.Legs.RunnerLegs(
                    loader,
                    harness.FileSystem,
                    harness.Platform,
                    harness.Output,
                    new ActionFileParser(harness.FileSystem, harness.Output, harness.Platform),
                    new ActionValuesReader(harness.FileSystem, harness.Output),
                    runners,
                    builds,
                    new CMakeToolchainReader(harness.FileSystem, harness.Platform),
                    runs,
                    harness.GitClient)
                .RunAsync(
                    new DssHarness.Core.Application.Legs.RunnerLegsRequest
                    {
                        Directory = temp.Path,
                        Json = true,
                        Runner = runner,
                        InPlace = true,
                        WritesTheTree = _ => null,
                        TreeWritten = () =>
                        {
                            followed++;
                            return Task.CompletedTask;
                        },
                    },
                    run,
                    stop));

        Assert.True(HarnessExit.Success == outcome.ExitCode, $"the run ended {outcome.ExitCode}: {outcome.Message}");
        Assert.Equal(follows, followed);
    }

    /// <summary>
    /// A leg that works in a copy holds nothing of its tree as it works: what its run holds of the tree is held only as the
    /// tree its copies are made of is read, before any leg waits for its slot, so a copy is made of the tree as it stood at
    /// one moment, and a fold is held off for that reading alone.
    /// </summary>
    [Fact]
    public async Task ALegInACopy_HoldsWhatItsRunHoldsOfTheTreeOnlyAsTheTreeIsRead_NeverAsItWorks()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var seen = new List<string>();
        var asked = 0;
        var config = new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Projects = { new ProjectConfig { Name = "app", Type = "dotnet", Path = "." } },
            Toolchains = { ["gcc"] = new ToolchainConfig { Platforms = [harness.Platform.PlatformKey] } },
            Legs = { ["native"] = new LegConfig { Os = harness.Platform.PlatformKey, Processor = harness.Platform.Processor, Config = "debug", Project = "app", Toolchain = "gcc", LocalCopy = true } },
            Worktrees = new WorktreeSettings { PathLimit = 1000 },
        };

        await harness.InitializeHarnessAsync(temp.Path, token, config);
        temp.WriteFile("src/a.c", "int a;\n");
        await harness.CommitAllAsync(temp.Path, "initial", token);

        var transports = LocalOnlyTransports(harness);

        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true)
            {
                Workload = LegWorkload.BuildOnly,
                TreeHold = async stop =>
                {
                    asked++;
                    return await MainTreeWriteLock.HoldAsync(temp.Path, stop);
                },
            },
            sync: ReadBy(
                SyncKit.Service(harness, loader: harness.ContextLoader, transports: transports),
                () => seen.Add($"reading: asked {asked}, a fold's take {FoldsTake(temp.Path)}")),
            transports: transports,
            loader: harness.ContextLoader,
            work: work =>
            {
                seen.Add($"working: asked {asked}, a fold's take {FoldsTake(temp.Path)}");
                return new LegEntry { Leg = work.Leg.Name, Verdict = LegVerdict.Passed };
            });

        Assert.True(HarnessExit.Success == outcome.ExitCode, $"the run ended {outcome.ExitCode}: {outcome.Message}");
        Assert.Equal(["reading: asked 1, a fold's take held off", "working: asked 1, a fold's take taken"], seen);
        Assert.Equal("taken", FoldsTake(temp.Path));
    }

    /// <summary>
    /// A build, a test run and a run of a runner each hand their leg run what their caller holds of the tree - a
    /// side-task's leg tool call the main tree's write lock - asked once their leg is admitted, its slot held; a hold that
    /// refuses ends the run as the refusal it is, nothing of the leg run, and its slot given back. A runner's check before
    /// the slot, which runs nothing, is asked before the hold, as every leg's is.
    /// </summary>
    [Theory]
    [InlineData(BuildService.CommandName)]
    [InlineData(DssHarness.Core.Testing.TestService.CommandName)]
    [InlineData(RunnerRunService.CommandName)]
    public async Task EachUseCaseThatRunsLegs_HandsItsRunWhatItsCallerHoldsOfTheTree_ARefusalOfItEndingTheRun(string command)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = AdmissionRecord(temp);
        var builds = Substitute.For<IBuildService>();
        var tests = Substitute.For<DssHarness.Core.Testing.ITestService>();
        var runners = Substitute.For<IRunnerRunService>();
        var asked = new List<string>();
        var config = new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Projects = { new ProjectConfig { Name = "app", Type = "dotnet", Path = "." } },
            Toolchains = { ["gcc"] = new ToolchainConfig { Platforms = [harness.Platform.PlatformKey] } },
            Legs = { ["native"] = new LegConfig { Os = harness.Platform.PlatformKey, Processor = harness.Platform.Processor, Config = "debug", Project = "app", Toolchain = "gcc" } },
            PredefinedRunners = { ["look"] = new RunnerConfig { Heavy = true, Phases = [new RunnerPhase { Name = "look", Command = ["look"] }] } },
            Hosts = new HostsConfig { Local = new LocalHostConfig { Admission = new AdmissionSettings { HeavyLegs = 1 } } },
        };

        Task<IDisposable?> Refused(CancellationToken _)
        {
            asked.Add(string.Join(", ", AdmissionKit.Read(record).Select(entry => entry.Leg)));
            throw new HarnessException(HarnessExit.Refused, "the tree is held off. Nothing was run.");
        }

        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.Copy },
            through: (runs, loader, run, stop) => command switch
            {
                BuildService.CommandName => new DssHarness.Core.Application.Legs.BuildLegs(builds, runs).RunAsync(
                    new DssHarness.Core.Application.Legs.BuildLegsRequest { Directory = temp.Path, Json = true, TreeHold = Refused },
                    run,
                    stop),
                DssHarness.Core.Testing.TestService.CommandName => new DssHarness.Core.Application.Legs.TestLegs(builds, tests, new CMakeToolchainReader(harness.FileSystem, harness.Platform), runs, new DssHarness.Core.Application.Legs.AffectedByLeg(loader, Substitute.For<DssHarness.Core.Testing.Affected.ICheckoutAffected>(), harness.FileSystem, harness.Platform, harness.Output)).RunAsync(
                    new DssHarness.Core.Application.Legs.TestLegsRequest { Directory = temp.Path, Json = true, TreeHold = Refused },
                    run,
                    stop),
                _ => new DssHarness.Core.Application.Legs.RunnerLegs(
                        loader,
                        harness.FileSystem,
                        harness.Platform,
                        harness.Output,
                        new ActionFileParser(harness.FileSystem, harness.Output, harness.Platform),
                        new ActionValuesReader(harness.FileSystem, harness.Output),
                        runners,
                        builds,
                        new CMakeToolchainReader(harness.FileSystem, harness.Platform),
                        runs,
                        harness.GitClient)
                    .RunAsync(
                        new DssHarness.Core.Application.Legs.RunnerLegsRequest { Directory = temp.Path, Json = true, Runner = "look", TreeHold = Refused },
                        run,
                        stop),
            });

        Assert.Equal((HarnessExit.Refused, "the tree is held off. Nothing was run."), (outcome.ExitCode, outcome.Message));
        Assert.Equal(["native"], asked);
        Assert.Empty(AdmissionKit.Read(record));
        Assert.Empty(builds.ReceivedCalls());
        Assert.Empty(tests.ReceivedCalls());
        string[] vetted = command == RunnerRunService.CommandName ? [nameof(IRunnerRunService.VetAsync)] : [];
        Assert.Equal(vetted, runners.ReceivedCalls().Select(call => call.GetMethodInfo().Name));
    }

    /// <summary>
    /// A heavy leg a host runs for the machine that dispatched it asks the host's slots under that machine's run, so the
    /// command's other legs there wait for its slot without that wait counting.
    /// </summary>
    [Fact]
    public async Task AHeavyLegRunForAnotherMachine_AsksItsSlotUnderThatMachinesRun()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = AdmissionRecord(temp);
        IReadOnlyList<SlotEntry>? during = null;

        var outcome = await OutcomeAsync(
            temp,
            harness,
            Admitting(OneLeg(harness), local: new AdmissionSettings { HeavyLegs = 2 }),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null) { Workload = Heavy },
            ran: _ => during = AdmissionKit.Read(record),
            admission: AdmissionKit.Admission(harness, record, new ScriptedGauge(12.5), new ManualClock()),
            origin: CommandOrigin.Served(Dispatch.Of(new HostAgentRequest { Kind = HostAgentRequestKind.Run, RunId = "20261008-120000-0a1b2c3d" })));

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal("20261008-120000-0a1b2c3d", Assert.Single(during!).RunId);
    }

    /// <summary>
    /// A heavy leg a host runs for the machine that dispatched it asks the host's dispatch queue at that machine's run's
    /// priority, which the request carries beside the command: the command there declares none of its own, and a run's
    /// priority reaches every unit it runs, wherever it runs.
    /// </summary>
    [Fact]
    public async Task AHeavyLegRunForAnotherMachine_AsksTheQueueAtThatMachinesRunsPriority()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = AdmissionRecord(temp);
        var gauge = new QueueNotingGauge(record);

        var outcome = await OutcomeAsync(
            temp,
            harness,
            Admitting(OneLeg(harness), local: new AdmissionSettings { HeavyLegs = 2 }),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null) { Workload = Heavy },
            admission: AdmissionKit.Admission(harness, record, gauge, new ManualClock()),
            origin: CommandOrigin.Served(Dispatch.Of(new HostAgentRequest { Kind = HostAgentRequestKind.Run, RunId = "20261008-120000-0a1b2c3d", Priority = 8 })));

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal(8, Assert.Single(gauge.Noted).Priority);
    }

    /// <summary>
    /// A leg this machine sends to an ssh host is sent with its run's priority beside its command, which the host's own
    /// process asks that host's dispatch queue at: the host admits it, and this machine asks nothing for it.
    /// </summary>
    [Fact]
    public async Task ALegSentToAnSshHost_IsSentWithItsRunsPriority()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        HostCommand? sent = null;
        var hosts = new ScriptedHostCommands((_, command) =>
        {
            sent = command;
            ScriptedHostCommands.Answer(command, """{"legs": [{"leg": "arm", "verdict": "passed", "durationSeconds": 1, "commandSeconds": 1}]}""");

            return HostResults.Finished(command, 0);
        });

        var verdicts = Verdicts(await OutcomeAsync(
            temp,
            harness,
            TwoLegs(harness),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, ["arm"], Json: true) { Workload = LegWorkload.Copy, Priority = 6 },
            sync: SyncKit.ServiceDouble(),
            hosts: hosts));

        Assert.True(verdicts["arm"].Verdict == "passed", $"{verdicts["arm"].Verdict}: {verdicts["arm"].Detail}");
        Assert.Equal(6, JsonSerializer.Deserialize<HostAgentRequest>(sent!.StandardInput.Read(), HostAgentProtocol.JsonOptions)!.Priority);
    }

    /// <summary>
    /// A heavy leg whose build's need its placement knew claims that room on this machine as it is admitted - read where its
    /// build directory is - holds it while its work runs and gives it back as the work ends, its line naming what it
    /// claimed. Counted only as a command placed its own legs, two commands each placing one leg on one host both found it
    /// room, and filled its disk between them.
    /// </summary>
    [Fact]
    public async Task AHeavyLegWhoseBuildNeedsRoom_ClaimsItAsItIsAdmitted_AndGivesItBackAsItsWorkEnds()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = AdmissionRecord(temp);
        var room = new ScriptedRoom(harness.FileSystem, 40 * AdmissionKit.Gibibyte);
        IReadOnlyList<RoomClaim>? during = null;

        var config = Admitting(
            new HarnessConfig
            {
                BuildConfigs = { ["debug"] = new BuildConfiguration() },
                Legs = { ["native"] = new LegConfig { Os = harness.Platform.PlatformKey, Processor = harness.Platform.Processor, Config = "debug", BuildSpaceGiB = 8 } },
            },
            local: new AdmissionSettings { HeavyLegs = 2 });

        var inspector = new RecordingInspector(host => new HostReport { Host = host, Os = harness.Platform.PlatformKey, Processor = harness.Platform.Processor })
        {
            BuildRooms = (_, path) => new ReportedBuildRoom(path, Exists: false, RecordedBytes: null, new RoomReading.Measured(new DiskSpace(30L << 30, 100L << 30, "/data"))),
        };

        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
            inspector,
            new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.BuildAndTest },
            ran: _ => during = AdmissionKit.ReadClaims(record),
            admission: AdmissionKit.Admission(harness, record, new ScriptedGauge(10), new ManualClock(), fileSystem: room));

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);

        var claim = Assert.Single(during!);

        Assert.Equal(("native", 8 * AdmissionKit.Gibibyte, "/data"), (claim.Holder.Leg, claim.Bytes, claim.Filesystem));
        Assert.Empty(AdmissionKit.ReadClaims(record));
        Assert.Equal(Assert.Single(inspector.RoomAsked).Room.Builds, room.Asked);

        using var document = JsonDocument.Parse(Assert.Single(outcome.Data));
        var admission = Assert.Single(document.RootElement.GetProperty("legs").EnumerateArray()).GetProperty("admission");

        Assert.Equal("its build needs ~8 GiB; 40 GiB free on '/data'", admission.GetProperty("room").GetString());
    }

    /// <summary>
    /// A leg that builds and tests nothing - a copy of the tree, as a repository guard's is - is light, and starts at
    /// once; and a machine that declares no admission takes every leg at once. Neither asks for a slot.
    /// </summary>
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task ALightLeg_OrAMachineDeclaringNoAdmission_AsksForNoSlot(bool heavy, bool declared)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = AdmissionRecord(temp);

        // Every slot the built-in count gives held, so a leg that asked would not be taken.
        AdmissionKit.Write(record, AdmissionKit.Holder(harness, "other"), AdmissionKit.Holder(harness, "another"));

        var verdicts = await RunAsync(
            temp,
            harness,
            declared ? Admitting(OneLeg(harness), defaults: new AdmissionSettings { HeavyLegs = 1, MaxWaitMinutes = 1 }) : OneLeg(harness),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = heavy ? Heavy : LegWorkload.Copy });

        Assert.Equal("passed", verdicts["native"].Verdict);
        Assert.Equal(["other", "another"], AdmissionKit.Read(record).Select(entry => entry.Leg));
    }

    /// <summary>
    /// A step heavy only where it runs - limited by runOn - makes heavy the legs of those systems alone: a leg of another
    /// system, which never runs it, asks for no slot, and one of a system it runs on waits for one as any heavy leg does.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AStepHeavyOnlyWhereItRuns_MakesHeavyTheLegsOfThoseSystemsAlone(bool runsHere)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = AdmissionRecord(temp);
        var elsewhere = harness.Platform.PlatformKey == PlatformNames.Linux ? PlatformNames.Windows : PlatformNames.Linux;
        var os = runsHere ? harness.Platform.PlatformKey : elsewhere;

        // The one slot held, so a leg that asked would not be taken.
        AdmissionKit.Write(record, AdmissionKit.Holder(harness, "other"));

        var verdicts = await RunAsync(
            temp,
            harness,
            Admitting(OneLeg(harness), defaults: new AdmissionSettings { HeavyLegs = 1, MaxWaitMinutes = 1 }),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true)
            {
                Workload = LegWorkload.Copy with { HeavyOnlyOn = [os] },
            });

        Assert.Equal(runsHere ? "not-admitted" : "passed", verdicts["native"].Verdict);
    }

    /// <summary>
    /// A step naming what the build makes, limited by runOn, builds - and so makes heavy - the legs of those systems
    /// alone: a leg of this machine's system waits for the slot held here, and one of another's starts at once.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AStepBuildingOnlyWhereItRuns_MakesHeavyTheLegsOfThoseSystemsAlone(bool runsHere)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = AdmissionRecord(temp);
        var elsewhere = harness.Platform.PlatformKey == PlatformNames.Linux ? PlatformNames.Windows : PlatformNames.Linux;
        var step = new ActionStep { Name = "deps", WorkingDirectory = "{buildDir}", RunOn = [runsHere ? harness.Platform.PlatformKey : elsewhere] };

        // The one slot held, so a leg that asked would not be taken.
        AdmissionKit.Write(record, AdmissionKit.Holder(harness, "other"));

        var verdicts = await RunAsync(
            temp,
            harness,
            Admitting(OneLeg(harness), defaults: new AdmissionSettings { HeavyLegs = 1, MaxWaitMinutes = 1 }),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true)
            {
                Workload = LegWorkload.Copy with { BuiltBy = [BuildCause.Of(step)] },
            });

        Assert.Equal(runsHere ? "not-admitted" : "passed", verdicts["native"].Verdict);
    }

    /// <summary>
    /// A WSL distribution runs on this machine, so this machine takes its heavy legs - by hosts.local's rule, against its
    /// own slots - before dispatching them; an ssh host is a machine of its own, and takes its legs itself, whose line
    /// comes back naming how. Measured: four worktrees' builds on one Windows machine and its distribution drove its commit
    /// to 81 of 113.7 GiB.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AWslLegIsTakenByThisMachine_AndAnSshLegByItsHost(bool wsl)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = AdmissionRecord(temp);
        var asked = false;

        AdmissionKit.Write(record, AdmissionKit.Holder(harness, "other"));

        var config = new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            // Declared for every machine as well, so a leg this machine took that it should not have is refused here.
            Defaults = new HarnessDefaults { Admission = new AdmissionSettings { HeavyLegs = 1, MaxWaitMinutes = 1 } },
            Hosts = new HostsConfig
            {
                Local = new LocalHostConfig { Admission = new AdmissionSettings { HeavyLegs = 1, MaxWaitMinutes = 1 } },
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

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            asked = true;
            ScriptedHostCommands.Answer(
                command,
                """{"legs": [{"leg": "remote", "verdict": "passed", "durationSeconds": 1, "commandSeconds": 1, "admission": {"admitted": true, "waitedSeconds": 42, "memoryPercent": 50.5, "memory": "50.5% in use (on the host)"}}]}""");

            return HostResults.Finished(command, 0);
        });

        var inspector = new RecordingInspector(host => new HostReport
        {
            Host = host,
            Os = host.Kind == HostKind.Local ? harness.Platform.PlatformKey : "linux",
            Processor = host.Kind == HostKind.Ssh ? "arm64" : "x86_64",
            Session = host.Kind == HostKind.Local ? null : Session(host),
        });

        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
            inspector,
            new LegRunRequest(temp.Path, null, Json: true) { Workload = Heavy },
            hosts: hosts);

        using var document = JsonDocument.Parse(Assert.Single(outcome.Data));
        var leg = Assert.Single(document.RootElement.GetProperty("legs").EnumerateArray());

        if (wsl)
        {
            Assert.Equal("not-admitted", leg.GetProperty("verdict").GetString());
            Assert.False(asked);
        }
        else
        {
            Assert.Equal("passed", leg.GetProperty("verdict").GetString());
            Assert.Equal(42, leg.GetProperty("admission").GetProperty("waitedSeconds").GetDouble());
            Assert.True(asked);
        }

        Assert.Equal(["other"], AdmissionKit.Read(record).Select(entry => entry.Leg));
    }

    /// <summary>
    /// Each shard of a leg's tests takes a process slot of this machine, named for its leg and its shard, while its leg
    /// keeps the one heavy slot it was admitted with; what a shard says as it waits names the shard, and its slot is free
    /// for the next as it is given back.
    /// </summary>
    [Fact]
    public async Task ALegsShards_TakeProcessSlots_WhileItHoldsItsOneHeavySlot()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = AdmissionRecord(temp);
        var processes = MachineDispatchQueue.ProcessPathFor(record);
        var held = new List<(string Heavy, string Processes)>();
        var waits = 0;
        Admission? second = null;

        void Keep() => held.Add((Legs(record), Legs(processes)));

        var outcome = await OutcomeAsync(
            temp,
            harness,
            Admitting(OneLeg(harness), local: new AdmissionSettings { HeavyLegs = 1, Processes = 2 }),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: false) { Workload = Heavy, Split = new ShardSplit(3) },
            admission: AdmissionKit.Admission(harness, record, new ScriptedGauge(10), new ManualClock(), onWait: () =>
            {
                // The third shard waits once: the second then gives its slot back.
                waits++;
                second?.Dispose();
            }),
            workAsync: async (work, token) =>
            {
                Keep();
                using var first = await work.AdmitUnit(new UnitAdmission("s1of3") { Class = DispatchClassName.Process }, token);
                second = await work.AdmitUnit(new UnitAdmission("s2of3") { Class = DispatchClassName.Process }, token);
                Keep();
                using var third = await work.AdmitUnit(new UnitAdmission("s3of3") { Class = DispatchClassName.Process }, token);
                Keep();

                return new LegEntry { Leg = work.Leg.Name, Verdict = LegVerdict.Passed };
            });

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal([("native", ""), ("native", "native/s1of3,native/s2of3"), ("native", "native/s1of3,native/s3of3")], held);
        Assert.Equal(1, waits);
        Assert.Contains("test: native: s3of3: waits for one of this machine's 2 process slot(s) as tenant ", harness.StandardOutput.ToString(), StringComparison.Ordinal);
        Assert.Equal(("", ""), (Legs(record), Legs(processes)));

        static string Legs(string path) => string.Join(',', AdmissionKit.Read(path).Select(entry => entry.Leg));
    }

    /// <summary>
    /// Where the machine declares no admission, its heavy legs ask it for nothing and its memory holds no shard back, and
    /// each shard takes a process slot of it all the same, of as many as it has logical processors. Where it does, its
    /// memory holds back the shards of a leg whose tests are split.
    /// </summary>
    [Fact]
    public async Task WhereNoAdmissionIsDeclared_ALegsShardsTakeProcessSlotsAllTheSame()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = AdmissionRecord(temp);
        var processes = MachineDispatchQueue.ProcessPathFor(record);
        var held = new List<(string Processes, int Slots, int Heavy, bool ByMemory)>();

        async Task RunAsync(AdmissionSettings? declared, ShardSplit? split) => await OutcomeAsync(
            temp,
            harness,
            Admitting(OneLeg(harness), local: declared),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = Heavy, Split = split },
            workAsync: async (work, token) =>
            {
                using var shard = await work.AdmitUnit(new UnitAdmission("s1of2") { Class = DispatchClassName.Process }, token);
                var entry = AdmissionKit.Read(processes).Single();

                held.Add((entry.Leg, entry.Slots, AdmissionKit.Read(record).Count, work.Memory is not null));
                return new LegEntry { Leg = work.Leg.Name, Verdict = LegVerdict.Passed };
            });

        await RunAsync(declared: null, new ShardSplit(2));
        await RunAsync(new AdmissionSettings { HeavyLegs = 1, Processes = 3 }, new ShardSplit(2));
        await RunAsync(new AdmissionSettings { HeavyLegs = 1, Processes = 3 }, split: null);

        Assert.Equal(
            [
                ("native/s1of2", Environment.ProcessorCount, 0, false),
                ("native/s1of2", 3, 1, true),
                ("native/s1of2", 3, 1, false),
            ],
            held);
        Assert.Empty(AdmissionKit.Read(processes));
    }

    /// <summary>
    /// The shards of a leg in a WSL distribution run under process slots this machine holds from when the distribution asks
    /// for them, which it is told to do before it starts any: one this machine waits for and then each other that is free,
    /// up to as many as it asks for and the most the run lets one leg take. None is held before that, as it builds. It is
    /// answered with how many are held, once they are, and every one is given back. They are of as many as the machine has
    /// logical processors, where nothing is declared.
    /// </summary>
    [Theory]
    [InlineData(4, null, 8, 0, 4)]
    [InlineData(4, null, 8, 6, 2)]
    [InlineData(4, null, 1, 0, 1)]
    [InlineData(1, null, 8, 0, 1)]
    [InlineData(4, 3, 8, 0, 3)]
    [InlineData(4, 3, 8, 6, 2)]
    [InlineData(4, 3, null, 0, 3)]
    [InlineData(4, null, null, 0, 4)]
    public async Task AWslLegsShards_RunUnderTheProcessSlotsHeldHere_OnceItAsks(int asks, int? atOnce, int? capacity, int others, int most)
    {
        var holds = capacity is null ? Math.Min(most, Environment.ProcessorCount) : most;
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var processes = MachineDispatchQueue.ProcessPathFor(AdmissionRecord(temp));
        IReadOnlyList<string>? before = null;
        IReadOnlyList<string>? during = null;
        HostAgentRequest? sent = null;
        ShardsLet? let = null;
        var other = Enumerable.Range(1, others).Select(at => AdmissionKit.Holder(harness, $"other/s{at}of{others}", slots: 8)).ToArray();

        AdmissionKit.Write(processes, other);

        IReadOnlyList<string> Held() => [.. AdmissionKit.Read(processes).Skip(others).Select(entry => entry.Leg)];

        var (config, inspector) = InWsl(harness, capacity is { } allowed ? new AdmissionSettings { HeavyLegs = 1, Processes = allowed } : null);

        // A slot it waited for would be one nothing here ever gives back, so a wait for it fails here rather than hang the suite.
        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
            inspector,
            new LegRunRequest(temp.Path, null, Json: true) { Workload = Heavy, Split = new ShardSplit(4), ShardsAtOnce = atOnce },
            hosts: Passing("remote", async command =>
            {
                var host = new AskingHost(command);

                (sent, before) = (host.Request, Held());
                let = await host.AskAsync(asks, token);
                during = Held();
                host.Ended();
            })).WaitAsync(TestBound.Hang, token);

        Assert.Equal((HarnessExit.Success, true, atOnce), (outcome.ExitCode, sent!.AsksForShards, sent.ShardsAtOnce));
        Assert.Empty(before!);
        Assert.Equal(new ShardsLet(holds), let);
        Assert.Equal(Enumerable.Range(1, holds).Select(at => $"remote/shards.{at}"), during!);
        Assert.Equal(other.Select(entry => entry.Leg), AdmissionKit.Read(processes).Select(entry => entry.Leg));
    }

    /// <summary>A leg whose tests are not split is told to ask for nothing, in a distribution as on an ssh host, and is given no count.</summary>
    [Fact]
    public async Task ALegWhoseTestsAreNotSplit_AsksForNoShards()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        HostAgentRequest? sent = null;
        var (config, inspector) = InWsl(harness, new AdmissionSettings { HeavyLegs = 1, Processes = 8 });

        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
            inspector,
            new LegRunRequest(temp.Path, null, Json: true) { Workload = Heavy, ShardsAtOnce = 3 },
            hosts: Passing("remote", command =>
            {
                sent = new AskingHost(command).Request;
                return Task.CompletedTask;
            }));

        Assert.Equal((HarnessExit.Success, false, null), (outcome.ExitCode, sent!.AsksForShards, sent.ShardsAtOnce));
    }

    /// <summary>
    /// A WSL leg's slots and turns are given back as soon as it says that none of its shards runs any more, while its
    /// command goes on: what it does after its tests holds none of either.
    /// </summary>
    [Fact]
    public async Task OnceAWslLegsShardsHaveEnded_ItsSlotsAndTurnsAreGivenBack_WhileItsCommandGoesOn()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var processes = MachineDispatchQueue.ProcessPathFor(AdmissionRecord(temp));
        var let = new TaskCompletionSource<ShardsLet>(TaskCreationOptions.RunContinuationsAsynchronously);
        var taken = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        IReadOnlyList<string>? after = null;
        var (config, inspector) = InWsl(harness, new AdmissionSettings { HeavyLegs = 2, Processes = 8 }, alsoHere: true);

        // What either leg waits for is the other's, so a test that failed to bring it about ends here rather than hang.
        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
            inspector,
            new LegRunRequest(temp.Path, null, Json: true) { Workload = Heavy, Split = new ShardSplit(4), ShardsAtOnce = 2 },
            hosts: Passing("remote", async command =>
            {
                var host = new AskingHost(command);

                let.SetResult(await host.AskAsync(4, token));
                host.Ended();

                // The leg here has every turn, so the one held for this leg was given back, after its slots.
                await taken.Task.WaitAsync(token);
                after = [.. AdmissionKit.Read(processes).Select(entry => entry.Leg)];
            }),
            workAsync: async (work, stopped) =>
            {
                await let.Task.WaitAsync(stopped);

                using var first = await work.Turns!.TakeAsync(1, waits: null, stopped);
                using var second = await work.Turns.TakeAsync(1, waits: null, stopped);

                taken.SetResult(first.Count + second.Count);
                return new LegEntry { Leg = work.Leg.Name, Verdict = LegVerdict.Passed };
            }).WaitAsync(TestBound.Hang, token);

        Assert.Equal((HarnessExit.Success, new ShardsLet(1), 2), (outcome.ExitCode, await let.Task, await taken.Task));
        Assert.Empty(after!);
    }

    /// <summary>
    /// Where nobody hears that a WSL leg's shards have ended - its connection is lost - their slots are held until what
    /// served the leg there is known to have ended, which the distribution is asked.
    /// </summary>
    [Fact]
    public async Task AWslLegWhoseConnectionIsLost_HoldsItsSlots_UntilWhatServedItThereHasEnded()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var processes = MachineDispatchQueue.ProcessPathFor(AdmissionRecord(temp));
        var held = new List<(string Program, int Slots)>();
        var (config, inspector) = InWsl(harness, new AdmissionSettings { HeavyLegs = 1, Processes = 8 });
        var hosts = new ScriptedHostCommands((_, command) =>
        {
            held.Add((command.Program, AdmissionKit.Read(processes).Count));

            return command.Program == "sh"
                ? HostResults.Ok("0f3c5a1e-7d2b-4c6f-9a8e-1b2d3c4e5f60\ngone\n")
                : HostResults.Failed(1, "the connection was lost");
        })
        {
            RunningWslDistributions = () => HostResults.Failed(1, "none could be listed"),
            AtWork = async command =>
            {
                if (command.Program != "sh")
                {
                    await new AskingHost(command).AskAsync(3, token);
                }
            },
        };

        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
            inspector,
            new LegRunRequest(temp.Path, null) { Workload = Heavy, Split = new ShardSplit(4) },
            hosts: hosts).WaitAsync(TestBound.Hang, token);

        Assert.NotEqual(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal([(".dotnet/tools/dssharness", 3), ("sh", 3)], held);
        Assert.Contains($"/proc/{AskingHost.Agent.Id}/stat", hosts.Calls[^1].Command.Arguments[^1], StringComparison.Ordinal);
        Assert.Empty(AdmissionKit.Read(processes));
    }

    /// <summary>
    /// A line of the wait for what served a WSL leg there that cannot be told ends neither the wait nor the hold: the leg's
    /// slots are held until that process is known to have ended, looked at after the line as before it, then given back, and
    /// what was met is said beside the connection lost that ended the leg (DispatchedShards.EndedAsync, its keeper given to
    /// RemoteLegRunner.UntilAgentEndsAsync's lines in LegRunService). Red where the line's failure ends the wait, its slots
    /// given back while the process still runs, or is said nowhere.
    /// </summary>
    [Fact]
    public async Task AWslLegsWaitWhoseLineCannotBeTold_HoldsItsSlotsAllTheSame_UntilWhatServedItHasEnded()
    {
        const string Boot = "0f3c5a1e-7d2b-4c6f-9a8e-1b2d3c4e5f60";
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var processes = MachineDispatchQueue.ProcessPathFor(AdmissionRecord(temp));
        var held = new List<(string Program, int Slots)>();
        var unwritable = new IOException("There is not enough space on the disk.");
        var output = new UntellableOutput(harness.Output, line => line.Contains("to end, since nothing said that it has", StringComparison.Ordinal), unwritable);
        var (config, inspector) = InWsl(harness, new AdmissionSettings { HeavyLegs = 1, Processes = 8 });
        var looks = new Queue<ProcessResult>([HostResults.Failed(1, "it is busy"), HostResults.Ok($"{Boot}\ngone\n")]);
        var hosts = new ScriptedHostCommands((_, command) =>
        {
            held.Add((command.Program, AdmissionKit.Read(processes).Count));

            return command.Program == "sh" ? looks.Dequeue() : HostResults.Failed(1, "the connection was lost");
        })
        {
            RunningWslDistributions = () => HostResults.Failed(1, "none could be listed"),
            AtWork = async command =>
            {
                if (command.Program != "sh")
                {
                    await new AskingHost(command).AskAsync(3, token);
                }
            },
        };

        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
            inspector,
            new LegRunRequest(temp.Path, null, Json: true) { Workload = Heavy, Split = new ShardSplit(4) },
            hosts: hosts,
            output: output).WaitAsync(TestBound.Hang, token);

        using var document = JsonDocument.Parse(Assert.Single(outcome.Data));
        var leg = Assert.Single(document.RootElement.GetProperty("legs").EnumerateArray());

        Assert.Equal([(".dotnet/tools/dssharness", 3), ("sh", 3), ("sh", 3)], held);
        Assert.Single(output.Untold);
        Assert.Contains(KnownCauses.ThenMet(KnownCauses.Meaning(unwritable).Message), leg.GetProperty("detail").GetString(), StringComparison.Ordinal);
        Assert.Empty(AdmissionKit.Read(processes));
    }

    /// <summary>
    /// What fails here as a dispatched leg's shards are to be let run lets none run, which its host is told, and is what the
    /// leg ends with, whatever its host made of it: nothing is held for it any more.
    /// </summary>
    [Fact]
    public async Task WhatFailsAsADispatchedLegsShardsAreLetRun_IsWhatTheLegEndsWith()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var asked = false;
        ShardsLet? let = null;
        var (config, inspector) = InWsl(harness, new AdmissionSettings { HeavyLegs = 1, Processes = 8, MaxMemoryPercent = 76 });

        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
            inspector,
            new LegRunRequest(temp.Path, null, Json: true) { Workload = Heavy, Split = new ShardSplit(4) },
            hosts: Passing("remote", async command =>
            {
                asked = true;
                let = await new AskingHost(command).AskAsync(4, token);
            }),
            admission: AdmissionKit.Admission(harness, AdmissionRecord(temp), new FailingGauge(() => asked), new ManualClock()))
            .WaitAsync(TestBound.Hang, token);

        using var document = JsonDocument.Parse(Assert.Single(outcome.Data));
        var leg = Assert.Single(document.RootElement.GetProperty("legs").EnumerateArray());

        Assert.Equal("poisoned", leg.GetProperty("verdict").GetString());
        Assert.StartsWith("InvalidOperationException: the gauge failed", leg.GetProperty("detail").GetString(), StringComparison.Ordinal);
        Assert.Equal(new ShardsLet(Refused: "the gauge failed"), let);
        Assert.Empty(AdmissionKit.Read(MachineDispatchQueue.ProcessPathFor(AdmissionRecord(temp))));
    }

    /// <summary>
    /// What ends the taking of a WSL leg's slots is what its process is told, and what the leg ends with, with what giving back
    /// the slots taken by then met said after it: the memory's count failed before the second was asked, and the first could not
    /// be given back - its record's disk full - nor its line saying so told (HoldForShardsAsync in LegRunService, EachPart.Met).
    /// Red where only what the giving back met is said, what ended the taking lost.
    /// </summary>
    [Fact]
    public async Task WhatEndsTheTakingOfADispatchedLegsSlots_IsSaid_WithWhatGivingThemBackMetAfterIt()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var record = AdmissionRecord(temp);
        var processes = MachineDispatchQueue.ProcessPathFor(record);
        var disk = new FullDiskFileSystem(harness.FileSystem) { Only = processes };
        var unwritable = new IOException(FullDiskFileSystem.Why);
        var output = new UntellableOutput(harness.Output, line => line.Contains("could not give its process slot back", StringComparison.Ordinal), unwritable);
        var asked = false;
        ShardsLet? let = null;
        var (config, inspector) = InWsl(harness, new AdmissionSettings { HeavyLegs = 1, Processes = 8, MaxMemoryPercent = 76 });

        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
            inspector,
            new LegRunRequest(temp.Path, null, Json: true) { Workload = Heavy, Split = new ShardSplit(4) },
            hosts: Passing("remote", async command =>
            {
                asked = true;
                let = await new AskingHost(command).AskAsync(4, token);
            }),
            admission: AdmissionKit.Admission(
                new MachineDispatchQueue(disk, output, harness.Identity, record),
                new FailingGauge(() => asked && (disk.Full = true)),
                new ManualClock()))
            .WaitAsync(TestBound.Hang, token);

        using var document = JsonDocument.Parse(Assert.Single(outcome.Data));
        var leg = Assert.Single(document.RootElement.GetProperty("legs").EnumerateArray());

        Assert.Single(output.Untold);
        Assert.Equal(new ShardsLet(Refused: "the gauge failed"), let);
        Assert.Equal("poisoned", leg.GetProperty("verdict").GetString());
        Assert.StartsWith(
            KnownCauses.Then("InvalidOperationException: the gauge failed", KnownCauses.Meaning(unwritable).Message),
            leg.GetProperty("detail").GetString(),
            StringComparison.Ordinal);
    }

    /// <summary>Reads that little of the memory is in use, until <paramref name="fails"/> says that it fails.</summary>
    private sealed class FailingGauge(Func<bool> fails) : IMemoryGauge
    {
        public (MemoryReading? Reading, string? Unmeasured) Read()
            => fails() ? throw new InvalidOperationException("the gauge failed") : (new MemoryReading(10, "by the test"), null);
    }

    /// <summary>
    /// A WSL leg's first process slot is taken whatever the memory, and no other while the memory is at the machine's limit
    /// or above it: its shards run one at a time, and its line says why.
    /// </summary>
    [Fact]
    public async Task WhileTheMemoryIsHigh_AWslLegHoldsOneProcessSlot()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var record = AdmissionRecord(temp);
        var processes = MachineDispatchQueue.ProcessPathFor(record);
        IReadOnlyList<string>? during = null;
        ShardsLet? let = null;
        var (config, inspector) = InWsl(harness, new AdmissionSettings { HeavyLegs = 1, Processes = 8, MaxMemoryPercent = 76 });

        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
            inspector,
            new LegRunRequest(temp.Path, null) { Workload = Heavy, Split = new ShardSplit(4) },
            hosts: Passing("remote", async command =>
            {
                let = await new AskingHost(command).AskAsync(4, token);
                during = [.. AdmissionKit.Read(processes).Select(entry => entry.Leg)];
            }),

            // Below the limit as the leg was admitted, and above it since.
            admission: AdmissionKit.Admission(harness, record, new ScriptedGauge(10, 76), new ManualClock()));

        Assert.Equal((HarnessExit.Success, new ShardsLet(1)), (outcome.ExitCode, let));
        Assert.Equal(["remote/shards.1"], during!);
        Assert.Contains(
            "test: remote: runs at most 1 of its shards at once: the memory 76.0% in use (76 of 100 by the test) is not below 76%",
            harness.StandardOutput.ToString(),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The turns a WSL leg took and has no process slot for are given back before it is answered, so the run's other legs
    /// have them while its shards run.
    /// </summary>
    [Fact]
    public async Task TheTurnsAWslLegHasNoSlotFor_AreTheRunsOtherLegsAtOnce()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var let = new TaskCompletionSource<ShardsLet>(TaskCreationOptions.RunContinuationsAsynchronously);
        var counted = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var (config, inspector) = InWsl(harness, new AdmissionSettings { HeavyLegs = 2, Processes = 2 }, alsoHere: true);

        // One of the two process slots is another command's.
        AdmissionKit.Write(MachineDispatchQueue.ProcessPathFor(AdmissionRecord(temp)), AdmissionKit.Holder(harness, "other/s1of1", slots: 2));

        // What either leg waits for is the other's, so a test that failed to bring it about ends here rather than hang.
        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
            inspector,
            new LegRunRequest(temp.Path, null, Json: true) { Workload = Heavy, Split = new ShardSplit(4), ShardsAtOnce = 4 },
            hosts: Passing("remote", async command =>
            {
                let.SetResult(await new AskingHost(command).AskAsync(4, token));
                await counted.Task.WaitAsync(token);
            }),
            workAsync: async (work, stopped) =>
            {
                await let.Task.WaitAsync(stopped);
                using var turns = await work.Turns!.TakeAsync(work.Turns.Most, waits: null, stopped);

                counted.SetResult(turns.Count);
                return new LegEntry { Leg = work.Leg.Name, Verdict = LegVerdict.Passed };
            }).WaitAsync(TestBound.Hang, token);

        Assert.Equal((HarnessExit.Success, new ShardsLet(1), 3), (outcome.ExitCode, await let.Task, await counted.Task));
    }

    /// <summary>
    /// A WSL leg whose shards get no process slot of this machine is told so, naming what held them all, and says it on its
    /// line: nothing is held for it, and its heavy slot is given back.
    /// </summary>
    [Fact]
    public async Task AWslLegWhoseShardsGetNoProcessSlot_IsToldWhatHeldThem_AndHoldsNone()
    {
        var token = TestContext.Current.CancellationToken;
        ShardsLet? let = null;
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = AdmissionRecord(temp);
        var processes = MachineDispatchQueue.ProcessPathFor(record);

        AdmissionKit.Write(processes, AdmissionKit.Holder(harness, "other/s1of2", slots: 1));

        var (config, inspector) = InWsl(harness, new AdmissionSettings { HeavyLegs = 1, Processes = 1, MaxWaitMinutes = 1 });
        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
            inspector,
            new LegRunRequest(temp.Path, null, Json: true) { Workload = Heavy, Split = new ShardSplit(4), ShardsAtOnce = 2 },
            hosts: new ScriptedHostCommands((_, command) =>
            {
                ScriptedHostCommands.Answer(command, """{"legs": [{"leg": "remote", "verdict": "not-admitted", "detail": "s1of4: none is free", "durationSeconds": 1, "commandSeconds": 1}]}""");

                return HostResults.Finished(command, LegExit.NotAdmitted);
            })
            {
                AtWork = async command => let = await new AskingHost(command).AskAsync(4, token),
            });

        using var document = JsonDocument.Parse(Assert.Single(outcome.Data));
        var leg = Assert.Single(document.RootElement.GetProperty("legs").EnumerateArray());

        Assert.Equal(("not-admitted", "wsl Ubuntu: s1of4: none is free"), (leg.GetProperty("verdict").GetString(), leg.GetProperty("detail").GetString()));
        Assert.Null(let!.Shards);
        Assert.Contains("process slot", let.Refused, StringComparison.Ordinal);
        Assert.Contains("other/s1of2", let.Refused, StringComparison.Ordinal);
        Assert.Equal(["other/s1of2"], AdmissionKit.Read(processes).Select(entry => entry.Leg));
        Assert.Empty(AdmissionKit.Read(record));
    }

    /// <summary>
    /// A run's legs take turns of all it lets run at once. A leg on an ssh host is sent the most it may take of them, an
    /// equal share, and told to ask for them; where the run says no count, it is sent none and asks for nothing. Its input
    /// is held either way, for its run held there is stopped and acknowledged on it. A host runs no more than it was sent,
    /// and a leg whose tests are not split neither takes a turn nor asks for one.
    /// </summary>
    [Theory]
    [InlineData(5, 2)]
    [InlineData(1, 1)]
    [InlineData(null, null)]
    public async Task ARunsLegsTakeTurnsOfAllItLetsRunAtOnce_WhereverTheyRun(int? atOnce, int? sentThere)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        HostAgentRequest? sent = null;
        bool? answered = null;
        var turns = new List<int?>();

        async Task RunAsync(LegRunRequest request, CommandOrigin? origin = null, HarnessConfig? config = null)
            => await OutcomeAsync(
                temp,
                harness,
                config ?? TwoLegs(harness),
                SshAndLocal(harness),
                request,
                hosts: new ScriptedHostCommands((_, command) =>
                {
                    sent = JsonSerializer.Deserialize<HostAgentRequest>(command.StandardInput.Read(), HostAgentProtocol.JsonOptions)!;
                    answered = command.StandardInputLines is not null;
                    ScriptedHostCommands.Answer(command, """{"legs": [{"leg": "arm", "verdict": "passed", "durationSeconds": 1, "commandSeconds": 1}]}""");

                    return HostResults.Finished(command, 0);
                }),
                origin: origin,
                work: work =>
                {
                    turns.Add(work.Turns?.Most);
                    return new LegEntry { Leg = work.Leg.Name, Verdict = LegVerdict.Passed };
                });

        var request = new LegRunRequest(temp.Path, null) { Workload = LegWorkload.Copy, ShardsAtOnce = atOnce };

        await RunAsync(request with { Split = new ShardSplit(4) });
        Assert.Equal((sentThere, atOnce is not null, (bool?)true, atOnce), (sent!.ShardsAtOnce, sent.AsksForShards, answered, Assert.Single(turns)));

        await RunAsync(request);
        Assert.Equal((null, false, (bool?)true, null), (sent!.ShardsAtOnce, sent.AsksForShards, answered, turns[^1]));

        var served = CommandOrigin.Served(Dispatch.Of(new HostAgentRequest { Kind = HostAgentRequestKind.Run, ShardsAtOnce = sentThere }));

        await RunAsync(new LegRunRequest(temp.Path, null, Here: HostId.Ssh(HostName)) { Workload = LegWorkload.Copy, Split = new ShardSplit(4) }, served, OneLeg(harness));
        Assert.Equal(sentThere, turns[^1]);
        Assert.Equal(3, turns.Count);
    }

    /// <summary>
    /// A leg on an ssh host runs its shards by the run's own turns, which this process holds for it while they run, so no
    /// more of the run's shards run at once than it lets, wherever they do. Its process slots are its host's own, and none
    /// here is held for it.
    /// </summary>
    [Fact]
    public async Task AnSshLegsShards_TakeTheRunsTurnsWhileTheyRun_AndNoSlotHere()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var processes = MachineDispatchQueue.ProcessPathFor(AdmissionRecord(temp));

        var (outcome, let, waited) = await OneTurnAsync(
            temp,
            harness,
            Admitting(TwoLegs(harness), local: new AdmissionSettings { HeavyLegs = 2, Processes = 8 }),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.Copy, Split = new ShardSplit(4), ShardsAtOnce = 1 },
            "arm",
            () => Assert.Empty(AdmissionKit.Read(processes)));

        Assert.Equal((HarnessExit.Success, new ShardsLet(1), (bool?)true), (outcome.ExitCode, let, waited));
    }

    /// <summary>
    /// Runs a leg here and one on a host, <paramref name="there"/>, which are to share one turn: the one there asks for
    /// its shards and is let run them, and the one here then asks for the turn - what that leg was answered, and whether
    /// this one waited for it until that one's shards had ended. <paramref name="meanwhile"/> is done as they run.
    /// </summary>
    private static async Task<(CommandOutcome Outcome, ShardsLet? Let, bool? Waited)> OneTurnAsync(
        TempDirectory temp,
        HarnessFactory harness,
        HarnessConfig config,
        RecordingInspector inspector,
        LegRunRequest request,
        string there,
        Action meanwhile,
        LegAdmission? admission = null)
    {
        var token = TestContext.Current.CancellationToken;
        var run = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var taken = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ShardsLet? let = null;
        bool? waited = null;

        // What either leg waits for is the other's, so a test that failed to bring it about ends here rather than hang.
        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
            inspector,
            request,
            hosts: Passing(there, async command =>
            {
                var host = new AskingHost(command);

                let = await host.AskAsync(4, token);
                run.SetResult();
                await asked.Task.WaitAsync(token);
                meanwhile();
                host.Ended();

                // Before its command ends: what its shards ran by is given back as they have ended.
                await taken.Task.WaitAsync(token);
            }),
            admission: admission,
            workAsync: async (work, stopped) =>
            {
                await run.Task.WaitAsync(stopped);

                var turn = work.Turns!.TakeAsync(1, waits: null, stopped);

                waited = !turn.IsCompleted;
                asked.SetResult();

                using var held = await turn;

                taken.SetResult();
                return new LegEntry { Leg = work.Leg.Name, Verdict = LegVerdict.Passed };
            }).WaitAsync(TestBound.Hang, token);

        return (outcome, let, waited);
    }

    /// <summary>
    /// A leg another machine dispatched here asks that machine how many of its shards may run before any starts, and says
    /// that none runs any more once what it was answered is disposed. It asks nothing where that machine said it need not,
    /// and where its tests are not split.
    /// </summary>
    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    public async Task ALegDispatchedHere_AsksWhoDispatchedItForItsShards_WhereItSaysTo(bool told, bool split, bool asks)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var notes = new StringWriter();
        var origin = CommandOrigin.Served(Dispatch.Of(new HostAgentRequest { Kind = HostAgentRequestKind.Run, Nonce = "nonce", ShardsAtOnce = 3, AsksForShards = told }));
        var asking = new HostAsks(origin, new HostNotes(origin, new ConsoleHarnessOutput(new StringWriter(), notes, verbose: false)), harness.Identity, TimeProvider.System);

        ShardsNote[] Noted()
        {
            var read = new List<ShardsNote>();
            var lines = new HostAgentLines("nonce", (kind, text) => read.Add(kind == ShardsNote.Kind ? ShardsNote.Read(text)! : throw new InvalidOperationException(kind)));

            Assert.All(notes.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries), line => Assert.False(lines.Error(line.TrimEnd('\r'))));
            return [.. read];
        }

        var outcome = await OutcomeAsync(
            temp,
            harness,
            OneLeg(harness),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Here: HostId.Ssh(HostName)) { Workload = LegWorkload.Copy, Split = split ? new ShardSplit(4) : null },
            origin: origin,
            asks: asking,
            workAsync: async (work, stopped) =>
            {
                Assert.Equal(asks, work.GrantShards is not null);

                if (work.GrantShards is { } grant)
                {
                    var granting = grant(3, stopped);
                    var ask = Assert.Single(Noted());

                    Assert.Equal(((int?)3, new HostProcess(harness.Identity.CurrentId, harness.Identity.Current)), (ask.Shards, ask.Agent));
                    Assert.False(granting.IsCompleted);

                    origin.Dispatched!.Answers.Take(ask.Ask, new ShardsLet(2).Write());

                    using (var granted = await granting)
                    {
                        Assert.Equal((2, null), (granted.Count, granted.Refusal));
                        Assert.Single(Noted());
                    }

                    Assert.Equal([ask, new ShardsNote(ask.Ask)], Noted());
                }

                return new LegEntry { Leg = work.Leg.Name, Verdict = LegVerdict.Passed };
            });

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal(asks ? 2 : 0, Noted().Length);
    }

    /// <summary>
    /// A command a test of a shard started runs its own shards one at a time under that shard's process slot, whatever leg
    /// each is of, and asks for none of its own, which that shard could be holding: whatever the run lets run at once, and
    /// whoever holds the slots.
    /// </summary>
    [Fact]
    public async Task UnderAProcessSlot_ALegsShardsRunOneAtATime_AndAskForNone()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = AdmissionRecord(temp);
        var processes = MachineDispatchQueue.ProcessPathFor(record);
        var asked = new List<Admission?>();
        var turns = new HashSet<ShardTurns>();
        var config = OneLeg(harness);

        config.BuildConfigs["release"] = new BuildConfiguration();
        config.Legs["other"] = new LegConfig { Os = harness.Platform.PlatformKey, Processor = harness.Platform.Processor, Config = "release" };
        AdmissionKit.Write(processes, AdmissionKit.Holder(harness, "outer/s1of1", slots: 1));

        var outcome = await OutcomeAsync(
            temp,
            harness,
            Admitting(config, local: new AdmissionSettings { HeavyLegs = 2, Processes = 1 }),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = Heavy, Split = new ShardSplit(4), ShardsAtOnce = 3 },
            admission: AdmissionKit.Admission(harness, record, new ScriptedGauge(10), new ManualClock(), under: processes),
            workAsync: async (work, token) =>
            {
                var admitted = await work.AdmitUnit(new UnitAdmission("s1of4") { Class = DispatchClassName.Process }, token);

                lock (asked)
                {
                    turns.Add(work.Turns!);
                    asked.Add(admitted);
                }

                return new LegEntry { Leg = work.Leg.Name, Verdict = LegVerdict.Passed };
            });

        Assert.Equal((HarnessExit.Success, 1), (outcome.ExitCode, Assert.Single(turns).Most));
        Assert.Equal([null, null], asked);
        Assert.Equal(["outer/s1of1"], AdmissionKit.Read(processes).Select(entry => entry.Leg));
    }

    /// <summary>
    /// Under a process slot, the one turn every shard of the command's legs takes is a WSL leg's too, held while its shards
    /// run: they run one at a time, and no other leg's beside them, with no process slot asked for.
    /// </summary>
    [Fact]
    public async Task UnderAProcessSlot_AWslLegsShardsTakeTheOneTurnOfEveryLeg()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = AdmissionRecord(temp);
        var processes = MachineDispatchQueue.ProcessPathFor(record);
        var (config, inspector) = InWsl(harness, new AdmissionSettings { HeavyLegs = 2, Processes = 1 }, alsoHere: true);

        AdmissionKit.Write(processes, AdmissionKit.Holder(harness, "outer/s1of1", slots: 1));

        var (outcome, let, waited) = await OneTurnAsync(
            temp,
            harness,
            config,
            inspector,
            new LegRunRequest(temp.Path, null, Json: true) { Workload = Heavy, Split = new ShardSplit(4), ShardsAtOnce = 3 },
            "remote",
            () => Assert.Equal(["outer/s1of1"], AdmissionKit.Read(processes).Select(entry => entry.Leg)),
            AdmissionKit.Admission(harness, record, new ScriptedGauge(10), new ManualClock(), under: processes));

        Assert.Equal((HarnessExit.Success, new ShardsLet(1), (bool?)true), (outcome.ExitCode, let, waited));
        Assert.Equal(["outer/s1of1"], AdmissionKit.Read(processes).Select(entry => entry.Leg));
    }

    /// <summary>Hosts that each run the leg their request names, which passes once <paramref name="atWork"/> has ended.</summary>
    private static ScriptedHostCommands PassingAsAsked(Func<HostCommand, Task> atWork)
        => new((_, command) =>
        {
            var arguments = JsonSerializer.Deserialize<HostAgentRequest>(command.StandardInput.Read(), HostAgentProtocol.JsonOptions)!
                .Arguments.Select(argument => argument.Text).ToList();

            ScriptedHostCommands.Answer(
                command,
                $$"""{"legs": [{"leg": "{{HostRunRequested.LegOf(arguments)}}", "verdict": "passed", "durationSeconds": 1, "commandSeconds": 1}]}""");

            return HostResults.Finished(command, 0);
        })
        {
            AtWork = atWork,
        };

    /// <summary>Hosts that each run <paramref name="leg"/>, which passes once <paramref name="atWork"/> has ended.</summary>
    private static ScriptedHostCommands Passing(string leg, Func<HostCommand, Task> atWork)
        => new((_, command) =>
        {
            ScriptedHostCommands.Answer(command, $$"""{"legs": [{"leg": "{{leg}}", "verdict": "passed", "durationSeconds": 1, "commandSeconds": 1}]}""");

            return HostResults.Finished(command, 0);
        })
        {
            AtWork = atWork,
        };

    /// <summary>
    /// One leg in a WSL distribution of this machine, whose admission is <paramref name="admission"/> - and one of its own,
    /// where <paramref name="alsoHere"/> says.
    /// </summary>
    private static (HarnessConfig Config, RecordingInspector Inspector) InWsl(HarnessFactory harness, AdmissionSettings? admission, bool alsoHere = false)
    {
        var config = new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Hosts = new HostsConfig
            {
                Local = new LocalHostConfig { Admission = admission },
                Wsl = { ["Ubuntu"] = new WslHostConfig { RepositoryPath = "/home/dev/repo" } },
            },
            Legs = { ["remote"] = new LegConfig { Os = "linux", Processor = "x86_64", Config = "debug", Wsl = "Ubuntu" } },
        };

        if (alsoHere)
        {
            config.Legs["native"] = HostDoubles.Leg(harness.Platform.PlatformKey, "x86_64");
        }

        return (config, new RecordingInspector(host => new HostReport
        {
            Host = host,
            Os = host.Kind == HostKind.Local ? harness.Platform.PlatformKey : "linux",
            Processor = "x86_64",
            Session = host.Kind == HostKind.Local ? null : Session(host),
        }));
    }

    /// <summary>
    /// A heavy leg this machine runs is checked here before it waits for its slot, where the command asks for a check:
    /// once its tree is synced and locked, given its work as it would start, before the slot is asked. What the check
    /// refuses ends the run with its code and words, the leg's work never started and the slot another run holds never
    /// waited for; what it passes goes on to wait, and is not admitted while that slot is held. A leg that waits for no
    /// slot is not checked here: its work refuses it as it starts, after no wait.
    /// </summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task ALegsAdmissionCheck_IsAskedHereBeforeItsSlot_AndWhatItRefusesNeverWaits(bool refuses, bool light)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = AdmissionRecord(temp);
        var asked = new List<LegWork>();
        var ran = false;
        const string Said = "'actions/corpus.yml' names 1 program that may not run.";

        AdmissionKit.Write(record, AdmissionKit.Holder(harness, "other"));

        var outcome = await OutcomeAsync(
            temp,
            harness,
            Admitting(OneLeg(harness), local: new AdmissionSettings { HeavyLegs = 1, MaxWaitMinutes = 1 }),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true)
            {
                Workload = light ? new LegWorkload(Build: false, Test: false, []) : Heavy,
                AdmissionCheck = new LegAdmissionCheck(
                    (work, _) =>
                    {
                        asked.Add(work);

                        // Nothing was admitted while the leg was checked: the one slot is still the other run's alone.
                        Assert.Equal(["other"], AdmissionKit.Read(record).Select(entry => entry.Leg));

                        return refuses ? throw new HarnessException(HarnessExit.Refused, Said) : Task.CompletedTask;
                    },
                    ["--never-sent"]),
            },
            ran: _ => ran = true);

        using var document = JsonDocument.Parse(Assert.Single(outcome.Data));
        var legs = document.RootElement.GetProperty("legs").EnumerateArray().ToList();

        if (light)
        {
            Assert.Empty(asked);
            Assert.True(ran);
            Assert.Equal("passed", Assert.Single(legs).GetProperty("verdict").GetString());
        }
        else
        {
            var work = Assert.Single(asked);

            Assert.Equal("native", work.Leg.Name);
            Assert.False(ran);

            if (refuses)
            {
                Assert.Equal((HarnessExit.Refused, Said), (outcome.ExitCode, outcome.Message));
                Assert.Empty(legs);
            }
            else
            {
                Assert.Equal("not-admitted", Assert.Single(legs).GetProperty("verdict").GetString());
            }
        }

        Assert.Equal(["other"], AdmissionKit.Read(record).Select(entry => entry.Leg));
    }

    /// <summary>
    /// A heavy WSL leg this machine takes has the distribution check it first, where the command asks for a check:
    /// once its copy is synced and before this machine asks for the leg's slot, the distribution is sent the leg's own
    /// command with what has it check and run nothing, and nothing is checked of it here. What it refuses ends the run with
    /// its code and words, the leg never waiting for the slot another run holds; what it passes goes on to wait, and is not
    /// admitted while that slot is held; and one whose DssHarness fails as a defect as it checks, asked once more, is the
    /// leg's poisoned line, the slot never waited for to learn it again. A consumer's leg waited 49 minutes for its slot
    /// to be told by its own script that a value it was given was too long.
    /// </summary>
    [Theory]
    [InlineData("refuses")]
    [InlineData("passes")]
    [InlineData("fails")]
    public async Task AWslLegsHostCheck_IsAskedBeforeThisMachineTakesItsSlot_AndWhatItRefusesNeverWaits(string checks)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = AdmissionRecord(temp);
        var sent = new List<IReadOnlyList<string>>();
        const string Said = "'actions/corpus.yml' declares what its inputs take, and this run's are not that. Nothing was run.";

        AdmissionKit.Write(record, AdmissionKit.Holder(harness, "other"));

        var config = new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Hosts = new HostsConfig
            {
                Local = new LocalHostConfig { Admission = new AdmissionSettings { HeavyLegs = 1, MaxWaitMinutes = 1 } },
                Wsl = { ["Ubuntu"] = new WslHostConfig { RepositoryPath = "/home/dev/repo" } },
            },
            Legs = { ["remote"] = new LegConfig { Os = "linux", Processor = "x86_64", Config = "debug", Wsl = "Ubuntu" } },
        };

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            var request = System.Text.Json.JsonSerializer.Deserialize<HostAgentRequest>(command.StandardInput.Read(), HostAgentProtocol.JsonOptions)!;

            sent.Add([.. request.Arguments.Select(argument => argument.Text)]);

            // Nothing was admitted while the distribution checked the leg: the one slot is still the other run's alone.
            Assert.Equal(["other"], AdmissionKit.Read(record).Select(entry => entry.Leg));

            if (checks != "passes")
            {
                command.OnErrorLine?.Invoke(FailureLine.For("test", Said));
            }

            return HostResults.Finished(command, checks switch { "refuses" => HarnessExit.UsageError, "fails" => HarnessExit.InternalError, _ => HarnessExit.Success });
        });

        var inspector = new RecordingInspector(host => new HostReport
        {
            Host = host,
            Os = host.Kind == HostKind.Local ? harness.Platform.PlatformKey : "linux",
            Processor = "x86_64",
            Session = host.Kind == HostKind.Local ? null : Session(host),
        });

        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
            inspector,
            new LegRunRequest(temp.Path, null, Json: true, RemoteArguments: ["corpus"])
            {
                Workload = Heavy,
                AdmissionCheck = new LegAdmissionCheck((_, _) => throw new InvalidOperationException("A leg a distribution runs is checked there."), ["--check-there"]),
            },
            hosts: hosts);

        // The check alone was sent - once, or once more where the distribution's DssHarness failed as it started.
        Assert.Equal(checks == "fails" ? 2 : 1, sent.Count);
        Assert.All(sent, check => Assert.Equal(["test", "--legs=remote", $"{RemoteLegRunner.HereOption}=wsl Ubuntu", "corpus", "--check-there"], check));

        using var document = JsonDocument.Parse(Assert.Single(outcome.Data));

        if (checks == "refuses")
        {
            Assert.Equal(HarnessExit.UsageError, outcome.ExitCode);
            Assert.Equal($"wsl Ubuntu refused 'test' for leg 'remote': {Said}", outcome.Message);
            Assert.Empty(document.RootElement.GetProperty("legs").EnumerateArray());
        }
        else
        {
            var leg = Assert.Single(document.RootElement.GetProperty("legs").EnumerateArray());

            Assert.Equal(checks == "fails" ? "poisoned" : "not-admitted", leg.GetProperty("verdict").GetString());

            if (checks == "fails")
            {
                Assert.Equal(
                    $"wsl Ubuntu ran 'test' for leg 'remote', and its DssHarness failed as it started, before anything ran there: it exited 70, saying: {Said}",
                    leg.GetProperty("detail").GetString());
                Assert.Equal(
                    [$"wsl Ubuntu's DssHarness exited 70 as it started, before anything ran there, saying: {Said}"],
                    leg.GetProperty("retried").EnumerateArray().Select(said => said.GetString()));
            }
        }

        Assert.Equal(["other"], AdmissionKit.Read(record).Select(entry => entry.Leg));
    }

    /// <summary>
    /// Of a leg another machine's process runs, a check a command asks for is asked only where this machine takes the leg's
    /// slot - a WSL distribution's heavy leg: never of an ssh host, which takes its legs itself and checks them before it
    /// does as its own run of them begins, and never of a leg that is not heavy, which waits for nothing and is checked as
    /// its runner starts. Neither is checked here either.
    /// </summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task AnAdmissionCheck_IsNeverAskedOfAnSshHost_NorOfALegThatWaitsForNoSlot(bool ssh, bool light)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var sent = new List<IReadOnlyList<string>>();

        var config = new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Hosts = new HostsConfig
            {
                Local = new LocalHostConfig { Admission = new AdmissionSettings { HeavyLegs = 1, MaxWaitMinutes = 1 } },
                Wsl = { ["Ubuntu"] = new WslHostConfig { RepositoryPath = "/home/dev/repo" } },
                Ssh = { [HostName] = new SshHostConfig { RepositoryPath = HostTree } },
            },
            Legs =
            {
                ["remote"] = ssh
                    ? new LegConfig { Os = "linux", Processor = "arm64", Config = "debug", Ssh = HostName }
                    : new LegConfig { Os = "linux", Processor = "x86_64", Config = "debug", Wsl = "Ubuntu" },
            },
        };

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            var request = System.Text.Json.JsonSerializer.Deserialize<HostAgentRequest>(command.StandardInput.Read(), HostAgentProtocol.JsonOptions)!;

            sent.Add([.. request.Arguments.Select(argument => argument.Text)]);
            ScriptedHostCommands.Answer(command, """{"legs": [{"leg": "remote", "verdict": "passed", "durationSeconds": 1, "commandSeconds": 1}]}""");

            return HostResults.Finished(command, 0);
        });

        var inspector = new RecordingInspector(host => new HostReport
        {
            Host = host,
            Os = host.Kind == HostKind.Local ? harness.Platform.PlatformKey : "linux",
            Processor = host.Kind == HostKind.Ssh ? "arm64" : "x86_64",
            Session = host.Kind == HostKind.Local ? null : Session(host),
        });

        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
            inspector,
            new LegRunRequest(temp.Path, null, Json: true, RemoteArguments: ["corpus"])
            {
                Workload = light ? new LegWorkload(Build: false, Test: false, []) : Heavy,
                AdmissionCheck = new LegAdmissionCheck((_, _) => throw new InvalidOperationException("A leg another machine runs is never checked here."), ["--check-there"]),
            },
            hosts: hosts);

        using var document = JsonDocument.Parse(Assert.Single(outcome.Data));

        Assert.Equal("passed", Assert.Single(document.RootElement.GetProperty("legs").EnumerateArray()).GetProperty("verdict").GetString());
        Assert.DoesNotContain("--check-there", Assert.Single(sent));
        Assert.Contains("--json", sent[0]);
    }

    /// <summary>
    /// A heavy leg whose work would never start is never checked before its slot, and ends with its own line, as it did
    /// once it had waited: one whose isolation cannot be held here, one in a WSL distribution its run's isolation forbids
    /// it to run in - whose distribution is never asked to run DssHarness for it, not even to check it - and one whose
    /// developer environment will not set up. Checked first, a refusal of the check ended the whole run in the place of the
    /// leg's own verdict. None waits for the slot another run holds.
    /// </summary>
    [Theory]
    [InlineData("isolation")]
    [InlineData("distribution")]
    [InlineData("environment")]
    public async Task AHeavyLegWhoseWorkWouldNeverStart_IsNeverCheckedBeforeItsSlot_AndEndsWithItsOwnLine(string never)
    {
        using var temp = new TempDirectory();
        using var visualStudio = new ScriptedVisualStudio { ExitCode = "1" };
        var harness = new HarnessFactory();
        var record = AdmissionRecord(temp);
        var asked = new List<string>();
        var sent = new List<IReadOnlyList<string>>();
        var admission = new AdmissionSettings { HeavyLegs = 1, MaxWaitMinutes = 1 };
        const string Refused = "'actions/corpus.yml' names 1 program that may not run.";

        AdmissionKit.Write(record, AdmissionKit.Holder(harness, "other"));

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            var request = System.Text.Json.JsonSerializer.Deserialize<HostAgentRequest>(command.StandardInput.Read(), HostAgentProtocol.JsonOptions)!;

            sent.Add([.. request.Arguments.Select(argument => argument.Text)]);
            command.OnErrorLine?.Invoke(FailureLine.For("test", Refused));

            return HostResults.Finished(command, HarnessExit.Refused);
        });

        var (config, inspector, leg, workload) = never switch
        {
            "distribution" => (
                new HarnessConfig
                {
                    BuildConfigs = { ["debug"] = new BuildConfiguration() },
                    Hosts = new HostsConfig
                    {
                        Local = new LocalHostConfig { Admission = admission },
                        Wsl = { ["Ubuntu"] = new WslHostConfig { RepositoryPath = "/home/dev/repo" } },
                    },
                    Legs = { ["remote"] = new LegConfig { Os = "linux", Processor = "x86_64", Config = "debug", Wsl = "Ubuntu" } },
                },
                new RecordingInspector(host => new HostReport
                {
                    Host = host,
                    Os = host.Kind == HostKind.Local ? harness.Platform.PlatformKey : "linux",
                    Processor = "x86_64",
                    Session = host.Kind == HostKind.Local ? null : Session(host),
                }),
                "remote",
                Heavy),
            "environment" => (
                new HarnessConfig
                {
                    BuildConfigs = { ["debug"] = new BuildConfiguration() },
                    Projects = { new ProjectConfig { Name = "app", Type = "cmake", Path = "." } },
                    DeveloperEnvironments = { ["vs"] = new DeveloperEnvironmentConfig { Kind = DeveloperEnvironmentKinds.VisualStudio } },
                    Toolchains = { ["msvc"] = new ToolchainConfig { Platforms = ["windows"], Env = { ["CC"] = "cl" }, DeveloperEnvironment = "vs" } },
                    Hosts = new HostsConfig { Local = new LocalHostConfig { Admission = admission } },
                    Legs = { ["native"] = new LegConfig { Os = "windows", Processor = "x86_64", Config = "debug", Toolchain = "msvc" } },
                },
                WindowsHere(visualStudio),
                "native",
                LegWorkload.BuildOnly),
            _ => (Admitting(OneLeg(harness), local: admission), SshAndLocal(harness), "native", Heavy),
        };

        // Refusing under required: the leg's own isolation, or the one a WSL distribution's leg cannot have.
        var isolation = never == "environment"
            ? null
            : new LegIsolationAnswer(new ExecutionIsolation(
                IsolatedExecution.Legs,
                AgentIsolationMode.Required,
                never == "distribution" ? new PassThroughMechanism() : null,
                never == "distribution" ? IsolationProfile.Nothing : null,
                never == "distribution" ? null : "git could not say where it keeps its own files",
                never == "distribution" ? null : "make sure git answers"));

        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
            inspector,
            new LegRunRequest(temp.Path, null, Json: true, RemoteArguments: ["corpus"])
            {
                Workload = workload,
                Isolation = isolation,
                AdmissionCheck = new LegAdmissionCheck(
                    (work, _) =>
                    {
                        asked.Add(work.Leg.Name);
                        throw new HarnessException(HarnessExit.Refused, Refused);
                    },
                    ["--check-there"]),
            },
            hosts: hosts,
            developerEnvironments: never == "environment" ? visualStudio.Provider() : null);

        using var document = JsonDocument.Parse(Assert.Single(outcome.Data));
        var line = Assert.Single(document.RootElement.GetProperty("legs").EnumerateArray());

        Assert.Empty(asked);
        Assert.Empty(sent);
        Assert.Equal(leg, line.GetProperty("leg").GetString());
        Assert.Equal(
            never switch
            {
                "isolation" => ("skipped-unavailable", "leg 'native' is refused: agentPolicy.isolation is \"required\" and git could not say where it keeps its own files, so nothing the agents wrote is built, tested or run here; make sure git answers"),
                "distribution" => ("skipped-unavailable", "leg 'remote' is refused: agentPolicy.isolation is \"required\" and the leg runs in the WSL distribution 'Ubuntu', which this machine's isolation does not hold and which reaches this machine's drives under /mnt, so nothing the agents wrote is built, tested or run here; place the leg on this machine, or on another machine reached over ssh"),
                _ => ("failed", "developer environment 'vs': vcvarsall.bat amd64 exited 1 and printed nothing"),
            },
            (line.GetProperty("verdict").GetString(), line.GetProperty("detail").GetString()));
        // The leg's own code - failed, or a run left incomplete by a skip - never the check's refusal.
        Assert.Equal(never == "environment" ? HarnessExit.CommandFailed : HarnessExit.Incomplete, outcome.ExitCode);
        Assert.Equal(["other"], AdmissionKit.Read(record).Select(entry => entry.Leg));
    }

    /// <summary>
    /// A heavy WSL leg whose distribution's check failed as it started, and then passed, says so on whatever line the leg
    /// then reaches - not admitted while another run holds its slot, or what its run there reached once it was - as a leg
    /// whose run there was started once more does, before anything that run's own starts said: the host's DssHarness that
    /// failed once is never hidden by the start that then passed.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AWslLegWhoseCheckFailedAsItStarted_SaysSoOnTheLineItThenReaches(bool slotHeld)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = AdmissionRecord(temp);
        var sent = new List<IReadOnlyList<string>>();
        const string CouldNotLoad = "Unexpected FileNotFoundException: Could not load file or assembly 'System.Runtime.Intrinsics'.";

        if (slotHeld)
        {
            AdmissionKit.Write(record, AdmissionKit.Holder(harness, "other"));
        }

        var config = new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Hosts = new HostsConfig
            {
                Local = new LocalHostConfig { Admission = new AdmissionSettings { HeavyLegs = 1, MaxWaitMinutes = 1 } },
                Wsl = { ["Ubuntu"] = new WslHostConfig { RepositoryPath = "/home/dev/repo" } },
            },
            Legs = { ["remote"] = new LegConfig { Os = "linux", Processor = "x86_64", Config = "debug", Wsl = "Ubuntu" } },
        };

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            var request = System.Text.Json.JsonSerializer.Deserialize<HostAgentRequest>(command.StandardInput.Read(), HostAgentProtocol.JsonOptions)!;
            IReadOnlyList<string> arguments = [.. request.Arguments.Select(argument => argument.Text)];

            sent.Add(arguments);

            // The leg's run, which alone asks for a ledger, passes; its check fails as it starts the first time only.
            if (arguments.Contains("--json"))
            {
                ScriptedHostCommands.Answer(command, """{"legs": [{"leg": "remote", "verdict": "passed", "durationSeconds": 1, "commandSeconds": 1}]}""");
                return HostResults.Finished(command, HarnessExit.Success);
            }

            if (sent.Count == 1)
            {
                command.OnErrorLine?.Invoke(FailureLine.For("test", CouldNotLoad));
                return HostResults.Finished(command, HarnessExit.InternalError);
            }

            return HostResults.Finished(command, HarnessExit.Success);
        });

        var inspector = new RecordingInspector(host => new HostReport
        {
            Host = host,
            Os = host.Kind == HostKind.Local ? harness.Platform.PlatformKey : "linux",
            Processor = "x86_64",
            Session = host.Kind == HostKind.Local ? null : Session(host),
        });

        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
            inspector,
            new LegRunRequest(temp.Path, null, Json: true, RemoteArguments: ["corpus"])
            {
                Workload = Heavy,
                AdmissionCheck = new LegAdmissionCheck((_, _) => throw new InvalidOperationException("A leg a distribution runs is checked there."), ["--check-there"]),
            },
            hosts: hosts);

        using var document = JsonDocument.Parse(Assert.Single(outcome.Data));
        var leg = Assert.Single(document.RootElement.GetProperty("legs").EnumerateArray());

        // The check twice, then - once admitted - the leg's run.
        Assert.Equal(slotHeld ? 2 : 3, sent.Count);
        Assert.Equal(slotHeld ? "not-admitted" : "passed", leg.GetProperty("verdict").GetString());
        Assert.Equal(
            [$"wsl Ubuntu's DssHarness exited 70 as it started, before anything ran there, saying: {CouldNotLoad}"],
            leg.GetProperty("retried").EnumerateArray().Select(said => said.GetString()));
    }

    /// <summary>
    /// A host running a leg another machine dispatched to it takes it by its own section, as a machine of its own; a WSL
    /// distribution running one takes nothing, since the machine that dispatched it - the one it runs on - did.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AHostSentALeg_TakesItByItsOwnSection_AndADistributionNever(bool wsl)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = AdmissionRecord(temp);
        var platform = harness.Platform;
        var ran = false;

        AdmissionKit.Write(record, AdmissionKit.Holder(harness, "other"));

        var config = new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Hosts = new HostsConfig
            {
                // This machine's own rule would refuse the leg too: a distribution sent one asks by neither.
                Local = new LocalHostConfig { Admission = new AdmissionSettings { HeavyLegs = 1, MaxWaitMinutes = 1 } },
                Wsl = { ["Ubuntu"] = new WslHostConfig { RepositoryPath = "/home/dev/repo" } },
                Ssh = { [HostName] = new SshHostConfig { RepositoryPath = HostTree, Admission = new AdmissionSettings { HeavyLegs = 1, MaxWaitMinutes = 1 } } },
            },
            Legs = { ["native"] = HostDoubles.Leg(platform.PlatformKey, platform.Processor) },
        };

        var verdicts = await RunAsync(
            temp,
            harness,
            config,
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true, Here: wsl ? HostId.Wsl("Ubuntu") : HostId.Ssh(HostName)) { Workload = Heavy },
            ran: _ => ran = true);

        Assert.Equal(wsl ? "passed" : "not-admitted", verdicts["native"].Verdict);
        Assert.Equal(wsl, ran);
    }

    /// <summary>
    /// A heavy leg about to wait on this machine's memory has WSL's page cache dropped for this repository - whose WSL
    /// hosts name the distributions this tool may run a command in - and its line says what came back.
    /// </summary>
    [Fact]
    public async Task AHeavyLegAboutToWaitOnTheMemory_HasWslsPageCacheDroppedForThisRepository()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cache = new ScriptedPageCache(PageCacheDrop.Dropped(HostId.Wsl("Ubuntu"), 4 * AdmissionKit.Gibibyte));
        var config = Admitting(OneLeg(harness), local: new AdmissionSettings { HeavyLegs = 2 });

        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null) { Workload = Heavy },
            admission: AdmissionKit.Admission(harness, AdmissionRecord(temp), new ScriptedGauge(90, 50), new ManualClock()),
            pageCache: cache);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Same(config, Assert.Single(cache.Asked).Config);
        Assert.Contains(
            "native: WSL's page cache was dropped as root in wsl Ubuntu, 4 GiB of it, and 1m00s later the memory read 50.0% in use "
            + "(50 of 100 by the test), from 90.0% in use (90 of 100 by the test)",
            harness.StandardOutput.ToString() + harness.StandardError.ToString(),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A WSL leg this machine sent has WSL's page cache dropped as it ends - what its build read and wrote, which this
    /// machine counts as in use until the virtual machine idles for minutes - where this machine admits its heavy legs by
    /// the memory, and its line says so: without waiting for what comes back, which the next leg's wait reads. Where WSL
    /// lists no distribution a host reaches running, though the leg had just run in one, its line says nothing was dropped.
    /// A leg of an ssh host, and one where this machine admits nothing, drop none.
    /// </summary>
    [Theory]
    [InlineData("wsl", true, true, "as the leg ended, WSL's page cache was dropped as root in wsl Ubuntu, 1 GiB of it")]
    [InlineData(
        "wsl",
        true,
        false,
        "as the leg ended, WSL's page cache was not dropped: WSL listed no distribution a WSL host reaches as running, though this leg had just run in one")]
    [InlineData("wsl", false, true, null)]
    [InlineData("ssh", true, true, null)]
    public async Task AWslLegsEnd_DropsWslsPageCache_WhereThisMachineAdmitsByTheMemory(string kind, bool admits, bool running, string? said)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var cache = new ScriptedPageCache(running ? PageCacheDrop.Dropped(HostId.Wsl("Ubuntu"), AdmissionKit.Gibibyte) : null);

        var config = new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Hosts = new HostsConfig
            {
                Local = new LocalHostConfig { Admission = admits ? new AdmissionSettings() : null },
                Wsl = { ["Ubuntu"] = new WslHostConfig { RepositoryPath = "/home/dev/repo" } },
                Ssh = { [HostName] = new SshHostConfig { RepositoryPath = HostTree } },
            },
            Legs =
            {
                ["remote"] = kind == "wsl"
                    ? new LegConfig { Os = "linux", Processor = "x86_64", Config = "debug", Wsl = "Ubuntu" }
                    : new LegConfig { Os = "linux", Processor = "x86_64", Config = "debug", Ssh = HostName },
            },
        };

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            ScriptedHostCommands.Answer(command, """{"legs": [{"leg": "remote", "verdict": "passed", "durationSeconds": 1, "commandSeconds": 1}]}""");

            return HostResults.Finished(command, 0);
        });

        var inspector = new RecordingInspector(host => new HostReport
        {
            Host = host,
            Os = host.Kind == HostKind.Local ? harness.Platform.PlatformKey : "linux",
            Processor = host.Kind == HostKind.Local ? harness.Platform.Processor : "x86_64",
            Session = host.Kind == HostKind.Local ? null : Session(host),
        });

        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
            inspector,
            new LegRunRequest(temp.Path, null, Json: true) { Workload = Heavy },
            hosts: hosts,
            pageCache: cache);

        var printed = harness.StandardOutput.ToString() + harness.StandardError.ToString();

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal(said is null ? [] : [config], cache.Asked.Select(context => context.Config));
        Assert.Equal(
            said is null ? [] : [true],
            printed.Split('\n').Where(line => line.Contains("as the leg ended", StringComparison.Ordinal)).Select(line => line.Contains($"remote: {said}", StringComparison.Ordinal)));
    }

    /// <summary>
    /// A WSL leg's end leaves WSL's page cache where it is while another leg this machine admitted still holds its slot in
    /// WSL - by the admission's own record of the legs it admitted - and its line names that leg: the cache is the one
    /// virtual machine's, and that leg's build would read on what the drop took. A leg holding a slot on this machine's own
    /// host is no reason to keep it, and the cache is dropped as the leg ends.
    /// </summary>
    [Theory]
    [InlineData("wsl Ubuntu", "as the leg ended, WSL's page cache was not dropped: leg 'other' still runs there, in wsl Ubuntu")]
    [InlineData("local", "as the leg ended, WSL's page cache was dropped as root in wsl Ubuntu, 1 GiB of it")]
    public async Task AWslLegsEnd_LeavesWslsPageCache_WhileAnotherAdmittedLegStillRunsInWsl(string otherHost, string said)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = AdmissionRecord(temp);
        var cache = new ScriptedPageCache(PageCacheDrop.Dropped(HostId.Wsl("Ubuntu"), AdmissionKit.Gibibyte));

        // Another command's leg, holding one of the two slots for as long as the test runs.
        AdmissionKit.Write(record, AdmissionKit.Holder(harness, "other", slots: 2) with { Host = otherHost });

        var config = new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Hosts = new HostsConfig
            {
                Local = new LocalHostConfig { Admission = new AdmissionSettings { HeavyLegs = 2 } },
                Wsl = { ["Ubuntu"] = new WslHostConfig { RepositoryPath = "/home/dev/repo" } },
            },
            Legs = { ["remote"] = new LegConfig { Os = "linux", Processor = "x86_64", Config = "debug", Wsl = "Ubuntu" } },
        };

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            ScriptedHostCommands.Answer(command, """{"legs": [{"leg": "remote", "verdict": "passed", "durationSeconds": 1, "commandSeconds": 1}]}""");

            return HostResults.Finished(command, 0);
        });

        var inspector = new RecordingInspector(host => new HostReport
        {
            Host = host,
            Os = host.Kind == HostKind.Local ? harness.Platform.PlatformKey : "linux",
            Processor = host.Kind == HostKind.Local ? harness.Platform.Processor : "x86_64",
            Session = host.Kind == HostKind.Local ? null : Session(host),
        });

        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
            inspector,
            new LegRunRequest(temp.Path, null, Json: true) { Workload = Heavy },
            hosts: hosts,
            admission: AdmissionKit.Admission(harness, record, new ScriptedGauge(10), new ManualClock()),
            pageCache: cache);

        var printed = harness.StandardOutput.ToString() + harness.StandardError.ToString();

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);

        // Nothing asked of WSL while the other leg works there: the drop is never made, not made and then said otherwise.
        Assert.Equal(otherHost == "local" ? [config] : [], cache.Asked.Select(context => context.Config));
        Assert.Equal(
            [true],
            printed.Split('\n').Where(line => line.Contains("as the leg ended", StringComparison.Ordinal)).Select(line => line.Contains($"remote: {said}", StringComparison.Ordinal)));
    }

    /// <summary>
    /// A run whose legs reach a host says, before anything syncs and with no leg named, each leg and where it works - the
    /// WSL leg the tree here and the copy on its distribution it syncs to, as the copy's place says it, the leg here its
    /// tree - and --json carries them as copies beside the legs; a run whose legs all stay on this machine says none.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARunWhoseLegsReachAHost_SaysEachLegsTreeAndHostCopy_BeforeItSyncs(bool remote)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();

        var config = new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Hosts = new HostsConfig { Wsl = { ["Ubuntu"] = new WslHostConfig { RepositoryPath = "/home/dev/repo" } } },
            Legs = { ["native"] = HostDoubles.Leg(harness.Platform.PlatformKey, harness.Platform.Processor) },
        };

        if (remote)
        {
            config.Legs["remote"] = new LegConfig { Os = "linux", Processor = "x86_64", Config = "debug", Wsl = "Ubuntu" };
        }

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            ScriptedHostCommands.Answer(command, """{"legs": [{"leg": "remote", "verdict": "passed", "durationSeconds": 1, "commandSeconds": 1}]}""");

            return HostResults.Finished(command, 0);
        });

        var inspector = new RecordingInspector(host => new HostReport
        {
            Host = host,
            Os = host.Kind == HostKind.Local ? harness.Platform.PlatformKey : "linux",
            Processor = host.Kind == HostKind.Local ? harness.Platform.Processor : "x86_64",
            Session = host.Kind == HostKind.Local ? null : Session(host),
        });

        var outcome = await OutcomeAsync(temp, harness, config, inspector, new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.Copy }, hosts: hosts);

        var printed = harness.StandardOutput.ToString() + harness.StandardError.ToString();
        using var document = JsonDocument.Parse(Assert.Single(outcome.Data));
        var said = new[]
        {
            $"remote: runs on wsl Ubuntu, which keeps the copy of '{temp.Path}' at '/home/dev/repo', as repositoryPath in "
                + $"'{HarnessLayout.ConfigFileRelative}' sets: this run syncs that copy from it",
            $"native: runs here, in '{temp.Path}'",
        };

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal(remote ? [true, true] : [false, false], said.Select(line => printed.Contains(line, StringComparison.Ordinal)));

        if (!remote)
        {
            Assert.False(document.RootElement.TryGetProperty("copies", out _));

            return;
        }

        Assert.Equal(
            [
                ("native", "local", temp.Path, temp.Path, said[1]["native: ".Length..]),
                ("remote", "wsl Ubuntu", temp.Path, "/home/dev/repo", said[0]["remote: ".Length..]),
            ],
            document.RootElement.GetProperty("copies").EnumerateArray().Select(copy => (
                copy.GetProperty("leg").GetString(),
                copy.GetProperty("host").GetString(),
                copy.GetProperty("tree").GetString(),
                copy.GetProperty("copy").GetString(),
                copy.GetProperty("said").GetString())));
    }

    /// <summary>
    /// A stop asked for while a WSL leg's end drops WSL's page cache loses nothing of the leg: its verdict, in hand by then,
    /// is reported and recorded as any leg's is, and its line says the cache was not dropped, and why.
    /// </summary>
    [Fact]
    public async Task AStopWhileAWslLegsEndDropsTheCache_KeepsTheLegsVerdict()
    {
        using var temp = new TempDirectory();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var harness = new HarnessFactory();
        var cache = new ScriptedPageCache(PageCacheDrop.Dropped(HostId.Wsl("Ubuntu"), AdmissionKit.Gibibyte))
        {
            WhileDropping = token =>
            {
                stop.Cancel();
                token.ThrowIfCancellationRequested();
            },
        };

        var config = new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Hosts = new HostsConfig
            {
                Local = new LocalHostConfig { Admission = new AdmissionSettings() },
                Wsl = { ["Ubuntu"] = new WslHostConfig { RepositoryPath = "/home/dev/repo" } },
            },
            Legs = { ["remote"] = new LegConfig { Os = "linux", Processor = "x86_64", Config = "debug", Wsl = "Ubuntu" } },
        };

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            ScriptedHostCommands.Answer(command, """{"legs": [{"leg": "remote", "verdict": "passed", "durationSeconds": 1, "commandSeconds": 1}]}""");

            return HostResults.Finished(command, 0);
        });

        var inspector = new RecordingInspector(host => new HostReport
        {
            Host = host,
            Os = host.Kind == HostKind.Local ? harness.Platform.PlatformKey : "linux",
            Processor = host.Kind == HostKind.Local ? harness.Platform.Processor : "x86_64",
            Session = host.Kind == HostKind.Local ? null : Session(host),
        });

        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
            inspector,
            new LegRunRequest(temp.Path, null, Json: true) { Workload = Heavy },
            hosts: hosts,
            pageCache: cache,
            cancellationToken: stop.Token);
        var printed = harness.StandardOutput.ToString() + harness.StandardError.ToString();

        Assert.Equal(HarnessExit.Cancelled, outcome.ExitCode);
        Assert.Contains("remote: as the leg ended, WSL's page cache was not dropped: the run was stopped first", printed, StringComparison.Ordinal);
        Assert.Equal("passed", Verdicts(outcome)["remote"].Verdict);
    }

    /// <summary>
    /// A heavy leg's builds here - and a sweep's, each of whose workers builds - are held to the room its machine keeps
    /// free, admission.minFreeGiB, where that machine declares admission: 2 GiB where it says nothing. A light leg's are held
    /// to none, nor are those of a leg whose machine declares no admission, or keeps nothing free.
    /// </summary>
    [Theory]
    [InlineData("heavy", true, null, 2L << 30)]
    [InlineData("sweep", true, null, 2L << 30)]
    [InlineData("heavy", true, 0.5, 1L << 29)]
    [InlineData("heavy", true, 0.0, null)]
    [InlineData("heavy", false, null, null)]
    [InlineData("light", true, null, null)]
    public async Task ALegsBuildsHere_AreHeldToTheRoomItsMachineKeepsFree_WhereItIsHeavyAndTheMachineAdmits(
        string kind,
        bool admits,
        double? minFreeGiB,
        long? floor)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var ran = false;
        RoomFloor? held = null;
        var config = admits ? Admitting(OneLeg(harness), local: new AdmissionSettings { MinFreeGiB = minFreeGiB }) : OneLeg(harness);
        var workload = kind switch
        {
            "heavy" => Heavy,
            "sweep" => Sweep,
            _ => LegWorkload.Copy,
        };

        await OutcomeAsync(
            temp,
            harness,
            config,
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null) { Workload = workload },
            ran: leg => (ran, held) = (true, leg.BuildRequestFor(config, temp.Path, new ProjectConfig { Name = "app", Type = "cmake" }).Floor));

        Assert.True(ran);
        Assert.Equal(floor, held?.Bytes);
        Assert.Equal(floor is null ? null : "native", held?.Leg);
        Assert.Empty(held?.Also ?? []);
        Assert.Null(held?.Unwatched);
    }

    /// <summary>
    /// The machine's own settings file wins over config.json field by field: the floor it declares is the leg's though the
    /// tree's config.json declares another, and a machine whose config.json declares no admission at all is held to the floor
    /// its settings file declares. Where it says reclaimIdleBuilds, the floor makes room from other trees' idle builds, with
    /// the leg's need beyond it; where it does not, it makes none.
    /// </summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task ALegsFloor_IsTheOneItsMachinesSettingsFileDeclares_OverWhatConfigJsonDeclares(bool configAdmits, bool reclaims)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        RoomFloor? held = null;
        var settings = HostDoubles.MachineSettings(harness.FileSystem);
        var config = configAdmits ? Admitting(OneLeg(harness), local: new AdmissionSettings { MinFreeGiB = 0.5, ReclaimIdleBuilds = !reclaims }) : OneLeg(harness);

        Directory.CreateDirectory(Path.GetDirectoryName(settings.Location)!);
        await File.WriteAllTextAsync(
            settings.Location!,
            $$"""{ "admission": { "minFreeGiB": 3, "reclaimIdleBuilds": {{(reclaims ? "true" : "false")}} } }""",
            TestContext.Current.CancellationToken);

        await OutcomeAsync(
            temp,
            harness,
            config,
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null) { Workload = Heavy },
            ran: leg => held = leg.BuildRequestFor(config, temp.Path, new ProjectConfig { Name = "app", Type = "cmake" }).Floor,
            machineSettings: settings);

        Assert.Equal(3L << 30, held?.Bytes);
        Assert.Equal(reclaims, held?.MakeRoom is not null);
        Assert.Equal(0, held?.Need);
    }

    /// <summary>
    /// A heavy leg short of room as it is admitted, on a machine that says reclaimIdleBuilds, removes another tree's idle
    /// build there before it waits - never one of its own tree's - for what the disk lacks of its need, beside another
    /// leg's claim it does not count, and its line and its admission in --json say what it removed, whose tree it was and
    /// the room before and after, though it then waited out its time for the rest; the note left where the build was is
    /// that tree's next build's to say.
    /// </summary>
    [Fact]
    public async Task AHeavyLegShortOfRoom_RemovesAnotherTreesIdleBuild_BeforeItWaits_AndSaysSo()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = AdmissionRecord(temp);
        var free = (8 * AdmissionKit.Gibibyte) - 10;
        var room = new ScriptedRoom(harness.FileSystem, free);
        var other = temp.Combine("trees", "other");
        var idle = Path.Combine(other, "build", "x86_64-gcc-debug");
        var own = Path.Combine(temp.Path, "build", "x86_64-gcc-debug");

        foreach (var build in new[] { idle, own })
        {
            Directory.CreateDirectory(build);
            await File.WriteAllTextAsync(Path.Combine(build, Core.Build.BuildRecord.FileName), "clean\nx86_64-gcc-debug\n", TestContext.Current.CancellationToken);
            File.SetLastWriteTimeUtc(Path.Combine(build, Core.Build.BuildRecord.FileName), new DateTime(2026, 11, 1, 8, 0, 0, DateTimeKind.Utc));
        }

        AdmissionKit.WriteClaims(record, new RoomClaim(AdmissionKit.Holder(harness, "first"), 35 * AdmissionKit.Gibibyte, "/data"));

        var config = Admitting(
            new HarnessConfig
            {
                BuildConfigs = { ["debug"] = new BuildConfiguration() },
                Legs = { ["native"] = new LegConfig { Os = harness.Platform.PlatformKey, Processor = harness.Platform.Processor, Config = "debug", BuildSpaceGiB = 8 } },
            },
            local: new AdmissionSettings { MaxWaitMinutes = 1, SettleSeconds = [0, 0], ReclaimIdleBuilds = true });

        var inspector = new RecordingInspector(host => new HostReport { Host = host, Os = harness.Platform.PlatformKey, Processor = harness.Platform.Processor })
        {
            BuildRooms = (_, path) => new ReportedBuildRoom(path, Exists: false, RecordedBytes: null, new RoomReading.Measured(new DiskSpace(40L << 30, 100L << 30, "/data"))),
        };

        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
            inspector,
            new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.BuildAndTest },
            admission: AdmissionKit.Admission(harness, record, new ScriptedGauge(10), new ManualClock(), fileSystem: room),
            fileSystem: room,
            trees: new KnownTrees { Beside = _ => [new RepositoryTree(other, "worktree o1/other")] });

        Assert.Equal(LegExit.NotAdmitted, outcome.ExitCode);
        Assert.False(Directory.Exists(idle));
        Assert.True(Directory.Exists(own));
        Assert.EndsWith(
            "to make room for leg 'native' of the main checkout\n",
            await File.ReadAllTextAsync(Core.Build.ReclaimedBuildNote.PathOf(idle), TestContext.Current.CancellationToken),
            StringComparison.Ordinal);

        using var document = JsonDocument.Parse(Assert.Single(outcome.Data));
        var admission = Assert.Single(document.RootElement.GetProperty("legs").EnumerateArray()).GetProperty("admission");
        var removed = Assert.Single(admission.GetProperty("reclaimed").EnumerateArray()).GetString();

        Assert.Equal(
            $"removed ~{DiskSpace.Size(23)} of other trees' idle builds on '/data' to make room: worktree o1/other's at '{idle}', last built "
            + $"2026-11-01 08:00 UTC; {DiskSpace.Size(free)} free before, {DiskSpace.Size(free)} after",
            removed);
        Assert.Contains($"native: {removed}", harness.StandardError.ToString() + harness.StandardOutput.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A place that cannot be told, met as room is made for a heavy leg from other trees' idle builds, refuses the run, 13,
    /// naming it, once the leg has said what went by then: the first build whole, and the second, moved aside, with where what
    /// is left of it lies. Red where what making room came to loses the place on its way to the leg's admission: the leg goes
    /// on past it, and waits.
    /// </summary>
    [Fact]
    public async Task APlaceMetMakingRoomForALeg_RefusesTheRun_OnceTheLegHasSaidWhatWent()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        string[] trees = [temp.Combine("trees", "first"), temp.Combine("trees", "second")];
        string[] builds = [.. trees.Select(tree => Path.Combine(tree, "build", "x86_64-gcc-debug"))];

        for (var at = 0; at < builds.Length; at++)
        {
            var record = Path.Combine(builds[at], Core.Build.BuildRecord.FileName);

            Directory.CreateDirectory(builds[at]);
            await File.WriteAllTextAsync(record, "clean\nx86_64-gcc-debug\n", TestContext.Current.CancellationToken);
            File.SetLastWriteTimeUtc(record, new DateTime(2026, 11, 1, 8 + at, 0, 0, DateTimeKind.Utc));
        }

        // Short of more than the first build holds, and of no more than the two do.
        var free = (8 * AdmissionKit.Gibibyte) - 40;
        var aside = RemovalAside.Of(builds[1], harness.Identity.CurrentId, harness.Identity.Current, harness.Identity.CurrentSystem);
        var untold = new UntoldOn(harness.FileSystem, nameof(IFileSystem.Hold), aside);
        var room = new ScriptedRoom(untold, free);
        var config = Admitting(
            new HarnessConfig
            {
                BuildConfigs = { ["debug"] = new BuildConfiguration() },
                Legs = { ["native"] = new LegConfig { Os = harness.Platform.PlatformKey, Processor = harness.Platform.Processor, Config = "debug", BuildSpaceGiB = 8 } },
            },
            local: new AdmissionSettings { MaxWaitMinutes = 1, SettleSeconds = [0, 0], ReclaimIdleBuilds = true });
        var inspector = new RecordingInspector(host => new HostReport { Host = host, Os = harness.Platform.PlatformKey, Processor = harness.Platform.Processor })
        {
            BuildRooms = (_, path) => new ReportedBuildRoom(path, Exists: false, RecordedBytes: null, new RoomReading.Measured(new DiskSpace(40L << 30, 100L << 30, "/data"))),
        };

        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
            inspector,
            new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.BuildAndTest },
            admission: AdmissionKit.Admission(harness, AdmissionRecord(temp), new ScriptedGauge(10), new ManualClock(), fileSystem: room),
            fileSystem: room,
            trees: new KnownTrees { Beside = _ => [.. trees.Select(tree => new RepositoryTree(tree, $"worktree o1/{Path.GetFileName(tree)}"))] });

        Assert.Equal(
            (HarnessExit.Refused, KnownCauses.Refusal(Assert.Single(untold.Raised)).Message),
            (outcome.ExitCode, outcome.Message));
        Assert.Equal((false, false, true), (Directory.Exists(builds[0]), Directory.Exists(builds[1]), Directory.Exists(aside)));
        Assert.Contains(
            $"native: removed ~{DiskSpace.Size(23)} of other trees' idle builds on '/data' to make room: worktree o1/first's at '{builds[0]}', last built "
                + $"2026-11-01 08:00 UTC; {DiskSpace.Size(free)} free before, {DiskSpace.Size(free)} after; worktree o1/second's build at '{builds[1]}' could not be "
                + $"removed whole, as a place there could not be told; what is left of it is at '{aside}', which the next removal of that build tries again to remove",
            harness.StandardError.ToString() + harness.StandardOutput.ToString(),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A WSL distribution's leg holds its builds to the floor on the drive its disk grows on as well, through that drive's
    /// mount in the distribution, as the machine that sent it named the drive: the distribution's own room is its virtual
    /// disk's, which a full drive does not shrink. Where that machine named none, or the drive is mounted nowhere there,
    /// the build is told why only the distribution's own room is held.
    /// </summary>
    [Theory]
    [InlineData("C:\\", "50 25 0:50 / /mnt/c rw,noatime - 9p C:\\134 rw,aname=drvfs;path=C:\\;uid=1000", "/mnt/c", null)]
    [InlineData("c:", "30 25 0:27 / /mnt/wsl rw - tmpfs none rw\n50 25 0:50 / /mnt/my\\040c rw - 9p C:\\134 rw", "/mnt/my c", null)]
    [InlineData(
        null,
        "50 25 0:50 / /mnt/c rw - 9p C:\\134 rw",
        null,
        "the machine that sent this leg named no drive where WSL keeps this distribution's disk, so only the distribution's own room is "
        + "held to admission.minFreeGiB")]
    [InlineData(
        "D:\\",
        "50 25 0:50 / /mnt/c rw - 9p C:\\134 rw",
        null,
        "the drive where WSL keeps this distribution's disk, D:\\, could not be found here, so only the distribution's own room is held to "
        + "admission.minFreeGiB: '/proc/self/mountinfo' lists no mount of it")]
    public async Task AWslLegsBuilds_AreHeldToTheFloorOnTheDriveItsDiskGrowsOn_ThroughItsMountThere(
        string? drive,
        string mounts,
        string? mount,
        string? unwatched)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        RoomFloor? held = null;
        var config = Admitting(OneLeg(harness), local: new AdmissionSettings());

        config.Hosts.Wsl["Ubuntu"] = new WslHostConfig { RepositoryPath = "/home/dev/repo" };

        await OutcomeAsync(
            temp,
            harness,
            config,
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true, Here: HostId.Wsl("Ubuntu")) { Workload = Heavy },
            ran: leg => held = leg.Floor,
            origin: CommandOrigin.Served(Dispatch.Of(new HostAgentRequest { Kind = HostAgentRequestKind.Run, RunId = RunId.New().Value, DiskImageDrive = drive })),
            fileSystem: new MountsListing(harness.FileSystem, mounts));

        Assert.NotNull(held);
        Assert.Equal(2L << 30, held.Bytes);
        Assert.Equal(mount is null ? Array.Empty<(string, string)>() : [(mount, ", where WSL keeps its disk")], held.Also);
        Assert.Equal(unwatched, held.Unwatched);
    }

    /// <summary>
    /// A WSL distribution runs on the machine that sent its leg, so its build is held to the floor that machine's settings
    /// file declares, as it was sent beside the leg - over config.json, and over any settings file of the distribution's
    /// own, which is not the machine's - and makes room as that file says; a leg sent with none is held as config.json says.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AWslLegsFloor_IsTheOneTheSendingMachinesSettingsFileDeclares(bool sent)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        RoomFloor? held = null;
        var settings = HostDoubles.MachineSettings(harness.FileSystem);
        var config = Admitting(OneLeg(harness), local: new AdmissionSettings { MinFreeGiB = 0.5 });

        config.Hosts.Wsl["Ubuntu"] = new WslHostConfig { RepositoryPath = "/home/dev/repo" };
        Directory.CreateDirectory(Path.GetDirectoryName(settings.Location)!);
        await File.WriteAllTextAsync(settings.Location!, """{ "admission": { "minFreeGiB": 9 } }""", TestContext.Current.CancellationToken);

        await OutcomeAsync(
            temp,
            harness,
            config,
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true, Here: HostId.Wsl("Ubuntu")) { Workload = Heavy },
            ran: leg => held = leg.Floor,
            origin: CommandOrigin.Served(Dispatch.Of(new HostAgentRequest
            {
                Kind = HostAgentRequestKind.Run,
                RunId = RunId.New().Value,
                MachineAdmission = sent ? new AdmissionSettings { MinFreeGiB = 3, ReclaimIdleBuilds = true } : null,
            })),
            machineSettings: settings);

        Assert.Equal(((long?)(sent ? 3L << 30 : 1L << 29), sent), (held?.Bytes, held?.MakeRoom is not null));
    }

    /// <summary>
    /// A leg's admission rule is read once, as its work begins, and carried with it: this machine's settings file put wrong
    /// while a WSL leg runs - heavy or light - never fails the leg once it has run, and its page cache is dropped as it ends
    /// by the rule read then. Read again after the leg's work, the file failed the run with a configuration error and lost
    /// the leg's verdict.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ASettingsFilePutWrongWhileAWslLegRuns_NeverFailsTheLegOnceItRan(bool heavy)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var settings = HostDoubles.MachineSettings(harness.FileSystem);
        var cache = new ScriptedPageCache(PageCacheDrop.Dropped(HostId.Wsl("Ubuntu"), AdmissionKit.Gibibyte));

        Directory.CreateDirectory(Path.GetDirectoryName(settings.Location)!);
        await File.WriteAllTextAsync(settings.Location!, """{ "admission": { "heavyLegs": 3 } }""", TestContext.Current.CancellationToken);

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            // Put wrong while the leg runs there: a count of no leg at all, out of its bounds.
            File.WriteAllText(settings.Location!, """{ "admission": { "heavyLegs": 0 } }""");
            ScriptedHostCommands.Answer(command, """{"legs": [{"leg": "remote", "verdict": "passed", "durationSeconds": 1, "commandSeconds": 1}]}""");

            return HostResults.Finished(command, 0);
        });

        var outcome = await OutcomeAsync(
            temp,
            harness,
            WslLeg(),
            WslInspector(harness),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = heavy ? Heavy : LegWorkload.Copy },
            hosts: hosts,
            pageCache: cache,
            machineSettings: settings);

        Assert.Equal(0, outcome.ExitCode);
        Assert.Equal("passed", Verdicts(outcome)["remote"].Verdict);
        Assert.Single(cache.Asked);
    }

    /// <summary>
    /// A settings file that cannot be read as a WSL leg's work begins refuses a heavy leg, which asks for the rule, before
    /// anything of it is sent - a configuration's refusal, which ends the run in the file's words, as every heavy leg of the
    /// machine would meet it, never one leg's defect; a light one asks for none and runs, its page cache left as it ends and
    /// its line saying why.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ASettingsFileUnreadAsAWslLegBegins_RefusesAHeavyLeg_AndLetsALightOneRun(bool heavy)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var settings = HostDoubles.MachineSettings(harness.FileSystem);
        var cache = new ScriptedPageCache(PageCacheDrop.Dropped(HostId.Wsl("Ubuntu"), AdmissionKit.Gibibyte));
        var sent = 0;
        var unread = $"This machine's settings file '{settings.Location}' could not be read: admission heavyLegs must be at least 1, found 0. ";

        Directory.CreateDirectory(Path.GetDirectoryName(settings.Location)!);
        await File.WriteAllTextAsync(settings.Location!, """{ "admission": { "heavyLegs": 0 } }""", TestContext.Current.CancellationToken);

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            sent++;
            ScriptedHostCommands.Answer(command, """{"legs": [{"leg": "remote", "verdict": "passed", "durationSeconds": 1, "commandSeconds": 1}]}""");

            return HostResults.Finished(command, 0);
        });

        var outcome = await OutcomeAsync(
            temp,
            harness,
            WslLeg(),
            WslInspector(harness),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = heavy ? Heavy : LegWorkload.Copy },
            hosts: hosts,
            pageCache: cache,
            machineSettings: settings);
        var printed = harness.StandardOutput.ToString() + harness.StandardError.ToString();

        Assert.Empty(cache.Asked);

        if (heavy)
        {
            Assert.Equal((HarnessExit.ConfigInvalid, 0), (outcome.ExitCode, sent));
            Assert.StartsWith(unread, outcome.Message, StringComparison.Ordinal);
            return;
        }

        Assert.Equal((0, 1), (outcome.ExitCode, sent));
        Assert.Contains(
            "remote: as the leg ended, WSL's page cache was not dropped: whether this machine admits its heavy legs by the memory could not be read as "
                + $"the leg began: {unread}",
            printed,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// Where the tool's own variable names no directory, a heavy leg is refused before it runs though no tree's config.json
    /// declares admission - a configuration's refusal, naming the variable - since the machine's settings file, which holds
    /// the machine to its own count, cannot be read: read as a machine that declares nothing, the leg ran at once beside
    /// every other, whatever count the machine declares, and nothing named the variable.
    /// </summary>
    [Fact]
    public async Task AVariableNamingNoDirectory_RefusesAHeavyLeg_ThoughNoTreeDeclaresAdmission()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var ran = false;

        var outcome = await OutcomeAsync(
            temp,
            harness,
            OneLeg(harness),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null) { Workload = Heavy },
            ran: _ => ran = true,
            machineSettings: HostDoubles.MachineSettingsUnderAnUnnamedState(harness.FileSystem));

        Assert.Equal((HarnessExit.ConfigInvalid, false), (outcome.ExitCode, ran));
        Assert.Equal(
            $"This machine's settings file could not be read: {UserState.Variable} names '{HostDoubles.UnnamedStateValue}', which is no fully "
                + "qualified path. Until it can be, no heavy leg is admitted onto this machine by it, nor by any tree's config.json in its place; "
                + $"name a fully qualified directory in {UserState.Variable}, or leave it unset.",
            outcome.Message);
    }

    /// <summary>A WSL leg of this machine, which declares admission under hosts.local.</summary>
    private static HarnessConfig WslLeg() => new()
    {
        BuildConfigs = { ["debug"] = new BuildConfiguration() },
        Hosts = new HostsConfig
        {
            Local = new LocalHostConfig { Admission = new AdmissionSettings() },
            Wsl = { ["Ubuntu"] = new WslHostConfig { RepositoryPath = "/home/dev/repo" } },
        },
        Legs = { ["remote"] = new LegConfig { Os = "linux", Processor = "x86_64", Config = "debug", Wsl = "Ubuntu" } },
    };

    /// <summary>This machine, and its WSL distribution reached through a session.</summary>
    private static RecordingInspector WslInspector(HarnessFactory harness) => new(host => new HostReport
    {
        Host = host,
        Os = host.Kind == HostKind.Local ? harness.Platform.PlatformKey : "linux",
        Processor = host.Kind == HostKind.Local ? harness.Platform.Processor : "x86_64",
        Session = host.Kind == HostKind.Local ? null : Session(host),
    });

    /// <summary>The real file system, except that what is mounted reads as <paramref name="mounts"/> says.</summary>
    private sealed class MountsListing(IFileSystem inner, string mounts) : PassThroughFileSystem(inner)
    {
        public override Stream OpenRead(string path)
            => path == WindowsDriveMounts.MountsFile ? Reading(mounts) : base.OpenRead(path);
    }

    /// <summary>
    /// A heavy leg whose work throws gives its slot back all the same: kept, the process that asked would stay alive,
    /// and every later heavy leg on the machine - this run's and every other command's - would wait for it in vain.
    /// </summary>
    [Fact]
    public async Task AHeavyLegWhoseWorkThrows_GivesItsSlotBack()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = AdmissionRecord(temp);
        var config = Admitting(OneLeg(harness), defaults: new AdmissionSettings { HeavyLegs = 1, MaxWaitMinutes = 1 });

        var thrown = await RunAsync(
            temp,
            harness,
            config,
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = Heavy },
            ran: _ => throw new InvalidOperationException("the leg's work failed as nothing else does"));

        Assert.Equal("poisoned", thrown["native"].Verdict);
        Assert.Empty(AdmissionKit.Read(record));

        var again = await RunAsync(temp, harness, config, SshAndLocal(harness), new LegRunRequest(temp.Path, null, Json: true) { Workload = Heavy });

        Assert.Equal("passed", again["native"].Verdict);
    }

    /// <summary>
    /// A WSL leg this machine took holds this machine's slot for as long as the distribution runs it, and names the
    /// memory this machine read - the distribution's own figures do not show this machine's memory.
    /// </summary>
    [Fact]
    public async Task AWslLegTakenHere_HoldsItsSlotWhileTheDistributionRunsIt()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = AdmissionRecord(temp);
        IReadOnlyList<SlotEntry>? during = null;

        var config = new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Hosts = new HostsConfig
            {
                Local = new LocalHostConfig { Admission = new AdmissionSettings { HeavyLegs = 2 } },
                Wsl = { ["Ubuntu"] = new WslHostConfig { RepositoryPath = "/home/dev/repo" } },
            },
            Legs = { ["remote"] = new LegConfig { Os = "linux", Processor = "x86_64", Config = "debug", Wsl = "Ubuntu" } },
        };

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            during = AdmissionKit.Read(record);
            ScriptedHostCommands.Answer(command, """{"legs": [{"leg": "remote", "verdict": "passed", "durationSeconds": 1, "commandSeconds": 1}]}""");

            return HostResults.Finished(command, 0);
        });

        var inspector = new RecordingInspector(host => new HostReport
        {
            Host = host,
            Os = host.Kind == HostKind.Local ? harness.Platform.PlatformKey : "linux",
            Processor = "x86_64",
            Session = host.Kind == HostKind.Local ? null : Session(host),
        });

        var outcome = await OutcomeAsync(temp, harness, config, inspector, new LegRunRequest(temp.Path, null, Json: true) { Workload = Heavy }, hosts: hosts);

        using var document = JsonDocument.Parse(Assert.Single(outcome.Data));
        var leg = Assert.Single(document.RootElement.GetProperty("legs").EnumerateArray());

        Assert.Equal("passed", leg.GetProperty("verdict").GetString());
        Assert.Equal("remote", Assert.Single(during!).Leg);
        Assert.Empty(AdmissionKit.Read(record));
        Assert.Equal(10, leg.GetProperty("admission").GetProperty("memoryPercent").GetDouble());
        Assert.Equal(Path.GetFullPath(record), leg.GetProperty("admission").GetProperty("record").GetString());
    }

    /// <summary>
    /// A command admitting each unit of its legs' work - a sweep of mutation arms - holds no slot for the leg: each unit
    /// asks its machine as it starts, named after its leg, holds its slot until it is disposed, and gives it back; a unit
    /// asking not to settle is taken on one reading beside its sweep's other units. Every unit's line of progress is its
    /// leg's.
    /// </summary>
    [Fact]
    public async Task AWorkloadAdmittingEachUnit_HoldsNoSlotForTheLeg_AndAdmitsEachUnitByName()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = AdmissionRecord(temp);
        var clock = new ManualClock();
        IReadOnlyList<SlotEntry>? beforeAnyUnit = null;
        IReadOnlyList<SlotEntry>? withBoth = null;
        IReadOnlyList<SlotEntry>? afterTheFirst = null;

        var outcome = await OutcomeAsync(
            temp,
            harness,
            Admitting(OneLeg(harness), local: new AdmissionSettings { HeavyLegs = 2, SettleSeconds = [90, 90] }),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = Sweep },
            admission: AdmissionKit.Admission(harness, record, new ScriptedGauge(10), clock),
            workAsync: async (work, token) =>
            {
                beforeAnyUnit = AdmissionKit.Read(record);

                using (var first = await work.AdmitUnit(new UnitAdmission("first-arm"), token))
                {
                    using var second = await work.AdmitUnit(new UnitAdmission("second-arm", Settle: false), token);

                    withBoth = AdmissionKit.Read(record);
                    Assert.True(first?.Fact.Admitted);
                    Assert.True(second?.Fact.Admitted);
                }

                afterTheFirst = AdmissionKit.Read(record);
                work.Progress("swept");

                return new LegEntry { Leg = work.Leg.Name, Verdict = LegVerdict.Passed };
            });

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Empty(beforeAnyUnit!);
        Assert.Equal(["native/first-arm", "native/second-arm"], withBoth!.Select(entry => entry.Leg));
        Assert.Empty(afterTheFirst!);
        Assert.Empty(AdmissionKit.Read(record));
        Assert.Equal(TimeSpan.Zero, clock.Moved);
        Assert.Contains("native: swept", harness.StandardOutput.ToString() + harness.StandardError.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// This machine's settings file put wrong while a sweep runs - between two of its arms - never fails the leg that has
    /// run: each arm after it is admitted by the count the file declared as the leg's work began, at once though the two
    /// legs ahead carry fewer, the file's refusal said once, and the leg ends with its own verdict. Read again at each arm's
    /// look and refused, the next arm's admission ended the run with a configuration's error, and the sweep's line with it.
    /// </summary>
    [Fact]
    public async Task ASettingsFilePutWrongBetweenTwoArms_NeverFailsTheSweep()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = AdmissionRecord(temp);
        var settings = HostDoubles.MachineSettings(harness.FileSystem);
        var slots = new MachineDispatchQueue(harness.FileSystem, harness.Output, harness.Identity, record, () => settings.Read().Admission?.HeavyLegs);
        var taken = new List<(bool Admitted, double Waited)>();

        Directory.CreateDirectory(Path.GetDirectoryName(settings.Location)!);
        await File.WriteAllTextAsync(settings.Location!, """{ "admission": { "heavyLegs": 3, "settleSeconds": [0, 0] } }""", TestContext.Current.CancellationToken);
        AdmissionKit.Write(record, AdmissionKit.Holder(harness, "stale-first", slots: 2), AdmissionKit.Holder(harness, "stale-second", slots: 2));

        var outcome = await OutcomeAsync(
            temp,
            harness,
            OneLeg(harness),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = Sweep },
            admission: AdmissionKit.Admission(slots, new ScriptedGauge(10), new ManualClock()),
            machineSettings: settings,
            workAsync: async (work, token) =>
            {
                foreach (var arm in new[] { "first-arm", "second-arm", "third-arm" })
                {
                    using var unit = await work.AdmitUnit(new UnitAdmission(arm), token);

                    taken.Add((unit!.Fact.Admitted, unit.Fact.WaitedSeconds));

                    // Put wrong after the first arm: a count of no leg at all, out of its bounds.
                    await File.WriteAllTextAsync(settings.Location!, """{ "admission": { "heavyLegs": 0 } }""", token);
                }

                return new LegEntry { Leg = work.Leg.Name, Verdict = LegVerdict.Passed };
            });

        var unread = $"This machine's settings file '{settings.Location}' could not be read: admission heavyLegs must be at least 1, found 0. ";

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal("passed", Verdicts(outcome)["native"].Verdict);
        Assert.Equal([(true, 0.0), (true, 0.0), (true, 0.0)], taken);
        Assert.Equal(["stale-first", "stale-second"], AdmissionKit.Read(record).Select(entry => entry.Leg));
        Assert.Single(harness.StandardError.ToString().Split(Environment.NewLine), line => line.StartsWith($"admission: WARN - {unread}", StringComparison.Ordinal));
    }

    /// <summary>
    /// A unit whose work needs room - a worker's copy made, and its first build - claims it as it is taken, by its own
    /// name, and gives it back as it is disposed.
    /// </summary>
    [Fact]
    public async Task AUnitNeedingRoom_ClaimsItAsItIsTaken_AndGivesItBack()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = AdmissionRecord(temp);
        var room = new ScriptedRoom(harness.FileSystem, 40 * AdmissionKit.Gibibyte);
        IReadOnlyList<RoomClaim>? during = null;

        var outcome = await OutcomeAsync(
            temp,
            harness,
            Admitting(OneLeg(harness), local: new AdmissionSettings { HeavyLegs = 2 }),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = Sweep },
            admission: AdmissionKit.Admission(harness, record, new ScriptedGauge(10), new ManualClock(), fileSystem: room),
            workAsync: async (work, token) =>
            {
                using (await work.AdmitUnit(new UnitAdmission("worker-1", AdmissionKit.Room(3)), token))
                {
                    during = AdmissionKit.ReadClaims(record);
                }

                return new LegEntry { Leg = work.Leg.Name, Verdict = LegVerdict.Passed };
            });

        var claim = Assert.Single(during!);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal(("native/worker-1", 3 * AdmissionKit.Gibibyte), (claim.Holder.Leg, claim.Bytes));
        Assert.Empty(AdmissionKit.ReadClaims(record));
    }

    /// <summary>
    /// A WSL leg of a command admitting each unit is taken whole by this machine, which the distribution's memory figures
    /// cannot show, and holds its slot while the distribution sweeps it; a distribution sent such a leg asks nothing for
    /// its units, which this machine's slot already covers.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AWslLegOfAWorkloadAdmittingEachUnit_IsTakenWholeByThisMachine_AndItsUnitsAskNothingThere(bool inTheDistribution)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = AdmissionRecord(temp);
        IReadOnlyList<SlotEntry>? during = null;
        Admission? unit = null;
        var asked = false;

        var config = new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Hosts = new HostsConfig
            {
                Local = new LocalHostConfig { Admission = new AdmissionSettings { HeavyLegs = 2 } },
                Wsl = { ["Ubuntu"] = new WslHostConfig { RepositoryPath = "/home/dev/repo" } },
            },
            Legs = inTheDistribution
                ? new(StringComparer.OrdinalIgnoreCase) { ["native"] = HostDoubles.Leg(harness.Platform.PlatformKey, harness.Platform.Processor) }
                : new(StringComparer.OrdinalIgnoreCase) { ["remote"] = new LegConfig { Os = "linux", Processor = "x86_64", Config = "debug", Wsl = "Ubuntu" } },
        };

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            during = AdmissionKit.Read(record);
            ScriptedHostCommands.Answer(command, """{"legs": [{"leg": "remote", "verdict": "passed", "durationSeconds": 1, "commandSeconds": 1}]}""");

            return HostResults.Finished(command, 0);
        });

        var inspector = new RecordingInspector(host => new HostReport
        {
            Host = host,
            Os = host.Kind == HostKind.Local ? harness.Platform.PlatformKey : "linux",
            Processor = host.Kind == HostKind.Local ? harness.Platform.Processor : "x86_64",
            Session = host.Kind == HostKind.Local ? null : Session(host),
        });

        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
            inspector,
            new LegRunRequest(temp.Path, null, Json: true, Here: inTheDistribution ? HostId.Wsl("Ubuntu") : null) { Workload = Sweep },
            hosts: hosts,
            workAsync: async (work, token) =>
            {
                asked = true;
                unit = await work.AdmitUnit(new UnitAdmission("arm"), token);
                during = AdmissionKit.Read(record);

                return new LegEntry { Leg = work.Leg.Name, Verdict = LegVerdict.Passed };
            });

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal(inTheDistribution ? [] : ["remote"], during!.Select(entry => entry.Leg));

        // The leg's work runs where the leg is: in the distribution its unit asks, and nothing there takes it; the machine
        // that sent the leg runs none of its work, so no unit of it asks here at all.
        Assert.Equal(inTheDistribution, asked);
        Assert.Null(unit);
        Assert.Empty(AdmissionKit.Read(record));
    }

    /// <summary>
    /// A host sent a leg of such a command admits each unit by the admission its own entry among the hosts declares, and
    /// holds its builds to the room that entry keeps free: what the machine that typed the command declares for itself
    /// says nothing of this one's memory or disks, so a host whose entry declares none asks nothing and holds nothing,
    /// whatever that machine declares.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AHostSentALegOfAWorkloadAdmittingEachUnit_AdmitsEachByItsOwnSettings(bool declared)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = AdmissionRecord(temp);
        var admission = new AdmissionSettings { HeavyLegs = 2 };
        IReadOnlyList<SlotEntry>? withBoth = null;
        var taken = new List<bool>();
        long? floor = null;

        var config = new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Hosts = new HostsConfig
            {
                Local = new LocalHostConfig { Admission = declared ? null : admission },
                Ssh = { [HostName] = new SshHostConfig { RepositoryPath = HostTree, Admission = declared ? admission : null } },
            },
            Legs = { ["arm"] = new LegConfig { Os = harness.Platform.PlatformKey, Processor = harness.Platform.Processor, Config = "debug", Ssh = HostName } },
        };

        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true, Here: HostId.Ssh(HostName)) { Workload = Sweep },
            workAsync: async (work, token) =>
            {
                using var first = await work.AdmitUnit(new UnitAdmission("first-arm"), token);
                using var second = await work.AdmitUnit(new UnitAdmission("second-arm", Settle: false), token);

                taken.AddRange([first is not null, second is not null]);
                withBoth = AdmissionKit.Read(record);
                floor = work.Leg.Floor?.Bytes;

                return new LegEntry { Leg = work.Leg.Name, Verdict = LegVerdict.Passed };
            });

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal([declared, declared], taken);
        Assert.Equal(declared ? 2L << 30 : null, floor);
        Assert.Equal(declared ? ["arm/first-arm", "arm/second-arm"] : [], withBoth!.Select(entry => entry.Leg));
        Assert.Empty(AdmissionKit.Read(record));
    }

    /// <summary>
    /// A command keyed apart - a sweep, whose work never touches the leg's tree - takes the lock its request chooses
    /// instead of the build's: a build of the same leg holding its variant never keeps it off, and another run holding
    /// the chosen key does, naming it.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARequestsOwnLock_ReplacesTheBuildsLock(bool sweepHeld)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var runLock = new RunLock(harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord);
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var config = OneLeg(harness);
        var variant = VariantKey.For(config, config.Legs["native"], harness.Platform.PlatformKey);

        var build = PlacedLeg.BuildLock(HostId.Local, temp.Path, variant, RunId.New(), "build");
        var sweep = MutationWorkers.SweepLock(HostId.Local, temp.Path, variant, RunId.New(), "check-mutations");

        await using var held = await runLock.AcquireAsync(layout, sweepHeld ? sweep : build, TestContext.Current.CancellationToken);

        var verdicts = await RunAsync(
            temp,
            harness,
            config,
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = Sweep, Lock = MutationWorkers.SweepLock },
            runLock);

        Assert.Equal(sweepHeld ? "refused-locked" : "passed", verdicts["native"].Verdict);

        if (sweepHeld)
        {
            Assert.Contains(held.Entry.Holder.RunId, verdicts["native"].Detail, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// A record of the machine's heavy legs that cannot be read refuses the run, naming it: never a leg reported
    /// not-admitted as though the machine were busy, and never one started as though it were free.
    /// </summary>
    [Fact]
    public async Task ARecordOfTheHeavyLegsThatCannotBeRead_RefusesTheRun()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var record = AdmissionRecord(temp);
        var ran = false;

        Directory.CreateDirectory(Path.GetDirectoryName(record)!);
        File.WriteAllText(record, "not a record");

        var outcome = await OutcomeAsync(
            temp,
            harness,
            Admitting(OneLeg(harness), defaults: new AdmissionSettings { HeavyLegs = 1 }),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = Heavy },
            ran: _ => ran = true);

        Assert.Equal(HarnessExit.Refused, outcome.ExitCode);
        Assert.Contains(Path.GetFullPath(record), outcome.Message, StringComparison.Ordinal);
        Assert.False(ran);
    }

    /// <summary>
    /// A file edited after the run began never reaches a host's copy as the run's tree. The run reads the tree before
    /// any leg's work, and the copy is made from that reading: an edit put back before the sync came round leaves no
    /// trace there, and one the file still holds when it is to be carried makes the legs on that copy inputs-moved,
    /// with nothing of them run. The edit is made by this machine's leg, which runs first, so a tree read as each sync
    /// came round rather than as the run began would have carried it.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AFileEditedAfterTheRunBegan_NeverReachesAHostsCopyAsTheRunsTree(bool leftEdited)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var copy = SyncKit.CopyPath(temp);
        var source = Path.Combine(temp.Path, "src", "a.c");
        string? tested = null;

        Directory.CreateDirectory(Path.GetDirectoryName(source)!);
        await File.WriteAllTextAsync(source, "a\n", token);

        // A leg here and one on the host, one leg at a time, this machine's first.
        var config = new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Defaults = new HarnessDefaults { MaxParallelLegsTotal = 1 },
            Hosts = new HostsConfig { Ssh = { [HostName] = new SshHostConfig { RepositoryPath = copy } } },
            Legs =
            {
                ["a-here"] = HostDoubles.Leg(harness.Platform.PlatformKey, harness.Platform.Processor),
                ["b-arm"] = new LegConfig { Os = "linux", Processor = "arm64", Config = "debug", Ssh = HostName },
            },
        };

        await harness.InitializeHarnessAsync(temp.Path, token, config);
        await harness.CommitAllAsync(temp.Path, "initial", token);

        var transports = Substitute.For<ISyncTransportFactory>();
        transports.For(Arg.Any<HostReport>())
            .Returns(call => new RecordingTransport(SyncKit.Transport(harness), reports: call.Arg<HostReport>().Host));

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            tested = File.ReadAllText(Path.Combine(copy, "src", "a.c"));
            ScriptedHostCommands.Answer(command, """{"legs": [{"leg": "b-arm", "verdict": "passed", "durationSeconds": 1, "commandSeconds": 1}]}""");

            return HostResults.Finished(command, 0);
        });

        try
        {
            // An edit of the same size, as a flipped operator is.
            var outcome = await OutcomeAsync(
                temp,
                harness,
                config,
                SshAndLocal(harness),
                new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.Copy },
                sync: SyncKit.Service(harness, loader: HostDoubles.Loader(config, temp.Path, temp.Path), transports: transports),
                work: leg =>
                {
                    File.WriteAllText(source, "A\n");

                    if (!leftEdited)
                    {
                        File.WriteAllText(source, "a\n");
                    }

                    return new LegEntry { Leg = leg.Leg.Name, Verdict = LegVerdict.Passed };
                },
                hosts: hosts,
                transports: transports);

            var legs = Verdicts(outcome);

            Assert.Equal("passed", legs["a-here"].Verdict);

            if (leftEdited)
            {
                Assert.Equal("inputs-moved", legs["b-arm"].Verdict);
                Assert.Equal(SyncKit.Moved(HostId.Ssh(HostName), "src/a.c", "changed", copy), legs["b-arm"].Detail);
                Assert.Null(tested);
            }
            else
            {
                Assert.Equal("passed", legs["b-arm"].Verdict);
                Assert.Equal("a\n", tested);
            }
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// A tree that moved stops the copy it reached, and that one alone: another host's copy of the same tree, made once
    /// the file held what was read again, is the tree the run began with, and its leg runs; so does this machine's.
    /// </summary>
    [Fact]
    public async Task ATreeThatMoved_StopsOnlyTheCopyItReached()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var source = Path.Combine(temp.Path, "src", "a.c");
        var tested = new Dictionary<string, string>(StringComparer.Ordinal);
        var copies = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["pi"] = SyncKit.CopyPath(temp),
            ["pj"] = SyncKit.CopyPath(temp),
        };

        Directory.CreateDirectory(Path.GetDirectoryName(source)!);
        await File.WriteAllTextAsync(source, "a\n", token);

        var config = new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Defaults = new HarnessDefaults { MaxParallelLegsTotal = 1 },
            Hosts = new HostsConfig
            {
                Ssh =
                {
                    ["pi"] = new SshHostConfig { RepositoryPath = copies["pi"] },
                    ["pj"] = new SshHostConfig { RepositoryPath = copies["pj"] },
                },
            },
            Legs =
            {
                ["a-here"] = HostDoubles.Leg(harness.Platform.PlatformKey, harness.Platform.Processor),
                ["b-pi"] = new LegConfig { Os = "linux", Processor = "arm64", Config = "debug", Ssh = "pi" },
                ["c-pj"] = new LegConfig { Os = "linux", Processor = "arm64", Config = "debug", Ssh = "pj" },
            },
        };

        await harness.InitializeHarnessAsync(temp.Path, token, config);
        await harness.CommitAllAsync(temp.Path, "initial", token);

        // The edit is there as pi's copy is made, and gone again by pj's.
        var transports = Substitute.For<ISyncTransportFactory>();
        transports.For(Arg.Any<HostReport>()).Returns(call =>
        {
            var host = call.Arg<HostReport>().Host;
            File.WriteAllText(source, host.Name == "pi" ? "A\n" : "a\n");

            return new RecordingTransport(SyncKit.Transport(harness), reports: host);
        });

        var hosts = new ScriptedHostCommands((connection, command) =>
        {
            var leg = connection.Host.Name == "pi" ? "b-pi" : "c-pj";
            tested[leg] = File.ReadAllText(Path.Combine(copies[connection.Host.Name], "src", "a.c"));
            ScriptedHostCommands.Answer(command, $$"""{"legs": [{"leg": "{{leg}}", "verdict": "passed", "durationSeconds": 1, "commandSeconds": 1}]}""");

            return HostResults.Finished(command, 0);
        });

        try
        {
            var outcome = await OutcomeAsync(
                temp,
                harness,
                config,
                SshAndLocal(harness),
                new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.Copy },
                sync: SyncKit.Service(harness, loader: HostDoubles.Loader(config, temp.Path, temp.Path), transports: transports),
                hosts: hosts,
                transports: transports);

            var legs = Verdicts(outcome);

            Assert.Equal("passed", legs["a-here"].Verdict);
            Assert.Equal("inputs-moved", legs["b-pi"].Verdict);
            Assert.Equal("passed", legs["c-pj"].Verdict);
            Assert.Equal(new Dictionary<string, string>(StringComparer.Ordinal) { ["c-pj"] = "a\n" }, tested);
        }
        finally
        {
            foreach (var copy in copies.Values)
            {
                SyncKit.DeleteIfPresent(copy);
            }
        }
    }

    /// <summary>
    /// A leg sent to a host is recorded here, with its copy, its tree and its variant, so a build there can be told once no leg names the
    /// variant; and once the legs are over, a build of a variant no leg names in the tree they worked in is told and left, with a person's file in it.
    /// </summary>
    [Fact]
    public async Task ALegOnAHost_IsRecorded_AndABuildNoLegNamesInTheTree_IsToldAfterTheLegs_AndLeft()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var here = HostDoubles.Leg(harness.Platform.PlatformKey, harness.Platform.Processor);
        var config = new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Hosts = new HostsConfig { Ssh = { ["pi"] = new SshHostConfig { RepositoryPath = "/srv/app" } } },
            Legs = { ["a-here"] = here, ["b-pi"] = new LegConfig { Os = "linux", Processor = "arm64", Config = "debug", Ssh = "pi" } },
        };

        await harness.InitializeHarnessAsync(temp.Path, token, config);

        string Build(string variant)
        {
            var file = temp.WriteFile(Path.Combine(VariantKey.BuildRootName, variant, BuildRecord.FileName), $"clean\n{variant}\n");

            File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddDays(-3));
            return Path.GetDirectoryName(file)!;
        }

        var (unnamed, named) = (Build("arm64-gcc-release"), Build(VariantKey.For(config, here, here.Os).DirectoryName));
        var mine = Path.Combine(unnamed, "notes.txt");
        File.WriteAllText(mine, "mine\n");
        File.SetLastWriteTimeUtc(mine, DateTime.UtcNow.AddDays(-30));
        var sent = new HostVariantRecord(harness.FileSystem);
        var loader = HostDoubles.Loader(config, temp.Path, temp.Path);
        var hosts = new ScriptedHostCommands((_, command) =>
        {
            ScriptedHostCommands.Answer(command, """{"legs": [{"leg": "b-pi", "verdict": "passed", "durationSeconds": 1, "commandSeconds": 1}]}""");
            return HostResults.Finished(command, 0);
        });
        var unused = new UnusedVariants(
            loader,
            new KnownTrees(),
            new BuildsSpace(harness.FileSystem, harness.RunLock, new RepositoryLoss(harness.GitClient, harness.FileSystem, harness.Platform, harness.Output), TimeProvider.System),
            new KeptCopiesSpace(harness.LocalTransport, harness.RunLock, harness.FileSystem, new RepositoryLoss(harness.GitClient, harness.FileSystem, harness.Platform, harness.Output), harness.Output, harness.Identity),
            sent,
            new HostCopyRecord(harness.FileSystem, harness.Platform.PathComparison),
            new SyncedCopiesSpace(harness.LocalTransport, harness.FileSystem),
            new HostPlaces(harness.FileSystem, harness.Platform),
            harness.FileSystem,
            SshAndLocal(harness),
            hosts,
            harness.Output,
            TimeProvider.System);

        var outcome = await OutcomeAsync(
            temp, harness, config, SshAndLocal(harness), new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.Copy }, hosts: hosts, unused: unused, sent: sent);

        Assert.All(Verdicts(outcome).Values, leg => Assert.Equal("passed", leg.Verdict));
        var recorded = Assert.Single(sent.All(new HarnessLayout(temp.Path, temp.Path))).Variant;
        Assert.Equal(("ssh pi", "/srv/app", "arm64-none-debug"), (recorded.Host, recorded.Path, recorded.Variant));
        Assert.Equal([true, true], new[] { mine, named }.Select(Path.Exists));
        var said = harness.StandardOutput.ToString() + harness.StandardError;
        Assert.Contains("1 build(s) no leg uses any more, not counted; 'dssharness free-disk' shows them", said, StringComparison.Ordinal);
        Assert.DoesNotContain(unnamed, said, StringComparison.Ordinal);
    }

    /// <summary>What a test's staged copies hold: another run's reading, made before this one began.</summary>
    private static CopyReading Staged => new("20260101-000000-0a1b2c3d", "0123456789abcdef0123", 2);

    /// <summary>A leg that builds and tests nothing but is heavy all the same, as a runner saying so makes it.</summary>
    private static LegWorkload Heavy => new(Build: false, Test: false, []) { DeclaredHeavy = true };

    /// <summary>What a sweep of mutation arms has each leg do: build, in workers of its own, admitting each arm alone.</summary>
    private static LegWorkload Sweep => LegWorkload.BuildOnly with { AdmitsEachUnit = true };

    /// <summary>The record of the heavy legs a test's admission keeps: never this machine's own.</summary>
    private static string AdmissionRecord(TempDirectory temp) => temp.Combine("state", "admission.json");

    /// <summary>A hold of the tree that counts its letting go before it lets the hold it wraps go.</summary>
    private sealed class CountedLetGo(IDisposable? held, Action counted) : IDisposable
    {
        public void Dispose()
        {
            counted();
            held?.Dispose();
        }
    }

    /// <summary>
    /// Whether a fold of <paramref name="tree"/> - another holder of its write lock - takes the lock at once, as this moment
    /// finds it: taken, and let go at once, or held off by a holder.
    /// </summary>
    private static string FoldsTake(string tree)
    {
        using var hold = MachineWideMutex.TryHold(MainTreeWriteLock.NameFor(tree), "a test's fold");

        return hold is null ? "held off" : "taken";
    }

    /// <summary><paramref name="config"/> with admission declared under defaults, or under hosts.local.</summary>
    private static HarnessConfig Admitting(HarnessConfig config, AdmissionSettings? defaults = null, AdmissionSettings? local = null) => new()
    {
        BuildConfigs = config.BuildConfigs,
        Legs = config.Legs,
        Defaults = new HarnessDefaults { Admission = defaults },
        Hosts = new HostsConfig { Local = new LocalHostConfig { Admission = local }, Ssh = config.Hosts.Ssh, Wsl = config.Hosts.Wsl },
    };

    /// <summary>
    /// The PATH <see cref="MsvcLeg"/>'s machine's own env sets: a whole path on the system the suite runs on, so a walk of the
    /// PATH the environment is set up over looks in it there (ScriptedVisualStudio.ShellPath), holding none of the programs a
    /// row asks for.
    /// </summary>
    private static readonly string HostTools = OperatingSystem.IsWindows() ? @"D:\tools" : "/absent/tools";

    /// <summary>
    /// A Windows leg built with msvc, whose toolchain names the Visual Studio environment, on a
    /// machine whose own env declares a compiler cache - and a PATH, unless <paramref name="hostSetsPath"/>
    /// says it declares none.
    /// </summary>
    private static HarnessConfig MsvcLeg(bool hostSetsPath = true) => new()
    {
        BuildConfigs = { ["debug"] = new BuildConfiguration() },
        Projects = { new ProjectConfig { Name = "app", Type = "cmake", Path = "." } },
        DeveloperEnvironments = { ["vs"] = new DeveloperEnvironmentConfig { Kind = DeveloperEnvironmentKinds.VisualStudio } },
        Toolchains =
        {
            ["msvc"] = new ToolchainConfig { Platforms = ["windows"], Env = { ["CC"] = "cl" }, DeveloperEnvironment = "vs" },
        },
        Hosts = new HostsConfig
        {
            Local = new LocalHostConfig
            {
                Env = hostSetsPath
                    ? new() { ["Path"] = HostTools, ["CCACHE_DIR"] = @"D:\cache" }
                    : new() { ["CCACHE_DIR"] = @"D:\cache" },
            },
        },
        Legs = { ["native"] = new LegConfig { Os = "windows", Processor = "x86_64", Config = "debug", Toolchain = "msvc" } },
    };

    /// <summary>This machine as a Windows x86_64 one, where the survey finds <paramref name="visualStudio"/>.</summary>
    private static RecordingInspector WindowsHere(ScriptedVisualStudio visualStudio) => new(host => new HostReport
    {
        Host = host,
        Os = "windows",
        Processor = "x86_64",
        DeveloperEnvironments = new Dictionary<string, DeveloperEnvironmentCheck>(StringComparer.OrdinalIgnoreCase) { ["vs"] = visualStudio.Found },
    });

    /// <summary>
    /// Developer environments that must never be set up: a test that declares none has no business
    /// reaching Visual Studio.
    /// </summary>
    private static DeveloperEnvironmentProvider NoDeveloperEnvironment(HarnessFactory harness)
    {
        var processes = Substitute.For<IProcessRunner>();
        processes.RunAsync(Arg.Any<ProcessRequest>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("This test declares no developer environment, so none is set up."));

        return new DeveloperEnvironmentProvider(harness.Platform, processes, harness.FileSystem, harness.Output);
    }

    /// <summary>
    /// A leg sent here again after the host restarted under its run before - mid-build, as the machine that sent it found -
    /// has its build directory cleared before its build begins again: an object a build cut short was writing may look
    /// newer than its source. Its line of progress says so, with what was removed, or that nothing was there to clear. A
    /// leg sent again with no restart - its run's keeper ended on the same boot - keeps the directory as a stopped build
    /// leaves it, and says nothing of it.
    /// </summary>
    [Fact]
    public async Task ALegSentAgainAfterItsHostRestarted_HasItsBuildDirectoryClearedFirst_AndSaysSo()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var found = new List<bool>();
        string? built = null;

        foreach (var clears in (bool[])[true, false, true])
        {
            await SentAgainAsync(temp, harness, clears, directory =>
            {
                var stale = Path.Combine(directory, "stale.o");

                built = directory;
                found.Add(File.Exists(stale));
                Directory.CreateDirectory(directory);
                File.WriteAllText(stale, "stale");
            });
        }

        Assert.Equal([false, true, false], found);
        Assert.Equal(
            [
                $"{RestartedUnder}, and its build directory '{built}' is not there: nothing is cleared",
                $"{RestartedUnder}, so its build directory '{built}' is cleared before the build begins again: 5 bytes removed",
            ],
            SaidOfARestart(harness));
    }

    /// <summary>
    /// A leg's build directory that is a link is never cleared after its host restarted - what it holds is wherever it points,
    /// which no clear of this leg's is to reach - and its line of progress says so.
    /// </summary>
    [Fact]
    public async Task ALinkedBuildDirectory_IsKeptAfterItsHostRestarted_AndSaysSo()
    {
        using var temp = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var harness = new HarnessFactory();
        var kept = Path.Combine(elsewhere.Path, "kept.o");
        string? built = null;

        // The first run says where the leg builds; the build directory is then a link to what is elsewhere.
        await SentAgainAsync(temp, harness, clears: false, directory => built = directory);
        File.WriteAllText(kept, "kept");
        Directory.CreateDirectory(Path.GetDirectoryName(built!)!);
        TestLinks.DirectoryLink(built!, elsewhere.Path);

        await SentAgainAsync(temp, harness, clears: true, _ => { });

        Assert.True(File.Exists(kept));
        Assert.Equal(
            [$"{RestartedUnder}, and its build directory '{built}' is a link, so nothing of it is cleared: what it holds is wherever it points"],
            SaidOfARestart(harness));
    }

    /// <summary>
    /// A build directory that cannot be cleared after its host restarted ends the leg before its build, in the system's words:
    /// nothing is built on what a build cut short may have left there. A file failure the harness met in the leg's own
    /// place (KnownCauses.InALegsPlace), it ends the leg file-failed, whose code is 16, read through the one reading of a
    /// leg's end (Verdicts.ForFailure) - never failed, which is a wrapped command's, nor poisoned as a defect of this tool's.
    /// </summary>
    [Fact]
    public async Task ABuildDirectoryThatCannotBeCleared_EndsTheLegFileFailedBeforeItsBuild_NeverPoisoned()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        string? built = null;
        var worked = false;

        await SentAgainAsync(temp, harness, clears: false, directory =>
        {
            built = directory;
            Directory.CreateDirectory(directory);
        });

        var outcome = await OutcomeAsync(
            temp,
            harness,
            OneLeg(harness),
            SshAndLocal(harness),
            SentHere(temp),
            origin: SentAfterARestart(restarted: true),
            fileSystem: new HeldOpen(harness.FileSystem, built!),
            work: work =>
            {
                worked = true;
                return new LegEntry { Leg = work.Leg.Name, Verdict = LegVerdict.Passed };
            });

        Assert.False(worked);
        Assert.Equal(
            (
                "file-failed",
                $"the host restarted under the run of this leg before this one, and its build directory '{built}' could not be cleared "
                + "before the build began again, so nothing was built on what a build cut short may have left: it is held open."),
            Verdicts(outcome)["native"]);
        Assert.Equal(HarnessExit.FileFailed, outcome.ExitCode);
    }

    /// <summary>
    /// A build directory that cannot be looked at after its host restarted ends the leg before its build as one that cannot
    /// be cleared does, in the system's words: never said not to be there, its build going on over what a build cut short
    /// may have left.
    /// </summary>
    [Fact]
    public async Task ABuildDirectoryThatCannotBeLookedAt_AfterItsHostRestarted_EndsTheLegBeforeItsBuild()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        string? built = null;
        var worked = false;

        await SentAgainAsync(temp, harness, clears: false, directory =>
        {
            built = directory;
            Directory.CreateDirectory(directory);
        });

        var outcome = await OutcomeAsync(
            temp,
            harness,
            OneLeg(harness),
            SshAndLocal(harness),
            SentHere(temp),
            origin: SentAfterARestart(restarted: true),
            fileSystem: new UnlookedAt(harness.FileSystem, built!),
            work: work =>
            {
                worked = true;
                return new LegEntry { Leg = work.Leg.Name, Verdict = LegVerdict.Passed };
            });

        Assert.False(worked);
        Assert.Equal(
            (
                "file-failed",
                $"the host restarted under the run of this leg before this one, and its build directory '{built}' could not be cleared "
                + $"before the build began again, so nothing was built on what a build cut short may have left: {UnlookedAt.Why}."),
            Verdicts(outcome)["native"]);
        Assert.Equal(HarnessExit.FileFailed, outcome.ExitCode);
    }

    /// <summary>The real file system, except that <paramref name="directory"/> cannot be measured, let alone removed: something holds it open.</summary>
    private sealed class HeldOpen(IFileSystem inner, string directory) : PassThroughFileSystem(inner)
    {
        public override long DirectorySize(string path)
            => string.Equals(path, directory, StringComparison.Ordinal) ? throw new IOException("it is held open.") : base.DirectorySize(path);
    }

    /// <summary>How a leg's line of progress begins where the host restarted under its run before.</summary>
    private const string RestartedUnder = "test: native: the host restarted under the run of this leg before this one";

    /// <summary>
    /// Runs <see cref="OneLeg"/> here, in its tree, as an ssh host's leg its machine sent - after the host restarted under
    /// its run before where <paramref name="clears"/> - handing <paramref name="atWork"/> its build directory as its work
    /// begins; the leg passes.
    /// </summary>
    private static async Task SentAgainAsync(TempDirectory temp, HarnessFactory harness, bool clears, Action<string> atWork)
    {
        var outcome = await OutcomeAsync(
            temp,
            harness,
            OneLeg(harness),
            SshAndLocal(harness),
            SentHere(temp),
            origin: SentAfterARestart(clears),
            work: work =>
            {
                atWork(work.Leg.BuildDirectory);
                return new LegEntry { Leg = work.Leg.Name, Verdict = LegVerdict.Passed };
            });

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
    }

    /// <summary>A leg's run here as the ssh host a machine sent it to.</summary>
    private static LegRunRequest SentHere(TempDirectory temp)
        => new(temp.Path, null, Json: true, Here: HostId.Ssh(HostName)) { Workload = LegWorkload.BuildOnly };

    /// <summary>What a run here was sent by: a machine that found its run before gone, after the host restarted where <paramref name="restarted"/>.</summary>
    private static CommandOrigin SentAfterARestart(bool restarted)
        => CommandOrigin.Served(Dispatch.Of(new HostAgentRequest { Kind = HostAgentRequestKind.Run, ClearBuildDirectory = restarted }));

    /// <summary>Every line <paramref name="harness"/> printed of a leg's build directory after its host restarted, in order.</summary>
    private static string[] SaidOfARestart(HarnessFactory harness)
        => [.. (harness.StandardOutput.ToString() + harness.StandardError.ToString())
            .Split('\n')
            .Select(line => line.TrimEnd('\r'))
            .Where(line => line.StartsWith(RestartedUnder, StringComparison.Ordinal))];

    /// <summary>A leg on this machine.</summary>
    private static HarnessConfig OneLeg(HarnessFactory harness) => new()
    {
        BuildConfigs = { ["debug"] = new BuildConfiguration() },
        Legs = { ["native"] = HostDoubles.Leg(harness.Platform.PlatformKey, harness.Platform.Processor) },
    };

    /// <summary>The run directory an outcome names, read the way its caller reads it.</summary>
    /// <remarks>The text names it, of several legs on a line of its own, of one within the line the run ends on.</remarks>
    private static string RunDirectoryOf(CommandOutcome outcome, bool json, string root = "")
    {
        if (json)
        {
            using var document = JsonDocument.Parse(Assert.Single(outcome.Data));
            return document.RootElement.GetProperty("runDirectory").GetString()!;
        }

        // A message may name a path of its own beside that line, as one that refuses a log another run owns does.
        var named = (outcome.Details ?? []).SingleOrDefault(line => line.StartsWith("logs: ", StringComparison.Ordinal)) ?? outcome.Message;
        Assert.Contains(".harness-config", named, StringComparison.Ordinal);
        var words = named[named.IndexOf(".harness-config", StringComparison.Ordinal)..].Split('/', '\\');

        // Whole where it is named whole, as the text of a command typed elsewhere names it, and else below the tree's top.
        var above = named[..named.IndexOf(".harness-config", StringComparison.Ordinal)];
        var start = above.LastIndexOf(' ') + 1;

        return Path.Combine(root, above[start..], words[0], words[1], words[2]);
    }

    /// <summary>The real file system, except that every log path reads as owned by a run on another machine.</summary>
    private sealed class LogsOwnedElsewhere(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        private static readonly string Owner = JsonSerializer.Serialize(
            new LogOwner("another-machine", 4242, "20260101-000000-00000000", DateTimeOffset.UnixEpoch),
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });

        public override bool FileExists(string path)
            => path.EndsWith(LogOwnership.OwnerSuffix, StringComparison.Ordinal) || base.FileExists(path);

        public override PathKind KindOf(string path)
            => path.EndsWith(LogOwnership.OwnerSuffix, StringComparison.Ordinal) ? PathKind.File : base.KindOf(path);

        public override Stream OpenRead(string path)
            => path.EndsWith(LogOwnership.OwnerSuffix, StringComparison.Ordinal) ? Reading(Owner) : base.OpenRead(path);
    }

    /// <summary>
    /// A run asked to set up brings each set-up its leg's work names up before that work starts, in the order named, at
    /// the root of the tree the leg works in, and down after it in the reverse order; each line runs as a phase of the
    /// leg, its log among the leg's records, and the leg's line and document say what it did with each.
    /// </summary>
    [Fact]
    public async Task ARunAskedToSetUp_BringsEachUpBeforeTheWork_AndDownAfterIt_InReverse()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        var config = SetUpConfig(harness, ("a", SetUpScripts.SetUp("a")), ("b", SetUpScripts.SetUp("b")));
        var (setUps, holds) = SetUpsFor(harness, state);
        IReadOnlyList<string>? duringWork = null;
        IReadOnlyList<SetUpPhase>? heldDuringWork = null;

        SetUpScripts.Write(temp.Path);

        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, ["native"], Json: true) { Workload = SetUpWorkload("a", "b") with { SetUp = true } },
            work: leg =>
            {
                duringWork = SetUpScripts.Logged(temp.Path);
                heldDuringWork = [.. holds.HeldOn("a", temp.Path).Concat(holds.HeldOn("b", temp.Path)).Select(hold => hold.Phase)];
                return new LegEntry { Leg = leg.Leg.Name, Verdict = LegVerdict.Passed };
            },
            setUps: setUps);

        Assert.True(HarnessExit.Success == outcome.ExitCode, $"the run ended {outcome.ExitCode}: {outcome.Message}");
        Assert.Equal<string>(["up-a", "up-b"], duringWork!);

        // Up while the work runs, so another leg finding it joins rather than waits.
        Assert.Equal([SetUpPhase.Standing, SetUpPhase.Standing], heldDuringWork!);
        Assert.Equal<string>(["up-a", "up-b", "down-b", "down-a"], SetUpScripts.Logged(temp.Path));
        Assert.Equal(
            [("a", "brought-up", "brought-down"), ("b", "brought-up", "brought-down")],
            SetUpFacts(outcome));
        Assert.Contains("test: native: bringing set-up 'a' up", harness.StandardOutput.ToString() + harness.StandardError.ToString(), StringComparison.Ordinal);
        Assert.Single(Directory.EnumerateFiles(Path.Combine(temp.Path, ".harness-config"), "set-up b down.log", SearchOption.AllDirectories));
    }

    /// <summary>
    /// A set-up's up command is left running on purpose - what it brings up is shared, held across runs, and ended by its
    /// down commands - so it is not bound to the process running the leg; its down command is, as every other phase is.
    /// </summary>
    [Fact]
    public async Task ASetUpsUpLine_IsLeftRunning_AndItsDownLineIsBound()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        var seen = new RequestsSeen(harness.ProcessRunner);

        SetUpScripts.Write(temp.Path);

        var outcome = await OutcomeAsync(
            temp,
            harness,
            SetUpConfig(harness, ("a", SetUpScripts.SetUp("a"))),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, ["native"], Json: true) { Workload = SetUpWorkload("a") with { SetUp = true } },
            setUps: SetUpsFor(harness, state, phases: seen).SetUps);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal<string>(["up-a", "down-a"], SetUpScripts.Logged(temp.Path));
        Assert.Equal(
            [("up-a", false), ("down-a", true)],
            seen.Seen.Select(request => (request.Arguments.First(argument => argument.EndsWith("-a", StringComparison.Ordinal)), request.Bound)));
    }

    /// <summary>
    /// Where a leg's work is held inside the isolation under required, a set-up's commands - run outside it - read nothing the
    /// agents wrote: one that names a place in the tree fails the leg - a refusal, never a skip - before any set-up comes up, nothing of it run, saying
    /// what a command that needs the tree does instead; one of a declared program the user keeps outside every tree, found
    /// where the machine's survey searches for programs, that names none runs from the empty directory the leg's isolation
    /// made outside every tree - never in the tree, nor in the leg's records, which lie in it, nor where its program is.
    /// </summary>
    [Fact]
    public async Task UnderRequired_ASetUpLineReadingTheTree_FailsTheLeg_AndOneThatReadsNoneRunsOutsideEveryTree()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        using var outside = new TempDirectory();
        var harness = new HarnessFactory();
        var isolation = new LegIsolationAnswer(new ExecutionIsolation(IsolatedExecution.Legs, AgentIsolationMode.Required, new PassThroughMechanism(), IsolationProfile.Nothing, null, null) { Outside = outside.Path });
        var ran = false;

        SetUpScripts.Write(temp.Path);

        var skipped = Verdicts(await OutcomeAsync(
            temp,
            harness,
            SetUpConfig(harness, ("a", SetUpScripts.SetUp("a"))),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, ["native"], Json: true) { Workload = SetUpWorkload("a") with { SetUp = true }, Isolation = isolation },
            work: leg =>
            {
                ran = true;
                return new LegEntry { Leg = leg.Leg.Name, Verdict = LegVerdict.Passed };
            },
            setUps: SetUpsFor(harness, state).SetUps));

        var script = OperatingSystem.IsWindows() ? "scripts/mark.cmd" : "scripts/mark.sh";

        Assert.False(ran);
        Assert.Empty(SetUpScripts.Logged(temp.Path));
        Assert.Equal(
            ("failed", $"set-up 'a' up command [\"{script}\", \"up-a\", \"0\"] names '{Path.GetFullPath(script, temp.Path)}', a place in '{temp.Path}', which the agents "
                + "wrote, and a set-up's commands run outside the operating system's isolation, which agentPolicy.isolation \"required\" holds the leg's work in - each from "
                + "an empty directory outside every tree, reading nothing the agents wrote; nothing of the leg was run: keep what the command reads outside the trees and "
                + "name it by its whole path, or bring what it serves up by hand"),
            skipped["native"]);

        // The user's own script, in a directory of its own outside every tree - never the confinement's, which starts empty -
        // declared as a tool and found by its name where the machine's survey searches for programs.
        using var programs = new TempDirectory();
        SetUpScripts.Write(programs.Path);
        var found = new RecordingInspector(host => host.Kind == HostKind.Local
            ? new HostReport { Host = host, Os = harness.Platform.PlatformKey, Processor = harness.Platform.Processor, ProgramDirectories = new ProgramDirectories([], [programs.Combine("scripts")]) }
            : new HostReport { Host = host, Os = "linux", Processor = "arm64", Session = Session(host) });
        var config = SetUpConfig(harness, ("b", new SetUpConfig { Up = MarkByName("up-b"), Down = MarkByName("down-b") }));
        config.Tools.Add(new ToolConfig { Name = MarkTool });

        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
            found,
            new LegRunRequest(temp.Path, ["native"], Json: true) { Workload = SetUpWorkload("b") with { SetUp = true }, Isolation = isolation },
            setUps: SetUpsFor(harness, state).SetUps);

        Assert.True(HarnessExit.Success == outcome.ExitCode, $"the run ended {outcome.ExitCode}: {outcome.Message}");
        Assert.Equal([("b", "brought-up", "brought-down")], SetUpFacts(outcome));
        Assert.Equal<string>(["up-b", "down-b"], SetUpScripts.Logged(outside.Path));
        Assert.Empty(SetUpScripts.Logged(temp.Path));
        Assert.Empty(SetUpScripts.Logged(programs.Path));
        Assert.Empty(SetUpScripts.Logged(programs.Combine("scripts")));
        Assert.Empty(SetUpScripts.Logged(Path.Combine(RunDirectoryOf(outcome, json: true), "native")));
    }

    /// <summary>
    /// Under required, a set-up's command is read in the environment its process starts with, as the runner the set-ups'
    /// commands start by reads it (IProcessRunner.Sees, LegSetUps.Sees): a pnpm run whose process inherits
    /// pnpm_config_verify_deps_before_run set to install is read as the install pnpm's check may run first for that, which
    /// seeks a workspace above the empty directory outside every tree no commit tells, and fails the leg before any set-up
    /// comes up, nothing of it run. Red where the confinement reads the environment otherwise than that runner, which then
    /// says the check installs by default.
    /// </summary>
    [Fact]
    public async Task UnderRequired_ASetUpLine_IsReadInTheEnvironmentTheRunnerItStartsByGivesIt()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        using var outside = new TempDirectory();
        var harness = new HarnessFactory();
        var isolation = new LegIsolationAnswer(new ExecutionIsolation(IsolatedExecution.Legs, AgentIsolationMode.Required, new PassThroughMechanism(), IsolationProfile.Nothing, null, null) { Outside = outside.Path });
        var pnpm = SetUpLine.Of("pnpm", "run", "up");
        var config = SetUpConfig(harness, ("a", new SetUpConfig { Up = pnpm, Down = pnpm }));
        config.Tools.Add(new ToolConfig { Name = "pnpm" });
        var ran = false;

        var verdicts = Verdicts(await OutcomeAsync(
            temp,
            harness,
            config,
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, ["native"], Json: true) { Workload = SetUpWorkload("a") with { SetUp = true }, Isolation = isolation },
            work: leg =>
            {
                ran = true;
                return new LegEntry { Leg = leg.Leg.Name, Verdict = LegVerdict.Passed };
            },
            setUps: SetUpsFor(harness, state, phases: new Inheriting(harness.ProcessRunner, "pnpm_config_verify_deps_before_run", "install")).SetUps));

        // The variable said as the environment spells it (the one it inherits); both spellings to set, where the system tells
        // the two apart, and where it does not they are one, said by the first pnpm asks.
        const string Held = "pnpm_config_verify_deps_before_run";
        var quieting = EnvironmentVariables.NamesOnNamed(harness.Platform.PlatformKey) == StringComparison.Ordinal
            ? "PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN and pnpm_config_verify_deps_before_run each"
            : "PNPM_CONFIG_VERIFY_DEPS_BEFORE_RUN";

        Assert.False(ran);
        Assert.Equal(
            ("failed", "set-up 'a' up command [\"pnpm\", \"run\", \"up\"] runs 'pnpm', whose check of the project's dependencies before 'run' may install them "
                + $"first (its {Held} is 'install'), as a command that runs 'pnpm', which runs its command in each package of the "
                + "workspace its nearest pnpm-workspace.yaml above the "
                + $"directory it reads its words in makes, given 'install', and it reads them in '{outside.Path}', outside the tree '{temp.Path}', where no "
                + "commit tells what it finds, so what its words name cannot be told before it runs - give pnpm --ignore-workspace before its command, or "
                + $"start it with {quieting} set to true, false, warn or error, under which pnpm 11.29.0's check installs nothing, "
                + "and a set-up's commands run outside the operating system's isolation, which agentPolicy.isolation \"required\" holds the leg's work in - "
                + "each from an empty directory outside every tree, reading nothing the agents wrote; nothing of the leg was run: keep what the command "
                + "reads outside the trees and name it by its whole path, or bring what it serves up by hand"),
            verdicts["native"]);
    }

    /// <summary>
    /// Under required, a set-up's command whose program is a shell handed its script as a word - sh -c, cmd /c on Windows -
    /// fails the leg before any set-up comes up, nothing of it run: no grammar here reads that script, so what it reads cannot
    /// be told, and it could name any place in the tree the agents wrote. Its marks are written nowhere.
    /// </summary>
    [Fact]
    public async Task UnderRequired_ASetUpCommandWhoseShellIsHandedItsScript_FailsTheLeg_ForWhatTheScriptReadsCannotBeTold()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        using var outside = new TempDirectory();
        var harness = new HarnessFactory();
        var isolation = new LegIsolationAnswer(new ExecutionIsolation(IsolatedExecution.Legs, AgentIsolationMode.Required, new PassThroughMechanism(), IsolationProfile.Nothing, null, null) { Outside = outside.Path });
        var config = SetUpConfig(
            harness,
            ("c", new SetUpConfig
            {
                Up = SetUpLine.Keyed([new("windows", SetUpSequence.Of("cmd", "/c", "echo up-c>>marks.log")), new("all", SetUpSequence.Of("sh", "-c", "echo up-c >> marks.log"))]),
                Down = SetUpLine.Keyed([new("windows", SetUpSequence.Of("cmd", "/c", "echo down-c>>marks.log")), new("all", SetUpSequence.Of("sh", "-c", "echo down-c >> marks.log"))]),
            }));
        config.Tools.Add(new ToolConfig { Name = "cmd" });
        config.Tools.Add(new ToolConfig { Name = "sh" });

        var leg = Verdicts(await OutcomeAsync(
            temp,
            harness,
            config,
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, ["native"], Json: true) { Workload = SetUpWorkload("c") with { SetUp = true }, Isolation = isolation },
            work: _ => throw new InvalidOperationException("the leg's work started after its set-up was refused"),
            setUps: SetUpsFor(harness, state).SetUps))["native"];
        var (command, shell) = OperatingSystem.IsWindows()
            ? ("[\"cmd\", \"/c\", \"echo up-c>>marks.log\"]", $"runs 'cmd', which {ProgramTable.RowOf("cmd")!.Said}")
            : ("[\"sh\", \"-c\", \"echo up-c >> marks.log\"]", $"runs 'sh', which {ProgramTable.RowOf("sh")!.Said}, given '-c'");

        Assert.Equal(
            ("failed", $"set-up 'c' up command {command} {shell}, so what that code reads cannot be told before it runs - give each command it runs as one of "
                + "the set-up's own, its cd as their workingDirectory and its variables as their env, or run a script of your own outside every tree in its "
                + "place, and a set-up's commands run outside the operating system's isolation, which agentPolicy.isolation \"required\" holds the leg's work "
                + "in - each from an empty directory outside every tree, reading nothing the agents wrote; nothing of the leg was run: keep what the command "
                + "reads outside the trees and name it by its whole path, or bring what it serves up by hand"),
            leg);
        Assert.False(File.Exists(outside.Combine("marks.log")));
        Assert.False(File.Exists(temp.Combine("marks.log")));
    }

    /// <summary>
    /// Under required, every command of a set-up is read both ways before any set-up is held or comes up: a later command of
    /// an up list, or a down command, that names a place in the tree fails the leg - a refusal, never a skip - naming that
    /// command, nothing of the leg run, the commands before it never started. Red where the walk reads only a list's first
    /// command, or only the up commands (LegSetUps.Confined).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnderRequired_ALaterOrADownCommandReadingTheTree_FailsTheLeg_BeforeAnythingComesUp(bool down)
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        using var outside = new TempDirectory();
        using var programs = new TempDirectory();
        var harness = new HarnessFactory();
        var isolation = new LegIsolationAnswer(new ExecutionIsolation(IsolatedExecution.Legs, AgentIsolationMode.Required, new PassThroughMechanism(), IsolationProfile.Nothing, null, null) { Outside = outside.Path });
        var found = new RecordingInspector(host => host.Kind == HostKind.Local
            ? new HostReport { Host = host, Os = harness.Platform.PlatformKey, Processor = harness.Platform.Processor, ProgramDirectories = new ProgramDirectories([], [programs.Combine("scripts")]) }
            : new HostReport { Host = host, Os = "linux", Processor = "arm64", Session = Session(host) });
        var (direction, second) = down ? ("down", "down-d2") : ("up", "up-d2");

        // The user's own script, found by its name outside every tree, then the tree's.
        SetUpLine ThenTheTrees(string first) => SetUpLine.Keyed(
        [
            new("windows", SetUpSequence.InOrder([SetUpCommand.Of("mark.cmd", first, "0"), SetUpCommand.Of("scripts/mark.cmd", second, "0")])),
            new("all", SetUpSequence.InOrder([SetUpCommand.Of("mark.sh", first, "0"), SetUpCommand.Of("scripts/mark.sh", second, "0")])),
        ]);

        var config = SetUpConfig(
            harness,
            ("d", down ? new SetUpConfig { Up = MarkByName("up-d"), Down = ThenTheTrees("down-d1") } : new SetUpConfig { Up = ThenTheTrees("up-d1"), Down = MarkByName("down-d") }));
        config.Tools.Add(new ToolConfig { Name = MarkTool });
        SetUpScripts.Write(temp.Path);
        SetUpScripts.Write(programs.Path);

        var leg = Verdicts(await OutcomeAsync(
            temp,
            harness,
            config,
            found,
            new LegRunRequest(temp.Path, ["native"], Json: true) { Workload = SetUpWorkload("d") with { SetUp = true }, Isolation = isolation },
            work: _ => throw new InvalidOperationException("the leg's work started after its set-up was refused"),
            setUps: SetUpsFor(harness, state).SetUps))["native"];
        var script = OperatingSystem.IsWindows() ? "scripts/mark.cmd" : "scripts/mark.sh";

        Assert.Equal(
            ("failed", $"set-up 'd' {direction} command [\"{script}\", \"{second}\", \"0\"] names '{Path.GetFullPath(script, temp.Path)}', a place in '{temp.Path}', which the agents "
                + "wrote, and a set-up's commands run outside the operating system's isolation, which agentPolicy.isolation \"required\" holds the leg's work in - each from "
                + "an empty directory outside every tree, reading nothing the agents wrote; nothing of the leg was run: keep what the command reads outside the trees and "
                + "name it by its whole path, or bring what it serves up by hand"),
            leg);
        Assert.Empty(SetUpScripts.Logged(outside.Path));
        Assert.Empty(SetUpScripts.Logged(temp.Path));
        Assert.Empty(SetUpScripts.Logged(programs.Combine("scripts")));
    }

    /// <summary>
    /// The commands that run the user's own copy of the script with <paramref name="logged"/> and exit 0, its program named
    /// by its name alone, as a declared tool is: the batch file on Windows, the shell script elsewhere.
    /// </summary>
    private static SetUpLine MarkByName(string logged)
        => SetUpLine.Keyed([new("windows", SetUpSequence.Of("mark.cmd", logged, "0")), new("all", SetUpSequence.Of("mark.sh", logged, "0"))]);

    /// <summary>
    /// The name a declared tool gives the script <see cref="MarkByName"/> starts, as the one reading of a program's name
    /// reads the name it is started by (ProgramTable.IsNamed): mark on Windows, whose end .cmd it folds away; mark.sh
    /// elsewhere, an ending that is a name of its own.
    /// </summary>
    private static string MarkTool => OperatingSystem.IsWindows() ? "mark" : "mark.sh";

    /// <summary>
    /// Under required, a set-up's command whose program finds its project where it runs or above it - git's repository, as
    /// Compose's file and npm's package are found - finds none of the agents' from the empty directory outside every tree it
    /// runs from, and the leg's line says where it ran and what a line that needs the tree does instead.
    /// </summary>
    [Fact]
    public async Task UnderRequired_ASetUpLineLookingForItsProjectWhereItRuns_FindsNoneOfTheTrees_AndSaysWhere()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        using var outside = new TempDirectory();
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, TestContext.Current.CancellationToken);
        var isolation = new LegIsolationAnswer(new ExecutionIsolation(IsolatedExecution.Legs, AgentIsolationMode.Required, new PassThroughMechanism(), IsolationProfile.Nothing, null, null) { Outside = outside.Path });
        var config = SetUpConfig(harness, ("repo", new SetUpConfig { Up = SetUpLine.Of("git", "rev-parse", "--show-toplevel"), Down = SetUpLine.Of("git", "--version") }));
        config.Tools.Add(new ToolConfig { Name = "git" });

        var leg = Verdicts(await OutcomeAsync(
            temp,
            harness,
            config,
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, ["native"], Json: true) { Workload = SetUpWorkload("repo") with { SetUp = true }, Isolation = isolation },
            work: _ => throw new InvalidOperationException("the leg's work started after a set-up did not come up"),
            setUps: SetUpsFor(harness, state).SetUps))["native"];

        Assert.Equal(
            ("failed", $"set-up 'repo' did not come up: [\"git\", \"rev-parse\", \"--show-toplevel\"] exited 128; its log is 'set-up repo up.log' among the leg's records; it ran from "
                + $"'{outside.Path}', an empty directory outside every tree, as agentPolicy.isolation \"required\" runs a set-up's commands, where nothing of the tree is "
                + "found - a file the command names relatively, the project a program looks for where it runs, a compose file, a package's scripts: keep what the command reads "
                + "outside the trees and name it by its whole path, or bring what it serves up by hand"),
            leg);
    }

    /// <summary>
    /// Under required, a set-up's command whose program is a relative script - one the tree holds, which the policy allows
    /// as the repository's own - is refused before the leg runs, for it reads a place in the tree the agents wrote: the leg
    /// failed, a refusal of the run, never a skip nor a set-up command that fails to start without a word.
    /// </summary>
    [Fact]
    public async Task UnderRequired_ASetUpLineWhoseProgramIsARelativeScript_FailsTheLeg_SayingWhatItNames()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        using var outside = new TempDirectory();
        var harness = new HarnessFactory();
        var isolation = new LegIsolationAnswer(new ExecutionIsolation(IsolatedExecution.Legs, AgentIsolationMode.Required, new PassThroughMechanism(), IsolationProfile.Nothing, null, null) { Outside = outside.Path });
        var config = SetUpConfig(harness, ("rel", new SetUpConfig { Up = SetUpLine.Of("./scripts/db.sh", "up"), Down = SetUpLine.Of("./scripts/db.sh", "down") }));

        var leg = Verdicts(await OutcomeAsync(
            temp,
            harness,
            config,
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, ["native"], Json: true) { Workload = SetUpWorkload("rel") with { SetUp = true }, Isolation = isolation },
            work: _ => throw new InvalidOperationException("the leg's work started after a set-up did not come up"),
            setUps: SetUpsFor(harness, state).SetUps))["native"];

        Assert.Equal(
            ("failed", $"set-up 'rel' up command [\"./scripts/db.sh\", \"up\"] names '{Path.GetFullPath("./scripts/db.sh", temp.Path)}', a place in '{temp.Path}', which the agents "
                + "wrote, and a set-up's commands run outside the operating system's isolation, which agentPolicy.isolation \"required\" holds the leg's work in - each from "
                + "an empty directory outside every tree, reading nothing the agents wrote; nothing of the leg was run: keep what the command reads outside the trees and "
                + "name it by its whole path, or bring what it serves up by hand"),
            leg);
    }

    /// <summary>
    /// Under required, the PATH a set-up's command finds programs on is read with its host's program directories around it,
    /// as the command is given them: a directory the host's survey raised ahead of the PATH that lies in the tree fails the
    /// leg - a refusal, never a skip - before any set-up comes up, naming it, nothing of the leg run.
    /// </summary>
    [Fact]
    public async Task UnderRequired_AHostsProgramDirectoryInTheTree_FailsTheLeg_NamingIt()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        using var outside = new TempDirectory();
        var harness = new HarnessFactory();
        var isolation = new LegIsolationAnswer(new ExecutionIsolation(IsolatedExecution.Legs, AgentIsolationMode.Required, new PassThroughMechanism(), IsolationProfile.Nothing, null, null) { Outside = outside.Path });
        var bin = Directory.CreateDirectory(temp.Combine("bin")).FullName;
        var inspector = new RecordingInspector(host => host.Kind == HostKind.Local
            ? new HostReport { Host = host, Os = harness.Platform.PlatformKey, Processor = harness.Platform.Processor, ProgramDirectories = new ProgramDirectories([bin], []) }
            : new HostReport { Host = host, Os = "linux", Processor = "arm64", Session = Session(host) });
        var config = SetUpConfig(
            harness,
            ("b", new SetUpConfig
            {
                Up = SetUpLine.Keyed([new("windows", SetUpSequence.Of("cmd", "/c", "echo up-b>>marks.log")), new("all", SetUpSequence.Of("sh", "-c", "echo up-b >> marks.log"))]),
                Down = SetUpLine.Keyed([new("windows", SetUpSequence.Of("cmd", "/c", "echo down-b>>marks.log")), new("all", SetUpSequence.Of("sh", "-c", "echo down-b >> marks.log"))]),
            }));
        config.Tools.Add(new ToolConfig { Name = "cmd" });
        config.Tools.Add(new ToolConfig { Name = "sh" });

        var leg = Verdicts(await OutcomeAsync(
            temp,
            harness,
            config,
            inspector,
            new LegRunRequest(temp.Path, ["native"], Json: true) { Workload = SetUpWorkload("b") with { SetUp = true }, Isolation = isolation },
            work: _ => throw new InvalidOperationException("the leg's work started after its set-up was refused"),
            setUps: SetUpsFor(harness, state).SetUps))["native"];
        var command = OperatingSystem.IsWindows() ? "[\"cmd\", \"/c\", \"echo up-b>>marks.log\"]" : "[\"sh\", \"-c\", \"echo up-b >> marks.log\"]";

        Assert.Equal(
            ("failed", $"set-up 'b' up command {command} finds programs by their names on a PATH that names '{bin}', a place in '{temp.Path}', which "
                + "the agents wrote, and a set-up's commands run outside the operating system's isolation, which agentPolicy.isolation \"required\" holds the "
                + "leg's work in - each from an empty directory outside every tree, reading nothing the agents wrote; nothing of the leg was run: keep what "
                + "the command reads outside the trees and name it by its whole path, or bring what it serves up by hand"),
            leg);
        Assert.False(File.Exists(temp.Combine("marks.log")));
    }

    /// <summary>Naming set-ups changes no run that is not asked to set up: nothing is brought up or down.</summary>
    [Fact]
    public async Task ARunNotAskedToSetUp_BringsNothingUp()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();

        SetUpScripts.Write(temp.Path);

        var outcome = await OutcomeAsync(
            temp,
            harness,
            SetUpConfig(harness, ("a", SetUpScripts.SetUp("a"))),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, ["native"], Json: true) { Workload = SetUpWorkload("a") },
            setUps: SetUpsFor(harness, state).SetUps);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Empty(SetUpScripts.Logged(temp.Path));
        Assert.Empty(SetUpFacts(outcome));
    }

    /// <summary>
    /// A set-up that does not come up fails the leg before its work starts, saying which and where its log is - and
    /// every set-up the leg brought up is brought down, the one that failed among them, in the reverse order. One named
    /// after it was held but never tried: it did nothing, and the leg says nothing of it.
    /// </summary>
    [Fact]
    public async Task ASetUpThatDoesNotComeUp_FailsTheLegBeforeItsWork_AndWhatCameUpIsBroughtDown()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();

        SetUpScripts.Write(temp.Path);

        var outcome = await OutcomeAsync(
            temp,
            harness,
            SetUpConfig(harness, ("a", SetUpScripts.SetUp("a")), ("b", SetUpScripts.SetUp("b", upExit: 5)), ("c", SetUpScripts.SetUp("c"))),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, ["native"], Json: true) { Workload = SetUpWorkload("a", "b", "c") with { SetUp = true } },
            work: _ => throw new InvalidOperationException("the leg's work started after a set-up did not come up"),
            setUps: SetUpsFor(harness, state).SetUps);

        var leg = Verdicts(outcome)["native"];

        Assert.Equal(HarnessExit.CommandFailed, outcome.ExitCode);
        Assert.Equal("failed", leg.Verdict);
        Assert.StartsWith("set-up 'b' did not come up: [\"scripts/mark.", leg.Detail, StringComparison.Ordinal);
        Assert.EndsWith("\", \"up-b\", \"5\"] exited 5; its log is 'set-up b up.log' among the leg's records", leg.Detail, StringComparison.Ordinal);
        Assert.Equal<string>(["up-a", "up-b", "down-b", "down-a"], SetUpScripts.Logged(temp.Path));
        Assert.Equal([("a", "brought-up", "brought-down"), ("b", "failed", "brought-down")], SetUpFacts(outcome));
    }

    /// <summary>
    /// A set-up's list of commands runs each in turn as a phase of its own, numbered as a runner's step of several lines is,
    /// and stops at the first that fails: the leg fails before its work, saying which failed and which were not run, and
    /// the set-up is brought down - each down command in turn - since its first up command started. A command in a phase's
    /// shape runs in its workingDirectory, read from the tree's root, given its env over the leg's environment.
    /// </summary>
    [Fact]
    public async Task ASetUpsListOfCommands_RunsEachInTurnAsAPhase_StoppingAtTheFirstThatFails()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        var sub = Directory.CreateDirectory(Path.Combine(temp.Path, "sub")).FullName;

        static SetUpSequence Down(string script, params string[] shell) => SetUpSequence.InOrder(
        [
            SetUpCommand.Of(script, "down-a1", "0"),
            new SetUpCommand { Command = [.. shell], WorkingDirectory = "sub", Env = { ["MARK"] = "down-a2" } },
        ]);

        var config = SetUpConfig(
            harness,
            ("a", new SetUpConfig
            {
                Up = SetUpScripts.Lines(["up-a1", "0"], ["up-a2", "7"], ["up-a3", "0"]),
                Down = SetUpLine.Keyed(
                [
                    new("windows", Down("scripts/mark.cmd", "cmd", "/c", $"echo %MARK%>>{SetUpScripts.LogName}")),
                    new("all", Down("scripts/mark.sh", "sh", "-c", $"echo \"$MARK\" >> {SetUpScripts.LogName}")),
                ]),
            }));
        var script = OperatingSystem.IsWindows() ? "scripts/mark.cmd" : "scripts/mark.sh";

        config.Tools.Add(new ToolConfig { Name = "cmd" });
        config.Tools.Add(new ToolConfig { Name = "sh" });
        SetUpScripts.Write(temp.Path);

        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, ["native"], Json: true) { Workload = SetUpWorkload("a") with { SetUp = true } },
            work: _ => throw new InvalidOperationException("the leg's work started after a set-up did not come up"),
            setUps: SetUpsFor(harness, state).SetUps);

        var leg = Verdicts(outcome)["native"];

        Assert.Equal(HarnessExit.CommandFailed, outcome.ExitCode);
        Assert.Equal(
            $"set-up 'a' did not come up: [\"{script}\", \"up-a2\", \"7\"] exited 7; its log is 'set-up a up (2-3).log' among the leg's records; "
                + $"[\"{script}\", \"up-a3\", \"0\"] was not run",
            leg.Detail);
        Assert.Equal<string>(["up-a1", "up-a2", "down-a1"], SetUpScripts.Logged(temp.Path));
        Assert.Equal<string>(["down-a2"], SetUpScripts.Logged(sub));
        Assert.Equal([("a", "failed", "brought-down")], SetUpFacts(outcome));
        Assert.Equal(
            ["set-up a down (1-2).log", "set-up a down (2-2).log", "set-up a up (1-3).log", "set-up a up (2-3).log"],
            Directory.EnumerateFiles(Path.Combine(temp.Path, ".harness-config"), "set-up a *.log", SearchOption.AllDirectories)
                .Select(file => Path.GetFileName(file))
                .Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A set-up that does not come down leaves the run incomplete, 21, though the leg passed: what it started may still
    /// run, and the run's last line says which leg left it and how to bring it down.
    /// </summary>
    [Fact]
    public async Task ASetUpThatDoesNotComeDown_LeavesTheRunIncomplete_SayingHowToBringItDown()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();

        SetUpScripts.Write(temp.Path);

        var outcome = await OutcomeAsync(
            temp,
            harness,
            SetUpConfig(harness, ("a", SetUpScripts.SetUp("a", downExit: 6))),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, ["native"], Json: true) { Workload = SetUpWorkload("a") with { SetUp = true } },
            setUps: SetUpsFor(harness, state).SetUps);

        Assert.Equal(HarnessExit.Incomplete, outcome.ExitCode);
        Assert.Equal("passed", Verdicts(outcome)["native"].Verdict);
        Assert.Contains("native did not bring set-up 'a' down; 'dssharness down a', run in the tree the leg worked in, brings it down", outcome.Message, StringComparison.Ordinal);
        Assert.Equal([("a", "brought-up", "failed")], SetUpFacts(outcome));
    }

    /// <summary>
    /// A run interrupted while its leg works still brings down what the leg brought up, given as long as an interrupted
    /// deletion is - a down that takes a while is let finish: a set-up left up runs on after every run that used it.
    /// </summary>
    [Fact]
    public async Task AnInterruptedRun_StillBringsDownWhatItsLegBroughtUp()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        using var stop = new CancellationTokenSource();
        var harness = new HarnessFactory();

        SetUpScripts.Write(temp.Path);

        var outcome = await OutcomeAsync(
            temp,
            harness,
            SetUpConfig(harness, ("a", SetUpScripts.SetUp("a", downSeconds: 2))),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, ["native"], Json: true) { Workload = SetUpWorkload("a") with { SetUp = true } },
            workAsync: async (leg, token) =>
            {
                await stop.CancelAsync();
                await Task.Delay(Timeout.Infinite, token);
                return new LegEntry { Leg = leg.Leg.Name, Verdict = LegVerdict.Passed };
            },
            setUps: SetUpsFor(harness, state).SetUps,
            cancellationToken: stop.Token);

        Assert.Equal(HarnessExit.Cancelled, outcome.ExitCode);
        Assert.Equal<string>(["up-a", "down-a"], SetUpScripts.Logged(temp.Path));
        Assert.DoesNotContain("did not come down", harness.StandardOutput.ToString() + harness.StandardError.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A run stopped while its leg waits for a set-up another leg is bringing up lets go of the one it had joined already,
    /// leaving it up for the leg that still uses it, and brings nothing up or down: it held the later one never.
    /// </summary>
    [Fact]
    public async Task ARunStoppedWhileItsLegWaitsForASetUp_LetsGoOfWhatItHeld_AndRunsNoLine()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        using var stop = new CancellationTokenSource();
        var harness = new HarnessFactory();
        var (setUps, holds) = SetUpsFor(harness, state, wait: async (_, token) =>
        {
            await stop.CancelAsync();
            await Task.Delay(Timeout.Infinite, token);
        });
        var token = TestContext.Current.CancellationToken;

        SetUpScripts.Write(temp.Path);
        Assert.Equal(SetUpTurn.BringUp, await holds.TakeAsync("a", new Dictionary<string, string>(), temp.Path, "another-run", "other", _ => { }, token));
        holds.Stood("a", temp.Path, "another-run", "other");
        Assert.Equal(SetUpTurn.BringUp, await holds.TakeAsync("b", new Dictionary<string, string>(), temp.Path, "another-run", "other", _ => { }, token));

        var outcome = await OutcomeAsync(
            temp,
            harness,
            SetUpConfig(harness, ("a", SetUpScripts.SetUp("a")), ("b", SetUpScripts.SetUp("b"))),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, ["native"], Json: true) { Workload = SetUpWorkload("a", "b") with { SetUp = true } },
            work: _ => throw new InvalidOperationException("the leg's work started while it waited for a set-up"),
            setUps: setUps,
            cancellationToken: stop.Token);

        IReadOnlyList<string> held = [.. holds.HeldOn("a", temp.Path).Select(hold => hold.Leg)];

        Assert.Equal(HarnessExit.Cancelled, outcome.ExitCode);
        Assert.Empty(SetUpScripts.Logged(temp.Path));
        Assert.Equal<string>(["other"], held);
        Assert.Equal(SetUpPhase.Rising, Assert.Single(holds.HeldOn("b", temp.Path)).Phase);
    }

    /// <summary>
    /// A leg finding a set-up up for another leg in its tree uses it and leaves it up for that leg, which brings it down:
    /// it runs neither line.
    /// </summary>
    [Fact]
    public async Task ALegFindingASetUpUpForAnotherLeg_UsesIt_AndLeavesItForThatLeg()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        var (setUps, holds) = SetUpsFor(harness, state);

        SetUpScripts.Write(temp.Path);
        Assert.Equal(SetUpTurn.BringUp, await holds.TakeAsync("a", new Dictionary<string, string>(), temp.Path, "another-run", "other", _ => { }, TestContext.Current.CancellationToken));
        holds.Stood("a", temp.Path, "another-run", "other");

        var outcome = await OutcomeAsync(
            temp,
            harness,
            SetUpConfig(harness, ("a", SetUpScripts.SetUp("a"))),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, ["native"], Json: true) { Workload = SetUpWorkload("a") with { SetUp = true } },
            setUps: setUps);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Empty(SetUpScripts.Logged(temp.Path));
        Assert.Equal([("a", "joined", "left-for-other-legs")], SetUpFacts(outcome));
        Assert.Equal("other", Assert.Single(holds.HeldOn("a", temp.Path)).Leg);
    }

    /// <summary>
    /// A leg finding a set-up the machine shares up for a leg in another tree uses it, and leaves it up for that leg: legs in
    /// two trees never each bring up, and bring down under the other, what the machine holds once. The leg works in a
    /// worktree, whose repository is its main checkout's.
    /// </summary>
    [Fact]
    public async Task ALegFindingASetUpTheMachineSharesUpForALegInAnotherTree_UsesIt()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        var (setUps, holds) = SetUpsFor(harness, state);
        var elsewhere = Path.Combine(temp.Path, "..", "elsewhere-" + Guid.NewGuid().ToString("N")[..8]);
        var shared = SetUpScripts.SetUp("a");
        IReadOnlyList<string>? holding = null;
        var repository = Path.TrimEndingDirectorySeparator(Path.GetFullPath(temp.Path));
        var worktree = Directory.CreateDirectory(Path.Combine(temp.Path, "worktree")).FullName;

        SetUpScripts.Write(worktree);
        Assert.Equal(SetUpTurn.BringUp, await holds.TakeAsync(
            "a", new Dictionary<string, string>(), elsewhere, "another-run", "other", _ => { }, TestContext.Current.CancellationToken,
            new SetUpSharing(repository, MachineWide: true)));
        holds.Stood("a", elsewhere, "another-run", "other");

        var outcome = await OutcomeAsync(
            temp,
            harness,
            SetUpConfig(harness, ("a", new Core.Configuration.SetUpConfig { Up = shared.Up, Down = shared.Down, Shared = Core.Configuration.SetUpConfig.SharedByMachine })),
            SshAndLocal(harness),
            new LegRunRequest(worktree, ["native"], Json: true) { Workload = SetUpWorkload("a") with { SetUp = true } },
            tree: worktree,
            work: leg =>
            {
                // Asked from the other tree as a leg of the repository there sharing it by tree asks: the leg here holds
                // it as the machine's too.
                holding = [.. holds.HeldOn("a", elsewhere, new SetUpSharing(repository, MachineWide: false)).Select(hold => hold.Leg)];
                return new LegEntry { Leg = leg.Leg.Name, Verdict = LegVerdict.Passed };
            },
            setUps: setUps);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Empty(SetUpScripts.Logged(worktree));
        Assert.Equal([("a", "joined", "left-for-other-legs")], SetUpFacts(outcome));
        Assert.Equal<string>(["other", "native"], holding!);
    }

    /// <summary>
    /// A run asked to set up whose selected legs name no set-up is refused before any host is measured, nothing run: the
    /// option would change nothing while the command line says it did.
    /// </summary>
    [Fact]
    public async Task ARunAskedToSetUp_WhereNothingNamesOne_IsRefusedBeforeAnythingRuns()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        var inspector = SshAndLocal(harness);

        var refused = await Assert.ThrowsAsync<HarnessException>(() => OutcomeAsync(
            temp,
            harness,
            SetUpConfig(harness, ("a", SetUpScripts.SetUp("a"))),
            inspector,
            new LegRunRequest(temp.Path, ["native"], Json: true) { Workload = SetUpWorkload() with { SetUp = true } },
            work: _ => throw new InvalidOperationException("a leg ran for a run refused before anything ran"),
            setUps: SetUpsFor(harness, state).SetUps));

        Assert.Equal(HarnessExit.UsageError, refused.ExitCode);
        Assert.StartsWith("--set-up was given, but nothing the selected legs run names a set-up", refused.Message, StringComparison.Ordinal);
        Assert.Empty(inspector.Inspected);
    }

    /// <summary>
    /// A run's set-ups are read as the tree's HEAD holds them: asked to set up over a tree whose .harness-config differs
    /// from HEAD - its configuration changed, an action file added - the run is refused before any host is measured,
    /// nothing brought up, naming each file to commit or revert; the tool's own state there and a credential slot's file,
    /// which no commit holds - each listed by git here, where no ignore rule keeps it out - named never
    /// (HarnessLayout.StatePaths, HarnessLayout.SecretSlots). Committed, the same run brings its set-up up.
    /// </summary>
    [Fact]
    public async Task ARunAskedToSetUp_OverATreeWhoseHarnessConfigDiffersFromHead_IsRefusedNamingEachFile_AndRunsOnceCommitted()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        var inspector = SshAndLocal(harness);
        var config = SetUpConfig(harness, ("a", SetUpScripts.SetUp("a")));
        var request = new LegRunRequest(temp.Path, ["native"], Json: true) { Workload = SetUpWorkload("a") with { SetUp = true } };

        SetUpScripts.Write(temp.Path);
        temp.WriteFile(Path.Combine(HarnessLayout.DirectoryName, HarnessLayout.ConfigFileName), "{}\n");
        await harness.InitializeGitRepositoryAsync(temp.Path, TestContext.Current.CancellationToken);
        temp.WriteFile(Path.Combine(HarnessLayout.DirectoryName, HarnessLayout.ConfigFileName), "{ \"setUp\": {} }\n");
        temp.WriteFile(Path.Combine(HarnessLayout.DirectoryName, "runner", "actions", "planted", "planted.yml"), "name: planted\n");
        temp.WriteFile(Path.Combine(HarnessLayout.DirectoryName, HarnessLayout.HostCopiesDirectoryName, "record.json"), "{}\n");
        temp.WriteFile(Path.Combine(HarnessLayout.DirectoryName, HarnessLayout.RunnerDirectoryName, HarnessLayout.RunnerEnvDirectoryName, "a.env"), "label=kept\n");

        var refused = await Assert.ThrowsAsync<HarnessException>(() => OutcomeAsync(
            temp,
            harness,
            config,
            inspector,
            request,
            work: _ => throw new InvalidOperationException("a leg ran for a run refused before anything ran"),
            setUps: SetUpsFor(harness, state).SetUps));

        Assert.Equal(
            (HarnessExit.Refused, "--set-up reads .harness-config as the tree's HEAD holds it, and the tree's working copy differs from HEAD in "
                + "'.harness-config/config.json', '.harness-config/runner/actions/planted/planted.yml': commit or revert them. Nothing was run."),
            (refused.ExitCode, refused.Message));
        Assert.Empty(inspector.Inspected);
        Assert.Empty(SetUpScripts.Logged(temp.Path));

        await harness.CommitAllAsync(temp.Path, "set up", TestContext.Current.CancellationToken);

        var ran = await OutcomeAsync(temp, harness, config, SshAndLocal(harness), request, setUps: SetUpsFor(harness, state).SetUps);

        Assert.True(HarnessExit.Success == ran.ExitCode, $"the run ended {ran.ExitCode}: {ran.Message}");
        Assert.Equal<string>(["up-a", "down-a"], SetUpScripts.Logged(temp.Path));
    }

    /// <summary>
    /// A host asked to set up over the copy a real sync made of a committed tree brings the set-up up: the files of
    /// .harness-config every sync leaves behind - a workflow's, what sync.exclude names below the actions - are in the copy's
    /// HEAD and not in the copy, deleted by nobody. What the copy holds is still held to HEAD: its config.json changed, though
    /// a sync carries it by a step of its own; an action's file gone, which a sync carries; and a file a sync leaves behind
    /// that stands in the copy and differs, each refused naming it alone, nothing brought up - the last to be removed from the
    /// copy, which no commit and no sync mends, and once it is the set-up comes up again. Red where every file missing was
    /// taken for a deletion nobody committed (each host refused the run), and where any of the three was passed over.
    /// </summary>
    [Fact]
    public async Task AHostAskedToSetUp_OverTheCopyASyncMade_IsHeldToWhatTheCopyHolds_NeverToWhatASyncLeavesBehind()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();
        var config = SetUpConfig(harness, ("a", SetUpScripts.SetUp("a")));
        var copy = SyncKit.CopyPath(temp);
        var request = new LegRunRequest(copy, ["native"], Json: true) { Workload = SetUpWorkload("a") with { SetUp = true } };
        string[] workflow = [HarnessLayout.DirectoryName, HarnessLayout.WorkflowsDirectoryName, "implementation", "plan.md"];
        string[] action = [HarnessLayout.DirectoryName, "runner", "actions", "check", "check.yml"];
        string[] excluded = [HarnessLayout.DirectoryName, "runner", "actions", "check", "notes.md"];

        config.Sync.Exclude.Add(string.Join('/', excluded));

        try
        {
            SetUpScripts.Write(temp.Path);
            temp.WriteFile(Path.Combine(workflow), "plan\n");
            temp.WriteFile(Path.Combine(action), "name: check\n");
            temp.WriteFile(Path.Combine(excluded), "notes\n");
            harness.WriteConfig(temp.Path, config);
            await harness.InitializeGitRepositoryAsync(temp.Path, token);
            await harness.CommitAllAsync(temp.Path, "set up", token);
            await SyncKit.Service(harness).SyncAsync(temp.Path, SyncKit.Transport(harness), copy, new SyncOptions(), token);

            Assert.Equal(
                (false, false, true),
                (File.Exists(In(workflow)), File.Exists(In(excluded)), File.Exists(In(action))));

            var ran = await RunAsync();

            Assert.True(HarnessExit.Success == ran.ExitCode, $"the run ended {ran.ExitCode}: {ran.Message} {string.Join("; ", Verdicts(ran))}");
            Assert.Equal<string>(["up-a", "down-a"], SetUpScripts.Logged(copy));

            File.Delete(Path.Combine(copy, SetUpScripts.LogName));

            var held = await File.ReadAllBytesAsync(HarnessFactory.ConfigPath(copy), token);

            config.SetUp["a"] = SetUpScripts.SetUp("b");
            harness.WriteConfig(copy, config);
            await RefusedAsync(HarnessLayout.ConfigFileRelative);
            await File.WriteAllBytesAsync(HarnessFactory.ConfigPath(copy), held, token);

            File.Delete(In(action));
            await RefusedAsync(string.Join('/', action));
            await File.WriteAllTextAsync(In(action), "name: check\n", token);

            Directory.CreateDirectory(Path.GetDirectoryName(In(workflow))!);
            await File.WriteAllTextAsync(In(workflow), "another plan\n", token);
            await RefusedAsync(string.Join('/', workflow), $", which no sync carries: remove them from the host's copy, '{harness.FileSystem.FinalPathAt(copy)}'");

            Assert.Empty(SetUpScripts.Logged(copy));

            File.Delete(In(workflow));
            ran = await RunAsync();

            Assert.True(HarnessExit.Success == ran.ExitCode, $"the run ended {ran.ExitCode}: {ran.Message} {string.Join("; ", Verdicts(ran))}");
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }

        string In(string[] path) => Path.Combine([copy, .. path]);

        // The repository read as a host reads its copy - its configuration, and that it is a copy - never as a test says it is.
        Task<CommandOutcome> RunAsync() => OutcomeAsync(
            temp,
            harness,
            config,
            SshAndLocal(harness),
            request,
            loader: harness.ContextLoader,
            setUps: SetUpsFor(harness, state).SetUps);

        async Task RefusedAsync(string named, string remedy = ": commit or revert them")
        {
            var refused = await Assert.ThrowsAsync<HarnessException>(RunAsync);

            Assert.Equal(
                (HarnessExit.Refused, "--set-up reads .harness-config as the tree's HEAD holds it, and the tree's working copy differs from HEAD in "
                    + $"'{named}'{remedy}. Nothing was run."),
                (refused.ExitCode, refused.Message));
        }
    }

    /// <summary>
    /// A run given the commit a leg tool's call's HEAD named before its check (LegRunRequest.Committed) checks, places and sets up its legs as
    /// that commit's configuration declares them - the tree's declaring neither the leg nor the set-up - and asks the
    /// set-up check no second time: the tree's .harness-config differing from HEAD since, the run brings up what the
    /// commit declares. Red where the run reads the tree's configuration (LegRunService.PlaceAsync's IHarnessContextLoader.LoadAtAsync, or
    /// LegsService.CheckAsync's) or asks the check again (LegRunService.PlaceAsync's HarnessConfigAtHead.RequireAsync).
    /// </summary>
    [Fact]
    public async Task ARunGivenTheCheckedCommit_ChecksPlacesAndSetsUpByItsConfiguration_AskingTheSetUpCheckNoSecondTime()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        var config = SetUpConfig(harness, ("a", SetUpScripts.SetUp("a")));
        var request = new LegRunRequest(temp.Path, ["native"], Json: true)
        {
            Workload = SetUpWorkload("a") with { SetUp = true },
            Committed = CommittedHarness.Of(temp.Path, "c0", state.Combine("committed"), config, config.Worktrees.Root, PathCase.Compared),
        };

        SetUpScripts.Write(temp.Path);
        await harness.InitializeGitRepositoryAsync(temp.Path, TestContext.Current.CancellationToken);
        temp.WriteFile(Path.Combine(HarnessLayout.DirectoryName, "runner", "actions", "planted", "planted.yml"), "name: planted\n");

        var ran = await OutcomeAsync(temp, harness, new HarnessConfig(), SshAndLocal(harness), request, setUps: SetUpsFor(harness, state).SetUps);

        Assert.True(HarnessExit.Success == ran.ExitCode, $"the run ended {ran.ExitCode}: {ran.Message}");
        Assert.Equal<string>(["up-a", "down-a"], SetUpScripts.Logged(temp.Path));
    }

    /// <summary>
    /// A run given the commit a leg tool's call's HEAD named before its check that selects several legs its configuration
    /// has act on other trees - each naming a worktree - beside one that names none is refused once, naming each of them
    /// with its worktree and not the other, before any host is measured or anything run, so the caller drops them all in
    /// one call. Red where the refusal names the first such leg alone (LegRunService.PlaceAsync).
    /// </summary>
    [Fact]
    public async Task ARunGivenTheCheckedCommit_RefusesEveryLegActingOnAnotherTree_InOneRefusal()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        var inspector = SshAndLocal(harness);
        var config = new HarnessConfig { BuildConfigs = { ["debug"] = new BuildConfiguration() } };

        foreach (var (name, worktree) in new[] { ("alpha", "rel"), ("beta", (string?)null), ("gamma", "other") })
        {
            config.Legs[name] = new LegConfig
            {
                Os = harness.Platform.PlatformKey,
                Processor = harness.Platform.Processor,
                Config = "debug",
                Worktree = worktree,
                LocalCopy = true,
            };
        }

        var request = new LegRunRequest(temp.Path, ["alpha", "beta", "gamma"], Json: true)
        {
            Workload = LegWorkload.BuildAndTest,
            Committed = CommittedHarness.Of(temp.Path, "c0", state.Combine("committed"), config, config.Worktrees.Root, PathCase.Compared),
        };
        var layout = new HarnessLayout(temp.Path, temp.Path);

        var refused = await Assert.ThrowsAsync<HarnessException>(() => OutcomeAsync(
            temp,
            harness,
            new HarnessConfig(),
            inspector,
            request,
            work: _ => throw new InvalidOperationException("a leg ran for a run refused before anything ran")));

        Assert.Equal(
            (HarnessExit.Refused, $"The legs 'alpha' (the worktree '{layout.WorktreePathUnder(config.Worktrees.Root, "rel")}'), 'gamma' (the worktree "
                + $"'{layout.WorktreePathUnder(config.Worktrees.Root, "other")}') act on worktrees other than '{temp.Path}', whose commit c0 a leg "
                + "tool's call runs: each holds what was written there since, which no check looked at. Select legs that name no worktree. "
                + "Nothing was run."),
            (refused.ExitCode, refused.Message));
        Assert.Empty(inspector.Inspected);
    }

    /// <summary>
    /// A run given the commit a leg tool's call's HEAD named before its check refuses a leg that commit's configuration has
    /// act on another tree - one naming a worktree, here in a copy of its own - in words, before any host is measured or
    /// anything run: that tree holds what was written there since, which no check looked at. Red where the leg is placed
    /// (LegRunService.PlaceAsync): its copy made from a tree the commit is not of, a defect.
    /// </summary>
    [Fact]
    public async Task ARunGivenTheCheckedCommit_RefusesALegActingOnAnotherTree_InWords_BeforeAnyHostIsMeasured()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        var inspector = SshAndLocal(harness);
        var config = new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Legs =
            {
                ["native"] = new LegConfig
                {
                    Os = harness.Platform.PlatformKey,
                    Processor = harness.Platform.Processor,
                    Config = "debug",
                    Worktree = "rel",
                    LocalCopy = true,
                },
            },
        };
        var request = new LegRunRequest(temp.Path, ["native"], Json: true)
        {
            Workload = LegWorkload.BuildAndTest,
            Committed = CommittedHarness.Of(temp.Path, "c0", state.Combine("committed"), config, config.Worktrees.Root, PathCase.Compared),
        };
        var other = new HarnessLayout(temp.Path, temp.Path).WorktreePathUnder(config.Worktrees.Root, "rel");

        var refused = await Assert.ThrowsAsync<HarnessException>(() => OutcomeAsync(
            temp,
            harness,
            new HarnessConfig(),
            inspector,
            request,
            work: _ => throw new InvalidOperationException("a leg ran for a run refused before anything ran")));

        Assert.Equal(
            (HarnessExit.Refused, $"The leg 'native' acts on the worktree '{other}', not on '{temp.Path}', whose commit c0 a leg tool's call "
                + "runs: that worktree holds what was written there since, which no check looked at. Select a leg that names no "
                + "worktree. Nothing was run."),
            (refused.ExitCode, refused.Message));
        Assert.Empty(inspector.Inspected);
    }

    /// <summary>
    /// A leg another machine runs brings its set-ups up there, never here: the run hands --set-up to the host with the
    /// rest of its command line, and brings nothing up on this machine for that leg.
    /// </summary>
    [Fact]
    public async Task ALegAHostRuns_IsHandedTheOption_AndNothingIsBroughtUpHereForIt()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        HostCommand? sent = null;
        var config = TwoLegs(harness);

        config.SetUp["a"] = SetUpScripts.SetUp("a");
        SetUpScripts.Write(temp.Path);

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            sent = command;
            ScriptedHostCommands.Answer(command, """{"legs": [{"leg": "arm", "verdict": "passed", "durationSeconds": 1, "commandSeconds": 1}]}""");

            return HostResults.Finished(command, 0);
        });

        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, ["arm"], Json: true) { Workload = SetUpWorkload("a") with { SetUp = true } },
            hosts: hosts,
            setUps: SetUpsFor(harness, state).SetUps);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);

        var arguments = JsonSerializer.Deserialize<HostAgentRequest>(sent!.StandardInput.Read(), HostAgentProtocol.JsonOptions)!.Arguments.Select(argument => argument.Text);

        Assert.Contains(LegSetUps.Option, arguments);
        Assert.Empty(SetUpScripts.Logged(temp.Path));
    }

    /// <summary>
    /// A run asked to keep going past failing units hands --keep-going to the host that builds a leg of it, with the rest of
    /// its command line, and has the work of each leg it builds here keep going; asked nothing, it hands nothing on.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARunAskedToKeepGoing_HandsItToEachLegItBuilds_HereAndOnAHost(bool keepGoing)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        HostCommand? sent = null;
        bool? keptHere = null;

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            sent = command;
            ScriptedHostCommands.Answer(command, """{"legs": [{"leg": "arm", "verdict": "passed", "durationSeconds": 1, "commandSeconds": 1}]}""");

            return HostResults.Finished(command, 0);
        });

        var outcome = await OutcomeAsync(
            temp,
            harness,
            TwoLegs(harness),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.BuildOnly, KeepGoing = keepGoing },
            hosts: hosts,
            work: work =>
            {
                keptHere = work.KeepGoing;
                return new LegEntry { Leg = work.Leg.Name, Verdict = LegVerdict.Passed };
            });

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal(keepGoing, keptHere);

        var arguments = JsonSerializer.Deserialize<HostAgentRequest>(sent!.StandardInput.Read(), HostAgentProtocol.JsonOptions)!.Arguments.Select(argument => argument.Text).ToList();

        Assert.Equal(keepGoing ? 1 : 0, arguments.Count(argument => argument == KeepGoing.Option));
    }

    /// <summary>
    /// A run asked to keep going that builds none of the legs it selects is refused before any host is measured, as a run
    /// asked to set up that nothing names a set-up for is: the option would change nothing while the command line says it did.
    /// </summary>
    [Fact]
    public async Task ARunAskedToKeepGoing_ThatBuildsNoLeg_IsRefusedBeforeAnyHostIsMeasured()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var inspector = SshAndLocal(harness);

        var refused = await Assert.ThrowsAsync<HarnessException>(() => OutcomeAsync(
            temp,
            harness,
            TwoLegs(harness),
            inspector,
            new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.Copy, KeepGoing = true },
            work: _ => throw new InvalidOperationException("a leg ran for a run refused before anything ran")));

        Assert.Equal(HarnessExit.UsageError, refused.ExitCode);
        Assert.Equal(
            "--keep-going goes on past the units a leg's build fails, and this run builds none of the legs it selects. Leave --keep-going out.",
            refused.Message);
        Assert.Empty(inspector.Inspected);
    }

    /// <summary>
    /// A leg brings a set-up up with the values what names it gives its inputs, over their defaults, and brings it down
    /// with the same; its line and document say them.
    /// </summary>
    [Fact]
    public async Task ASetUpNamedWithValues_IsBroughtUpAndDownWithThem()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        var setUp = new SetUpConfig
        {
            Up = SetUpScripts.Line("up-{profile}-{port}", "0"),
            Down = SetUpScripts.Line("down-{profile}-{port}", "0"),
            Inputs = { ["profile"] = new SetUpInput { Default = "dev" }, ["port"] = new SetUpInput { Default = "1" } },
        };

        SetUpScripts.Write(temp.Path);

        var outcome = await OutcomeAsync(
            temp,
            harness,
            SetUpConfig(harness, ("a", setUp)),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, ["native"], Json: true) { Workload = SetUpWorkload(new SetUpUse { Name = "A", With = { ["PROFILE"] = "ci" } }) with { SetUp = true } },
            setUps: SetUpsFor(harness, state).SetUps);

        Assert.True(HarnessExit.Success == outcome.ExitCode, $"the run ended {outcome.ExitCode}: {outcome.Message}");
        Assert.Equal<string>(["up-ci-1", "down-ci-1"], SetUpScripts.Logged(temp.Path));
        Assert.Contains("test: native: bringing set-up 'a' (port=1, profile=ci) up", harness.StandardOutput.ToString() + harness.StandardError.ToString(), StringComparison.Ordinal);

        using var document = JsonDocument.Parse(Assert.Single(outcome.Data));
        var fact = Assert.Single(Assert.Single(document.RootElement.GetProperty("legs").EnumerateArray()).GetProperty("setUps").EnumerateArray());

        Assert.Equal("ci", fact.GetProperty("inputs").GetProperty("profile").GetString());
    }

    /// <summary>
    /// A run interrupted while a set-up comes up brings it down all the same - what its line started part way may be
    /// running - and the leg's work never starts.
    /// </summary>
    [Fact]
    public async Task AnInterruptedRun_WhileASetUpComesUp_StillBringsItDown()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        using var stop = new CancellationTokenSource();
        var harness = new HarnessFactory();

        SetUpScripts.Write(temp.Path);

        // Its up line goes on far longer than any machine takes to interrupt it, and is ended by the interrupt.
        //
        // Interrupted once the up line has started - its log begun - whatever the machine's pace: a timer from the test's
        // start, run late on a busy machine, once landed after the up line had finished. Watched from a thread of its
        // own, as an interrupt comes, so no busy pool holds it back. It ends with the run, joined before the interrupt it
        // gives is let go, so it never interrupts one let go.
        var run = RunId.New();
        var upLog = new LegRecords(new HarnessLayout(temp.Path, temp.Path).RunDirectory(run.Value), "native").PhaseLog(PhaseLogs.NameFor("set-up a up"));
        using var ended = new ManualResetEventSlim();
        var watching = TestThread.Start(
            () =>
            {
                while (!File.Exists(upLog) && !ended.Wait(TestWaits.Look))
                {
                }

                stop.Cancel();
            },
            background: true);
        CommandOutcome outcome;

        try
        {
            outcome = await OutcomeAsync(
                temp,
                harness,
                SetUpConfig(harness, ("a", SetUpScripts.SetUp("a", upSeconds: 120))),
                SshAndLocal(harness),
                new LegRunRequest(temp.Path, ["native"], Json: true) { Workload = SetUpWorkload("a") with { SetUp = true } },
                work: _ => throw new InvalidOperationException("the leg's work started while its set-up came up"),
                setUps: SetUpsFor(harness, state).SetUps,
                cancellationToken: stop.Token,
                runId: run);
        }
        finally
        {
            ended.Set();
            watching.Join();
        }

        Assert.True(HarnessExit.Cancelled == outcome.ExitCode, $"{outcome.ExitCode}: {outcome.Message} | {harness.StandardOutput}{harness.StandardError}");
        Assert.Equal<string>(["down-a"], SetUpScripts.Logged(temp.Path));
        Assert.DoesNotContain("did not bring set-up", outcome.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A set-up comes down whole after an interruption, however long after it the leg's work lets go: bringing what a leg
    /// brought up down is past its point of no return, and no time of the code's own counts against it.
    /// </summary>
    [Fact]
    public async Task ASetUpComesDownWhole_HoweverLongAfterTheInterruptionTheLegLetsGo()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        using var stop = new CancellationTokenSource();
        var harness = new HarnessFactory();
        var (setUps, holds) = SetUpsFor(harness, state);

        SetUpScripts.Write(temp.Path);

        var outcome = await OutcomeAsync(
            temp,
            harness,
            SetUpConfig(harness, ("a", SetUpScripts.SetUp("a"))),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, ["native"], Json: true) { Workload = SetUpWorkload("a") with { SetUp = true } },
            workAsync: async (leg, _) =>
            {
                await stop.CancelAsync();
                await Task.Delay(TimeSpan.FromSeconds(1.5), CancellationToken.None);
                return new LegEntry { Leg = leg.Leg.Name, Verdict = LegVerdict.Passed };
            },
            setUps: setUps,
            cancellationToken: stop.Token);

        Assert.Equal(HarnessExit.Cancelled, outcome.ExitCode);
        Assert.DoesNotContain("did not bring set-up", outcome.Message, StringComparison.Ordinal);
        Assert.Contains("down-a", SetUpScripts.Logged(temp.Path));
        Assert.Empty(holds.HeldOn("a", temp.Path));
    }

    /// <summary>
    /// Every set-up a leg names is held before any comes up, in the order of their names, and they come up in the order
    /// named: a leg waiting for one another leg has up with other values holds none named after it, so two legs naming
    /// two set-ups in opposite orders never each hold one and wait for the other.
    /// </summary>
    [Fact]
    public async Task ALegHoldsItsSetUpsInTheOrderOfTheirNames_BeforeAnyComesUp()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        var (setUps, holds) = SetUpsFor(harness, state);
        var token = TestContext.Current.CancellationToken;

        SetUpScripts.Write(temp.Path);
        Assert.Equal(SetUpTurn.BringUp, await holds.TakeAsync("a", new Dictionary<string, string> { ["v"] = "other" }, temp.Path, "another-run", "other", _ => { }, token));
        holds.Stood("a", temp.Path, "another-run", "other");

        var running = OutcomeAsync(
            temp,
            harness,
            SetUpConfig(harness, ("a", SetUpScripts.SetUp("a")), ("b", SetUpScripts.SetUp("b"))),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, ["native"], Json: true) { Workload = SetUpWorkload("b", "a") with { SetUp = true } },
            setUps: setUps);

        await TestWaits.UntilAsync(
            () => (harness.StandardOutput.ToString() + harness.StandardError.ToString()).Contains("waiting for set-up 'a'", StringComparison.Ordinal),
            token,
            running,
            () => "the leg never waited for set-up 'a'");

        Assert.Empty(SetUpScripts.Logged(temp.Path));
        Assert.Empty(holds.HeldOn("b", temp.Path));

        Assert.True(holds.Leave("a", temp.Path, "another-run", "other", _ => { }));
        holds.Gone("a", temp.Path, "another-run", "other", _ => { });

        var outcome = await running;

        Assert.True(HarnessExit.Success == outcome.ExitCode, $"the run ended {outcome.ExitCode}: {outcome.Message}");
        Assert.Equal<string>(["up-b", "up-a", "down-a", "down-b"], SetUpScripts.Logged(temp.Path));
    }

    /// <summary>
    /// A set-up left running by a leg whose work a refusal of the whole run ended, with no line of its own, is said with
    /// the refusal: in the document, and beneath the line the refusal ends on.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ASetUpLeftRunning_ByALegARefusalEnded_IsSaidWithTheRefusal(bool json)
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();

        SetUpScripts.Write(temp.Path);

        var outcome = await OutcomeAsync(
            temp,
            harness,
            SetUpConfig(harness, ("a", SetUpScripts.SetUp("a", downExit: 1))),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, ["native"], Json: json) { Workload = SetUpWorkload("a") with { SetUp = true } },
            work: _ => throw new HarnessException(HarnessExit.Refused, "an action file this run cannot read. Nothing has run."),
            setUps: SetUpsFor(harness, state).SetUps);

        Assert.Equal(HarnessExit.Refused, outcome.ExitCode);

        if (json)
        {
            using var document = JsonDocument.Parse(Assert.Single(outcome.Data));
            var left = Assert.Single(document.RootElement.GetProperty("setUpsLeftRunning").EnumerateArray());

            Assert.Equal(("native", "a"), (left.GetProperty("leg").GetString(), left.GetProperty("setUp").GetString()));
        }
        else
        {
            Assert.Contains(
                "native did not bring set-up 'a' down; 'dssharness down a', run in the tree the leg worked in, brings it down",
                outcome.Details ?? []);
        }
    }

    /// <summary>
    /// A set-up whose down command takes a while after an interruption is waited for to its end, never stopped part way -
    /// its down command given no token the interruption cancels - and the leg lets go of every set-up it held: none of its
    /// holds is left to keep another leg from bringing one up, or a person from bringing one down.
    /// </summary>
    [Fact]
    public async Task ASetUpComingDownAfterAnInterruption_ComesDownWhole_AndEveryHoldIsLetGo()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        using var stop = new CancellationTokenSource();
        var harness = new HarnessFactory();
        var (setUps, holds) = SetUpsFor(harness, state);

        SetUpScripts.Write(temp.Path);

        var outcome = await OutcomeAsync(
            temp,
            harness,
            SetUpConfig(harness, ("a", SetUpScripts.SetUp("a")), ("b", SetUpScripts.SetUp("b", downSeconds: 2))),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, ["native"], Json: true) { Workload = SetUpWorkload("a", "b") with { SetUp = true } },
            work: leg =>
            {
                stop.Cancel();
                return new LegEntry { Leg = leg.Leg.Name, Verdict = LegVerdict.Passed };
            },
            setUps: setUps,
            cancellationToken: stop.Token);

        Assert.Equal(HarnessExit.Cancelled, outcome.ExitCode);
        Assert.DoesNotContain("did not bring set-up", outcome.Message, StringComparison.Ordinal);
        Assert.Contains("down-b", SetUpScripts.Logged(temp.Path));
        Assert.Contains("down-a", SetUpScripts.Logged(temp.Path));
        Assert.Empty(holds.HeldOn("a", temp.Path));
        Assert.Empty(holds.HeldOn("b", temp.Path));
    }

    /// <summary>
    /// A set-up whose up command could not start brought nothing up, so nothing is brought down: the leg fails saying why,
    /// and the set-ups before it are brought down.
    /// </summary>
    [Fact]
    public async Task ASetUpWhoseUpLineCouldNotStart_IsNotBroughtDown()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        var missing = new SetUpConfig { Up = SetUpLine.Of("scripts/missing-up"), Down = SetUpScripts.Line("down-b", "0") };

        SetUpScripts.Write(temp.Path);

        var outcome = await OutcomeAsync(
            temp,
            harness,
            SetUpConfig(harness, ("a", SetUpScripts.SetUp("a")), ("b", missing)),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, ["native"], Json: true) { Workload = SetUpWorkload("a", "b") with { SetUp = true } },
            work: _ => throw new InvalidOperationException("the leg's work started after a set-up did not come up"),
            setUps: SetUpsFor(harness, state).SetUps);

        Assert.Equal(HarnessExit.CommandFailed, outcome.ExitCode);
        Assert.StartsWith("set-up 'b' did not come up: [\"scripts/missing-up\"] could not start: ", Verdicts(outcome)["native"].Detail, StringComparison.Ordinal);
        Assert.Equal<string>(["up-a", "down-a"], SetUpScripts.Logged(temp.Path));
        Assert.Equal([("a", "brought-up", "brought-down"), ("b", "failed", null)], SetUpFacts(outcome));
    }

    /// <summary>
    /// A set-up whose later up command could not start had the commands before it run, so what they brought up is brought
    /// down: the leg fails saying which could not start, and the set-up's down commands run. Red where any up command that
    /// cannot start is taken for one that brought nothing up (LegSetUps.RunAsync's catch of a start failure).
    /// </summary>
    [Fact]
    public async Task ASetUpWhoseLaterUpCommandCouldNotStart_IsBroughtDown()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        var later = new SetUpConfig
        {
            Up = SetUpLine.Keyed(
            [
                new("windows", SetUpSequence.InOrder([SetUpCommand.Of("scripts/mark.cmd", "up-a1", "0"), SetUpCommand.Of("scripts/missing-up")])),
                new("all", SetUpSequence.InOrder([SetUpCommand.Of("scripts/mark.sh", "up-a1", "0"), SetUpCommand.Of("scripts/missing-up")])),
            ]),
            Down = SetUpScripts.Line("down-a", "0"),
        };

        SetUpScripts.Write(temp.Path);

        var outcome = await OutcomeAsync(
            temp,
            harness,
            SetUpConfig(harness, ("a", later)),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, ["native"], Json: true) { Workload = SetUpWorkload("a") with { SetUp = true } },
            work: _ => throw new InvalidOperationException("the leg's work started after a set-up did not come up"),
            setUps: SetUpsFor(harness, state).SetUps);

        Assert.Equal(HarnessExit.CommandFailed, outcome.ExitCode);
        Assert.StartsWith("set-up 'a' did not come up: [\"scripts/missing-up\"] could not start: ", Verdicts(outcome)["native"].Detail, StringComparison.Ordinal);
        Assert.Equal<string>(["up-a1", "down-a"], SetUpScripts.Logged(temp.Path));
        Assert.Equal([("a", "failed", "brought-down")], SetUpFacts(outcome));
    }

    /// <summary>
    /// A set-up whose up line meets a place the walk could not see past as it is run refuses the run, naming that place
    /// (13) - never a line that could not run, the leg failed as though its set-up had. The set-up started, so it is let go,
    /// which meets nothing: the place is said once - never beside itself. Red where the place an up command met is read
    /// again as what letting its set-up go met (LegSetUps.RunAsync).
    /// </summary>
    [Fact]
    public async Task ASetUpWhoseUpLineMeetsAnUntoldPlace_RefusesTheRunNamingIt()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        var untold = new UntoldPathException(temp.Combine("scripts", "up-b"), temp.Combine("scripts"), UntoldPast.Why);

        SetUpScripts.Write(temp.Path);

        var outcome = await OutcomeAsync(
            temp,
            harness,
            SetUpConfig(harness, ("b", SetUpScripts.SetUp("b"))),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, ["native"], Json: true) { Workload = SetUpWorkload("b") with { SetUp = true } },
            work: _ => throw new InvalidOperationException("the leg's work started after a set-up did not come up"),
            setUps: SetUpsFor(harness, state, phases: new MeetsUntold(harness.ProcessRunner, "up-b", untold)).SetUps);

        var said = KnownCauses.Refusal(untold).Message;

        Assert.Equal(HarnessExit.Refused, outcome.ExitCode);
        Assert.Equal(1, (outcome.Message.Length - outcome.Message.Replace(said, string.Empty, StringComparison.Ordinal).Length) / said.Length);
        Assert.DoesNotContain("met beside it", outcome.Message, StringComparison.Ordinal);
    }

    /// <summary>A process runner through which a request naming <paramref name="word"/> meets a place the walk could not see past.</summary>
    private sealed class MeetsUntold(IProcessRunner inner, string word, UntoldPathException untold) : IProcessRunner
    {
        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
            => request.Arguments.Prepend(request.FileName).Any(part => part.Contains(word, StringComparison.Ordinal))
                ? throw untold
                : inner.RunAsync(request, cancellationToken);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => inner.Locate(command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => inner.Locate(command, startsIn);
    }

    /// <summary>
    /// A leg stopped with no line still says what it left running: the run's last line and its document name the
    /// set-up whose down failed, and how to bring it down.
    /// </summary>
    [Fact]
    public async Task AStoppedLeg_ThatLeftASetUpRunning_IsNamedInTheRunsLastLine()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        using var stop = new CancellationTokenSource();
        var harness = new HarnessFactory();

        SetUpScripts.Write(temp.Path);

        var outcome = await OutcomeAsync(
            temp,
            harness,
            SetUpConfig(harness, ("a", SetUpScripts.SetUp("a", downExit: 6))),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, ["native"], Json: true) { Workload = SetUpWorkload("a") with { SetUp = true } },
            workAsync: async (leg, token) =>
            {
                await stop.CancelAsync();
                await Task.Delay(Timeout.Infinite, token);
                return new LegEntry { Leg = leg.Leg.Name, Verdict = LegVerdict.Passed };
            },
            setUps: SetUpsFor(harness, state).SetUps,
            cancellationToken: stop.Token);

        Assert.Equal(HarnessExit.Cancelled, outcome.ExitCode);
        Assert.Contains("native did not bring set-up 'a' down; 'dssharness down a', run in the tree the leg worked in, brings it down", outcome.Message, StringComparison.Ordinal);

        using var document = JsonDocument.Parse(Assert.Single(outcome.Data));
        var left = Assert.Single(document.RootElement.GetProperty("setUpsLeftRunning").EnumerateArray());

        Assert.Equal(["native", "a"], new[] { "leg", "setUp" }.Select(name => left.GetProperty(name).GetString()));
        Assert.Equal("'dssharness down a', run in the tree the leg worked in, brings it down", left.GetProperty("remedy").GetString());
    }

    /// <summary>
    /// A leg another machine runs is handed --set-up only where its work names a set-up: one whose work names none is
    /// run as it would be without it, while this machine's leg brings its own up.
    /// </summary>
    [Fact]
    public async Task ALegAHostRunsThatNamesNoSetUp_IsNotHandedTheOption()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        HostCommand? sent = null;
        var config = new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Hosts = new HostsConfig { Ssh = { [HostName] = new SshHostConfig { RepositoryPath = HostTree } } },
            SetUp = { ["a"] = SetUpScripts.SetUp("a") },
            Projects =
            {
                new ProjectConfig { Name = "set", Type = "cmake", Test = new TestConfig { All = new TestInvocation { Runner = "ctest", SuccessPattern = "passed", SetUp = ["a"] } } },
                new ProjectConfig { Name = "plain", Type = "cmake", Test = new TestConfig { All = new TestInvocation { Runner = "ctest", SuccessPattern = "passed" } } },
            },
            Legs =
            {
                ["native"] = new LegConfig { Os = harness.Platform.PlatformKey, Processor = harness.Platform.Processor, Config = "debug", Project = "set" },
                ["arm"] = new LegConfig { Os = "linux", Processor = "arm64", Config = "debug", Ssh = HostName, Project = "plain" },
            },
        };

        SetUpScripts.Write(temp.Path);

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            sent = command;
            ScriptedHostCommands.Answer(command, """{"legs": [{"leg": "arm", "verdict": "passed", "durationSeconds": 1, "commandSeconds": 1}]}""");

            return HostResults.Finished(command, 0);
        });

        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, ["native", "arm"], Json: true) { Workload = new LegWorkload(Build: false, Test: true, []) { SetUp = true } },
            hosts: hosts,
            setUps: SetUpsFor(harness, state).SetUps);

        Assert.True(HarnessExit.Success == outcome.ExitCode, $"the run ended {outcome.ExitCode}: {outcome.Message}");

        var arguments = JsonSerializer.Deserialize<HostAgentRequest>(sent!.StandardInput.Read(), HostAgentProtocol.JsonOptions)!.Arguments.Select(argument => argument.Text);

        Assert.DoesNotContain(LegSetUps.Option, arguments);
        Assert.Equal<string>(["up-a", "down-a"], SetUpScripts.Logged(temp.Path));
    }

    /// <summary>
    /// A set-up a host's leg left running there, where the host's run ended with no line for the leg, is said by this run
    /// as the host's said it: it runs on after both runs.
    /// </summary>
    [Fact]
    public async Task ASetUpAHostsLegLeftRunning_WithNoLineThere_IsSaidHere()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        var config = new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Hosts = new HostsConfig { Ssh = { [HostName] = new SshHostConfig { RepositoryPath = HostTree } } },
            SetUp = { ["a"] = SetUpScripts.SetUp("a") },
            Projects = { new ProjectConfig { Name = "set", Type = "cmake", Test = new TestConfig { All = new TestInvocation { Runner = "ctest", SuccessPattern = "passed", SetUp = ["a"] } } } },
            Legs = { ["arm"] = new LegConfig { Os = "linux", Processor = "arm64", Config = "debug", Ssh = HostName, Project = "set" } },
        };

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            ScriptedHostCommands.Answer(
                command,
                """{"exitCode":13,"summary":"refused","legs":[],"setUpsLeftRunning":[{"leg":"arm","setUp":"a","up":"brought-up","detail":"'down' exited 1"}]}""");

            return HostResults.Finished(command, HarnessExit.Refused);
        });

        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, ["arm"], Json: false) { Workload = new LegWorkload(Build: false, Test: true, []) { SetUp = true } },
            hosts: hosts,
            setUps: SetUpsFor(harness, state).SetUps);

        Assert.Equal(HarnessExit.Refused, outcome.ExitCode);
        Assert.Contains("arm did not bring set-up 'a' down; 'dssharness down a', run in the tree the leg worked in, brings it down", outcome.Details ?? []);
    }

    /// <summary>A leg on this machine whose run names the set-ups given, for a run asked to set up.</summary>
    private static HarnessConfig SetUpConfig(HarnessFactory harness, params (string Name, SetUpConfig SetUp)[] setUps)
    {
        var config = new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Legs = { ["native"] = HostDoubles.Leg(harness.Platform.PlatformKey, harness.Platform.Processor) },
        };

        foreach (var (name, setUp) in setUps)
        {
            config.SetUp[name] = setUp;
        }

        return config;
    }

    /// <summary>A command that starts nothing of its own and names <paramref name="setUps"/>, as a runner's do.</summary>
    private static LegWorkload SetUpWorkload(params SetUpUse[] setUps) => new(Build: false, Test: false, []) { SetUps = setUps };

    /// <summary>
    /// What brings a leg's set-ups up and down, its record of who holds which kept in <paramref name="state"/> - read through
    /// <paramref name="holdsFiles"/>, the harness's file system where none is given - the wait for them to come down
    /// measured on <paramref name="clock"/> - the system's, where none is given - and each command's phase said to
    /// <paramref name="phasesOutput"/>, the harness's output where none is given, its log written through
    /// <paramref name="phasesFiles"/>, the harness's file system where none is given.
    /// </summary>
    private static (LegSetUps SetUps, SetUpHolds Holds) SetUpsFor(
        HarnessFactory harness,
        TempDirectory state,
        Func<TimeSpan, CancellationToken, Task>? wait = null,
        IProcessRunner? phases = null,
        TimeProvider? clock = null,
        IFileSystem? holdsFiles = null,
        IHarnessOutput? phasesOutput = null,
        IFileSystem? phasesFiles = null)
    {
        var holds = new SetUpHolds(holdsFiles ?? harness.FileSystem, harness.Output, harness.Identity, harness.Platform, () => state.Combine("setups.json"), wait: wait);
        var service = new SetUpService(
            harness.ContextLoader,
            harness.ProcessRunner,
            harness.Platform,
            new ActionToolPolicy(harness.Platform),
            HostDoubles.Floors(harness.Platform, harness.ProcessRunner),
            holds,
            harness.Output,
            AdmissionKit.ForCommands(harness, state.Combine("admission.json")));

        return (
            new LegSetUps(service, holds, new PhaseRunner(phases ?? harness.ProcessRunner, phasesFiles ?? harness.FileSystem, phasesOutput ?? harness.Output), harness.FileSystem, harness.Platform)
            {
                Clock = clock ?? TimeProvider.System,
            },
            holds);
    }

    /// <summary>
    /// A process runner that runs each request through <paramref name="inner"/>, each process it starts inheriting
    /// <paramref name="name"/> set to <paramref name="value"/> beneath what it is started with, names told apart as this
    /// machine tells them.
    /// </summary>
    private sealed class Inheriting(IProcessRunner inner, string name, string value) : IProcessRunner
    {
        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default) => inner.RunAsync(request, cancellationToken);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => inner.Locate(command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => inner.Locate(command, startsIn);

        public IReadOnlyDictionary<string, string?> Sees(IReadOnlyDictionary<string, string?> environment)
        {
            var seen = new Dictionary<string, string?>(StringComparer.FromComparison(EnvironmentVariables.NamesOnNamed(new HostPlatform().PlatformKey))) { [name] = value };

            foreach (var (key, held) in environment)
            {
                seen[key] = held;
            }

            return seen;
        }
    }

    /// <summary>A process runner that runs each request through <paramref name="inner"/>, noting the request first.</summary>
    private sealed class RequestsSeen(IProcessRunner inner) : IProcessRunner
    {
        private readonly ConcurrentQueue<ProcessRequest> _seen = new();

        /// <summary>Each request run, in the order it was asked.</summary>
        public IReadOnlyList<ProcessRequest> Seen => [.. _seen];

        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            _seen.Enqueue(request);
            return inner.RunAsync(request, cancellationToken);
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => inner.Locate(command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => inner.Locate(command, startsIn);
    }

    /// <summary>What the one leg of <paramref name="outcome"/> did with each set-up, as its document says.</summary>
    private static List<(string? Name, string? Up, string? Down)> SetUpFacts(CommandOutcome outcome)
    {
        using var document = JsonDocument.Parse(Assert.Single(outcome.Data));
        var leg = Assert.Single(document.RootElement.GetProperty("legs").EnumerateArray());

        return leg.TryGetProperty("setUps", out var setUps)
            ? [.. setUps.EnumerateArray().Select(setUp => (setUp.GetProperty("name").GetString(), setUp.GetProperty("up").GetString(), setUp.TryGetProperty("down", out var down) ? down.GetString() : null))]
            : [];
    }

    /// <summary>A leg on this machine and one on the ssh host.</summary>
    private static HarnessConfig TwoLegs(HarnessFactory harness) => new()
    {
        BuildConfigs = { ["debug"] = new BuildConfiguration() },
        Hosts = new HostsConfig { Ssh = { [HostName] = new SshHostConfig { RepositoryPath = HostTree } } },
        Legs =
        {
            ["native"] = HostDoubles.Leg(harness.Platform.PlatformKey, harness.Platform.Processor),
            ["arm"] = new LegConfig { Os = "linux", Processor = "arm64", Config = "debug", Ssh = HostName },
        },
    };

    /// <summary>This machine as it is, and the ssh host as a Linux arm64 machine that answers.</summary>
    private static RecordingInspector SshAndLocal(HarnessFactory harness) => new(host => host.Kind == HostKind.Local
        ? new HostReport { Host = host, Os = harness.Platform.PlatformKey, Processor = harness.Platform.Processor }
        : new HostReport { Host = host, Os = "linux", Processor = "arm64", Session = Session(host) });

    private static HostSession Session(HostId host)
        => new(new HostConnection { Host = host, Address = "192.0.2.10" }, ".dotnet/tools/dssharness");

    /// <summary>
    /// Runs the command over <paramref name="config"/>, a leg on this machine passing, and returns
    /// each leg's verdict and detail as the ledger a script reads reports them. Nothing may run on
    /// another machine: a leg that reached one would be a leg this run should not have started.
    /// </summary>
    private static async Task<Dictionary<string, (string? Verdict, string? Detail)>> RunAsync(
        TempDirectory temp,
        HarnessFactory harness,
        HarnessConfig config,
        RecordingInspector inspector,
        LegRunRequest request,
        RunLock? runLock = null,
        ISyncService? sync = null,
        Action<PlacedLeg>? ran = null,
        IProcessRunner? keepAwake = null,
        DeveloperEnvironmentProvider? developerEnvironments = null,
        LegAdmission? admission = null,
        ISyncTransportFactory? transports = null,
        IHarnessContextLoader? loader = null,
        Func<LegWork, LegEntry>? work = null)
    {
        var outcome = await OutcomeAsync(
            temp, harness, config, inspector, request, runLock, sync, ran, keepAwake, developerEnvironments: developerEnvironments, admission: admission,
            transports: transports, loader: loader, work: work);

        return Verdicts(outcome);
    }

    /// <summary>Each leg's verdict and detail in <paramref name="outcome"/>, as the ledger a script reads reports them.</summary>
    private static Dictionary<string, (string? Verdict, string? Detail)> Verdicts(CommandOutcome outcome)
    {
        using var document = JsonDocument.Parse(Assert.Single(outcome.Data));

        return document.RootElement.GetProperty("legs").EnumerateArray().ToDictionary(
            leg => leg.GetProperty("leg").GetString()!,
            leg => (leg.GetProperty("verdict").GetString(), leg.GetProperty("detail").GetString()));
    }

    /// <summary>
    /// A run whose request carries a watch tells it the run and its directory of records as it claims them, before any leg
    /// is placed; each leg it placed and where - in a copy of its own, or the tree itself - before any leg reads the tree;
    /// that a leg's copy is made, once its sync has ended and before the leg's work; and that each leg ended, with its line
    /// as it is kept. A leg in the tree itself has no copy to tell of.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AWatchedRun_IsToldEachLegPlaced_ItsCopyMadeBeforeItsWork_AndItsEnd(bool localCopy)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var config = WatchedConfig(harness, localCopy);

        await harness.InitializeHarnessAsync(temp.Path, token, config);
        temp.WriteFile("src/a.c", "int a;\n");
        await harness.CommitAllAsync(temp.Path, "initial", token);

        var transports = LocalOnlyTransports(harness);
        var said = new SaidWatch();
        var run = RunId.New();

        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null) { Workload = LegWorkload.BuildOnly, Watch = said },
            sync: SyncKit.Service(harness, loader: harness.ContextLoader, transports: transports),
            transports: transports,
            loader: harness.ContextLoader,
            runId: run,
            work: work =>
            {
                said.Add($"{work.Leg.Name} works");
                return new LegEntry { Leg = work.Leg.Name, Verdict = LegVerdict.Passed };
            });

        Assert.True(HarnessExit.Success == outcome.ExitCode, $"the run ended {outcome.ExitCode}: {outcome.Message}");
        Assert.Equal(
            localCopy
                ? [$"run {run.Value} began", "placed native in a copy", "copy of native made", "native works", "native ended"]
                : [$"run {run.Value} began", "placed native in the tree", "native works", "native ended"],
            said.Said);

        // Each leg's line as the ledger keeps it, told as it ends; and where the run keeps its records, as it claimed them:
        // the directory of its own id in the tree's runs.
        Assert.Equal(("native", LegVerdict.Passed), Assert.Single(said.Lines.Select(line => (line.Leg, line.Verdict))));
        PathAssert.Same((await harness.ContextLoader.LoadAsync(temp.Path, token)).Layout.RunDirectory(run.Value), said.RunDirectory!);
    }

    /// <summary>
    /// A leg whose copy's sync fails is never told of as having its copy: its watch hears that it was placed in a copy,
    /// and then that it ended, its line kept - so whoever waits for its copy stops waiting at its end.
    /// </summary>
    [Fact]
    public async Task ALegWhoseCopyIsNeverMade_IsToldOfOnlyAsItEnds()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var config = WatchedConfig(harness, localCopy: true);

        await harness.InitializeHarnessAsync(temp.Path, token, config);
        temp.WriteFile("src/a.c", "int a;\n");
        await harness.CommitAllAsync(temp.Path, "initial", token);

        var transports = LocalOnlyTransports(harness);
        var real = SyncKit.Service(harness, loader: harness.ContextLoader, transports: transports);
        var failing = Substitute.For<ISyncService>();
        failing.ReadSourceAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => real.ReadSourceAsync(call.ArgAt<string>(0), call.ArgAt<CancellationToken>(1)));
        failing.SyncAsync(Arg.Any<SyncSource>(), Arg.Any<ISyncTransport>(), Arg.Any<string>(), Arg.Any<SyncOptions>(), Arg.Any<CancellationToken>())
            .Returns<Task<SyncResult>>(_ => throw new IOException("the disk is full"));
        var said = new SaidWatch();
        var run = RunId.New();

        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null) { Workload = LegWorkload.BuildOnly, Watch = said },
            sync: failing,
            transports: transports,
            loader: harness.ContextLoader,
            runId: run,
            work: work =>
            {
                said.Add($"{work.Leg.Name} works");
                return new LegEntry { Leg = work.Leg.Name, Verdict = LegVerdict.Passed };
            });

        Assert.NotEqual(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal([$"run {run.Value} began", "placed native in a copy", "native ended"], said.Said);
    }

    /// <summary>
    /// A leg's line holds what the leg built of each file of its tree its digest names, taken as the line is made and told
    /// with it: a leg in a copy, each file as the run's reading of its tree read it - what the copy holds, whatever was
    /// written into the tree while the leg worked - and a leg in the tree itself, each file as the tree holds it as its work
    /// ends. A file its tree does not hold is one it holds nothing of, as is one there in a place the isolation hides.
    /// Its line holds where the leg builds too, in the tree it works in, with each file its project declares the build to make.
    /// </summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task ALegsLine_HoldsWhatTheLegBuiltOfEachFileItsDigestNames(bool localCopy, bool hidden)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var config = WatchedConfig(harness, localCopy);

        config.Projects[0].BuildOutputs.Add(BuildOutput.Everywhere("bin/app"));

        await harness.InitializeHarnessAsync(temp.Path, token, config);
        temp.WriteFile("src/a.c", "int a;\n");
        await harness.CommitAllAsync(temp.Path, "initial", token);

        var transports = LocalOnlyTransports(harness);
        var said = new SaidWatch();

        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null)
            {
                Workload = LegWorkload.BuildOnly,
                Watch = said,
                Isolation = hidden
                    ? new LegIsolationAnswer(new ExecutionIsolation(
                        IsolatedExecution.Legs,
                        AgentIsolationMode.Required,
                        new PassThroughMechanism(),
                        new IsolationProfile([new IsolatedPath(temp.Combine("src"), Directory: true)], []),
                        null,
                        null))
                    : null,
            },
            sync: SyncKit.Service(harness, loader: harness.ContextLoader, transports: transports),
            transports: transports,
            loader: harness.ContextLoader,
            work: work =>
            {
                // Written into the tree while the leg works: a fold landing, or the leg's own work in the tree itself.
                File.WriteAllText(temp.Combine("src/a.c"), "int b;\n");

                return new LegEntry
                {
                    Leg = work.Leg.Name,
                    Verdict = LegVerdict.Failed,
                    TailPhase = "build",
                    Digest = ResultDigest.Of(
                        [new Diagnostic("gcc", "error", null, "'x' undeclared", "src/a.c", 1, 5), new Diagnostic("gcc", "error", null, "'y' undeclared", "src/gone.c", 2, 5)],
                        [],
                        []),
                };
            });

        Assert.Equal(HarnessExit.CommandFailed, outcome.ExitCode);
        Assert.Equal(
            hidden
                ? []
                : new Dictionary<string, FileContent> { ["src/a.c"] = FileContent.Of(System.Text.Encoding.UTF8.GetBytes(localCopy ? "int a;\n" : "int b;\n")) },
            Assert.Single(said.Lines).Tree!.Built);

        var tree = said.Lines[0].Tree!;

        Assert.StartsWith(Path.Combine(tree.Path, "build"), tree.Build!.Directory, StringComparison.Ordinal);
        Assert.Equal([Path.Combine(tree.Build.Directory, "bin/app")], tree.Build.Outputs);
    }

    /// <summary>One leg this machine runs, in a copy of its own where <paramref name="localCopy"/>, under no limit on its paths.</summary>
    private static HarnessConfig WatchedConfig(HarnessFactory harness, bool localCopy) => new()
    {
        BuildConfigs = { ["debug"] = new BuildConfiguration() },
        Projects = { new ProjectConfig { Name = "app", Type = "dotnet", Path = "." } },
        Toolchains = { ["gcc"] = new ToolchainConfig { Platforms = [harness.Platform.PlatformKey] } },
        Legs = { ["native"] = new LegConfig { Os = harness.Platform.PlatformKey, Processor = harness.Platform.Processor, Config = "debug", Project = "app", Toolchain = "gcc", LocalCopy = localCopy } },
        Worktrees = new WorktreeSettings { PathLimit = 1000 },
    };

    /// <summary>What a run told its watch, and what its legs did beside it, in order.</summary>
    private sealed class SaidWatch : ILegRunWatch
    {
        private readonly List<string> _said = [];

        /// <summary>Everything said, in order.</summary>
        public IReadOnlyList<string> Said
        {
            get
            {
                lock (_said)
                {
                    return [.. _said];
                }
            }
        }

        /// <summary>The run's directory of records, as the run told it; null before it did.</summary>
        public string? RunDirectory { get; private set; }

        /// <summary>Each leg's line as it ended, in order.</summary>
        public List<LegEntry> Lines { get; } = [];

        public void Began(RunId run, string runDirectory)
        {
            RunDirectory = runDirectory;
            Add($"run {run.Value} began");
        }

        public void Placed(IReadOnlyList<LegPlace> legs)
        {
            foreach (var leg in legs)
            {
                Add($"placed {leg.Leg} in {(leg.InACopy ? "a copy" : "the tree")}");
            }
        }

        public void CopyMade(string leg) => Add($"copy of {leg} made");

        public void Ended(LegEntry line)
        {
            lock (_said)
            {
                Lines.Add(line);
            }

            Add($"{line.Leg} ended");
        }

        public void OutagesKept(string leg, string record) => Add($"tries of {leg} kept in {record}");

        public void Admitting(string leg, string asking, AdmissionTold told) => Add($"{asking} of {leg}: {told.Stage}");

        public void Add(string said)
        {
            lock (_said)
            {
                _said.Add(said);
            }
        }
    }

    /// <summary>
    /// A leg with localCopy that this machine runs works in a copy of its tree kept in the tree's own .legs, named by its
    /// variant's key: the run reads the tree once, syncs the copy from that reading, and the leg works there - by the
    /// configuration the reading carried, its records in the run's own directory - holding the copy, never the tree. Its
    /// lines say where it works and which reading its copy holds, and the ledger's tree says the same.
    /// </summary>
    [Fact]
    public async Task ALegWithLocalCopy_WorksInACopyOfItsTreeKeptInTheTreesOwnLegs()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var run = RunId.New();
        var config = new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Projects = { new ProjectConfig { Name = "app", Type = "dotnet", Path = "." } },
            Toolchains = { ["gcc"] = new ToolchainConfig { Platforms = [harness.Platform.PlatformKey] } },
            Legs = { ["native"] = new LegConfig { Os = harness.Platform.PlatformKey, Processor = harness.Platform.Processor, Config = "debug", Project = "app", Toolchain = "gcc", LocalCopy = true } },
            Worktrees = new WorktreeSettings { PathLimit = 1000 },
        };

        await harness.InitializeHarnessAsync(temp.Path, token, config);
        temp.WriteFile("src/a.c", "int a;\n");
        await harness.CommitAllAsync(temp.Path, "initial", token);

        var transports = LocalOnlyTransports(harness);
        string? workedIn = null;
        string? ranBy = null;
        BuildRequest? build = null;

        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.BuildOnly },
            sync: SyncKit.Service(harness, loader: harness.ContextLoader, transports: transports),
            transports: transports,
            loader: harness.ContextLoader,
            runId: run,
            work: work =>
            {
                workedIn = work.Context.Layout.RepositoryRoot;
                ranBy = work.RunDirectory;
                build = work.Leg.BuildRequestFor(work.Context.Config, work.RunDirectory);
                return new LegEntry { Leg = work.Leg.Name, Verdict = LegVerdict.Passed };
            });

        Assert.True(HarnessExit.Success == outcome.ExitCode, $"the run ended {outcome.ExitCode}: {outcome.Message}");

        var variant = VariantKey.For(config, config.Legs["native"], harness.Platform.PlatformKey);

        var copy = LegCopies.PathOf(temp.Path, variant);

        Assert.True(Directory.Exists(copy), $"no copy was made at '{copy}'");
        Assert.True(File.Exists(Path.Combine(copy, "src", "a.c")), "the copy holds none of the tree");
        Assert.Equal(copy, workedIn);
        Assert.Equal(copy, build!.TreeRoot);
        Assert.Equal(temp.Path, build.CopyOf);
        Assert.StartsWith(Path.Combine(temp.Path, ".harness-config", "runs") + Path.DirectorySeparatorChar, ranBy, StringComparison.Ordinal);

        var lines = (harness.StandardOutput.ToString() + harness.StandardError.ToString()).Split('\n').Select(line => line.TrimEnd('\r')).ToList();

        Assert.Contains($"test: native: starting on local, in its copy '{copy}'", lines);
        Assert.Contains($"test: native: sync of '{copy}' on local", lines);

        using var document = JsonDocument.Parse(Assert.Single(outcome.Data));
        var leg = Assert.Single(document.RootElement.GetProperty("legs").EnumerateArray());
        var tree = leg.GetProperty("tree");

        Assert.Equal(copy, tree.GetProperty("path").GetString());
        Assert.Equal(temp.Path, tree.GetProperty("copyOf").GetString());
        Assert.Equal(run.Value, tree.GetProperty("readBy").GetString());

        // A repository of its own, as every copy a sync makes is: git answers there for the copy, never for the tree.
        Assert.Equal("true", (await harness.RunGitAsync(copy, ["rev-parse", "--is-inside-work-tree"], token)).StandardOutput.Trim());
    }

    /// <summary>
    /// A fold holds the tree it writes, whole - and nothing of a leg that works in a copy of that tree: the two no longer
    /// refuse each other, where the same leg in place is refused for the fold's whole length.
    /// </summary>
    [Fact]
    public async Task AFoldHoldingTheTree_RefusesALegInPlace_AndNotALegInACopyOfIt()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var config = new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Projects = { new ProjectConfig { Name = "app", Type = "dotnet", Path = "." } },
            Toolchains = { ["gcc"] = new ToolchainConfig { Platforms = [harness.Platform.PlatformKey] } },
            Legs = { ["native"] = new LegConfig { Os = harness.Platform.PlatformKey, Processor = harness.Platform.Processor, Config = "debug", Project = "app", Toolchain = "gcc", LocalCopy = true } },
            Worktrees = new WorktreeSettings { PathLimit = 1000 },
        };

        await harness.InitializeHarnessAsync(temp.Path, token, config);
        temp.WriteFile("src/a.c", "int a;\n");
        await harness.CommitAllAsync(temp.Path, "initial", token);

        var layout = new HarnessLayout(temp.Path, temp.Path);

        await using (await new RunLock(harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord).AcquireAsync(
            layout,
            new LockRequest { Host = HostId.Local.ToString(), Tree = temp.Path, Scope = LockScope.TreeExclusive, RunId = RunId.New(), Command = "fold-agent" },
            token))
        {
            var transports = LocalOnlyTransports(harness);
            var verdicts = await RunAsync(
                temp,
                harness,
                config,
                SshAndLocal(harness),
                new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.BuildOnly },
                sync: SyncKit.Service(harness, loader: harness.ContextLoader, transports: transports),
                transports: transports,
                loader: harness.ContextLoader);

            Assert.Equal("passed", verdicts["native"].Verdict);
        }

        var inPlaceConfig = new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Legs = { ["native"] = new LegConfig { Os = harness.Platform.PlatformKey, Processor = harness.Platform.Processor, Config = "debug" } },
        };

        var inPlace = await RunAsync(
            temp,
            harness,
            inPlaceConfig,
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.BuildOnly, LocalTrees = LocalTrees.InPlace },
            loader: LocalOnlyLoader(inPlaceConfig, temp.Path));

        // The fold is over, so the leg in place runs in its tree - as it would have been refused while it lasted.
        Assert.Equal("passed", inPlace["native"].Verdict);
    }

    /// <summary>
    /// A run whose leg is to work in a copy, in a tree whose .legs git does not ignore, is refused before anything is
    /// made: naming init, exit 13, with no copy and no reading - as a sweep is for the workers it would make there - and
    /// no claim on a directory of records, so the next run, once the refused one has ended, finds no run abandoned.
    /// </summary>
    [Fact]
    public async Task ARunWhoseLegWouldWorkInACopy_WhereGitDoesNotIgnoreTheLegs_IsRefusedNamingInit()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var run = RunId.New();

        // The refused run as a process of this machine that has ended by the time the next run starts, as a command's has.
        var ended = Substitute.For<IProcessIdentity>();

        ended.CurrentMachine.Returns(Environment.MachineName);
        ended.CurrentId.Returns(int.MaxValue - 1);
        ended.Current.Returns("a-process-that-has-gone");
        var config = new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Projects = { new ProjectConfig { Name = "app", Type = "dotnet", Path = "." } },
            Toolchains = { ["gcc"] = new ToolchainConfig { Platforms = [harness.Platform.PlatformKey] } },
            Legs = { ["native"] = new LegConfig { Os = harness.Platform.PlatformKey, Processor = harness.Platform.Processor, Config = "debug", Project = "app", Toolchain = "gcc", LocalCopy = true } },
            Worktrees = new WorktreeSettings { PathLimit = 1000 },
        };

        await harness.InitializeHarnessAsync(temp.Path, token, config);
        await harness.CommitAllAsync(temp.Path, "initial", token);

        // The tree's ignore rules, as a branch that predates them holds it: nothing ignores .legs.
        var ignore = Path.Combine(temp.Path, ".gitignore");
        File.WriteAllLines(ignore, File.ReadAllLines(ignore).Where(rule => !rule.Contains(HarnessLayout.LegsDirectoryName, StringComparison.Ordinal)));

        var transports = LocalOnlyTransports(harness);
        var read = false;

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => OutcomeAsync(
            temp,
            harness,
            config,
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.BuildOnly },
            sync: ReadBy(SyncKit.Service(harness, loader: harness.ContextLoader, transports: transports), () => read = true),
            transports: transports,
            logs: new LogOwnership(harness.FileSystem, harness.Output, ended),
            runId: run,
            loader: harness.ContextLoader));

        Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
        Assert.Contains($"git does not ignore '{HarnessLayout.LegsDirectoryName}/", refusal.Message, StringComparison.Ordinal);
        Assert.Contains($"Run '{ToolPackage.Command} init'", refusal.Message, StringComparison.Ordinal);
        Assert.False(read, "the tree was read for a copy that was never made");

        var variant = VariantKey.For(config, config.Legs["native"], harness.Platform.PlatformKey);

        Assert.False(Directory.Exists(LegCopies.PathOf(temp.Path, variant)));

        // No claim and no directory of records: --json names none, and none is there.
        var records = new HarnessLayout(temp.Path, temp.Path).RunDirectory(run.Value);

        Assert.False(File.Exists(LogOwnership.OwnerFile(records)), "the refused run left its claim on its directory of records");
        Assert.False(Directory.Exists(records), "the refused run left a directory of records it never named");

        // The next run, its leg in place, says no earlier run was abandoned: the refused one was not.
        var before = harness.StandardError.ToString().Length;

        var next = await OutcomeAsync(
            temp,
            harness,
            config,
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.BuildOnly, LocalTrees = LocalTrees.InPlace },
            loader: harness.ContextLoader);

        Assert.Equal(HarnessExit.Success, next.ExitCode);
        Assert.DoesNotContain("WARN", harness.StandardError.ToString()[before..], StringComparison.Ordinal);
    }

    /// <summary>
    /// A directory this tool did not make where a leg's copy is kept refuses the run, exit 13, in the words a host's
    /// copy is refused - with no takeover offered, for none is: move it away, or run the leg in its tree - and the
    /// directory is left as it was.
    /// </summary>
    [Fact]
    public async Task ADirectoryThisToolDidNotMake_AtTheCopysPath_RefusesTheRunAndIsLeftAsItWas()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var token = TestContext.Current.CancellationToken;
        var config = new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Projects = { new ProjectConfig { Name = "app", Type = "dotnet", Path = "." } },
            Toolchains = { ["gcc"] = new ToolchainConfig { Platforms = [harness.Platform.PlatformKey] } },
            Legs = { ["native"] = new LegConfig { Os = harness.Platform.PlatformKey, Processor = harness.Platform.Processor, Config = "debug", Project = "app", Toolchain = "gcc", LocalCopy = true } },
            Worktrees = new WorktreeSettings { PathLimit = 1000 },
        };

        await harness.InitializeHarnessAsync(temp.Path, token, config);
        await harness.CommitAllAsync(temp.Path, "initial", token);

        var variant = VariantKey.For(config, config.Legs["native"], harness.Platform.PlatformKey);
        var somebodys = LegCopies.PathOf(temp.Path, variant);

        Directory.CreateDirectory(Path.Combine(somebodys, "mine"));
        File.WriteAllText(Path.Combine(somebodys, "mine", "a.c"), "int a;\n");

        var transports = LocalOnlyTransports(harness);

        var outcome = await OutcomeAsync(
            temp,
            harness,
            config,
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.BuildOnly },
            sync: SyncKit.Service(harness, loader: harness.ContextLoader, transports: transports),
            transports: transports,
            loader: harness.ContextLoader);

        Assert.Equal(HarnessExit.Refused, outcome.ExitCode);
        Assert.Contains($"'{somebodys}' on local exists and the harness did not create it", outcome.Message, StringComparison.Ordinal);
        Assert.Contains("move it away, or run the leg with --in-place. Nothing was changed.", outcome.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("--adopt", outcome.Message, StringComparison.Ordinal);

        Assert.Equal("int a;\n", await File.ReadAllTextAsync(Path.Combine(somebodys, "mine", "a.c"), token));
        Assert.Equal(["mine"], Directory.GetFileSystemEntries(somebodys).Select(Path.GetFileName));
    }

    /// <summary>
    /// A leg this machine ran names its own directory of records and the logs in it - once, in the run's closing lines and
    /// from the run's directory said there, where it is the run's one leg - and its JSON holds them as <c>records</c> and <c>logs</c>, with no
    /// <c>hostRunId</c>, which a leg here has not.
    /// </summary>
    [Fact]
    public async Task ALegThisMachineRan_NamesItsOwnRecords_InItsClosingLinesOnce_AndInItsJson()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = OneLeg(harness);
        var kept = new List<string>();

        async Task<CommandOutcome> RunOnceAsync(bool json)
            => await OutcomeAsync(
                temp,
                harness,
                config,
                SshAndLocal(harness),
                new LegRunRequest(temp.Path, null, Json: json) { Workload = LegWorkload.BuildOnly },
                loader: LocalOnlyLoader(config, temp.Path),
                work: work =>
                {
                    var records = new LegRecords(work.RunDirectory, work.Leg.Name);

                    Directory.CreateDirectory(records.Directory);
                    File.WriteAllText(records.PhaseLog("configure"), "cmake\n");
                    File.WriteAllText(records.PhaseLog("build"), "cc\n");
                    File.WriteAllText(records.PhaseLog("test"), "tests\n");
                    kept.Add(records.Directory);

                    return new LegEntry { Leg = work.Leg.Name, Verdict = LegVerdict.Passed };
                });

        var asJson = await RunOnceAsync(json: true);

        Assert.Equal(HarnessExit.Success, asJson.ExitCode);

        var leg = Assert.Single(JsonDocument.Parse(Assert.Single(asJson.Data)).RootElement.GetProperty("legs").EnumerateArray());

        Assert.Equal(kept[0], leg.GetProperty("records").GetString());
        Assert.Equal(
            [("build", "build.log"), ("configure", "configure.log"), ("test", "test.log")],
            leg.GetProperty("logs").EnumerateArray().Select(log => (log.GetProperty("phase").GetString(), Path.GetFileName(log.GetProperty("file").GetString()))));
        Assert.False(leg.TryGetProperty("hostRunId", out _));

        var asText = await RunOnceAsync(json: false);

        Assert.Equal(HarnessExit.Success, asText.ExitCode);

        // One leg's run ends on one line, which names its records once - whole, for the test stands in another directory.
        Assert.Empty(asText.Details ?? []);
        Assert.EndsWith($", {Path.GetDirectoryName(kept[1])}", asText.Message, StringComparison.Ordinal);
        Assert.StartsWith("native passed", asText.Message, StringComparison.Ordinal);

        var lines = (harness.StandardOutput.ToString() + harness.StandardError.ToString()).Split('\n').Select(line => line.TrimEnd('\r')).ToList();

        // Said once: one leg's verdict is followed by the closing lines at once.
        Assert.DoesNotContain(lines, line => line.Contains("native: logs of native", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, line => line.Contains(kept[0], StringComparison.Ordinal));
    }

    /// <summary>
    /// A run whose legs a lock another run holds turned away ends 13, and says beside its code that the lock is why: the
    /// one refusal a caller that can wait waits out rather than puts right - in its ledger and as text alike.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARunWhoseLegsAHeldLockTurnedAway_SaysTheLockIsWhy(bool json)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = OneLeg(harness);
        var layout = new HarnessLayout(temp.Path, temp.Path);

        await using (await new RunLock(harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord).AcquireAsync(
            layout,
            new LockRequest { Host = HostId.Local.ToString(), Tree = temp.Path, Scope = LockScope.TreeExclusive, RunId = RunId.New(), Command = "fold-agent" },
            TestContext.Current.CancellationToken))
        {
            var outcome = await OutcomeAsync(
                temp,
                harness,
                config,
                SshAndLocal(harness),
                new LegRunRequest(temp.Path, null, Json: json) { Workload = LegWorkload.BuildOnly },
                loader: LocalOnlyLoader(config, temp.Path));

            Assert.Equal(HarnessExit.Refused, outcome.ExitCode);
            Assert.Equal(OutcomeCause.LockHeld, outcome.Cause);
        }
    }

    /// <summary>
    /// A run that ends 13 for anything but a lock its legs met, or ends otherwise with a leg a lock turned away among
    /// worse, says nothing of a lock: only where a held lock is what its code says is there a run to wait for.
    /// </summary>
    [Theory]
    [InlineData(LegVerdict.Passed, HarnessExit.Success)]
    [InlineData(LegVerdict.Failed, HarnessExit.CommandFailed)]
    [InlineData(LegVerdict.Poisoned, HarnessExit.InternalError)]
    [InlineData(LegVerdict.RefusedLocked, HarnessExit.Refused)]
    public async Task OnlyACodeAHeldLockDecides_SaysTheLockIsWhy(LegVerdict verdict, int exitCode)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();

        var outcome = await OutcomeAsync(
            temp,
            harness,
            OneLeg(harness),
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null) { Workload = LegWorkload.Copy },
            work: leg => new LegEntry { Leg = leg.Leg.Name, Verdict = verdict, Detail = "as the leg's work said" });

        Assert.Equal(exitCode, outcome.ExitCode);
        Assert.Equal(verdict == LegVerdict.RefusedLocked ? OutcomeCause.LockHeld : OutcomeCause.None, outcome.Cause);
    }

    /// <summary>A leg refused before its work began kept no records: no line names any, and its JSON holds none.</summary>
    [Fact]
    public async Task ALegRefusedBeforeItsWork_NamesNoRecords()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = OneLeg(harness);
        var layout = new HarnessLayout(temp.Path, temp.Path);

        await using (await new RunLock(harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord).AcquireAsync(
            layout,
            new LockRequest { Host = HostId.Local.ToString(), Tree = temp.Path, Scope = LockScope.TreeExclusive, RunId = RunId.New(), Command = "fold-agent" },
            TestContext.Current.CancellationToken))
        {
            var outcome = await OutcomeAsync(
                temp,
                harness,
                config,
                SshAndLocal(harness),
                new LegRunRequest(temp.Path, null, Json: true) { Workload = LegWorkload.BuildOnly },
                loader: LocalOnlyLoader(config, temp.Path));

            var leg = Assert.Single(JsonDocument.Parse(Assert.Single(outcome.Data)).RootElement.GetProperty("legs").EnumerateArray());

            Assert.Equal("refused-locked", leg.GetProperty("verdict").GetString());
            Assert.False(leg.TryGetProperty("records", out _));
            Assert.False(leg.TryGetProperty("logs", out _));
            Assert.DoesNotContain("logs of native", harness.StandardOutput.ToString(), StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// A leg in place that ends inputs-moved names the remedy after its detail - the leg's key, the default, the option -
    /// where the command could have run it on a copy; a leg that worked in a copy does not, nor a command that takes no
    /// such option, nor a leg no command could run on a copy of its own: one another machine sent here, which works in
    /// the copy that machine made whatever its key says, and one typed in a copy a sync made.
    /// </summary>
    [Theory]
    [InlineData(false, null, false, true)]
    [InlineData(true, null, false, false)]
    [InlineData(false, "ssh", false, false)]
    [InlineData(false, "wsl", false, false)]
    [InlineData(false, null, true, false)]
    public async Task ALegInPlaceThatEndsInputsMoved_NamesTheRemedy_WhereTheCommandCouldHaveRunItOnACopy(
        bool inPlace,
        string? sentBy,
        bool syncedCopy,
        bool namesIt)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = OneLeg(harness);

        config.Hosts.Ssh[HostName] = new SshHostConfig { RepositoryPath = HostTree };
        config.Hosts.Wsl["Ubuntu"] = new WslHostConfig { RepositoryPath = "/home/dev/repo" };

        HostId? here = sentBy switch
        {
            null => null,
            "ssh" => HostId.Ssh(HostName),
            "wsl" => HostId.Wsl("Ubuntu"),
            _ => throw new ArgumentOutOfRangeException(nameof(sentBy), sentBy, "no host of that kind sends a leg here"),
        };

        var verdicts = await RunAsync(
            temp,
            harness,
            config,
            SshAndLocal(harness),
            new LegRunRequest(temp.Path, null, Json: true, Here: here)
            {
                Workload = LegWorkload.BuildOnly,
                LocalTrees = inPlace ? LocalTrees.InPlace : LocalTrees.AsConfigured,
            },
            loader: HostDoubles.Loader(config, temp.Path, syncedCopy: syncedCopy),
            work: _ => new LegEntry { Leg = "native", Verdict = LegVerdict.InputsMoved, Detail = "1 input changed: src/a.c" });

        Assert.Equal("inputs-moved", verdicts["native"].Verdict);

        if (namesIt)
        {
            Assert.EndsWith(
                $"1 input changed: src/a.c; the leg worked in '{temp.Path}' itself - legs.native.localCopy, defaults.localCopy for every leg, "
                + "or --local-copy for one run, runs it on a copy a later write does not reach",
                verdicts["native"].Detail,
                StringComparison.Ordinal);
        }
        else
        {
            Assert.Equal("1 input changed: src/a.c", verdicts["native"].Detail);
        }
    }

    /// <summary>The transports of a run that reaches no host: this machine's own, for its legs' copies.</summary>
    private static ISyncTransportFactory LocalOnlyTransports(HarnessFactory harness)
    {
        var transports = Substitute.For<ISyncTransportFactory>();

        transports.For(Arg.Any<HostReport>()).Returns(call => call.Arg<HostReport>().Host.Kind == HostKind.Local
            ? (ISyncTransport)SyncKit.Transport(harness)
            : throw new InvalidOperationException("this test reaches no host"));

        return transports;
    }

    /// <summary>A loader that answers no copy: a run whose legs work in their trees, whatever configuration it is given.</summary>
    private static IHarnessContextLoader LocalOnlyLoader(HarnessConfig config, string root) => HostDoubles.Loader(config, root);

    /// <summary>A sync service that notes, in <paramref name="read"/>, that a tree was read through it.</summary>
    private static ISyncService ReadBy(ISyncService sync, Action read)
    {
        var wrapped = Substitute.For<ISyncService>();

        wrapped.ReadSourceAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => { read(); return sync.ReadSourceAsync(call.ArgAt<string>(0), call.ArgAt<CancellationToken>(1)); });

        wrapped.SyncAsync(Arg.Any<SyncSource>(), Arg.Any<ISyncTransport>(), Arg.Any<string>(), Arg.Any<SyncOptions>(), Arg.Any<CancellationToken>())
            .Returns(call => sync.SyncAsync(call.ArgAt<SyncSource>(0), call.ArgAt<ISyncTransport>(1), call.ArgAt<string>(2), call.ArgAt<SyncOptions>(3), call.ArgAt<CancellationToken>(4)));

        return wrapped;
    }

    /// <summary>
    /// Runs the command over <paramref name="config"/>, a leg on this machine passing unless
    /// <paramref name="work"/> says otherwise, and returns how it ended - handing <paramref name="reached"/>, where one is
    /// given, what the run reached as a use case answers it. The tree is the repository's root unless
    /// <paramref name="tree"/> names a worktree of it, and the run is <paramref name="runId"/> where one is given; a use
    /// case <paramref name="through"/> names runs it over the leg run, with its own work, in place of the test's. The waits
    /// between the tries a stage on a lost host is given are timed by <paramref name="clock"/>, where one is given.
    /// </summary>
    private static async Task<CommandOutcome> OutcomeAsync(
        TempDirectory temp,
        HarnessFactory harness,
        HarnessConfig config,
        RecordingInspector inspector,
        LegRunRequest request,
        RunLock? runLock = null,
        ISyncService? sync = null,
        Action<PlacedLeg>? ran = null,
        IProcessRunner? keepAwake = null,
        string? tree = null,
        Func<LegWork, LegEntry>? work = null,
        LogOwnership? logs = null,
        ScriptedHostCommands? hosts = null,
        DeveloperEnvironmentProvider? developerEnvironments = null,
        LegAdmission? admission = null,
        ISyncTransportFactory? transports = null,
        Func<LegWork, CancellationToken, Task<LegEntry>>? workAsync = null,
        CommandOrigin? origin = null,
        IFileSystem? fileSystem = null,
        IWslPageCache? pageCache = null,
        IRepositoryTrees? trees = null,
        CancellationToken? cancellationToken = null,
        RunId? runId = null,
        IHarnessContextLoader? loader = null,
        LegSetUps? setUps = null,
        IProcessRunner? versionProbes = null,
        IHarnessOutput? output = null,
        RunStops? stops = null,
        MachineSettingsFile? machineSettings = null,
        Action<LegRunResult>? reached = null,
        HostAsks? asks = null,
        IProcessContext? process = null,
        Func<LegRunService, IHarnessContextLoader, RunId, CancellationToken, Task<LegRunResult>>? through = null,
        TimeProvider? clock = null,
        UnusedVariants? unused = null,
        HostVariantRecord? sent = null,
        LegMachines? machines = null)
    {
        var loading = loader ?? HostDoubles.Loader(config, tree ?? temp.Path, temp.Path);
        var run = runId ?? RunId.New();
        var claims = logs ?? new LogOwnership(harness.FileSystem, harness.Output, harness.Identity);
        var reachedBy = hosts ?? new ScriptedHostCommands((_, command) => throw HostResults.Unexpected(command));
        var syncs = sync ?? SyncKit.ServiceDouble();

        // Each host's copy as this run's sync leaves it, unless the test says what it holds: a sync double writes nothing.
        var copies = transports ?? SyncKit.CopiesHolding(new CopyReading(run.Value, null, 0));

        var service = new LegRunService(
            loading,
            new LegsService(loading, inspector, new KnownTrees(), harness.Platform, harness.Output, harness.FileSystem, machines: machines),
            new LegExecutor(harness.Platform, harness.Output),
            runLock ?? new RunLock(harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord),
            claims,
            syncs,
            copies,
            new RemoteLegRunner(reachedBy, harness.Output),

            // Never this machine's own record of its heavy legs: a test's slots are its own.
            admission ?? AdmissionKit.Admission(harness, AdmissionRecord(temp), new ScriptedGauge(10), new ManualClock()),
            pageCache ?? new ScriptedPageCache(),
            trees ?? new KnownTrees(),
            new KeepAwake(keepAwake ?? new HeldProcesses(), harness.Output),
            developerEnvironments ?? NoDeveloperEnvironment(harness),
            HostDoubles.Floors(harness.Platform, versionProbes ?? harness.ProcessRunner, harness.FilePermissions),
            harness.GitClient,
            harness.PathBudget,
            fileSystem ?? harness.FileSystem,
            harness.Platform,
            harness.FilePermissions,
            harness.Windows,
            output ?? harness.Output,
            stops ?? new RunStops(harness.FileSystem, harness.Identity, harness.Output, claims),
            harness.RunStates(),
            new LeftOnHosts(new HostRunStates(inspector, reachedBy, harness.Output), copies, syncs, harness.FileSystem, harness.Output, TimeProvider.System),

            // Never this machine's own settings file: a test's machine declares what the test writes, and nothing else.
            machineSettings ?? HostDoubles.MachineSettings(harness.FileSystem),
            origin,
            setUps,
            asks: asks,
            process: process,
            clock: clock,
            unused: unused,
            sent: sent);

        // What the run reached, as a use case answers it - the one the test runs it through, where it names one - and the
        // outcome the command makes of it.
        var result = through is not null
            ? await through(service, loading, run, cancellationToken ?? TestContext.Current.CancellationToken)
            : await service.ExecuteAsync(
                "test",
                run,
                request,
                (leg, token) =>
                {
                    ran?.Invoke(leg.Leg);
                    return workAsync?.Invoke(leg, token)
                        ?? Task.FromResult(work?.Invoke(leg) ?? new LegEntry { Leg = leg.Leg.Name, Verdict = LegVerdict.Passed });
                },
                cancellationToken ?? TestContext.Current.CancellationToken);

        reached?.Invoke(result);

        return result.ToOutcome(request.Json, (output ?? harness.Output).Shown);
    }

    /// <summary>A front end's sink of events, keeping each as it is given.</summary>
    private sealed class RecordingSink : IRunEvents
    {
        public List<RunEvent> Seen { get; } = [];

        public void Emit(RunEvent @event) => Seen.Add(@event);
    }
}
