using System.Globalization;
using System.Text.Json;
using NSubstitute;
using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Legs;
using DssHarness.Core.Mutations;
using DssHarness.Core.Output;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;
using DssHarness.Core.Sync;
using DssHarness.Core.Worktrees;

namespace DssHarness.Tests;

/// <summary>
/// A consumer's host filled its disk with two builds at once, and nothing could free it: a build from clean
/// fills it again, deleting the worktree takes its local tree too. clean removes a leg's build directory
/// where the leg runs, writing nothing there first, and never from under a build of it.
/// </summary>
public sealed class CleanServiceTests
{
    private const string HostName = "pi";

    private const string HostTree = "/home/pi/repo";

    /// <summary>
    /// A leg on this machine has its build directory removed, and its line says what it held and the room
    /// left on its filesystem, in words and as data. Nothing is written first: no lock file, no records.
    /// </summary>
    [Fact]
    public async Task ALegsBuildDirectory_IsRemoved_SayingWhatItHeldAndTheRoomLeft_AndNothingIsWritten()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var directory = BuildDirectory(temp, harness, config);
        File.WriteAllText(Written(Path.Combine(directory, "obj", "deep", "a.o")), new string('a', 1000));

        var (outcome, leg) = await CleanAsync(temp, harness, config);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal("passed", leg.GetProperty("verdict").GetString());
        Assert.StartsWith($"removed 1000 bytes from '{directory}'; ", leg.GetProperty("detail").GetString(), StringComparison.Ordinal);
        Assert.Contains(" free of ", leg.GetProperty("detail").GetString(), StringComparison.Ordinal);

        var space = leg.GetProperty("space");
        Assert.Equal(directory, space.GetProperty("directory").GetString());
        Assert.Equal(1000, space.GetProperty("buildBytes").GetInt64());
        Assert.True(space.GetProperty("removed").GetBoolean());
        Assert.True(space.GetProperty("disk").GetProperty("totalBytes").GetInt64() > 0);

        Assert.False(Directory.Exists(directory));
        Assert.Equal([], Directory.GetDirectories(Path.GetDirectoryName(directory)!));
        Assert.False(File.Exists(new HarnessLayout(temp.Path, temp.Path).LockFile));
    }

    /// <summary>
    /// A host cleaning a leg for another machine names the build directory from its home, as <c>~</c>, in words
    /// and as data: the machine that asked puts both in its own output.
    /// </summary>
    [Fact]
    public async Task AHostAnsweringAnotherMachine_NamesTheBuildDirectoryFromItsHome()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory(home: HostDoubles.HomeAt(temp.Path));
        var config = OneLocalLeg(harness);
        var directory = BuildDirectory(temp, harness, config);
        File.WriteAllText(Written(Path.Combine(directory, "a.o")), "a");
        var shown = "~" + directory[temp.Path.Length..];

        var (outcome, leg) = await CleanAsync(temp, harness, config);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.StartsWith($"removed 1 byte from '{shown}'; ", leg.GetProperty("detail").GetString(), StringComparison.Ordinal);
        Assert.Equal(shown, leg.GetProperty("space").GetProperty("directory").GetString());
    }

    /// <summary>
    /// A host cleaning for another machine that can place no leg says why from its home too: the ledger it ends
    /// with hands each leg's reason to the machine that asked, which puts it in its own output.
    /// </summary>
    [Fact]
    public async Task AHostAnsweringAnotherMachine_NamesItsHomeAsTilde_WhenNoLegCanBeCleaned()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory(home: HostDoubles.HomeAt(temp.Path));
        var gone = temp.Combine("gone");
        var inspector = new RecordingInspector(host => new HostReport { Host = host, Reason = $"'{gone}' could not be read" });

        var (outcome, leg) = await CleanAsync(temp, harness, OneLocalLeg(harness), inspector);

        Assert.Equal(LegsExit.Unavailable, outcome.ExitCode);
        Assert.EndsWith($"'{Path.Combine("~", "gone")}' could not be read", leg.GetProperty("detail").GetString(), StringComparison.Ordinal);
        Assert.DoesNotContain(temp.Path, leg.GetProperty("detail").GetString()!, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// A dry run says what each build directory holds and the room beside it, and removes nothing. What it measures of
    /// the build directory never reaches the tree's slot for workers: a worker's build there is counted as the worker's
    /// alone.
    /// </summary>
    [Fact]
    public async Task ADryRun_SaysWhatTheBuildDirectoryHolds_AndRemovesNothing()
    {
        using var temp = new TempDirectory();
        using var workers = new Workers(temp);
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var directory = BuildDirectory(temp, harness, config);
        var file = Written(Path.Combine(directory, "a.o"));
        File.WriteAllText(file, new string('a', 2048));
        workers.Made(Variant(harness, config), 1, 4096);

        var (outcome, leg) = await CleanAsync(temp, harness, config, dryRun: true);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.StartsWith($"2 KiB in '{directory}'; ", leg.GetProperty("detail").GetString(), StringComparison.Ordinal);
        Assert.False(leg.GetProperty("space").GetProperty("removed").GetBoolean());
        Assert.Equal(2048, leg.GetProperty("space").GetProperty("buildBytes").GetInt64());
        Assert.Equal(Workers.Holding(4096), leg.GetProperty("space").GetProperty("workerBytes").GetInt64());
        Assert.True(File.Exists(file));
    }

    /// <summary>
    /// A leg a run is building is refused-locked, naming the run, and its build directory is left whole: a
    /// build's objects are not removed from under it.
    /// </summary>
    [Fact]
    public async Task ALegARunIsBuilding_IsRefusedLocked_AndItsBuildDirectoryIsLeftWhole()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var directory = BuildDirectory(temp, harness, config);
        var file = Written(Path.Combine(directory, "a.o"));
        File.WriteAllText(file, "object");
        var runLock = new RunLock(harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord);

        await using var held = await runLock.AcquireAsync(
            new HarnessLayout(temp.Path, temp.Path),
            PlacedLeg.BuildLock(
                HostId.Local,
                temp.Path,
                VariantKey.For(config, config.Legs.Single().Value, harness.Platform.PlatformKey),
                RunId.New(),
                "build"),
            TestContext.Current.CancellationToken);

        var (outcome, leg) = await CleanAsync(temp, harness, config, runLock: runLock);

        Assert.Equal(HarnessExit.Refused, outcome.ExitCode);
        Assert.Equal("refused-locked", leg.GetProperty("verdict").GetString());
        Assert.Contains(held.Entry.Holder.RunId, leg.GetProperty("detail").GetString(), StringComparison.Ordinal);
        Assert.True(File.Exists(file));

        // A build in the way is waited out, not put right: the one thing the code cannot say, said beside it.
        Assert.Equal(OutcomeCause.LockHeld, outcome.Cause);
    }

    /// <summary>
    /// A leg a run is building, beside whose build directory an earlier removal had left something aside, loses what was
    /// left alone: refused-locked, the holder named first and then what went, its space counting those bytes and saying the
    /// directory not removed - a run is building in it. Red where the line leaves out what went, or says a live build
    /// directory was removed.
    /// </summary>
    [Fact]
    public async Task ALegARunIsBuilding_LosesOnlyWhatAnEarlierRemovalLeftAside_AndItsSpaceSaysTheDirectoryStands()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var directory = BuildDirectory(temp, harness, config);
        var aside = Path.Combine(Path.GetDirectoryName(directory)!, "." + Path.GetFileName(directory) + ".removing");
        var file = Written(Path.Combine(directory, "a.o"));
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var building = PlacedLeg.BuildLock(HostId.Local, temp.Path, Variant(harness, config), RunId.New(), "build");
        var runLock = new RunLock(harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord);

        File.WriteAllText(file, "object");
        File.WriteAllText(Written(Path.Combine(aside, "left.o")), new string('l', 10));

        await using var held = await runLock.AcquireAsync(layout, building, TestContext.Current.CancellationToken);

        var holder = runLock.HeldBy(layout, PlacedLeg.BuildLock(HostId.Local, temp.Path, Variant(harness, config), RunId.New(), CleanService.CommandName));
        var outcome = await Service(temp, harness, config, runLock: runLock).ExecuteAsync(new CleanRequest(temp.Path, null), TestContext.Current.CancellationToken);
        var line = Assert.Single(outcome.Report.Lines);

        Assert.NotNull(holder);
        Assert.Equal((HarnessExit.Refused, OutcomeCause.LockHeld), (outcome.ExitCode, outcome.Cause));
        Assert.Equal(
            (LegVerdict.RefusedLocked, $"{holder} What earlier removals of it had left aside was removed: {DiskSpace.Size(10)}."),
            (line.Verdict, line.Detail));
        Assert.Equal(new BuildSpace(directory, 10, Removed: false, Disk: null), line.Space);
        Assert.Equal((true, false), (File.Exists(file), Directory.Exists(aside)));
    }

    /// <summary>
    /// What an earlier removal left aside of a build directory that is no longer there goes, said as that and never as the
    /// directory's: text and space agree that nothing was at the directory. Red where either says the directory went.
    /// </summary>
    [Fact]
    public async Task WhatWasLeftAsideOfABuildDirectoryNoLongerThere_IsSaidAsThat_NeverAsTheDirectorys()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var directory = BuildDirectory(temp, harness, config);
        var aside = Path.Combine(Path.GetDirectoryName(directory)!, "." + Path.GetFileName(directory) + ".removing");

        File.WriteAllText(Written(Path.Combine(aside, "left.o")), new string('l', 10));

        var outcome = await Service(temp, harness, config).ExecuteAsync(new CleanRequest(temp.Path, null), TestContext.Current.CancellationToken);
        var line = Assert.Single(outcome.Report.Lines);

        Assert.Equal((HarnessExit.Success, LegVerdict.Passed), (outcome.ExitCode, line.Verdict));
        Assert.StartsWith(
            $"nothing to remove at '{directory}'; what earlier removals of '{directory}' had left aside was removed: {DiskSpace.Size(10)}; ",
            line.Detail,
            StringComparison.Ordinal);
        Assert.Equal((directory, 10L, false), (line.Space!.Directory, line.Space.BuildBytes, line.Space.Removed));
        Assert.False(Directory.Exists(aside));
    }

    /// <summary>
    /// A clean answers what it reached as every command that runs legs answers it - the ledger, the code, the line and
    /// the cause a caller that can wait reads - typed, for a step of a run to read, and naming no run, since it keeps
    /// none; and one stopped before any leg could be cleaned says so in the same terms.
    /// </summary>
    [Fact]
    public async Task AClean_AnswersWhatItReached_AsEveryCommandThatRunsLegsDoes_NamingNoRun()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var directory = BuildDirectory(temp, harness, config);
        File.WriteAllText(Written(Path.Combine(directory, "a.o")), "object");
        var runLock = new RunLock(harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord);
        var token = TestContext.Current.CancellationToken;

        await using var held = await runLock.AcquireAsync(
            new HarnessLayout(temp.Path, temp.Path),
            PlacedLeg.BuildLock(HostId.Local, temp.Path, VariantKey.For(config, config.Legs.Single().Value, harness.Platform.PlatformKey), RunId.New(), "build"),
            token);

        var locked = await Service(temp, harness, config, runLock: runLock).ExecuteAsync(new CleanRequest(temp.Path, null), token);
        var unplaced = await Service(temp, harness, config, inspector: new RecordingInspector(host => new HostReport { Host = host, Reason = "it is off" }))
            .ExecuteAsync(new CleanRequest(temp.Path, null), token);

        Assert.Equal(
            (CleanService.CommandName, (RunId?)null, (string?)null, HarnessExit.Refused, "refused-locked: 1 of 1 leg(s)", false, false, OutcomeCause.LockHeld),
            (locked.Command, locked.Run, locked.RunDirectory, locked.ExitCode, locked.Message, locked.Cancelled, locked.Stopped, locked.Cause));
        Assert.Equal(LegVerdict.RefusedLocked, Assert.Single(locked.Report.Lines).Verdict);
        Assert.Equal(
            (CleanService.CommandName, (RunId?)null, LegsExit.Unavailable, "no selected leg can run", true, OutcomeCause.None),
            (unplaced.Command, unplaced.Run, unplaced.ExitCode, unplaced.Message, unplaced.Stopped, unplaced.Cause));
        Assert.Equal(LegVerdict.SkippedUnavailable, Assert.Single(unplaced.Report.Lines).Verdict);
    }

    /// <summary>
    /// What an interrupted removal left aside is removed by the next clean of the leg, and counted with what
    /// it removes: nothing builds in a directory already moved out of a build's way.
    /// </summary>
    [Fact]
    public async Task WhatAnInterruptedRemovalLeftAside_IsRemovedByTheNextClean()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var directory = BuildDirectory(temp, harness, config);
        var aside = Path.Combine(Path.GetDirectoryName(directory)!, "." + Path.GetFileName(directory) + ".removing");
        File.WriteAllText(Written(Path.Combine(aside, "left.o")), new string('l', 100));
        File.WriteAllText(Written(Path.Combine(directory, "new.o")), new string('n', 20));

        var (_, leg) = await CleanAsync(temp, harness, config);

        Assert.Equal("passed", leg.GetProperty("verdict").GetString());
        Assert.Equal(120, leg.GetProperty("space").GetProperty("buildBytes").GetInt64());
        Assert.False(Directory.Exists(aside));
        Assert.False(Directory.Exists(directory));
    }

    /// <summary>
    /// A build directory that is a link was put somewhere on purpose: it is left alone, and so is what it
    /// points at, and the leg says why.
    /// </summary>
    [Fact]
    public async Task ABuildDirectoryThatIsALink_IsLeftAlone_WithWhatItPointsAt()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var directory = BuildDirectory(temp, harness, config);
        var elsewhere = temp.WriteFile(Path.Combine("elsewhere", "a.o"), "object");
        Directory.CreateDirectory(Path.GetDirectoryName(directory)!);

        TestLinks.OrSkip(() => Directory.CreateSymbolicLink(directory, Path.GetDirectoryName(elsewhere)!));

        var (_, leg) = await CleanAsync(temp, harness, config);

        Assert.Equal("failed", leg.GetProperty("verdict").GetString());
        Assert.Contains("is a link, so nothing was removed", leg.GetProperty("detail").GetString(), StringComparison.Ordinal);
        Assert.True(File.Exists(elsewhere));
        Assert.True(Directory.Exists(directory));
    }

    /// <summary>
    /// A leg on a host is cleaned by the DssHarness there, in the tree's copy, and on itself - asked only once
    /// the copy is known to be there - and what that host measured is the leg's line.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ALegOnAHost_IsCleanedByTheHost_InTheTreesCopy(bool dryRun)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        HostCommand? sent = null;

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            sent = command;
            ScriptedHostCommands.Answer(command, HostLedger());
            return HostResults.Finished(command, 0);
        });

        var (outcome, leg) = await CleanAsync(temp, harness, OneHostLeg(), OnTheHost(), hosts: hosts, copyThere: true, dryRun: dryRun);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal("removed 8 GiB from '/home/pi/repo/build/arm64-none-debug'; 30 GiB free of 48 GiB on '/'", leg.GetProperty("detail").GetString());
        Assert.Equal(8L << 30, leg.GetProperty("space").GetProperty("buildBytes").GetInt64());
        Assert.Equal("/", leg.GetProperty("space").GetProperty("disk").GetProperty("filesystem").GetString());

        var request = JsonSerializer.Deserialize<HostAgentRequest>(sent!.StandardInput.Read(), HostAgentProtocol.JsonOptions)!;

        Assert.Equal(HostTree, request.Directory);
        Assert.Equal(
            ["clean", "--legs=arm", "--json", $"{RemoteLegRunner.HereOption}=ssh {HostName}", .. dryRun ? new[] { CleanService.DryRunOption } : []],
            request.Arguments);
    }

    /// <summary>
    /// A clean of a leg on an ssh host whose connection was lost under it is taken up where it was after the schedule's first
    /// wait, and each try made of the host lost goes on the leg's line in the clean's data; a clean is held there as any
    /// leg's run, but keeps no run directory of records, so no record of the tries is named.
    /// </summary>
    [Fact]
    public async Task ACleanOnAHostLostUnderIt_IsTakenUp_ItsTriesOnTheLegsLine()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var clock = new JumpingClock();
        var hosts = new ScriptedHostCommands((_, command) =>
        {
            if (HostResults.Sent(command).Kind == HostAgentRequestKind.Run)
            {
                return HostResults.Failed(255, "Connection to 192.0.2.10 closed by remote host.\n");
            }

            HostResults.Resumed(command, HostRunState.Attached);
            ScriptedHostCommands.Answer(command, HostLedger());
            return HostResults.Finished(command, 0);
        });

        var (outcome, leg) = await CleanAsync(temp, harness, OneHostLeg(), OnTheHost(), hosts: hosts, copyThere: true, clock: clock);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal("removed 8 GiB from '/home/pi/repo/build/arm64-none-debug'; 30 GiB free of 48 GiB on '/'", leg.GetProperty("detail").GetString());
        Assert.Equal([TimeSpan.FromSeconds(5)], clock.Waits);
        Assert.Equal(
            [
                new HostOutage(HostOutageStage.Run, 1, null, $"the connection to ssh {HostName} ended while the work ran (exit 255): Connection to 192.0.2.10 closed by remote host", HostOutageCame.Lost),
                new HostOutage(HostOutageStage.Run, 2, 5, null, HostOutageCame.Reattached),
            ],
            LedgerDocument.Read(Assert.Single(outcome.Data))!.Legs!.Single().Entry(said => said).Outages);

        using var document = JsonDocument.Parse(Assert.Single(outcome.Data));

        Assert.False(document.RootElement.TryGetProperty("outageRecords", out _));
    }

    /// <summary>
    /// A leg its host left alone for a lock held there - a sweep still running on it - is refused-locked, as it is when
    /// this machine holds the lock: the run reports on its legs and is no refusal, though that verdict's code is one.
    /// </summary>
    [Fact]
    public async Task ALegItsHostLeftForALockHeldThere_IsRefusedLocked_AndTheRunIsNoRefusal()
    {
        const string Why = "a sweep still running holds its mutation workers: pid 4242, run 20261007-101500-abcd";

        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var report = LedgerReport.From([new LegEntry { Leg = "arm", Verdict = LegVerdict.RefusedLocked, Detail = Why }], durationWarningFactor: 0);

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            command.OnErrorLine?.Invoke(FailureLine.For(CleanService.CommandName, report.Summarize(cancelled: false, unfinished: [])));
            ScriptedHostCommands.Answer(command, report.ToJson(cancelled: false, unfinished: []));

            return HostResults.Finished(command, report.ExitCodeGiven(cancelled: false, unfinished: []));
        });

        var (outcome, leg) = await CleanAsync(temp, harness, OneHostLeg(), OnTheHost(), hosts: hosts, copyThere: true);

        using var document = JsonDocument.Parse(Assert.Single(outcome.Data));

        Assert.Equal(Verdicts.ExitCodeFor(LegVerdict.RefusedLocked), outcome.ExitCode);
        Assert.Equal("refused-locked", document.RootElement.GetProperty("verdict").GetString());
        Assert.Equal("refused-locked: 1 of 1 leg(s)", document.RootElement.GetProperty("summary").GetString());
        Assert.Equal(("refused-locked", $"ssh {HostName}: {Why}"), (leg.GetProperty("verdict").GetString(), leg.GetProperty("detail").GetString()));
    }

    /// <summary>
    /// A tree never synced to a host has no copy there, and nothing to remove: said as that, and the host is
    /// sent no command, which it would refuse as a copy it cannot run in.
    /// </summary>
    [Fact]
    public async Task ALegOnAHostWithNoCopyOfTheTree_HasNothingRemoved_AndTheHostIsSentNothing()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var hosts = new ScriptedHostCommands((_, command) => throw HostResults.Unexpected(command));

        var (outcome, leg) = await CleanAsync(temp, harness, OneHostLeg(), OnTheHost(), hosts: hosts, copyThere: false);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal($"nothing to remove: ssh {HostName} holds no copy of this tree at '{HostTree}'", leg.GetProperty("detail").GetString());
        Assert.False(leg.TryGetProperty("space", out _));
        Assert.Empty(hosts.Calls);
    }

    /// <summary>
    /// A host holding no copy of the tree holds none of its mutation workers either - they were kept in the copy - so it
    /// is asked to remove none, in a dry run or not: what an earlier version of this tool left beside where the copy was
    /// is known to nothing here, and is a person's to delete.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ALegOnAHostWithNoCopyOfTheTree_AsksTheHostToRemoveNoWorker(bool dryRun)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var transport = Substitute.For<ISyncTransport>();
        var transports = Substitute.For<ISyncTransportFactory>();

        transport.RootExistsAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(false);
        transports.For(Arg.Any<HostReport>()).Returns(transport);

        var (outcome, leg) = await CleanAsync(temp, harness, OneHostLeg(), OnTheHost(), dryRun: dryRun, transports: transports);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal("passed", leg.GetProperty("verdict").GetString());
        Assert.Equal($"nothing to remove: ssh {HostName} holds no copy of this tree at '{HostTree}'", leg.GetProperty("detail").GetString());
        Assert.False(leg.TryGetProperty("space", out _));
        await transport.DidNotReceiveWithAnyArgs().RemoveWorkersAsync(default!, default, TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// A run of this machine building a leg on a host holds this machine's lock for it: the leg is
    /// refused-locked here, and neither the host nor its copy is asked anything.
    /// </summary>
    [Fact]
    public async Task ALegOnAHostARunOfThisMachineIsBuilding_IsRefusedLocked_BeforeTheHostIsAsked()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var runLock = new RunLock(harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord);
        var hosts = new ScriptedHostCommands((_, command) => throw HostResults.Unexpected(command));
        var transports = Substitute.For<ISyncTransportFactory>();

        await using var held = await runLock.AcquireAsync(
            new HarnessLayout(temp.Path, temp.Path),
            PlacedLeg.BuildLock(HostId.Ssh(HostName), HostTree, VariantKey.For(OneHostLeg(), OneHostLeg().Legs["arm"], "linux"), RunId.New(), "test"),
            TestContext.Current.CancellationToken);

        var (_, leg) = await CleanAsync(temp, harness, OneHostLeg(), OnTheHost(), runLock, hosts, transports: transports);

        Assert.Equal("refused-locked", leg.GetProperty("verdict").GetString());
        Assert.Contains(held.Entry.Holder.RunId, leg.GetProperty("detail").GetString(), StringComparison.Ordinal);
        Assert.Empty(hosts.Calls);
        transports.DidNotReceiveWithAnyArgs().For(default!);
    }

    /// <summary>
    /// A leg on a host that a sweep of this machine's is sweeping there, in the copy of its own it works in, is
    /// refused-locked here, and the host - whose clean would remove that copy - is asked nothing.
    /// </summary>
    [Fact]
    public async Task ALegOnAHostASweepOfThisMachineHoldsInACopyOfItsOwn_IsRefusedLocked_BeforeTheHostIsAsked()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var runLock = new RunLock(harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord);
        var hosts = new ScriptedHostCommands((_, command) => throw HostResults.Unexpected(command));
        var transports = Substitute.For<ISyncTransportFactory>();
        var copy = LegCopies.PathOf(HostTree, VariantKey.For(OneHostLeg(), OneHostLeg().Legs["arm"], "linux"));

        await using var held = await runLock.AcquireAsync(
            new HarnessLayout(temp.Path, temp.Path),
            LegCopies.Whole(copy, MutationService.CommandName, HostId.Ssh(HostName)),
            TestContext.Current.CancellationToken);

        var (_, leg) = await CleanAsync(temp, harness, OneHostLeg(), OnTheHost(), runLock, hosts, transports: transports);

        Assert.Equal("refused-locked", leg.GetProperty("verdict").GetString());
        Assert.Contains(held.Entry.Holder.RunId, leg.GetProperty("detail").GetString(), StringComparison.Ordinal);
        Assert.Empty(hosts.Calls);
        transports.DidNotReceiveWithAnyArgs().For(default!);
    }

    /// <summary>
    /// Where the directory a tree's former workers were kept beside leads cannot be told past a place the walk could not
    /// see past, none is looked for by its spelling and none goes: the clean is refused, naming that place - the harness
    /// could not run there, which is neither a failure nor a defect.
    /// </summary>
    [Fact]
    public async Task FormerWorkersBesideATreeUntoldPastAPlace_AreLeft_AndTheCleanIsRefusedNamingIt()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var token = TestContext.Current.CancellationToken;
        var mine = temp.Path + MutationWorkers.FormerFamily + "357e24cw-1";
        var beside = Path.GetDirectoryName(temp.Path)!;
        var untold = new UntoldPast(harness.FileSystem, beside);

        try
        {
            await SyncKit.Transport(harness).CreateRootAsync(mine, CopyMark.Complete, token);

            var stopped = await Service(temp, harness, config, fileSystem: untold)
                .ExecuteAsync(new CleanRequest(temp.Path, null, false, Json: true, null) { FormerWorkers = true }, token);

            Assert.Equal(HarnessExit.Refused, stopped.ExitCode);
            Assert.Equal(KnownCauses.Refusal(new UntoldPathException(beside, untold.Place, UntoldPast.Why)).Message, stopped.Message);
            Assert.True(Directory.Exists(mine));
        }
        finally
        {
            if (Directory.Exists(mine))
            {
                Directory.Delete(mine, recursive: true);
            }
        }
    }

    /// <summary>
    /// Where the room a leg's build directory is on leads past a place the walk could not see past, the clean is refused
    /// naming that place - never a leg whose directory could not be measured or removed, failed. A dry run removes nothing;
    /// a clean's removal, made before the room after it is read, stands.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ALegsRoomUntoldPastAPlace_RefusesTheClean_NamingIt(bool dryRun)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var directory = BuildDirectory(temp, harness, config);
        var untold = new UntoldPathException(directory, Path.GetDirectoryName(directory)!, "is a directory this process may not look in");

        File.WriteAllText(Written(Path.Combine(directory, "a.o")), "object");

        var stopped = await Service(temp, harness, config, fileSystem: new RoomUntold(harness.FileSystem, untold))
            .ExecuteAsync(new CleanRequest(temp.Path, null, dryRun, Json: true, null), TestContext.Current.CancellationToken);

        Assert.Equal(HarnessExit.Refused, stopped.ExitCode);
        Assert.Equal(KnownCauses.Refusal(untold).Message, stopped.Message);
        Assert.Equal(dryRun, Directory.Exists(directory));
    }

    /// <summary>A disk where the way to <paramref name="directory"/>, listed, leads past a place the walk could not see past.</summary>
    private sealed class UntoldListing(IFileSystem inner, string directory, UntoldPathException untold) : PassThroughFileSystem(inner)
    {
        public override IEnumerable<string> EnumerateDirectories(string path)
            => string.Equals(Path.GetFullPath(path), Path.GetFullPath(directory), StringComparison.OrdinalIgnoreCase) ? throw untold : base.EnumerateDirectories(path);
    }

    /// <summary>A disk whose room, at every path, leads past a place the walk could not see past.</summary>
    private sealed class RoomUntold(IFileSystem inner, UntoldPathException untold) : PassThroughFileSystem(inner)
    {
        public override DiskSpace SpaceAt(string path) => throw untold;
    }

    /// <summary>
    /// Where the room a leg's build directory is on cannot be measured, the leg's clean - a dry run's or a removal's -
    /// still passes, its line saying why the room could not be measured, as the measure told it, and its space carrying
    /// no room.
    /// </summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task ALegsRoomThatCannotBeMeasured_IsSaidWhy_AndTheCleanPasses(bool dryRun, bool denied)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var directory = BuildDirectory(temp, harness, config);

        File.WriteAllText(Written(Path.Combine(directory, "a.o")), "object");

        var (outcome, leg) = await CleanAsync(temp, harness, config, dryRun: dryRun, fileSystem: new RoomUnmeasured(harness.FileSystem, denied));

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal("passed", leg.GetProperty("verdict").GetString());
        Assert.Contains("; the room on its filesystem could not be measured: the disk would not say", leg.GetProperty("detail").GetString(), StringComparison.Ordinal);
        Assert.False(leg.GetProperty("space").TryGetProperty("disk", out var disk) && disk.ValueKind != JsonValueKind.Null);
        Assert.Equal(dryRun, Directory.Exists(directory));
    }

    /// <summary>A disk whose room, at every path, cannot be measured: denied, or failing as a disk does.</summary>
    private sealed class RoomUnmeasured(IFileSystem inner, bool denied) : PassThroughFileSystem(inner)
    {
        public override DiskSpace SpaceAt(string path)
            => denied ? throw new UnauthorizedAccessException("the disk would not say.") : throw new IOException("the disk would not say.");
    }

    /// <summary>
    /// --former-workers removes the workers an earlier version of this tool kept beside each tree of the repository on
    /// this machine - the main checkout and every worktree - and nothing else: not the leg's build directory, not a
    /// directory under such a name that no sync made, which is said and left, not one beside another repository's tree.
    /// A dry run says each with its size and removes nothing; once a machine, whichever legs run there.
    /// </summary>
    [Fact]
    public async Task FormerWorkers_AreRemovedFromBesideEachTreeHere_AndNothingElse()
    {
        using var temp = new TempDirectory();
        using var worktree = new TempDirectory();
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var transport = SyncKit.Transport(harness);
        var token = TestContext.Current.CancellationToken;
        var directory = BuildDirectory(temp, harness, config);
        var mine = temp.Path + MutationWorkers.FormerFamily + "357e24cw-1";
        var worktrees = worktree.Path + MutationWorkers.FormerFamily + "357e24cs-2";
        var somebodys = temp.Path + MutationWorkers.FormerFamily + "357e24cw-3";
        var anothers = temp.Path + "-other" + MutationWorkers.FormerFamily + "357e24cw-1";
        var legCopy = new RepositoryTree(Path.Combine(temp.Path, ".legs", "357e24c"), "the main checkout's leg copy") { LegCopy = true };
        var trees = new KnownTrees { Beside = host => host == HostId.Local ? [new RepositoryTree(worktree.Path, "worktree w"), legCopy] : [] };

        File.WriteAllText(Written(Path.Combine(directory, "a.o")), "object");

        try
        {
            foreach (var made in new[] { mine, worktrees, anothers })
            {
                await transport.CreateRootAsync(made, CopyMark.Complete, token);
                File.WriteAllText(Path.Combine(made, "main.c"), new string('m', 100));
            }

            File.WriteAllText(Written(Path.Combine(somebodys, "notes.txt")), "somebody's");

            var (measured, dry) = await CleanAsync(temp, harness, config, dryRun: true, trees: trees, formerWorkers: true);
            var said = dry.GetProperty("detail").GetString()!;

            Assert.Equal(HarnessExit.Success, measured.ExitCode);
            Assert.StartsWith("2 worker(s) an earlier version kept beside or in its trees, ", said, StringComparison.Ordinal);
            Assert.Contains($"'{mine}'", said, StringComparison.Ordinal);
            Assert.Contains($"'{worktrees}'", said, StringComparison.Ordinal);
            Assert.Contains($"'{somebodys}': nothing there says the harness made it, so it is yours to remove", said, StringComparison.Ordinal);
            Assert.All(new[] { mine, worktrees }, path => Assert.True(Directory.Exists(path), path));

            var (outcome, leg) = await CleanAsync(temp, harness, config, trees: trees, formerWorkers: true);

            Assert.Equal(HarnessExit.Success, outcome.ExitCode);
            Assert.StartsWith("removed 2 worker(s) an earlier version kept beside or in its trees, ", leg.GetProperty("detail").GetString(), StringComparison.Ordinal);
            Assert.True(leg.GetProperty("space").GetProperty("workerBytes").GetInt64() > 0);
            Assert.All(new[] { mine, worktrees }, path => Assert.False(Directory.Exists(path), path));
            Assert.All(new[] { somebodys, anothers, directory }, path => Assert.True(Directory.Exists(path), path));

            var (_, again) = await CleanAsync(temp, harness, config, trees: trees, formerWorkers: true);

            Assert.Equal($"no worker an earlier version kept beside or in '{temp.Path}', '{worktree.Path}' is there; '{somebodys}': nothing there says the harness made it, so it is yours to remove", again.GetProperty("detail").GetString());
        }
        finally
        {
            foreach (var path in new[] { mine, worktrees, somebodys, anothers }.Where(Directory.Exists))
            {
                Directory.Delete(path, recursive: true);
            }
        }
    }

    /// <summary>
    /// --former-workers removes the workers an earlier version kept in each tree's former slot, .mutations - the main
    /// checkout's, a worktree's, and that of each copy kept in a tree's .legs - as it removes those beside a tree: a worker
    /// that version's sweep still claims is kept and named, refused-locked, a directory under a worker's name that no
    /// sync made is said and left, and the slot the tree keeps its workers in now is never touched.
    /// </summary>
    [Fact]
    public async Task FormerWorkers_InEachTreesFormerSlot_AndItsLegCopies_AreRemoved_AndAClaimedOneKept()
    {
        using var temp = new TempDirectory();
        using var worktree = new TempDirectory();
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var transport = SyncKit.Transport(harness);
        var token = TestContext.Current.CancellationToken;
        const string Former = HarnessLayout.FormerMutationsDirectoryName;
        var mine = Path.Combine(temp.Path, Former, "357e24cw-1");
        var claimed = Path.Combine(temp.Path, Former, "357e24cw-2");
        var somebodys = Path.Combine(temp.Path, Former, "357e24cw-3");
        var worktrees = Path.Combine(worktree.Path, Former, "357e24cs-1");
        var legCopys = Path.Combine(temp.Path, HarnessLayout.LegsDirectoryName, "357e24c", Former, "357e24cw-1");
        var current = MutationWorkers.PathOf(temp.Path, Variant(harness, config), 1);
        var trees = new KnownTrees { Beside = host => host == HostId.Local ? [new RepositoryTree(worktree.Path, "worktree w")] : [] };

        foreach (var made in new[] { mine, claimed, worktrees, legCopys, current })
        {
            await transport.CreateRootAsync(made, CopyMark.Complete, token);
            File.WriteAllText(Path.Combine(made, "main.c"), new string('m', 100));
        }

        File.WriteAllText(Written(Path.Combine(somebodys, "notes.txt")), "somebody's");

        var claim = RunId.New();

        new DirectoryClaims(harness.FileSystem, harness.Output, harness.Identity, MutationWorkers.Claims(MutationService.CommandName)).Claim(claimed, claim, LockForce.Unoffered);

        var (_, dry) = await CleanAsync(temp, harness, config, dryRun: true, trees: trees, formerWorkers: true);
        var measured = dry.GetProperty("detail").GetString()!;

        Assert.StartsWith("3 worker(s) an earlier version kept beside or in its trees, ", measured, StringComparison.Ordinal);
        Assert.All(new[] { mine, worktrees, legCopys }, path => Assert.Contains($"'{path}'", measured, StringComparison.Ordinal));
        Assert.All(new[] { mine, claimed, worktrees, legCopys, current }, path => Assert.True(Directory.Exists(path), path));

        var (outcome, leg) = await CleanAsync(temp, harness, config, trees: trees, formerWorkers: true);
        var said = leg.GetProperty("detail").GetString()!;

        Assert.Equal(HarnessExit.Refused, outcome.ExitCode);
        Assert.Equal("refused-locked", leg.GetProperty("verdict").GetString());
        Assert.StartsWith("removed 3 worker(s) an earlier version kept beside or in its trees, ", said, StringComparison.Ordinal);
        Assert.Contains($"'{claimed}'", said, StringComparison.Ordinal);
        Assert.Contains(claim.Value, said, StringComparison.Ordinal);
        Assert.Contains($"'{somebodys}': nothing there says the harness made it, so it is yours to remove", said, StringComparison.Ordinal);
        Assert.DoesNotContain(current, said, StringComparison.Ordinal);
        Assert.All(new[] { mine, worktrees, legCopys }, path => Assert.False(Directory.Exists(path), path));
        Assert.All(new[] { claimed, somebodys, current }, path => Assert.True(Directory.Exists(path), path));
    }

    /// <summary>
    /// A former worker whose marker does not hold what the harness writes is left by --former-workers, failed, and the clean
    /// ends in that refusal's code, 13 - its line's verdict and code taken together from the removal
    /// (<see cref="WorkersRemoval.EndBeside"/>), never the failed verdict's own 20 - with no wait; the worker beside it still
    /// removed. Red where the line's code is read back from its verdict.
    /// </summary>
    [Fact]
    public async Task AFormerWorkerWhoseMarkerDoesNotRead_EndsTheCleanIn13_NeverTheFailedVerdicts20()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var transport = SyncKit.Transport(harness);
        var token = TestContext.Current.CancellationToken;
        var mine = Path.Combine(temp.Path, HarnessLayout.FormerMutationsDirectoryName, "357e24cw-1");
        var damaged = Path.Combine(temp.Path, HarnessLayout.FormerMutationsDirectoryName, "357e24cw-2");

        foreach (var made in new[] { mine, damaged })
        {
            await transport.CreateRootAsync(made, CopyMark.Complete, token);
        }

        File.WriteAllText(Path.Combine(damaged, HarnessLayout.DirectoryName, LocalSyncTransport.MarkerFileName), "{}");

        var (outcome, leg) = await CleanAsync(temp, harness, config, trees: new KnownTrees(), formerWorkers: true);
        var said = leg.GetProperty("detail").GetString()!;

        Assert.Equal((HarnessExit.Refused, OutcomeCause.None), (outcome.ExitCode, outcome.Cause));
        Assert.Equal("failed", leg.GetProperty("verdict").GetString());
        Assert.StartsWith($"removed 1 worker(s) an earlier version kept beside or in its trees, ", said, StringComparison.Ordinal);
        Assert.Contains(
            $": '{mine}'; its marker cannot be read: '{Path.Combine(damaged, HarnessLayout.DirectoryName, LocalSyncTransport.MarkerFileName)}' records how '{damaged}' came to be",
            said,
            StringComparison.Ordinal);
        Assert.False(Directory.Exists(mine));
        Assert.True(Directory.Exists(damaged));
    }

    /// <summary>
    /// Where the worktrees cannot be listed, --former-workers still removes the workers beside the trees it knows - the
    /// one the command is typed in, and the main checkout - and the leg fails, saying the rest were not looked for.
    /// </summary>
    [Fact]
    public async Task FormerWorkers_BesideTheTreesKnown_AreRemoved_WhereTheWorktreesCannotBeListed_AndTheLegFailsSayingSo()
    {
        using var main = new TempDirectory();
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var mine = temp.Path + MutationWorkers.FormerFamily + "357e24cw-1";
        var mains = main.Path + MutationWorkers.FormerFamily + "357e24cw-1";

        try
        {
            foreach (var made in new[] { mine, mains })
            {
                await SyncKit.Transport(harness).CreateRootAsync(made, CopyMark.Complete, TestContext.Current.CancellationToken);
            }

            var (outcome, leg) = await CleanAsync(
                temp, harness, config, trees: new KnownTrees { Unlisted = "git worktree list exited 128" }, formerWorkers: true, mainCheckout: main.Path);
            var said = leg.GetProperty("detail").GetString()!;

            Assert.NotEqual(HarnessExit.Success, outcome.ExitCode);
            Assert.Equal("failed", leg.GetProperty("verdict").GetString());
            Assert.StartsWith("removed 2 worker(s) an earlier version kept beside or in its trees, ", said, StringComparison.Ordinal);
            Assert.EndsWith($": '{mine}', '{mains}'; not every tree beside the main checkout could be listed, so no worker beside one unlisted was looked for: git worktree list exited 128", said, StringComparison.Ordinal);
            Assert.False(Directory.Exists(mine));
            Assert.False(Directory.Exists(mains));
        }
        finally
        {
            foreach (var path in new[] { mine, mains }.Where(Directory.Exists))
            {
                Directory.Delete(path, recursive: true);
            }
        }
    }

    /// <summary>
    /// Where the worktrees deleted since cannot be looked for - the worktrees root cannot be listed, or not even looked at,
    /// which is never taken for a root that is not there - --former-workers
    /// still removes the workers beside the trees it knows, and the leg fails, saying why, rather than ending poisoned
    /// with nothing removed.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [InlineData(null)]
    public async Task FormerWorkers_BesideTheTreesKnown_AreRemoved_WhereTheWorktreesDeletedSinceCannotBeLookedFor(bool? denied)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var root = (await HostDoubles.Loader(config, temp.Path).LoadAsync(temp.Path, TestContext.Current.CancellationToken)).Layout.WorktreesDirectoryUnder(config.Worktrees.Root);
        var mine = temp.Path + MutationWorkers.FormerFamily + "357e24cw-1";

        Directory.CreateDirectory(root);

        try
        {
            await SyncKit.Transport(harness).CreateRootAsync(mine, CopyMark.Complete, TestContext.Current.CancellationToken);

            IFileSystem disk = denied is { } listing ? new CannotList(harness.FileSystem, root, listing) : new UnlookedAt(harness.FileSystem, root);
            var (outcome, leg) = await CleanAsync(temp, harness, config, fileSystem: disk, formerWorkers: true);
            var said = leg.GetProperty("detail").GetString()!;

            Assert.Equal(HarnessExit.FileFailed, outcome.ExitCode);
            Assert.Equal("file-failed", leg.GetProperty("verdict").GetString());
            Assert.StartsWith("removed 1 worker(s) an earlier version kept beside or in its trees, ", said, StringComparison.Ordinal);
            Assert.EndsWith($"; the worktrees deleted since could not be looked for, so none beside them was: {(denied is null ? UnlookedAt.Why : "the disk would not say")}", said, StringComparison.Ordinal);
            Assert.False(Directory.Exists(mine));
        }
        finally
        {
            if (Directory.Exists(mine))
            {
                Directory.Delete(mine, recursive: true);
            }
        }
    }

    /// <summary>
    /// Where the way to the worktrees deleted since leads past a place the walk could not see past, --former-workers is
    /// refused, naming the place (13): never a leg whose worktrees could not be looked for, failed, as one whose listing
    /// fails is (<see cref="FormerWorkers_BesideTheTreesKnown_AreRemoved_WhereTheWorktreesDeletedSinceCannotBeLookedFor"/>).
    /// Red where the place is taken for a listing that failed.
    /// </summary>
    [Fact]
    public async Task FormerWorkers_WhereTheWorktreesDeletedSinceAreUntoldPastAPlace_AreRefused_NamingIt()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var root = (await HostDoubles.Loader(config, temp.Path).LoadAsync(temp.Path, TestContext.Current.CancellationToken)).Layout.WorktreesDirectoryUnder(config.Worktrees.Root);
        var untold = new UntoldPathException(root, Path.GetDirectoryName(root)!, UntoldPast.Why);

        Directory.CreateDirectory(root);

        var stopped = await Service(temp, harness, config, fileSystem: new UntoldListing(harness.FileSystem, root, untold))
            .ExecuteAsync(new CleanRequest(temp.Path, null, Json: true) { FormerWorkers = true }, TestContext.Current.CancellationToken);

        Assert.Equal(HarnessExit.Refused, stopped.ExitCode);
        Assert.Equal(KnownCauses.Refusal(untold).Message, stopped.Message);
    }

    /// <summary>
    /// The workers beside one tree reached by two spellings - a separator after it, a link along the way to it - are said
    /// once: measured once for each spelling, a dry run counted them, and the room they hold, twice.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FormerWorkers_BesideOneTreeSpeltTwoWays_AreSaidOnce(bool throughALink)
    {
        using var temp = new TempDirectory();
        using var place = new TempDirectory();
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var real = Directory.CreateDirectory(Path.Combine(place.Path, "real")).FullName;
        var tree = Path.Combine(real, "wt");
        var worker = tree + MutationWorkers.FormerFamily + "357e24cw-1";
        var again = tree + Path.DirectorySeparatorChar;

        if (throughALink)
        {
            TestLinks.DirectoryLink(Path.Combine(place.Path, "linked"), real);
            again = Path.Combine(place.Path, "linked", "wt");
        }

        await SyncKit.Transport(harness).CreateRootAsync(worker, CopyMark.Complete, TestContext.Current.CancellationToken);

        var trees = new KnownTrees
        {
            Beside = host => host == HostId.Local ? [new RepositoryTree(tree, "worktree w"), new RepositoryTree(again, "worktree w, spelt again")] : [],
        };
        var (_, dry) = await CleanAsync(temp, harness, config, dryRun: true, trees: trees, formerWorkers: true);

        Assert.StartsWith("1 worker(s) an earlier version kept beside or in its trees, ", dry.GetProperty("detail").GetString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// --former-workers stopped part way says which went and that it was stopped, the leg stopped with it - also where a
    /// tree after the one it was stopped in holds none to stop in - and leaves the rest for the next clean.
    /// </summary>
    [Fact]
    public async Task FormerWorkers_StoppedPartWay_SayWhichWent_AndTheLegIsStopped()
    {
        using var temp = new TempDirectory();
        using var worktree = new TempDirectory();
        using var interruption = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var first = temp.Path + MutationWorkers.FormerFamily + "357e24cw-1";
        var second = temp.Path + MutationWorkers.FormerFamily + "357e24cw-2";

        try
        {
            foreach (var made in new[] { first, second })
            {
                await SyncKit.Transport(harness).CreateRootAsync(made, CopyMark.Complete, TestContext.Current.CancellationToken);
            }

            var (_, leg) = await CleanAsync(
                temp,
                harness,
                config,
                fileSystem: new InterruptsOnceRemoved(harness.FileSystem, first, interruption),
                trees: new KnownTrees { Beside = host => host == HostId.Local ? [new RepositoryTree(worktree.Path, "worktree w")] : [] },
                formerWorkers: true,
                cancellationToken: interruption.Token);
            var said = leg.GetProperty("detail").GetString()!;

            Assert.Equal("stopped", leg.GetProperty("verdict").GetString());
            Assert.StartsWith($"removed 1 worker(s) an earlier version kept beside or in its trees, ", said, StringComparison.Ordinal);
            Assert.EndsWith(LocalSyncTransport.StoppedPartWay, said, StringComparison.Ordinal);
            Assert.False(Directory.Exists(first));
            Assert.True(Directory.Exists(second));
        }
        finally
        {
            foreach (var path in new[] { first, second }.Where(Directory.Exists))
            {
                Directory.Delete(path, recursive: true);
            }
        }
    }

    /// <summary>
    /// --former-workers ended by a place the walk could not see past, once a worker had gone, says which went on its line and
    /// then refuses the run in the place's words; met at the first, with nothing gone, the place alone is the end.
    /// </summary>
    /// <param name="first">Whether the place is met at the first of the two workers, or at the second.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FormerWorkers_APlaceThatCouldNotBeToldEnded_SayWhichWent_AndThePlaceRefusesTheRun(bool first)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        string[] workers = [.. new[] { "357e24cw-1", "357e24cw-2" }.Select(name => HarnessLayout.InSlot(temp.Path, HarnessLayout.FormerMutationsDirectoryName, name))];

        foreach (var made in workers)
        {
            await SyncKit.Transport(harness).CreateRootAsync(made, CopyMark.Complete, TestContext.Current.CancellationToken);
        }

        var size = harness.FileSystem.DirectorySize(workers[0]);
        var untold = new UntoldOn(harness.FileSystem, nameof(IFileSystem.DeleteDirectory), workers[first ? 0 : 1]);
        var outcome = await Service(temp, harness, config, fileSystem: untold, trees: new KnownTrees())
            .ExecuteAsync(new CleanRequest(temp.Path, null) { FormerWorkers = true }, TestContext.Current.CancellationToken);

        Assert.Equal((HarnessExit.Refused, KnownCauses.Refusal(Assert.Single(untold.Raised)).Message), (outcome.ExitCode, outcome.Message));
        Assert.Equal(first, Directory.Exists(workers[0]));

        if (first)
        {
            Assert.DoesNotContain(outcome.Report.Lines, line => line.Verdict == LegVerdict.Stopped);
            return;
        }

        var line = Assert.Single(outcome.Report.Lines);

        Assert.Equal(
            (LegVerdict.Stopped,
                $"removed 1 worker(s) an earlier version kept beside or in its trees, {DiskSpace.Size(size)}: '{workers[0]}'; "
                + "the rest of the leg's clean was not done, as what ended the command stopped it there"),
            (line.Verdict, line.Detail));
        Assert.Equal(size, line.Space?.WorkerBytes);
    }

    /// <summary>
    /// --former-workers --dry-run gives what is there by the rule every dry run does: where a worker could not be counted, no
    /// number and how many could not, each named with why; else the number of all there are, one a sweep still claims among
    /// them. Red where the number is of those it would remove alone.
    /// </summary>
    /// <param name="uncounted">Whether a worker cannot be counted.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FormerWorkers_ADryRunThatCannotCountOne_GivesNoNumber_AndSaysHowManyAndWhy(bool uncounted)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        string[] workers = [.. new[] { "357e24cw-1", "357e24cw-2" }.Select(name => HarnessLayout.InSlot(temp.Path, HarnessLayout.FormerMutationsDirectoryName, name))];

        foreach (var made in workers)
        {
            await SyncKit.Transport(harness).CreateRootAsync(made, CopyMark.Complete, TestContext.Current.CancellationToken);
        }

        var somebodys = HarnessLayout.InSlot(temp.Path, HarnessLayout.FormerMutationsDirectoryName, "357e24cw-3");
        File.WriteAllText(Written(Path.Combine(somebodys, "notes.txt")), "mine");

        var sizes = workers.Append(somebodys).Sum(harness.FileSystem.DirectorySize);
        var (outcome, leg) = await CleanAsync(
            temp,
            harness,
            config,
            dryRun: true,
            formerWorkers: true,
            trees: new KnownTrees(),
            fileSystem: uncounted ? new CannotWeigh(harness.FileSystem, workers[1], denied: true) : harness.FileSystem);

        Assert.Equal(uncounted ? (null, 1) : (sizes, null), SpaceSaid(leg, "workerBytes", "workersUncounted"));
        Assert.Equal(uncounted ? HarnessExit.FileFailed : HarnessExit.Success, outcome.ExitCode);
        Assert.Equal(
            uncounted,
            leg.GetProperty("detail").GetString()!.Contains($"'{workers[1]}': what it holds could not be measured: the disk would not say", StringComparison.Ordinal));
        Assert.All(workers, worker => Assert.True(Directory.Exists(worker), worker));
    }

    /// <summary>
    /// --former-workers never says no worker is there and then names one that is: where the only worker could not be counted,
    /// and so is left, a dry run says none would be removed, naming it. Red where "is there" is said whenever none went.
    /// </summary>
    [Fact]
    public async Task FormerWorkers_WhereTheOnlyWorkerIsLeft_NeverSaysNoneIsThere()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var worker = HarnessLayout.InSlot(temp.Path, HarnessLayout.FormerMutationsDirectoryName, "357e24cw-1");

        await SyncKit.Transport(harness).CreateRootAsync(worker, CopyMark.Complete, TestContext.Current.CancellationToken);

        var (_, leg) = await CleanAsync(
            temp,
            harness,
            config,
            dryRun: true,
            formerWorkers: true,
            trees: new KnownTrees(),
            fileSystem: new CannotWeigh(harness.FileSystem, worker, denied: true));
        var said = leg.GetProperty("detail").GetString()!;

        Assert.StartsWith("no worker an earlier version kept beside or in ", said, StringComparison.Ordinal);
        Assert.Contains($" would be removed; '{worker}': what it holds could not be measured: the disk would not say", said, StringComparison.Ordinal);
        Assert.DoesNotContain(" is there", said, StringComparison.Ordinal);
        Assert.True(Directory.Exists(worker), worker);
        Assert.Contains(
            Prose.Words(
                "The line says no worker is there only where none was left but somebody's and the removal was not stopped; where every "
                + "one met was left, or it was stopped before any went, it says none was removed, or, in a dry run, that none would be."),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// --former-workers stopped while it weighs the workers, before any is dealt with, never says no worker is there: those it
    /// never reached are; it says none was removed, or in a dry run would be, and that it was stopped, the leg stopped with it
    /// and the worker as it was. Red where "is there" is said of a stopped removal that dealt with none.
    /// </summary>
    /// <param name="dryRun">Whether the clean is a dry run.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FormerWorkers_StoppedWhileWeighing_NeverSaysNoneIsThere(bool dryRun)
    {
        using var temp = new TempDirectory();
        using var interruption = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var worker = HarnessLayout.InSlot(temp.Path, HarnessLayout.FormerMutationsDirectoryName, "357e24cw-1");

        await SyncKit.Transport(harness).CreateRootAsync(worker, CopyMark.Complete, TestContext.Current.CancellationToken);

        var (_, leg) = await CleanAsync(
            temp,
            harness,
            config,
            dryRun: dryRun,
            formerWorkers: true,
            trees: new KnownTrees(),
            fileSystem: new InterruptsWhileWeighing(harness.FileSystem, worker, interruption),
            cancellationToken: interruption.Token);
        var said = leg.GetProperty("detail").GetString()!;

        Assert.Equal("stopped", leg.GetProperty("verdict").GetString());
        Assert.StartsWith("no worker an earlier version kept beside or in ", said, StringComparison.Ordinal);
        Assert.Contains(dryRun ? " would be removed; " : " was removed; ", said, StringComparison.Ordinal);
        Assert.EndsWith(LocalSyncTransport.StoppedPartWay, said, StringComparison.Ordinal);
        Assert.DoesNotContain(" is there", said, StringComparison.Ordinal);
        Assert.True(Directory.Exists(worker), worker);
    }

    /// <summary>
    /// --former-workers --dry-run where not every tree could be listed gives neither a number nor a count of the workers that
    /// could not be counted, one of those it met being such: how many are there is not known, and a count of those met would
    /// read as all that could not be (KeptSpace.There). Red where the count is given before the listing is asked.
    /// </summary>
    [Fact]
    public async Task FormerWorkers_ADryRunWhereNotEveryTreeCouldBeListed_GivesNeitherANumberNorACount()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        string[] workers = [.. new[] { "357e24cw-1", "357e24cw-2" }.Select(name => HarnessLayout.InSlot(temp.Path, HarnessLayout.FormerMutationsDirectoryName, name))];

        foreach (var made in workers)
        {
            await SyncKit.Transport(harness).CreateRootAsync(made, CopyMark.Complete, TestContext.Current.CancellationToken);
        }

        var (_, leg) = await CleanAsync(
            temp,
            harness,
            config,
            dryRun: true,
            formerWorkers: true,
            trees: new KnownTrees { Unlisted = "git worktree list exited 128" },
            fileSystem: new CannotWeigh(harness.FileSystem, workers[1], denied: true));

        Assert.Equal(((long?)null, (long?)null), SpaceSaid(leg, "workerBytes", "workersUncounted"));
        Assert.Contains($"'{workers[1]}': what it holds could not be measured: the disk would not say", leg.GetProperty("detail").GetString()!, StringComparison.Ordinal);
        Assert.All(workers, worker => Assert.True(Directory.Exists(worker), worker));
    }

    /// <summary>
    /// A host's answer to --former-workers --dry-run is said by the same rule as this machine's: it carries what each worker it
    /// would leave holds, or why that could not be counted, so the number is of all there are and is given only where every one
    /// was counted; one a sweep holds that could not be counted is said with both. Red where what a host left is in no number
    /// and no count.
    /// </summary>
    /// <param name="uncounted">Whether the worker a sweep holds there cannot be counted.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FormerWorkers_AHostsDryRun_IsSaidByTheSameRule(bool uncounted)
    {
        using var temp = new TempDirectory();
        var transport = Substitute.For<ISyncTransport>();
        var transports = Substitute.For<ISyncTransportFactory>();
        var family = HostTree + HostCopies.WorktreeSuffix + "gone" + MutationWorkers.FormerFamily;
        var held = new WorkerLeft(family + "357e24cw-2", "a sweep still running holds it: run r", WorkerLeftAs.Held)
        {
            Holds = uncounted ? new CopyHolding(Unmeasured: new CopyUnmeasured(HarnessExit.FileFailed, "the disk would not say.")) : new CopyHolding(1024),
        };
        var answered = SyncServe.ReadAnswer<SyncWorkersAnswer>(
            SyncServe.Answer(new SyncWorkersAnswer(new WorkersRemoval([new WorkerRemoved(family + "357e24cw-1", 2048)], [held]))))!.Workers;

        transport.RemoveFormerWorkersBesideCopiesAsync(HostTree, true, Arg.Any<CancellationToken>()).Returns(answered);
        transports.For(Arg.Any<HostReport>()).Returns(transport);

        var (_, leg) = await CleanAsync(temp, new HarnessFactory(), OneHostLeg(), OnTheHost(), transports: transports, dryRun: true, formerWorkers: true);

        Assert.Equal(uncounted ? (null, 1) : (3072, null), SpaceSaid(leg, "workerBytes", "workersUncounted"));
        Assert.Equal(
            $"1 worker(s) an earlier version kept beside or in its trees, 2 KiB: '{family}357e24cw-1'; '{family}357e24cw-2': a sweep still running holds it: run r"
                + (uncounted ? ", and what it holds could not be measured: the disk would not say." : string.Empty),
            leg.GetProperty("detail").GetString());
    }

    /// <summary>
    /// --former-workers on a host's leg ended by a place the walk could not see past there, once a worker had gone, says which
    /// went on its line, and the place then refuses the run naming the host it lies on, still carried as the place. Red where
    /// the path is said as one of this machine's.
    /// </summary>
    [Fact]
    public async Task FormerWorkers_APlaceAHostCouldNotTell_RefusesTheRun_NamingTheHost()
    {
        using var temp = new TempDirectory();
        var transport = Substitute.For<ISyncTransport>();
        var transports = Substitute.For<ISyncTransportFactory>();
        var gone = HostTree + HostCopies.WorktreeSuffix + "gone" + MutationWorkers.FormerFamily + "357e24cw-1";
        var place = new UntoldPlace(HostTree + HostCopies.WorktreeSuffix + "gone" + MutationWorkers.FormerFamily + "357e24cw-2", HostTree, UntoldPast.Why);

        transport.RemoveFormerWorkersBesideCopiesAsync(HostTree, false, Arg.Any<CancellationToken>())
            .Returns(new WorkersRemoval([new WorkerRemoved(gone, 2048)], []) { Untold = place });
        transports.For(Arg.Any<HostReport>()).Returns(transport);

        var (outcome, leg) = await CleanAsync(temp, new HarnessFactory(), OneHostLeg(), OnTheHost(), transports: transports, formerWorkers: true);

        Assert.Equal(
            (HarnessExit.Refused, $"{HostId.Ssh(HostName)}: {KnownCauses.Refusal(place.Raised()).Message}", HostTree),
            (outcome.ExitCode, outcome.Message, outcome.Untold?.Place));
        Assert.Equal("stopped", leg.GetProperty("verdict").GetString());
        Assert.Equal(
            $"removed 1 worker(s) an earlier version kept beside or in its trees, 2 KiB: '{gone}'; "
                + "the rest of the leg's clean was not done, as what ended the command stopped it there",
            leg.GetProperty("detail").GetString());
    }

    /// <summary>
    /// --former-workers on a leg a host runs is asked of the host from its home, beside its copies of the repository kept
    /// together, whatever copy of it the host holds - none, even, every one removed since - and --dry-run with it: no
    /// command is run in a tree there, and what went is said as here.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FormerWorkers_OfALegOnAHost_AreAskedOfTheHost_BesideItsCopies_WhateverCopyItHolds(bool dryRun)
    {
        using var temp = new TempDirectory();
        var transport = Substitute.For<ISyncTransport>();
        var transports = Substitute.For<ISyncTransportFactory>();
        var hosts = new ScriptedHostCommands((_, command) => throw HostResults.Unexpected(command));
        var worker = HostTree + HostCopies.WorktreeSuffix + "gone" + MutationWorkers.FormerFamily + "357e24cw-1";

        transport.RemoveFormerWorkersBesideCopiesAsync(HostTree, dryRun, Arg.Any<CancellationToken>())
            .Returns(new WorkersRemoval([new WorkerRemoved(worker, 2048)], []));
        transports.For(Arg.Any<HostReport>()).Returns(transport);

        var (outcome, leg) = await CleanAsync(temp, new HarnessFactory(), OneHostLeg(), OnTheHost(), hosts: hosts, transports: transports, dryRun: dryRun, formerWorkers: true);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal(
            $"{(dryRun ? string.Empty : "removed ")}1 worker(s) an earlier version kept beside or in its trees, 2 KiB: '{worker}'",
            leg.GetProperty("detail").GetString());
        Assert.Empty(hosts.Calls);
        _ = transport.DidNotReceiveWithAnyArgs().RootExistsAsync(default!, TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// --former-workers on a host keeping no worker of an earlier version says where it looked; one whose copies cannot
    /// be looked in fails the leg, saying why; and one that cannot be reached leaves it unavailable, as any leg there.
    /// </summary>
    [Fact]
    public async Task FormerWorkers_OfALegOnAHost_SayWhereTheyWereLookedFor_AndWhyNot()
    {
        using var temp = new TempDirectory();
        var answers = new Queue<Func<WorkersRemoval>>(
        [
            () => WorkersRemoval.None,
            () => throw new HarnessException(HarnessExit.CommandFailed, "'/home/pi' could not be looked in: Permission denied"),
            () => throw new HarnessException(HarnessExit.FileFailed, "'/home/pi' could not be looked in: No space left on device"),
            () => throw new HarnessException(HarnessExit.HostUnavailable, "ssh pi: the host did not answer"),
        ]);
        var transport = Substitute.For<ISyncTransport>();
        var transports = Substitute.For<ISyncTransportFactory>();

        transport.RemoveFormerWorkersBesideCopiesAsync(Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(_ => answers.Dequeue()());
        transports.For(Arg.Any<HostReport>()).Returns(transport);

        async Task<(string? Verdict, string? Detail)> CleanedAsync()
        {
            var (_, leg) = await CleanAsync(temp, new HarnessFactory(), OneHostLeg(), OnTheHost(), transports: transports, formerWorkers: true);
            return (leg.GetProperty("verdict").GetString(), leg.GetProperty("detail").GetString());
        }

        Assert.Equal(("passed", $"no worker an earlier version kept beside or in '{HostTree}' or a copy beside it is there"), await CleanedAsync());
        Assert.Equal(("failed", "'/home/pi' could not be looked in: Permission denied"), await CleanedAsync());
        Assert.Equal(("file-failed", "'/home/pi' could not be looked in: No space left on device"), await CleanedAsync());
        Assert.Equal("skipped-unavailable", (await CleanedAsync()).Verdict);
    }

    /// <summary>
    /// --former-workers removes the workers an earlier version kept beside a worktree deleted since, wherever in the
    /// worktrees root it was - as the worktree's directory, or in an orchestrator's - where list-worktree warns of each.
    /// </summary>
    [Fact]
    public async Task FormerWorkers_BesideAWorktreeDeletedSince_AreRemoved()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var root = (await HostDoubles.Loader(config, temp.Path).LoadAsync(temp.Path, TestContext.Current.CancellationToken)).Layout.WorktreesDirectoryUnder(config.Worktrees.Root);
        var plain = Path.Combine(root, "gone" + MutationWorkers.FormerFamily + "357e24cw-1");
        var agents = Path.Combine(root, "o1", "xa" + MutationWorkers.FormerFamily + "357e24cs-2");

        // All an unfinished removal of one left, with nothing else beside the tree it was kept beside.
        var aside = RemovalAside.Of(Path.Combine(root, "left" + MutationWorkers.FormerFamily + "357e24cw-3"));

        foreach (var made in new[] { plain, agents })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(made)!);
            await SyncKit.Transport(harness).CreateRootAsync(made, CopyMark.Complete, TestContext.Current.CancellationToken);
        }

        File.WriteAllText(Written(Path.Combine(aside, "part.o")), "what a removal left");

        var (outcome, leg) = await CleanAsync(temp, harness, config, formerWorkers: true);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.StartsWith("removed 3 worker(s) an earlier version kept beside or in its trees, ", leg.GetProperty("detail").GetString(), StringComparison.Ordinal);
        Assert.False(Directory.Exists(plain));
        Assert.False(Directory.Exists(agents));
        Assert.False(Directory.Exists(aside));
    }

    /// <summary>
    /// A host asked removes the workers an earlier version kept beside its copy of the main checkout, and beside a copy of
    /// a worktree removed since, and those a later one kept in the former slot of its main copy, of each worktree's copy
    /// there still and of each copy kept in their .legs - and nothing beside another repository's copy, nor where workers
    /// are kept now - measuring them first where asked to, removing nothing - here as through its agent.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FormerWorkers_OnAHost_AreRemovedBesideItsCopies_ThereStillOrRemovedSince(bool throughAnAgent)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        ISyncTransport transport = throughAnAgent ? SyncKit.AgentHere(harness) : SyncKit.Transport(harness);
        var mine = temp.Path + MutationWorkers.FormerFamily + "357e24cw-1";
        var removedCopys = temp.Path + HostCopies.WorktreeSuffix + "gone" + MutationWorkers.FormerFamily + "357e24cs-1";
        var anothers = temp.Path + "-other" + MutationWorkers.FormerFamily + "357e24cw-1";
        var noCopys = temp.Path + HostCopies.WorktreeSuffix + "Not_A_Copy" + MutationWorkers.FormerFamily + "357e24cw-1";
        var copy = temp.Path + HostCopies.WorktreeSuffix + "feature";
        var inMain = Path.Combine(temp.Path, HarnessLayout.FormerMutationsDirectoryName, "357e24cw-2");
        var inCopy = Path.Combine(copy, HarnessLayout.FormerMutationsDirectoryName, "357e24cw-1");
        var inCopysLegCopy = Path.Combine(copy, HarnessLayout.LegsDirectoryName, "357e24c", HarnessLayout.FormerMutationsDirectoryName, "357e24cs-1");
        var current = Path.Combine(copy, HarnessLayout.MutationsDirectoryName, "357e24cw-1");

        try
        {
            foreach (var made in new[] { mine, removedCopys, anothers, noCopys, inMain, inCopy, inCopysLegCopy, current })
            {
                await SyncKit.Transport(harness).CreateRootAsync(made, CopyMark.Complete, TestContext.Current.CancellationToken);
            }

            var measured = await transport.RemoveFormerWorkersBesideCopiesAsync(temp.Path, measureOnly: true, TestContext.Current.CancellationToken);

            Assert.Equal(
                new[] { mine, removedCopys, inMain, inCopy, inCopysLegCopy }.Order(StringComparer.Ordinal),
                measured.Removed.Select(worker => worker.Path).Order(StringComparer.Ordinal));
            Assert.True(Directory.Exists(mine));
            Assert.True(Directory.Exists(inCopy));

            var removed = await transport.RemoveFormerWorkersBesideCopiesAsync(temp.Path, cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal(5, removed.Removed.Count);
            Assert.All(new[] { mine, removedCopys, inMain, inCopy, inCopysLegCopy }, path => Assert.False(Directory.Exists(path), path));
            Assert.True(Directory.Exists(current), "a worker kept where workers are kept now is a sweep's, never a former one");
            Assert.True(Directory.Exists(anothers));
            Assert.True(Directory.Exists(noCopys));
            Assert.Empty((await transport.RemoveFormerWorkersBesideCopiesAsync(Path.Combine(temp.Path, "nowhere", "repo"), cancellationToken: TestContext.Current.CancellationToken)).Removed);
        }
        finally
        {
            foreach (var path in new[] { mine, removedCopys, anothers, noCopys, copy }.Where(Directory.Exists))
            {
                Directory.Delete(path, recursive: true);
            }
        }
    }

    /// <summary>
    /// A host asked to remove its former workers lists every place of every copy before any goes: where the .legs of a
    /// worktree's copy cannot be looked in, the removal fails naming it, and the worker beside the main copy is still
    /// there - a host answers a failure alone, so one that went before it would be one nothing said went.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FormerWorkers_OnAHost_WhereAPlaceOfACopyCannotBeLookedIn_NoneGo(bool denied)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var mine = temp.Path + MutationWorkers.FormerFamily + "357e24cw-1";
        var copy = temp.Path + HostCopies.WorktreeSuffix + "feature";
        var legs = Path.Combine(copy, HarnessLayout.LegsDirectoryName);

        try
        {
            await SyncKit.Transport(harness).CreateRootAsync(mine, CopyMark.Complete, TestContext.Current.CancellationToken);
            Directory.CreateDirectory(legs);

            var transport = SyncKit.Transport(harness, new CannotList(harness.FileSystem, legs, denied));
            var failure = await Assert.ThrowsAsync<HarnessException>(
                () => transport.RemoveFormerWorkersBesideCopiesAsync(temp.Path, cancellationToken: TestContext.Current.CancellationToken));

            Assert.Equal((HarnessExit.FileFailed, $"'{legs}' could not be looked in: the disk would not say"), (failure.ExitCode, failure.Message));
            Assert.True(Directory.Exists(mine), "a former worker went before every place was listed");
        }
        finally
        {
            foreach (var path in new[] { mine, copy }.Where(Directory.Exists))
            {
                Directory.Delete(path, recursive: true);
            }
        }
    }

    /// <summary>
    /// --former-workers here lists every place of every tree before any worker goes: where a worktree's .legs cannot be
    /// looked in, the leg ends file-failed (16) naming it and nothing else, and the worker beside the leg's own tree is still there -
    /// never one tree's workers removed and the trees after the one that failed left unvisited.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FormerWorkers_WhereAPlaceOfATreeCannotBeLookedIn_NoneGo_AndTheLegFailsNamingIt(bool denied)
    {
        using var temp = new TempDirectory();
        using var worktree = new TempDirectory();
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var mine = temp.Path + MutationWorkers.FormerFamily + "357e24cw-1";
        var legs = Path.Combine(worktree.Path, HarnessLayout.LegsDirectoryName);

        try
        {
            await SyncKit.Transport(harness).CreateRootAsync(mine, CopyMark.Complete, TestContext.Current.CancellationToken);
            Directory.CreateDirectory(legs);

            var (outcome, leg) = await CleanAsync(
                temp,
                harness,
                config,
                fileSystem: new CannotList(harness.FileSystem, legs, denied),
                trees: new KnownTrees { Beside = host => host == HostId.Local ? [new RepositoryTree(worktree.Path, "worktree w")] : [] },
                formerWorkers: true);

            Assert.Equal(Verdicts.ExitCodeFor(LegVerdict.FileFailed), outcome.ExitCode);
            Assert.Equal(
                ("file-failed", $"'{legs}' could not be looked in: the disk would not say"),
                (leg.GetProperty("verdict").GetString(), leg.GetProperty("detail").GetString()));
            Assert.True(Directory.Exists(mine), "a former worker went before every place was listed");
        }
        finally
        {
            if (Directory.Exists(mine))
            {
                Directory.Delete(mine, recursive: true);
            }
        }
    }

    /// <summary>
    /// --gone-copies is driven by the record, never by the legs: every host the record names a gone tree's copy on is
    /// asked - one no declared leg runs on included - each once, on a line of its own named as the record spells the host,
    /// only to measure on a dry run; no leg has a line of its own, and each line, and the line the clean ends on, names the
    /// record.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GoneCopies_AreAskedOfEveryHostTheRecordNames_EachOnALineOfItsOwn(bool dryRun)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = TwoLegs(harness);
        const string OnPi = "ssh pi: removed its copy at '/home/pi/repo.worktree-old', of the worktree that was at '/gone/old'";
        const string OnRetired = "ssh retired: removed its copy at '/srv/repo.worktree-older', of the worktree that was at '/gone/older'";
        var remover = new GoneCopiesAnswered(["ssh pi", "ssh retired"], host => new HostCopyRemoval([host == "ssh pi" ? OnPi : OnRetired], [], false, []));
        var record = await RecordAsync(temp, config);

        var (outcome, legs) = await CleanEveryLegAsync(temp, harness, config, OnTheHost(), dryRun: dryRun, goneCopies: true, hostCopies: remover);
        var done = dryRun ? "measured" : "dealt with";

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal($"{done} the copies worktrees gone from this machine left on 2 host(s), as '{record}' records them", outcome.Message);
        Assert.Equal([("ssh pi", dryRun), ("ssh retired", dryRun)], remover.Asked);
        Assert.Equal(
            [
                ("ssh pi", "passed", $"{done} 1 copy(ies) worktrees gone from this machine left there, as '{record}' records them: {OnPi}"),
                ("ssh retired", "passed", $"{done} 1 copy(ies) worktrees gone from this machine left there, as '{record}' records them: {OnRetired}"),
            ],
            legs.Select(leg => (leg.GetProperty("leg").GetString(), leg.GetProperty("verdict").GetString(), leg.GetProperty("detail").GetString())));
    }

    /// <summary>
    /// --legs narrows --gone-copies to the hosts the selected legs can run on, a host only another leg runs on left
    /// unasked; where the record names no gone tree's copy on any host - or none on a selected leg's - the clean says so,
    /// naming the record, and passes; and a leg nobody declared is refused before the record is read, no host asked.
    /// </summary>
    [Fact]
    public async Task GoneCopies_AreNarrowedByTheLegsNamed_AndNoneRecordedIsSaid()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = TwoLegs(harness);
        var record = await RecordAsync(temp, config);
        var narrowed = new GoneCopiesAnswered(["ssh pi", "ssh retired"], _ => HostCopyRemoval.None);

        var (_, onlyPi) = await CleanEveryLegAsync(temp, harness, config, OnTheHost(), legs: ["arm"], goneCopies: true, hostCopies: narrowed);

        Assert.Equal([("ssh pi", false)], narrowed.Asked);
        Assert.Equal(["ssh pi"], onlyPi.Select(leg => leg.GetProperty("leg").GetString()));

        var elsewhere = new GoneCopiesAnswered(["ssh retired"], _ => throw new InvalidOperationException("no host is asked"));
        var (none, noLine) = await CleanEveryLegAsync(temp, harness, config, OnTheHost(), legs: ["arm"], goneCopies: true, hostCopies: elsewhere);

        Assert.Equal(
            (HarnessExit.Success, $"'{record}' records no copy of a worktree gone from this machine on a host the selected legs run on"),
            (none.ExitCode, none.Message));
        Assert.Empty(noLine);

        var (nothing, _) = await CleanEveryLegAsync(temp, harness, config, OnTheHost(), goneCopies: true, hostCopies: new GoneCopiesAnswered([], _ => throw new InvalidOperationException("no host is asked")));

        Assert.Equal((HarnessExit.Success, $"'{record}' records no copy of a worktree gone from this machine"), (nothing.ExitCode, nothing.Message));

        var unknown = await Service(temp, harness, config, OnTheHost(), hostCopies: new GoneCopiesAnswered([], _ => throw new InvalidOperationException("no host is asked"), unreadable: new HarnessException(HarnessExit.Refused, "read")))
            .RunAsync(new CleanRequest(temp.Path, ["nobody"], Json: true) { GoneCopies = true }, TestContext.Current.CancellationToken);

        Assert.Equal(HarnessExit.UsageError, unknown.ExitCode);
        Assert.Equal(
            $"--legs names 'nobody', which is neither a leg nor a leg set; declared legs: native, arm; no host was asked, and '{record}' is as it was",
            unknown.Message);
    }

    /// <summary>
    /// A host whose copies were each dealt with and whose locks, given back, left the claim they were changed under says
    /// each copy, then the claim left, and its line ends as a file the harness met ends one (16), never passed.
    /// </summary>
    [Fact]
    public async Task GoneCopies_DealtWithLeavingAClaim_SayEachCopy_AndTheClaimLeft()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = TwoLegs(harness);
        var record = await RecordAsync(temp, config);
        const string Removed = "ssh pi: removed its copy at '/home/pi/repo.worktree-old', of the worktree that was at '/gone/old'";
        var left = new HarnessException(HarnessExit.FileFailed, "The claim 'locks.claim' could not be removed as the change ended.");

        var (outcome, lines) = await CleanEveryLegAsync(
            temp, harness, config, OnTheHost(), goneCopies: true, hostCopies: new GoneCopiesAnswered(["ssh pi"], _ => new HostCopyRemoval([Removed], [], false, []) { ClaimLeft = left }));

        Assert.Equal(HarnessExit.FileFailed, outcome.ExitCode);
        Assert.Equal(
            ("file-failed", $"dealt with 1 copy(ies) worktrees gone from this machine left there, as '{record}' records them: {Removed}; The claim 'locks.claim' could not be removed as the change ended"),
            (Assert.Single(lines).GetProperty("verdict").GetString(), lines[0].GetProperty("detail").GetString()));
    }

    /// <summary>
    /// A gone tree's copy a run or a sweep holds is kept, and leaves its host's line refused-locked, exit 13; a host that
    /// cannot be reached is unavailable, its copies kept recorded for a later clean, and the next host is asked all the
    /// same; a host whose copies cannot be dealt with says so on its own line, naming the record; a record that cannot be
    /// read asks no host; and asked with --former-workers as well, the clean is a usage error, said in the ledger's own
    /// document.
    /// </summary>
    [Fact]
    public async Task GoneCopies_KeptUnreachableOrUnread_SaySo_AndWithFormerWorkers_TheCleanIsAUsageError()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = TwoLegs(harness);
        var record = await RecordAsync(temp, config);
        const string Held = "ssh pi: its copy at '/home/pi/repo.worktree-old' stays, and is still recorded: a run still running holds it";
        const string Unreached = "ssh pi: its copy at '/home/pi/repo.worktree-old' stays, and is still recorded: the host did not answer";
        const string Removed = "ssh retired: removed its copy at '/srv/repo.worktree-older', of the worktree that was at '/gone/older'";

        var (held, heldLines) = await CleanEveryLegAsync(
            temp, harness, config, OnTheHost(), goneCopies: true, hostCopies: new GoneCopiesAnswered(["ssh pi"], _ => new HostCopyRemoval([Held], [CopyLeft.Held], false, [])));

        Assert.Equal(HarnessExit.Refused, held.ExitCode);
        Assert.Equal(("refused-locked", $"dealt with 1 copy(ies) worktrees gone from this machine left there, as '{record}' records them: {Held}"), Line(Assert.Single(heldLines)));

        var both = new GoneCopiesAnswered(
            ["ssh pi", "ssh retired"],
            host => host == "ssh pi" ? new HostCopyRemoval([Unreached], [CopyLeft.Unreached], false, []) : new HostCopyRemoval([Removed], [], false, []));
        var (unreached, unreachedLines) = await CleanEveryLegAsync(temp, harness, config, OnTheHost(), goneCopies: true, hostCopies: both);

        Assert.Equal(HarnessExit.Incomplete, unreached.ExitCode);
        Assert.Equal([("ssh pi", false), ("ssh retired", false)], both.Asked);
        Assert.Equal(["skipped-unavailable", "passed"], unreachedLines.Select(line => line.GetProperty("verdict").GetString()));

        var (_, refusedLines) = await CleanEveryLegAsync(
            temp, harness, config, OnTheHost(), goneCopies: true, hostCopies: new GoneCopiesAnswered(["ssh pi"], _ => throw new HarnessException(HarnessExit.CommandFailed, "The host's answer could not be read.")));

        Assert.Equal(
            ("failed", $"The host's answer could not be read, so no copy on it was removed, and '{record}' still records them"),
            Line(Assert.Single(refusedLines)));

        var unread = await Service(temp, harness, config, OnTheHost(), hostCopies: new GoneCopiesAnswered([], _ => throw new InvalidOperationException("no host is asked"), unreadable: new HarnessException(HarnessExit.Refused, $"'{record}' cannot be read.")))
            .RunAsync(new CleanRequest(temp.Path, null, Json: true) { GoneCopies = true }, TestContext.Current.CancellationToken);

        Assert.Equal((HarnessExit.Refused, $"'{record}' cannot be read; no host was asked, and '{record}' is as it was"), (unread.ExitCode, unread.Message));

        var formerToo = await Service(temp, harness, config, OnTheHost(), hostCopies: new GoneCopiesAnswered([], _ => HostCopyRemoval.None))
            .RunAsync(new CleanRequest(temp.Path, null, Json: true) { FormerWorkers = true, GoneCopies = true }, TestContext.Current.CancellationToken);

        Assert.Equal(HarnessExit.UsageError, formerToo.ExitCode);
        Assert.Equal("--former-workers and --gone-copies each remove one thing and nothing else: run the clean once for each.", formerToo.Message);
        using var document = JsonDocument.Parse(Assert.Single(formerToo.Data));
        Assert.Empty(document.RootElement.GetProperty("legs").EnumerateArray());

        static (string?, string?) Line(JsonElement line) => (line.GetProperty("verdict").GetString(), line.GetProperty("detail").GetString());
    }

    /// <summary>
    /// A host's line in a clean of the copies gone trees left is weighed by the one rule of every removal that leaves copies
    /// (<see cref="Verdicts.OfARemoval"/>), each copy by the verdict and the code it was left with (<see cref="CopyLeft"/>),
    /// as a tree's workers' is: a removal refused as a stop - 130, or the stopped verdict's 21 a stop part way on the host
    /// carries (<see cref="Verdicts.OfACopyLeft"/>) - stopped, never poisoned as a code nobody gave a meaning; a copy
    /// whose workers' removal was stopped there stopped, the clean ending 21, never 70; a copy left for a program it ran (20)
    /// beside one left for a file the harness met (16) file-failed, the removal ending 16 whatever their order; one held
    /// beside a host that could not be reached refused-locked, 13; a copy whose workers' removal was stopped beside one left
    /// for a file the harness met 16; a worker whose marker does not hold what the harness writes (13, failed) beside a copy
    /// left for a program (20) 20; a stop the copies carry the stopped verdict's code (21); and an interruption beside a copy
    /// left for a program failed, ranked after it. Red where the host's line takes the highest code, reads a stop as
    /// poisoned, or weighs a copy by its code alone.
    /// </summary>
    [Fact]
    public async Task GoneCopies_AHostsLine_IsWeighedByTheOneRuleOfARemoval_AStopStopped()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = TwoLegs(harness);
        _ = await RecordAsync(temp, config);
        const string Failed = "ssh pi: its copy at '/home/pi/repo.worktree-old' stays, and is still recorded: rm exited 1";
        const string Full = "ssh pi: its copy at '/home/pi/repo.worktree-older' stays, and is still recorded: the disk is full";
        const string WorkersStopped = "ssh pi: its copy at '/home/pi/repo.worktree-old' stays, and is still recorded: the removal of the mutation "
            + "workers kept in it was stopped before each had been dealt with";
        var stoppedThere = CopyLeft.KeptBy(new WorkersRemoval([], []) { Interrupted = true })!.Value;
        var damaged = CopyLeft.KeptBy(new WorkersRemoval([], [new WorkerLeft("/home/pi/repo.worktree-old/.mutations/w1", "its marker does not hold what the harness writes", WorkerLeftAs.NotRemoved, Code: HarnessExit.Refused)]))!.Value;

        var (_, stopped) = await CleanEveryLegAsync(
            temp, harness, config, OnTheHost(), goneCopies: true, hostCopies: new GoneCopiesAnswered(["ssh pi"], _ => throw new HarnessException(HarnessExit.Cancelled, "The host's removal was stopped.")));
        var (_, stoppedPartWay) = await CleanEveryLegAsync(
            temp, harness, config, OnTheHost(), goneCopies: true, hostCopies: new GoneCopiesAnswered(["ssh pi"], _ => throw new HarnessException(HarnessExit.Incomplete, "The host's removal was stopped part way.")));
        var (workers, workersLines) = await CleanEveryLegAsync(
            temp, harness, config, OnTheHost(), goneCopies: true, hostCopies: new GoneCopiesAnswered(["ssh pi"], _ => new HostCopyRemoval([WorkersStopped], [stoppedThere], false, [])));
        var (_, both) = await CleanEveryLegAsync(
            temp, harness, config, OnTheHost(), goneCopies: true, hostCopies: new GoneCopiesAnswered(["ssh pi"], _ => new HostCopyRemoval([Failed, Full], [CopyLeft.Refused(HarnessExit.CommandFailed), CopyLeft.Refused(HarnessExit.FileFailed)], false, [])));
        var (_, interrupted) = await CleanEveryLegAsync(
            temp, harness, config, OnTheHost(), goneCopies: true, hostCopies: new GoneCopiesAnswered(["ssh pi"], _ => new HostCopyRemoval([Failed], [CopyLeft.Refused(HarnessExit.CommandFailed)], true, [])));

        Assert.Equal(
            ["stopped", "stopped", "stopped", "file-failed", "failed"],
            new[] { stopped, stoppedPartWay, workersLines, both, interrupted }.Select(lines => Assert.Single(lines).GetProperty("verdict").GetString()));
        Assert.Equal(Verdicts.ExitCodeFor(LegVerdict.Stopped), workers.ExitCode);
        Assert.Equal(
            [
                HarnessExit.FileFailed, HarnessExit.FileFailed, HarnessExit.Refused, HarnessExit.FileFailed, HarnessExit.CommandFailed,
                Verdicts.ExitCodeFor(LegVerdict.Stopped), Verdicts.ExitCodeFor(LegVerdict.Stopped), Verdicts.ExitCodeFor(LegVerdict.Stopped),
                HarnessExit.CommandFailed, HarnessExit.Success,
            ],
            new[]
            {
                new HostCopyRemoval([], [CopyLeft.Refused(HarnessExit.CommandFailed), CopyLeft.Refused(HarnessExit.FileFailed)], false, []),
                new HostCopyRemoval([], [CopyLeft.Refused(HarnessExit.FileFailed), CopyLeft.Refused(HarnessExit.CommandFailed)], false, []),
                new HostCopyRemoval([], [CopyLeft.Unreached, CopyLeft.Held], false, []),
                new HostCopyRemoval([], [stoppedThere, CopyLeft.Refused(HarnessExit.FileFailed)], false, []),
                new HostCopyRemoval([], [damaged, CopyLeft.Refused(HarnessExit.CommandFailed)], false, []),
                new HostCopyRemoval([], [CopyLeft.Refused(HarnessExit.Cancelled)], false, []),
                new HostCopyRemoval([], [stoppedThere], false, []),
                new HostCopyRemoval([], [], true, []),
                new HostCopyRemoval([], [CopyLeft.Refused(HarnessExit.CommandFailed)], true, []),
                HostCopyRemoval.None,
            }.Select(removal => removal.ExitCode));
        Assert.Equal((LegVerdict.Failed, HarnessExit.Refused), (damaged.Verdict, damaged.ExitCode));
    }

    /// <summary>
    /// A host copy whose marker does not hold what the harness writes, and a host whose whole removal a record or a lock
    /// that does not read refused (13), are each weighed failed by the one map of the code a copy was left with
    /// (<see cref="Verdicts.OfACopyLeft"/>) - no run holds either, so waiting never ends it - and the clean never tells its
    /// caller it can wait (<see cref="OutcomeCause.LockHeld"/>). Red where a refusal's 13 is read as a hold.
    /// </summary>
    [Fact]
    public async Task GoneCopies_ACopyWhoseMarkerDoesNotRead_OrARecordThatDoesNot_IsFailed_NeverAWait()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = TwoLegs(harness);
        _ = await RecordAsync(temp, config);
        const string Damaged = "ssh pi: its copy at '/home/pi/repo.worktree-old' stays, and is still recorded: its marker does not hold what the harness writes";

        var (marker, markerLines) = await CleanEveryLegAsync(
            temp, harness, config, OnTheHost(), goneCopies: true, hostCopies: new GoneCopiesAnswered(["ssh pi"], _ => new HostCopyRemoval([Damaged], [CopyLeft.Unreadable(HarnessExit.Refused)], false, [])));
        var (record, recordLines) = await CleanEveryLegAsync(
            temp, harness, config, OnTheHost(), goneCopies: true, hostCopies: new GoneCopiesAnswered(["ssh pi"], _ => throw new HarnessException(HarnessExit.Refused, "The lock of the copy does not read.")));

        Assert.Equal(["failed", "failed"], new[] { markerLines, recordLines }.Select(lines => Assert.Single(lines).GetProperty("verdict").GetString()));
        Assert.Equal([(HarnessExit.Refused, OutcomeCause.None), (HarnessExit.Refused, OutcomeCause.None)], new[] { marker, record }.Select(outcome => (outcome.ExitCode, outcome.Cause)));
        Assert.Equal((LegVerdict.Failed, HarnessExit.Refused), (CopyLeft.Unreadable(HarnessExit.Refused).Verdict, CopyLeft.Unreadable(HarnessExit.Refused).ExitCode));
        Assert.Equal((LegVerdict.FileFailed, HarnessExit.FileFailed), (CopyLeft.Unreadable(HarnessExit.FileFailed).Verdict, CopyLeft.Unreadable(HarnessExit.FileFailed).ExitCode));
    }

    /// <summary>
    /// A clean of the copies gone trees left ends in the code each host's removal carries (<see cref="LegEntry.ExitCode"/>),
    /// the hosts ranked by the one rule of a removal that leaves copies (<see cref="Verdicts.OfARemoval"/>), never in the
    /// failed verdict's 20 read back from the ledger: a copy whose tree cannot be told, alone, or one a worker whose marker
    /// does not hold what the harness writes keeps, ends it 13, its line failed and no wait said; such a host beside one
    /// whose copy was left for a program (20) ends it 20; and a host that could not be reached beside one whose copies all
    /// went ends it 21, a clean that did not finish. Each such line's JSON carries its code, which its verdict does not give.
    /// Red where the clean reads its code back from the failed verdict.
    /// </summary>
    [Fact]
    public async Task GoneCopies_EndInTheCodeEachHostsRemovalCarries_NeverOneReadBackFromItsVerdict()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = TwoLegs(harness);
        _ = await RecordAsync(temp, config);
        var damaged = CopyLeft.KeptBy(new WorkersRemoval([], [new WorkerLeft("/home/pi/repo.worktree-old/.mutations/w1", "its marker does not hold what the harness writes", WorkerLeftAs.NotRemoved, Code: HarnessExit.Refused)]))!.Value;
        static HostCopyRemoval Left(CopyLeft copy) => new(["ssh pi: its copy at '/home/pi/repo.worktree-old' stays, and is still recorded"], [copy], false, []);
        static bool Pi(string host) => string.Equals(host, "ssh pi", StringComparison.Ordinal);

        var (untold, untoldLines) = await CleanEveryLegAsync(
            temp, harness, config, OnTheHost(), goneCopies: true, hostCopies: new GoneCopiesAnswered(["ssh pi"], _ => Left(CopyLeft.Untold)));
        var (worker, workerLines) = await CleanEveryLegAsync(
            temp, harness, config, OnTheHost(), goneCopies: true, hostCopies: new GoneCopiesAnswered(["ssh pi"], _ => Left(damaged)));
        var (beside, _) = await CleanEveryLegAsync(
            temp, harness, config, OnTheHost(), goneCopies: true,
            hostCopies: new GoneCopiesAnswered(["ssh pi", "ssh old"], host => Pi(host) ? Left(CopyLeft.Untold) : Left(CopyLeft.Refused(HarnessExit.CommandFailed))));
        var (unreached, _) = await CleanEveryLegAsync(
            temp, harness, config, OnTheHost(), goneCopies: true,
            hostCopies: new GoneCopiesAnswered(["ssh pi", "ssh old"], host => Pi(host) ? Left(CopyLeft.Unreached) : HostCopyRemoval.None));

        Assert.Equal(
            [
                (HarnessExit.Refused, OutcomeCause.None), (HarnessExit.Refused, OutcomeCause.None),
                (HarnessExit.CommandFailed, OutcomeCause.None), (HarnessExit.Incomplete, OutcomeCause.None),
            ],
            new[] { untold, worker, beside, unreached }.Select(outcome => (outcome.ExitCode, outcome.Cause)));
        Assert.Equal(["failed", "failed"], new[] { untoldLines, workerLines }.Select(lines => Assert.Single(lines).GetProperty("verdict").GetString()));
        Assert.All(untoldLines.Concat(workerLines), line => Assert.Equal(HarnessExit.Refused, line.GetProperty("exitCode").GetInt32()));
    }

    /// <summary>
    /// A clean of gone trees' copies whose first host's agent ends in a defect's code (70) keeps that host's line, poisoned, in
    /// that code and the host's words, and the next host is still asked, its line its own - removing and measuring alike; the
    /// clean ends in the code of the line ranked first. Red where a host's 70 is read as a defect of this process's own: it
    /// ended the clean, every line lost and no later host asked.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GoneCopies_OfAHostWhoseAgentMeetsADefect_KeepItsLine_AndTheNextHostIsStillAsked(bool dryRun)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = TwoLegs(harness);
        config.Hosts.Ssh["mac"] = new SshHostConfig { RepositoryPath = "/Users/dev/repo" };
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var copies = new HostCopyRecord(harness.FileSystem, harness.Platform.PathComparison);
        var gone = Path.Combine(Directory.CreateDirectory(temp.Combine("trees")).FullName, "old");
        const string OnPi = "/home/pi/repo.worktree-old";
        const string OnMac = "/Users/dev/repo.worktree-old";
        var record = await RecordAsync(temp, config);
        var (pi, mac) = (HostId.Ssh("pi"), HostId.Ssh("mac"));

        copies.Claim(layout, new HostCopyEntry("old", pi.ToString(), OnPi, gone));
        copies.Claim(layout, new HostCopyEntry("old", mac.ToString(), OnMac, gone));

        var marker = new CopyMarkerRead(CopyOrigin.Made);
        var transport = Substitute.For<ISyncTransport>();
        transport.RemoveWorkersAsync(OnMac, Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(WorkersRemoval.None);
        transport.ReadMarkerAsync(OnMac, Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(marker);
        transport.RemoveCopyAsync(OnMac, Arg.Any<CancellationToken>()).Returns(CopyRemoval.Removed);
        var others = Substitute.For<ISyncTransportFactory>();
        others.For(Arg.Any<HostReport>()).Returns(transport);

        var remover = new HostCopyRemover(
            OnTheHost(),
            new OneHostsAgentMeetsADefect(pi, others),
            new RunLock(harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord),
            harness.FileSystem,
            harness.Platform);

        var (outcome, lines) = await CleanEveryLegAsync(temp, harness, config, OnTheHost(), dryRun: dryRun, goneCopies: true, hostCopies: remover);

        var left = $"{(dryRun ? "measured" : "dealt with")} 1 copy(ies) worktrees gone from this machine left there, as '{record}' records them: ";
        var went = dryRun
            ? $"ssh mac: would remove its copy at '{OnMac}', of the worktree that was at '{gone}', {WorktreeReports.Held(marker)}"
            : $"ssh mac: removed its copy at '{OnMac}', of the worktree that was at '{gone}'";

        Assert.Equal(HarnessExit.InternalError, outcome.ExitCode);
        Assert.Equal(
            [
                ("ssh pi", "poisoned", $"{left}ssh pi: its copy at '{OnPi}' stays, and is still recorded: {OneHostsAgentMeetsADefect.Said(pi, SyncServe.RemoveWorkers).TrimEnd('.')}"),
                ("ssh mac", "passed", left + went),
            ],
            lines.Select(line => (line.GetProperty("leg").GetString(), line.GetProperty("verdict").GetString(), line.GetProperty("detail").GetString())));
        Assert.Equal(dryRun ? [pi.ToString(), mac.ToString()] : [pi.ToString()], copies.All(layout).Select(entry => entry.Host));
    }

    /// <summary>A leg on this machine and one on the host, the configuration's own.</summary>
    private static HarnessConfig TwoLegs(HarnessFactory harness) => new()
    {
        BuildConfigs = { ["debug"] = new BuildConfiguration() },
        Hosts = OneHostLeg().Hosts,
        Legs =
        {
            ["native"] = new LegConfig { Os = harness.Platform.PlatformKey, Processor = harness.Platform.Processor, Config = "debug" },
            ["arm"] = new LegConfig { Os = "linux", Processor = "arm64", Config = "debug", Ssh = HostName },
        },
    };

    /// <summary>Where the record of host copies of the repository in <paramref name="temp"/> is.</summary>
    private static async Task<string> RecordAsync(TempDirectory temp, HarnessConfig config)
        => HostCopyRecord.PathOf((await HostDoubles.Loader(config, temp.Path).LoadAsync(temp.Path, TestContext.Current.CancellationToken)).Layout);

    /// <summary>
    /// A removal of gone trees' copies that names the hosts it is told to, answers each as it is told, and records each host
    /// it was asked about; one given an unreadable record refuses to name any.
    /// </summary>
    private sealed class GoneCopiesAnswered(IReadOnlyList<string> hosts, Func<string, HostCopyRemoval> answer, HarnessException? unreadable = null) : IHostCopyRemover
    {
        /// <summary>Each host asked, and whether only to measure.</summary>
        public List<(string Host, bool MeasureOnly)> Asked { get; } = [];

        public Task<HostCopyRemoval> RemoveAsync(HarnessContext context, string worktree, string tree, HarnessConfig? treeConfig, RemovalRecords records, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("a clean deletes no worktree.");

        public IReadOnlyList<LockRequest> RemovalLocks(HarnessContext context, string worktree, string tree, RunId runId, RemovalRecords records)
            => throw new InvalidOperationException("a clean deletes no worktree.");

        public IReadOnlyList<string> HostsHoldingGone(HarnessContext context) => unreadable is null ? hosts : throw unreadable;

        public Task<HostCopyRemoval> RemoveGoneAsync(HarnessContext context, string host, bool measureOnly, CancellationToken cancellationToken = default)
        {
            Asked.Add((host, measureOnly));
            return Task.FromResult(answer(host));
        }
    }

    /// <summary>
    /// --former-workers looks beside a machine's trees once, whichever of the selected legs run there: the first leg on
    /// each machine removes them, every other leg there names it, and a host is asked once.
    /// </summary>
    [Fact]
    public async Task FormerWorkers_AreRemovedOnceAMachine_ByItsFirstLeg()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var platform = harness.Platform;
        var config = new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration(), ["release"] = new BuildConfiguration() },
            Hosts = OneHostLeg().Hosts,
            Legs =
            {
                ["native"] = new LegConfig { Os = platform.PlatformKey, Processor = platform.Processor, Config = "debug" },
                ["native-release"] = new LegConfig { Os = platform.PlatformKey, Processor = platform.Processor, Config = "release" },
                ["arm"] = new LegConfig { Os = "linux", Processor = "arm64", Config = "debug", Ssh = HostName },
                ["arm-release"] = new LegConfig { Os = "linux", Processor = "arm64", Config = "release", Ssh = HostName },
            },
        };
        var former = temp.Path + MutationWorkers.FormerFamily + "357e24cw-1";
        var transport = Substitute.For<ISyncTransport>();
        var transports = Substitute.For<ISyncTransportFactory>();

        transport.RemoveFormerWorkersBesideCopiesAsync(Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(WorkersRemoval.None);
        transports.For(Arg.Any<HostReport>()).Returns(transport);

        try
        {
            await SyncKit.Transport(harness).CreateRootAsync(former, CopyMark.Complete, TestContext.Current.CancellationToken);

            var (outcome, legs) = await CleanEveryLegAsync(temp, harness, config, OnTheHost(), transports: transports, formerWorkers: true);
            var said = legs.ToDictionary(leg => leg.GetProperty("leg").GetString()!, leg => leg.GetProperty("detail").GetString() ?? string.Empty, StringComparer.Ordinal);
            var here = new[] { "native", "native-release" };
            var removing = Assert.Single(here, leg => said[leg].StartsWith("removed 1 worker(s) an earlier version kept beside or in its trees, ", StringComparison.Ordinal));

            Assert.Equal(HarnessExit.Success, outcome.ExitCode);
            Assert.Equal(
                $"the workers an earlier version kept on this machine are cleaned with leg '{removing}'",
                said[Assert.Single(here, leg => leg != removing)]);
            Assert.False(Directory.Exists(former));
            await transport.Received(1).RemoveFormerWorkersBesideCopiesAsync(HostTree, false, Arg.Any<CancellationToken>());
            Assert.Single(["arm", "arm-release"], leg => said[leg].StartsWith("the workers an earlier version kept on ", StringComparison.Ordinal));
        }
        finally
        {
            if (Directory.Exists(former))
            {
                Directory.Delete(former, recursive: true);
            }
        }
    }

    /// <summary>
    /// The mutation workers a leg's sweeps keep in its tree are removed with its build directory, each named, and
    /// what they held counted; a claim a dead sweep left on one is released, and said, with it. Another leg's workers,
    /// and what an earlier removal of them left aside, are not this leg's to remove - its own aside is.
    /// </summary>
    [Fact]
    public async Task ALegsMutationWorkers_AreRemovedWithItsBuildDirectory()
    {
        using var temp = new TempDirectory();
        using var workers = new Workers(temp);
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var variant = Variant(harness, config);

        config.Sanitizers["asan"] = new VariantOverlay();
        config.Legs["native-asan"] = new LegConfig { Os = harness.Platform.PlatformKey, Processor = harness.Platform.Processor, Config = "debug", Sanitizer = "asan" };

        var first = workers.Made(variant, 1, 1000);
        var second = workers.Made(variant, 2, 24);
        var others = workers.Made(variant with { Sanitizer = "asan" }, 1, 10);
        var othersSelfTest = workers.Made(variant with { Sanitizer = "asan" }, 1, 10, selfTest: true);
        var aside = workers.Aside(variant, 3, 100);
        var othersAside = workers.Aside(variant with { Sanitizer = "asan" }, 2, 100);
        var anotherTreesAside = workers.AnotherTreesAside(variant, 4, 100);

        File.WriteAllText(
            first + MutationWorkers.ClaimSuffix,
            "{ \"machine\": \"" + Environment.MachineName + "\", \"processId\": " + (int.MaxValue - 1).ToString(CultureInfo.InvariantCulture)
            + ", \"processStamp\": \"gone\", \"runId\": \"20250101-120000-deadbeef\", \"takenUtc\": \"2025-01-01T12:00:00Z\" }");

        var (outcome, leg) = await CleanAsync(temp, harness, config, legs: ["native"]);

        Assert.False(File.Exists(first + MutationWorkers.ClaimSuffix), "a dead sweep's claim goes with the worker it claimed");
        Assert.Contains("An earlier run was abandoned", harness.StandardError.ToString(), StringComparison.Ordinal);
        var detail = leg.GetProperty("detail").GetString()!;

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.EndsWith(
            $"; removed 2 mutation worker(s), {DiskSpace.Size(Workers.Holding(1000) + Workers.Holding(24) + 100)} with what an earlier removal of them left aside: '{first}', '{second}'",
            detail,
            StringComparison.Ordinal);
        Assert.False(Directory.Exists(first));
        Assert.False(Directory.Exists(second));
        Assert.False(Directory.Exists(Workers.AsideOf(first)), "a worker moved aside is removed there");
        Assert.False(Directory.Exists(Workers.AsideOf(second)), "a worker moved aside is removed there");
        Assert.False(Directory.Exists(aside));
        Assert.True(Directory.Exists(others));
        Assert.True(Directory.Exists(othersSelfTest), "another leg's self-test's workers are that leg's");
        Assert.True(Directory.Exists(othersAside));
        Assert.True(Directory.Exists(anotherTreesAside), "a tree whose name starts alike and goes on is another tree");

        // What the workers held is the leg's to say as data too, and the room is measured once they are gone.
        Assert.Equal(Workers.Holding(1000) + Workers.Holding(24) + 100, leg.GetProperty("space").GetProperty("workerBytes").GetInt64());
    }

    /// <summary>
    /// A clean of a leg removes its build directory and its workers, and leaves the record of its verdicts as it was: it
    /// is in the main checkout's harness directory, outside every build directory and worker, and a worker made again
    /// after a clean comes to the same keys.
    /// </summary>
    [Fact]
    public async Task ACleanOfTheLeg_LeavesTheRecordAsItWas()
    {
        using var temp = new TempDirectory();
        using var workers = new Workers(temp);
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var variant = Variant(harness, config);
        var worker = workers.Made(variant, 1, 1000);
        var recorded = ArmVerdictRecordTests.Recorded(harness.FileSystem, new HarnessLayout(temp.Path, temp.Path));

        var (outcome, _) = await CleanAsync(temp, harness, config, legs: ["native"]);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.False(Directory.Exists(worker));
        Assert.Equal(recorded, ArmVerdictRecordTests.Snapshot(new HarnessLayout(temp.Path, temp.Path)));
    }

    /// <summary>
    /// A clean of a leg takes its self-test's workers with its own, and those of a variant no leg of its host and tree
    /// builds any more - which nothing else would ever remove - each family under the lock a sweep of its variant takes,
    /// with what an earlier removal of them left aside.
    /// </summary>
    [Fact]
    public async Task ALegsClean_TakesItsSelfTestsWorkers_AndThoseOfAVariantNoLegBuildsAnyMore()
    {
        using var temp = new TempDirectory();
        using var workers = new Workers(temp);
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var variant = Variant(harness, config);
        var renamed = variant with { Config = "relwithdebinfo" };
        var own = workers.Made(variant, 1, 10);
        var selfTest = workers.Made(variant, 1, 20, selfTest: true);
        var orphan = workers.Made(renamed, 2, 30);
        var orphanSelfTest = workers.Made(renamed, 1, 40, selfTest: true);
        var orphanAside = workers.Aside(renamed, 3, 50);
        var runLock = new RunLock(harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord);
        var sweep = RunId.New();

        // Listed by the name each family's workers are kept under, as the disk sorts them.
        var held = new Dictionary<string, int> { [own] = 10, [selfTest] = 20, [orphan] = 30, [orphanSelfTest] = 40 };
        IReadOnlyList<string> Sorted(params string[] paths) => [.. paths.OrderBy(Path.GetFileName, StringComparer.Ordinal)];

        var (measured, dry) = await CleanAsync(temp, harness, config, dryRun: true);

        Assert.Equal(HarnessExit.Success, measured.ExitCode);
        Assert.EndsWith(
            "; 4 mutation worker(s): "
            + string.Join(", ", Sorted(own, selfTest, orphan, orphanSelfTest).Select(path => $"{DiskSpace.Size(Workers.Holding(held[path]))} in '{path}'"))
            + $", {DiskSpace.Size(50)} a removal that did not finish left aside",
            dry.GetProperty("detail").GetString(),
            StringComparison.Ordinal);
        Assert.Equal(Workers.Holding(10) + Workers.Holding(20) + Workers.Holding(30) + Workers.Holding(40) + 50, dry.GetProperty("space").GetProperty("workerBytes").GetInt64());
        Assert.All(new[] { own, selfTest, orphan, orphanSelfTest, orphanAside }, path => Assert.True(Directory.Exists(path), path));

        // A sweep of the variant no leg builds any more - one still running from before the configuration changed -
        // keeps that variant's workers alone; the leg's own, and its self-test's, go.
        await using (await runLock.AcquireAsync(
            new HarnessLayout(temp.Path, temp.Path),
            MutationWorkers.SweepLock(HostId.Local, temp.Path, renamed, sweep, MutationService.CommandName),
            TestContext.Current.CancellationToken))
        {
            var (_, locked) = await CleanAsync(temp, harness, config, runLock: runLock);
            var said = locked.GetProperty("detail").GetString()!;

            Assert.Equal("refused-locked", locked.GetProperty("verdict").GetString());
            Assert.Contains(
                $"removed 2 mutation worker(s), {DiskSpace.Size(Workers.Holding(10) + Workers.Holding(20) + 50)} with what an earlier removal of them left aside: "
                + string.Join(", ", Sorted(own, selfTest).Select(path => $"'{path}'")),
                said,
                StringComparison.Ordinal);
            Assert.Contains($"the mutation workers keyed '{renamed.CopyKey}', of a variant no leg here builds, were left, as a sweep holds them: ", said, StringComparison.Ordinal);
            Assert.Contains(sweep.Value, said, StringComparison.Ordinal);
            Assert.All(new[] { own, selfTest, orphanAside }, path => Assert.False(Directory.Exists(path), path));
            Assert.All(new[] { orphan, orphanSelfTest }, path => Assert.True(Directory.Exists(path), path));
        }

        var (outcome, leg) = await CleanAsync(temp, harness, config, runLock: runLock);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.EndsWith(
            $"; removed 2 mutation worker(s), {DiskSpace.Size(Workers.Holding(30) + Workers.Holding(40))}: " + string.Join(", ", Sorted(orphan, orphanSelfTest).Select(path => $"'{path}'")),
            leg.GetProperty("detail").GetString(),
            StringComparison.Ordinal);
        Assert.All(new[] { orphan, orphanSelfTest }, path => Assert.False(Directory.Exists(path), path));
    }

    /// <summary>
    /// A worker of a variant no leg here builds is said by the variant its build recorded, as its key alone names nothing
    /// a reader knows: on the line saying a sweep holds them, and in the list of those removed; one never built is said by
    /// its key and path alone.
    /// </summary>
    [Fact]
    public async Task WorkersOfAVariantNoLegBuilds_AreSaidByTheVariantTheirBuildRecorded()
    {
        using var temp = new TempDirectory();
        using var workers = new Workers(temp);
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var variant = Variant(harness, config);
        var renamed = variant with { Config = "relwithdebinfo" };
        var unbuilt = variant with { Config = "minsizerel" };
        var built = workers.Made(renamed, 1, 10);
        var never = workers.Made(unbuilt, 1, 10);
        var record = new BuildRecord(null, renamed.DirectoryName, null, new Dictionary<string, string>(), new Dictionary<string, DateTime>());
        var runLock = new RunLock(harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord);
        var token = TestContext.Current.CancellationToken;

        File.WriteAllText(Path.Combine(MutationWorkers.BuildDirectoryOf(built), BuildRecord.FileName), record.Write());

        await using (await runLock.AcquireAsync(new HarnessLayout(temp.Path, temp.Path), MutationWorkers.SweepLock(HostId.Local, temp.Path, renamed, RunId.New(), MutationService.CommandName), token))
        await using (await runLock.AcquireAsync(new HarnessLayout(temp.Path, temp.Path), MutationWorkers.SweepLock(HostId.Local, temp.Path, unbuilt, RunId.New(), MutationService.CommandName), token))
        {
            var (_, locked) = await CleanAsync(temp, harness, config, runLock: runLock);
            var said = locked.GetProperty("detail").GetString()!;

            Assert.Contains(
                $"the mutation workers keyed '{renamed.CopyKey}', of {renamed.DirectoryName}, which no leg here builds, were left, as a sweep holds them: ",
                said,
                StringComparison.Ordinal);
            Assert.Contains(
                $"the mutation workers keyed '{unbuilt.CopyKey}', of a variant no leg here builds, were left, as a sweep holds them: ",
                said,
                StringComparison.Ordinal);
            Assert.True(Directory.Exists(built) && Directory.Exists(never));
        }

        var (_, leg) = await CleanAsync(temp, harness, config, runLock: runLock);
        string Shown(string path) => path == built ? $"'{path}' ({renamed.DirectoryName})" : $"'{path}'";

        Assert.EndsWith(
            $"; removed 2 mutation worker(s), {DiskSpace.Size(Workers.Holding(10) + Workers.Holding(10) + record.Write().Length)}: "
            + string.Join(", ", new[] { built, never }.OrderBy(Path.GetFileName, StringComparer.Ordinal).Select(Shown)),
            leg.GetProperty("detail").GetString(),
            StringComparison.Ordinal);
        Assert.False(Directory.Exists(built));
        Assert.False(Directory.Exists(never));
    }

    /// <summary>
    /// A variant only legs elsewhere build - on a host, in a distribution, or bound to another worktree - keeps its
    /// workers in its own tree there: ones of its name in this tree are no leg's here, and go with a clean of
    /// a leg that is.
    /// </summary>
    [Fact]
    public async Task WorkersOfAVariantOnlyLegsElsewhereBuild_AreNoLegsHere_AndGoWithAClean()
    {
        using var temp = new TempDirectory();
        using var workers = new Workers(temp);
        var harness = new HarnessFactory();
        var os = harness.Platform.PlatformKey;
        var processor = harness.Platform.Processor;
        var config = new HarnessConfig
        {
            BuildConfigs =
            {
                ["debug"] = new BuildConfiguration(),
                ["release"] = new BuildConfiguration(),
                ["relwithdebinfo"] = new BuildConfiguration(),
                ["minsizerel"] = new BuildConfiguration(),
            },
            Hosts = new HostsConfig
            {
                Ssh = { [HostName] = new SshHostConfig { RepositoryPath = HostTree } },
                Wsl = { ["Ubuntu"] = new WslHostConfig { RepositoryPath = HostTree } },
            },
            Legs =
            {
                ["native"] = HostDoubles.Leg(os, processor),
                ["on-host"] = new LegConfig { Os = os, Processor = processor, Config = "release", Ssh = HostName },
                ["in-wsl"] = new LegConfig { Os = os, Processor = processor, Config = "relwithdebinfo", Wsl = "Ubuntu" },
                ["bound"] = new LegConfig { Os = os, Processor = processor, Config = "minsizerel", Worktree = "other" },
            },
        };

        var variant = VariantKey.For(config, config.Legs["native"], os);
        var onHost = workers.Made(variant with { Config = "release" }, 1, 10);
        var inWsl = workers.Made(variant with { Config = "relwithdebinfo" }, 1, 20);
        var bound = workers.Made(variant with { Config = "minsizerel" }, 1, 30);

        var (outcome, leg) = await CleanAsync(temp, harness, config, legs: ["native"]);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Contains("removed 3 mutation worker(s), ", leg.GetProperty("detail").GetString(), StringComparison.Ordinal);
        Assert.All(new[] { onHost, inWsl, bound }, path => Assert.False(Directory.Exists(path), path));
    }

    /// <summary>
    /// A sweep of the leg holds its self-test's workers with its own, under the one lock: a clean leaves both and says
    /// so once, as the leg's, never as those of a variant no leg builds.
    /// </summary>
    [Fact]
    public async Task ASweepOfTheLeg_HoldsItsSelfTestsWorkersWithItsOwn_SaidOnce()
    {
        using var temp = new TempDirectory();
        using var workers = new Workers(temp);
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var variant = Variant(harness, config);
        var own = workers.Made(variant, 1, 10);
        var selfTest = workers.Made(variant, 1, 20, selfTest: true);
        var runLock = new RunLock(harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord);

        await using (await runLock.AcquireAsync(
            new HarnessLayout(temp.Path, temp.Path),
            MutationWorkers.SweepLock(HostId.Local, MutationWorkers.Of(temp.Path, variant, selfTest: true), RunId.New(), MutationService.CommandName),
            TestContext.Current.CancellationToken))
        {
            var (_, locked) = await CleanAsync(temp, harness, config, runLock: runLock);
            var said = locked.GetProperty("detail").GetString()!;

            Assert.Equal("refused-locked", locked.GetProperty("verdict").GetString());
            Assert.Single(said.Split("its mutation workers were left, as a sweep of the leg holds them: ", StringSplitOptions.None).Skip(1));
            Assert.DoesNotContain("which no leg here builds", said, StringComparison.Ordinal);
            Assert.DoesNotContain("removed", said.Split(';', 2)[1], StringComparison.Ordinal);
            Assert.All(new[] { own, selfTest }, path => Assert.True(Directory.Exists(path), path));
        }
    }

    /// <summary>
    /// A worker gone by the time its variant's lock is held - another leg of the same command, cleaning the same tree,
    /// took one no leg builds - is passed over: the clean removes what is there, and fails for nothing.
    /// </summary>
    [Fact]
    public async Task AWorkerTakenBeforeItsLockIsHeld_IsPassedOver()
    {
        using var temp = new TempDirectory();
        using var workers = new Workers(temp);
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var variant = Variant(harness, config);
        var first = workers.Made(variant, 1, 10);
        var second = workers.Made(variant, 2, 20);

        var (outcome, leg) = await CleanAsync(temp, harness, config, fileSystem: new TakenMeanwhile(harness.FileSystem, moved: first, taken: second));

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal("passed", leg.GetProperty("verdict").GetString());
        Assert.EndsWith(
            $"; removed 1 mutation worker(s), {DiskSpace.Size(Workers.Holding(10))}: '{first}'",
            leg.GetProperty("detail").GetString(),
            StringComparison.Ordinal);
        Assert.Equal(Workers.Holding(10), leg.GetProperty("space").GetProperty("workerBytes").GetInt64());
    }

    /// <summary>The disk, on which one directory is gone once another is being moved: taken by somebody else meanwhile.</summary>
    private sealed class TakenMeanwhile(IFileSystem inner, string moved, string taken) : PassThroughFileSystem(inner)
    {
        public override HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null)
        {
            if (asked is not null && string.Equals(Path.GetFullPath(asked), Path.GetFullPath(moved), StringComparison.OrdinalIgnoreCase))
            {
                base.DeleteDirectory(taken);
            }

            return base.Hold(anchor, directory, make, asked);
        }
    }

    /// <summary>
    /// A leg whose mutation workers cannot be listed - the directory they are kept in will not be read - ends its
    /// clean file-failed (16), saying why - never failed, which is a wrapped command's: never passed over as a leg that keeps none.
    /// So do the copies its legs work in. None of them went, which a clean says as 0; a dry run, whose number is what is
    /// there, gives none.
    /// </summary>
    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    public async Task WorkersThatCannotBeListed_FailTheLegsClean_SayingWhy(bool denied, bool dryRun, bool worker)
    {
        using var temp = new TempDirectory();
        using var workers = new Workers(temp);
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var kept = worker ? workers.Made(Variant(harness, config), 1, 10) : Copy(temp, Variant(harness, config), 10);
        var slot = Path.Combine(temp.Path, worker ? HarnessLayout.MutationsDirectoryName : HarnessLayout.LegsDirectoryName);

        var (outcome, leg) = await CleanAsync(temp, harness, config, dryRun: dryRun, fileSystem: new CannotList(harness.FileSystem, slot, denied));

        Assert.Equal("file-failed", leg.GetProperty("verdict").GetString());
        Assert.EndsWith(
            $"; {(worker ? "its mutation workers" : "the copies of its tree its legs work in")} could not be listed: the disk would not say",
            leg.GetProperty("detail").GetString(),
            StringComparison.Ordinal);
        Assert.Equal(Verdicts.ExitCodeFor(LegVerdict.FileFailed), outcome.ExitCode);
        Assert.True(Directory.Exists(kept));
        Assert.Equal<(long?, long?)>(
            (dryRun ? null : 0, null),
            (Number(worker ? "workerBytes" : "copyBytes"), Number(worker ? "workersUncounted" : "copiesUncounted")));

        long? Number(string member) => leg.GetProperty("space").TryGetProperty(member, out var said) && said.ValueKind == JsonValueKind.Number ? said.GetInt64() : null;
    }

    /// <summary>
    /// A dry run that cannot measure what a removal of a leg's workers left aside, and finds no worker, ends the leg
    /// file-failed (16), naming it and saying why, with no number and how many could not be counted: never passed as a leg
    /// whose workers were measured, with nothing said of them.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WorkersThatCannotBeMeasured_FailTheLegsDryRun_SayingWhy(bool denied)
    {
        using var temp = new TempDirectory();
        using var workers = new Workers(temp);
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var aside = workers.Aside(Variant(harness, config), 1, 10);

        var (outcome, leg) = await CleanAsync(temp, harness, config, dryRun: true, fileSystem: new CannotWeigh(harness.FileSystem, aside, denied));

        Assert.Equal("file-failed", leg.GetProperty("verdict").GetString());
        Assert.EndsWith($"; '{aside}': what a removal left aside could not be measured: the disk would not say", leg.GetProperty("detail").GetString(), StringComparison.Ordinal);
        Assert.Equal(Verdicts.ExitCodeFor(LegVerdict.FileFailed), outcome.ExitCode);
        Assert.Equal((null, 1), SpaceSaid(leg, "workerBytes", "workersUncounted"));
        Assert.True(Directory.Exists(aside));
    }

    /// <summary>
    /// A leg whose mutation workers cannot all be removed ends its clean file-failed (16), saying why, and counts only what went: the
    /// one left is aside by then, where the next clean of the leg removes it.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WorkersThatCannotAllBeRemoved_FailTheLegsClean_CountingOnlyWhatWent(bool denied)
    {
        using var temp = new TempDirectory();
        using var workers = new Workers(temp);
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var variant = Variant(harness, config);
        var first = workers.Made(variant, 1, 10);
        var second = workers.Made(variant, 2, 20);

        var (outcome, leg) = await CleanAsync(temp, harness, config, fileSystem: new CannotRemove(harness.FileSystem, Workers.AsideOf(second), denied));

        Assert.Equal("file-failed", leg.GetProperty("verdict").GetString());
        Assert.EndsWith(
            $"; removed 1 mutation worker(s), {DiskSpace.Size(Workers.Holding(10))}: '{first}'; "
            + "what is left of any moved aside is removed by the next clean of this leg; "
            + $"'{Workers.AsideOf(second)}': what a removal left aside could not be removed: the disk would not let go",
            leg.GetProperty("detail").GetString(),
            StringComparison.Ordinal);
        Assert.Equal(Verdicts.ExitCodeFor(LegVerdict.FileFailed), outcome.ExitCode);
        Assert.Equal(Workers.Holding(10), leg.GetProperty("space").GetProperty("workerBytes").GetInt64());
        Assert.False(Directory.Exists(first));
        Assert.False(Directory.Exists(Workers.AsideOf(first)));
        Assert.True(Directory.Exists(Workers.AsideOf(second)));

        // Still held, it is tried again by the next clean, which counts nothing of it while it cannot remove it.
        var (_, held) = await CleanAsync(temp, harness, config, fileSystem: new CannotRemove(harness.FileSystem, Workers.AsideOf(second), denied));

        Assert.Equal("file-failed", held.GetProperty("verdict").GetString());
        Assert.EndsWith(
            "; what is left of any moved aside is removed by the next clean of this leg; "
            + $"'{Workers.AsideOf(second)}': what a removal left aside could not be removed: the disk would not let go",
            held.GetProperty("detail").GetString(),
            StringComparison.Ordinal);
        Assert.Equal(0, held.GetProperty("space").GetProperty("workerBytes").GetInt64());
        Assert.True(Directory.Exists(Workers.AsideOf(second)));

        var (again, next) = await CleanAsync(temp, harness, config);

        Assert.Equal(HarnessExit.Success, again.ExitCode);
        Assert.Equal(Workers.Holding(20), next.GetProperty("space").GetProperty("workerBytes").GetInt64());
        Assert.False(Directory.Exists(Workers.AsideOf(second)));
    }

    /// <summary>A disk that will not remove one directory: something holds it, or it is not this user's to remove.</summary>
    private sealed class CannotRemove(IFileSystem inner, string directory, bool denied) : PassThroughFileSystem(inner)
    {
        private readonly string _directory = directory;
        private int _asked;

        /// <summary>How many times it is held to be removed as the real disk holds it, before the disk will not.</summary>
        public int Passed { get; init; }

        public override HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null)
        {
            if (!make
                && asked is not null
                && string.Equals(Path.GetFullPath(asked), Path.GetFullPath(_directory), StringComparison.OrdinalIgnoreCase)
                && _asked++ >= Passed)
            {
                throw denied ? new UnauthorizedAccessException("the disk would not let go.") : new IOException("the disk would not let go.");
            }

            return base.Hold(anchor, directory, make, asked);
        }
    }

    /// <summary>
    /// Where a leg's mutation workers, or the copies of its tree its legs work in, lead past a place the walk could not see
    /// past - as they are listed, measured by a dry run or removed - the clean is refused naming that place: never a leg
    /// whose workers or copies could not be listed, measured or removed, failed and gone on past.
    /// </summary>
    [Theory]
    [InlineData("workers listed")]
    [InlineData("workers measured")]
    [InlineData("workers removed")]
    [InlineData("copies listed")]
    [InlineData("copies measured")]
    [InlineData("copies removed")]
    public async Task WorkersAndCopiesUntoldPastAPlace_RefuseTheClean_NamingIt(string where)
    {
        using var temp = new TempDirectory();
        using var workers = new Workers(temp);
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var variant = Variant(harness, config);
        string member;
        string path;

        switch (where)
        {
            case "workers listed":
                workers.Made(variant, 1, 10);
                (member, path) = (nameof(IFileSystem.EnumerateDirectories), Path.Combine(temp.Path, HarnessLayout.MutationsDirectoryName));
                break;
            case "workers measured":
                (member, path) = (nameof(IFileSystem.DirectorySize), workers.Aside(variant, 1, 10));
                break;
            case "workers removed":
                (member, path) = (nameof(IFileSystem.Hold), Workers.AsideOf(workers.Made(variant, 1, 10)));
                break;
            case "copies listed":
                Copy(temp, variant, 100);
                (member, path) = (nameof(IFileSystem.EnumerateDirectories), Path.Combine(temp.Path, HarnessLayout.LegsDirectoryName));
                break;
            case "copies measured":
                var copy = Copy(temp, variant, 100);
                Directory.Move(copy, RemovalAside.Of(copy));
                (member, path) = (nameof(IFileSystem.DirectorySize), RemovalAside.Of(copy));
                break;
            default:
                (member, path) = (nameof(IFileSystem.Hold), RemovalAside.Of(Copy(temp, variant, 100)));
                break;
        }

        var untold = new UntoldOn(harness.FileSystem, member, path);

        var stopped = await Service(temp, harness, config, fileSystem: untold)
            .ExecuteAsync(new CleanRequest(temp.Path, null, where.EndsWith("measured", StringComparison.Ordinal), Json: true, null), TestContext.Current.CancellationToken);

        Assert.Equal(HarnessExit.Refused, stopped.ExitCode);
        Assert.Equal(KnownCauses.Refusal(Assert.Single(untold.Raised)).Message, stopped.Message);
    }

    /// <summary>
    /// A clean ended by a place that could not be told still says what it had removed by then, on the leg's line, stopped,
    /// before the refusal ends it in its own code and words: the leg's workers, where its copies could not be listed or the
    /// second of its workers could not be looked past; its copies with them, where its build directory could not be told;
    /// and its build directory, where the room after it could not. Red where the refusal alone is said: what went is said
    /// by nothing.
    /// </summary>
    [Theory]
    [InlineData("copies listed")]
    [InlineData("second worker moving")]
    [InlineData("second worker")]
    [InlineData("copy removed")]
    [InlineData("directory")]
    [InlineData("room")]
    public async Task ACleanAPlaceThatCouldNotBeToldEnded_StillSaysWhatItHadRemoved(string where)
    {
        using var temp = new TempDirectory();
        using var workers = new Workers(temp);
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var variant = Variant(harness, config);
        var directory = BuildDirectory(temp, harness, config);
        var first = workers.Made(variant, 1, 10);
        var second = workers.Made(variant, 2, 20);
        var copy = Copy(temp, variant, 100);

        File.WriteAllText(Written(Path.Combine(directory, "a.o")), "object");

        const string Rest = "the rest of the leg's clean was not done, as what ended the command stopped it there";
        const string Later = "what is left of any moved aside is removed by the next clean of this leg";
        var bothWorkers = $"removed 2 mutation worker(s), {DiskSpace.Size(Workers.Holding(10) + Workers.Holding(20))}: '{first}', '{second}'";
        var theCopy = $"removed 1 leg copy(ies), {DiskSpace.Size(Workers.Holding(100))}: '{copy}'";
        var (member, path) = where switch
        {
            "copies listed" => (nameof(IFileSystem.EnumerateDirectories), Path.Combine(temp.Path, HarnessLayout.LegsDirectoryName)),
            "second worker moving" => (nameof(IFileSystem.Hold), second),
            "second worker" => (nameof(IFileSystem.Hold), Workers.AsideOf(second)),
            "copy removed" => (nameof(IFileSystem.Hold), RemovalAside.Of(copy)),
            "directory" => (nameof(IFileSystem.IsLink), directory),
            _ => (nameof(IFileSystem.SpaceAt), directory),
        };
        var untold = new UntoldPathException(directory, Path.GetDirectoryName(directory)!, UntoldPast.Why);

        // A worker or a copy is held where it stands to be moved aside, and its aside - which the move makes its way to, a
        // hold no place is raised for - to be removed there: each the first hold asked of that path.
        var raising = new UntoldOn(harness.FileSystem, member, path);

        var stopped = await Service(temp, harness, config, fileSystem: where == "room" ? new RoomUntold(harness.FileSystem, untold) : raising)
            .ExecuteAsync(new CleanRequest(temp.Path, null), TestContext.Current.CancellationToken);
        var line = Assert.Single(stopped.Report.Lines);

        Assert.Equal(
            (HarnessExit.Refused, KnownCauses.Refusal(where == "room" ? untold : Assert.Single(raising.Raised)).Message),
            (stopped.ExitCode, stopped.Message));
        Assert.Equal(
            (LegVerdict.Stopped, where switch
            {
                "copies listed" => $"{bothWorkers}; {Rest}",
                "second worker moving" => $"{Later}; {Rest}",
                "second worker" => $"removed 1 mutation worker(s), {DiskSpace.Size(Workers.Holding(10))}: '{first}'; {Later}; {Rest}",
                "copy removed" => $"{bothWorkers}; {Later}; {Rest}",
                "directory" => $"{bothWorkers}; {theCopy}; {Rest}",
                _ => $"removed {DiskSpace.Size(6)} from '{directory}'; {Rest}; {bothWorkers}; {theCopy}",
            }),
            (line.Verdict, line.Detail));

        // What went, each kind by itself: nothing of a kind not come to, and nothing freed of one whose aside is still there.
        Assert.Equal(
            (where == "room" ? new BuildSpace(directory, 6, Removed: true, Disk: null) : new BuildSpace(directory, 0, Removed: false, Disk: null)) with
            {
                WorkerBytes = where switch
                {
                    "second worker moving" => 0,
                    "second worker" => Workers.Holding(10),
                    _ => Workers.Holding(10) + Workers.Holding(20),
                },
                CopyBytes = where switch
                {
                    "copies listed" or "second worker moving" or "second worker" => null,
                    "copy removed" => 0,
                    _ => Workers.Holding(100),
                },
            },
            line.Space);
        Assert.False(Directory.Exists(first));
        Assert.Equal(where != "room", Directory.Exists(directory));
    }

    /// <summary>
    /// Whichever one thing of a leg had gone when a refusal of the run ended its clean, the leg's line says it, and its
    /// space: the leg's copies alone, what an earlier removal of its workers or of its copies had left aside alone, its
    /// build directory alone - a lock file that does not read ending it so as a place that could not be told does. Red
    /// where the line is kept for workers that went alone.
    /// </summary>
    [Theory]
    [InlineData("copies")]
    [InlineData("workers aside")]
    [InlineData("copies aside")]
    [InlineData("directory")]
    [InlineData("workers aside, lock not JSON")]
    public async Task ACleanARefusalEnded_SaysTheOneThingThatHadGone_AndItsSpace(string gone)
    {
        using var temp = new TempDirectory();
        using var workers = new Workers(temp);
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var variant = Variant(harness, config);
        var directory = BuildDirectory(temp, harness, config);
        var copy = LegCopies.PathOf(temp.Path, variant);
        var locks = new HarnessLayout(temp.Path, temp.Path).LockFile;

        File.WriteAllText(Written(Path.Combine(directory, "a.o")), "object");

        switch (gone)
        {
            case "copies":
                Copy(temp, variant, 100);
                break;
            case "copies aside":
                File.WriteAllText(Written(Path.Combine(RemovalAside.Of(copy), "left.o")), new string('l', 10));
                break;
            case "directory":
                break;
            default:
                workers.Aside(variant, 1, 10);
                break;
        }

        if (gone.EndsWith("lock not JSON", StringComparison.Ordinal))
        {
            File.WriteAllText(Written(locks), "{");
        }

        var untold = new UntoldPathException(directory, Path.GetDirectoryName(directory)!, UntoldPast.Why);
        var stopped = await Service(
                temp,
                harness,
                config,
                fileSystem: gone switch
                {
                    "directory" => new RoomUntold(harness.FileSystem, untold),
                    "workers aside, lock not JSON" => null,
                    _ => new UntoldOn(harness.FileSystem, nameof(IFileSystem.IsLink), directory),
                })
            .ExecuteAsync(new CleanRequest(temp.Path, null), TestContext.Current.CancellationToken);
        var line = Assert.Single(stopped.Report.Lines);

        const string Rest = "the rest of the leg's clean was not done, as what ended the command stopped it there";

        Assert.Equal(HarnessExit.Refused, stopped.ExitCode);
        Assert.Equal(
            (LegVerdict.Stopped, gone switch
            {
                "copies" => $"removed 1 leg copy(ies), {DiskSpace.Size(Workers.Holding(100))}: '{copy}'; {Rest}",
                "copies aside" => $"removed what an earlier removal of the copies of its tree left aside: {DiskSpace.Size(10)}; {Rest}",
                "directory" => $"removed {DiskSpace.Size(6)} from '{directory}'; {Rest}",
                _ => $"removed what an earlier removal of its mutation workers left aside: {DiskSpace.Size(10)}; {Rest}",
            }),
            (line.Verdict, line.Detail));
        Assert.Equal(
            gone switch
            {
                "copies" => new BuildSpace(directory, 0, Removed: false, Disk: null) { CopyBytes = Workers.Holding(100) },
                "copies aside" => new BuildSpace(directory, 0, Removed: false, Disk: null) { CopyBytes = 10 },
                "directory" => new BuildSpace(directory, 6, Removed: true, Disk: null),
                _ => new BuildSpace(directory, 0, Removed: false, Disk: null) { WorkerBytes = 10 },
            },
            line.Space);
        Assert.Equal((gone != "directory", false, false), (Directory.Exists(directory), Directory.Exists(copy), Directory.Exists(RemovalAside.Of(copy))));
    }

    /// <summary>
    /// A clean interrupted as the last of a leg's mutation workers goes still says what went: the leg's line, stopped, names
    /// the workers and what they held and says the rest was not done, the leg's copy and build directory are still there,
    /// and the clean ends interrupted, 130, with no refusal. Red where a stop leaves the leg no line: what went is said by
    /// nothing.
    /// </summary>
    [Fact]
    public async Task ACleanInterruptedOnceSomethingOfTheLegWent_SaysWhatWent_AndEndsInterrupted()
    {
        using var temp = new TempDirectory();
        using var workers = new Workers(temp);
        using var interruption = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var variant = Variant(harness, config);
        var directory = BuildDirectory(temp, harness, config);
        var first = workers.Made(variant, 1, 10);
        var second = workers.Made(variant, 2, 20);
        var copy = Copy(temp, variant, 100);
        var held = Workers.Holding(10) + Workers.Holding(20);

        File.WriteAllText(Written(Path.Combine(directory, "a.o")), "object");

        var stopped = await Service(temp, harness, config, fileSystem: new InterruptsAsItGoes(harness.FileSystem, Workers.AsideOf(second), interruption))
            .ExecuteAsync(new CleanRequest(temp.Path, null), interruption.Token);
        var line = Assert.Single(stopped.Report.Lines);

        Assert.Equal((HarnessExit.Cancelled, true), (stopped.ExitCode, stopped.Cancelled));
        Assert.Equal(
            (LegVerdict.Stopped, $"removed 2 mutation worker(s), {DiskSpace.Size(held)}: '{first}', '{second}'; "
                + "the rest of the leg's clean was not done, as what ended the command stopped it there"),
            (line.Verdict, line.Detail));
        Assert.Equal(new BuildSpace(directory, 0, Removed: false, Disk: null) { WorkerBytes = held }, line.Space);
        Assert.Equal([false, false, true, true], new[] { first, second, copy, directory }.Select(Directory.Exists));
    }

    /// <summary>The real file system, save that <paramref name="interruption"/> is cancelled as <paramref name="weighed"/> is weighed.</summary>
    private sealed class InterruptsWhileWeighing(IFileSystem inner, string weighed, CancellationTokenSource interruption) : PassThroughFileSystem(inner)
    {
        public override long DirectorySize(string path)
        {
            if (Path.GetFullPath(path) == Path.GetFullPath(weighed))
            {
                interruption.Cancel();
            }

            return base.DirectorySize(path);
        }
    }

    /// <summary>A disk on which the command is interrupted as the directory <paramref name="going"/> is held to be removed.</summary>
    private sealed class InterruptsAsItGoes(IFileSystem inner, string going, CancellationTokenSource interruption) : PassThroughFileSystem(inner)
    {
        public override HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null)
        {
            if (!make && asked is not null && Path.GetFullPath(asked) == Path.GetFullPath(going))
            {
                interruption.Cancel();
            }

            return base.Hold(anchor, directory, make, asked);
        }
    }

    /// <summary>
    /// A leg's line says what went of its build directory as the removal itself answers it, whatever ended that removal:
    /// what earlier removals had left aside and went, though the lock file could then not be read; what an earlier one had
    /// left, taken over and not removed whole, never the directory, which nothing touched; and the directory moved aside,
    /// with where what is left of it lies - a place that could not be told and a lock file no run can read ending the run in
    /// their own codes after the line, a disk that would not let go the leg alone. The line's space says what went whole and
    /// nothing else, and the directory as removed in none of them: it still stands, or lies part removed in its aside, and
    /// where nothing but it was moved no space says anything went. Red
    /// where the line guesses what went from whether the aside is there, or says removed for an aside's bytes or for a
    /// directory moved and not gone.
    /// </summary>
    [Theory]
    [InlineData("lock not JSON")]
    [InlineData("lock denied")]
    [InlineData("aside untold")]
    [InlineData("aside refused")]
    [InlineData("directory untold")]
    [InlineData("directory refused")]
    [InlineData("directory untold", false)]
    [InlineData("directory refused", false)]
    public async Task WhatWentOfABuildDirectory_IsSaidAsItsRemovalAnswersIt_WhateverEndedIt(string ended, bool earlier = true)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var directory = BuildDirectory(temp, harness, config);
        var before = Path.Combine(Path.GetDirectoryName(directory)!, "." + Path.GetFileName(directory) + ".removing");
        var own = RemovalAside.Of(directory, harness.Identity.CurrentId, harness.Identity.Current, harness.Identity.CurrentSystem);
        var locks = new HarnessLayout(temp.Path, temp.Path).LockFile;

        File.WriteAllText(Written(Path.Combine(directory, "a.o")), "object");

        if (earlier)
        {
            File.WriteAllText(Written(Path.Combine(before, "left.o")), new string('l', 10));
        }

        File.WriteAllText(Written(locks), ended == "lock not JSON" ? "{" : "[]");

        // This process's aside is held to be removed there once for what an earlier removal left, and once for the directory.
        var untold = new UntoldOn(harness.FileSystem, nameof(IFileSystem.Hold), own) { Passed = earlier && ended == "directory untold" ? 1 : 0 };
        var service = Service(
            temp,
            harness,
            config,
            runLock: ended == "lock denied" ? new RunLock(new Held(harness.FileSystem, locks, denied: true), harness.Output, harness.Identity, harness.HostCopyRecord) : null,
            fileSystem: ended switch
            {
                "aside untold" or "directory untold" => untold,
                "aside refused" => new CannotRemove(harness.FileSystem, own, denied: false),
                "directory refused" => new CannotRemove(harness.FileSystem, own, denied: false) { Passed = earlier ? 1 : 0 },
                _ => null,
            });

        var outcome = await service.ExecuteAsync(new CleanRequest(temp.Path, null), TestContext.Current.CancellationToken);
        var line = Assert.Single(outcome.Report.Lines);

        const string Rest = "the rest of the leg's clean was not done, as what ended the command stopped it there";
        const string Refused = "could not be removed: the disk would not let go";
        var left = $"what is left of it is at '{own}', which the next clean of this leg tries again to remove";
        var asideLeft = $"what an earlier removal of '{directory}' had left aside could not be removed whole; {left}";
        var asideGone = $"what earlier removals of '{directory}' had left aside was removed: {DiskSpace.Size(10)}";
        var andThat = earlier ? $"; {asideGone}" : string.Empty;
        var ofTheDirectory = ended.StartsWith("directory", StringComparison.Ordinal);
        var ofAnAside = ended.StartsWith("aside", StringComparison.Ordinal);

        Assert.Equal(
            ended switch
            {
                "lock not JSON" or "lock denied" => (LegVerdict.Stopped, $"{asideGone}; {Rest}"),
                "aside untold" => (LegVerdict.Stopped, $"{asideLeft}; {Rest}"),
                "aside refused" => (LegVerdict.FileFailed, $"'{directory}' {Refused}; {asideLeft}"),
                "directory untold" => (LegVerdict.Stopped, $"'{directory}' could not be removed whole; {left}{andThat}; {Rest}"),
                _ => (LegVerdict.FileFailed, $"'{directory}' {Refused}; {left}{andThat}"),
            },
            (line.Verdict, line.Detail));
        Assert.Equal(ended is "lock denied" || ended.EndsWith("refused", StringComparison.Ordinal) ? HarnessExit.FileFailed : HarnessExit.Refused, outcome.ExitCode);
        Assert.StartsWith(
            ended switch
            {
                "lock not JSON" => $"The run lock '{locks}' is not readable as JSON: ",
                "lock denied" => $"The run lock '{locks}' could not be read: ",
                "aside untold" or "directory untold" => KnownCauses.Refusal(Assert.Single(untold.Raised)).Message,
                _ => string.Empty,
            },
            outcome.Message,
            StringComparison.Ordinal);
        Assert.Equal(
            ended switch
            {
                "aside untold" => new BuildSpace(directory, 0, Removed: false, Disk: null),
                "aside refused" => null,
                "directory untold" when !earlier => new BuildSpace(directory, 0, Removed: false, Disk: null),
                "directory refused" when !earlier => null,
                _ => new BuildSpace(directory, 10, Removed: false, Disk: null),
            },
            line.Space);
        Assert.Equal((!ofTheDirectory, false, ofTheDirectory || ofAnAside), (Directory.Exists(directory), Directory.Exists(before), Directory.Exists(own)));
    }

    /// <summary>
    /// The room a leg's line says is the room once its workers are gone too: they go before its build directory, whose
    /// removal measures it.
    /// </summary>
    [Fact]
    public async Task TheRoomALegSays_IsMeasuredOnceItsWorkersAreGone()
    {
        using var temp = new TempDirectory();
        using var workers = new Workers(temp);
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var worker = workers.Made(Variant(harness, config), 1, 10);

        File.WriteAllText(Written(Path.Combine(BuildDirectory(temp, harness, config), "a.o")), "object");

        var (outcome, leg) = await CleanAsync(temp, harness, config, fileSystem: new RoomWithout(harness.FileSystem, worker));

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal(RoomWithout.Freed, leg.GetProperty("space").GetProperty("disk").GetProperty("freeBytes").GetInt64());
    }

    /// <summary>A disk whose room is <see cref="Freed"/> once one directory is gone, and <see cref="Held"/> until then.</summary>
    private sealed class RoomWithout(IFileSystem inner, string directory) : PassThroughFileSystem(inner)
    {
        public const long Held = 1L << 30;

        public const long Freed = 5L << 30;

        public override DiskSpace SpaceAt(string path) => new(DirectoryExists(directory) ? Held : Freed, 8L << 30, "/");
    }

    /// <summary>
    /// A leg whose build directory is not measured - a link, left alone - still carries what was removed of its mutation
    /// workers: its space says them alone, and nothing of the directory.
    /// </summary>
    [Fact]
    public async Task ALegWhoseBuildDirectoryIsNotMeasured_StillCarriesWhatWasRemovedOfItsWorkers()
    {
        using var temp = new TempDirectory();
        using var workers = new Workers(temp);
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var directory = BuildDirectory(temp, harness, config);
        var elsewhere = temp.WriteFile(Path.Combine("elsewhere", "a.o"), "object");
        var worker = workers.Made(Variant(harness, config), 1, 10);

        Directory.CreateDirectory(Path.GetDirectoryName(directory)!);
        TestLinks.OrSkip(() => Directory.CreateSymbolicLink(directory, Path.GetDirectoryName(elsewhere)!));

        var (_, leg) = await CleanAsync(temp, harness, config);
        var space = leg.GetProperty("space");

        Assert.Equal("failed", leg.GetProperty("verdict").GetString());
        Assert.False(Directory.Exists(worker));
        Assert.Equal(Workers.Holding(10), space.GetProperty("workerBytes").GetInt64());
        Assert.Equal((0, false), (space.GetProperty("buildBytes").GetInt64(), space.GetProperty("removed").GetBoolean()));
        Assert.False(space.TryGetProperty("disk", out var disk) && disk.ValueKind != JsonValueKind.Null);
    }

    /// <summary>A dry run says what each worker holds, and what an earlier removal left aside, and removes none of it.</summary>
    [Fact]
    public async Task ADryRun_SaysWhatEachWorkerHolds_AndRemovesNothing()
    {
        using var temp = new TempDirectory();
        using var workers = new Workers(temp);
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var variant = Variant(harness, config);
        var made = workers.Made(variant, 1, 2048);
        var somebodys = workers.Unmarked(variant, 2);
        var aside = workers.Aside(variant, 3, 100);

        var (outcome, leg) = await CleanAsync(temp, harness, config, dryRun: true);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.EndsWith(
            $"; 2 mutation worker(s): {DiskSpace.Size(Workers.Holding(2048))} in '{made}', {DiskSpace.Size(4)} in '{somebodys}', which a clean leaves: "
            + $"nothing there says the harness made it, so it is yours to remove, {DiskSpace.Size(100)} a removal that did not finish left aside",
            leg.GetProperty("detail").GetString(),
            StringComparison.Ordinal);
        Assert.True(Directory.Exists(made));
        Assert.True(Directory.Exists(aside));
    }

    /// <summary>
    /// A sweep of the leg holding its lock keeps every worker from a clean, which says so; a worker a live sweep still
    /// claims is kept and named, the others removed; a directory under a worker's name that no sync made is said and
    /// left. A clean that kept a worker for a sweep is refused-locked, as one that kept the build directory is.
    /// </summary>
    [Fact]
    public async Task WorkersASweepHolds_AreKept_AndOnesNobodyMadeAreLeft()
    {
        using var temp = new TempDirectory();
        using var workers = new Workers(temp);
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var variant = Variant(harness, config);
        var free = workers.Made(variant, 1, 10);
        var claimed = workers.Made(variant, 2, 10);
        var somebodys = workers.Unmarked(variant, 3);
        var runLock = new RunLock(harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord);
        var sweep = RunId.New();

        await using (await runLock.AcquireAsync(
            new HarnessLayout(temp.Path, temp.Path),
            MutationWorkers.SweepLock(HostId.Local, temp.Path, variant, sweep, MutationService.CommandName),
            TestContext.Current.CancellationToken))
        {
            var (_, locked) = await CleanAsync(temp, harness, config, runLock: runLock);

            Assert.Equal("refused-locked", locked.GetProperty("verdict").GetString());
            Assert.Contains($"its mutation workers were left, as a sweep of the leg holds them: ", locked.GetProperty("detail").GetString(), StringComparison.Ordinal);
            Assert.Contains(sweep.Value, locked.GetProperty("detail").GetString(), StringComparison.Ordinal);
            Assert.True(Directory.Exists(free));
        }

        var claim = RunId.New();

        new DirectoryClaims(harness.FileSystem, harness.Output, harness.Identity, MutationWorkers.Claims(MutationService.CommandName)).Claim(claimed, claim, LockForce.Unoffered);

        var (_, leg) = await CleanAsync(temp, harness, config, runLock: runLock);
        var detail = leg.GetProperty("detail").GetString()!;

        Assert.Equal("refused-locked", leg.GetProperty("verdict").GetString());
        Assert.Contains($"removed 1 mutation worker(s), {DiskSpace.Size(Workers.Holding(10))}: '{free}'", detail, StringComparison.Ordinal);
        Assert.Contains($"worker 2, '{claimed}', is claimed by a sweep still running: ", detail, StringComparison.Ordinal);
        Assert.Contains(claim.Value, detail, StringComparison.Ordinal);
        Assert.Contains($"'{somebodys}' is named as worker 3, and was left: nothing there says the harness made it, so it is yours to remove", detail, StringComparison.Ordinal);
        Assert.False(Directory.Exists(free));
        Assert.True(Directory.Exists(claimed));
        Assert.True(Directory.Exists(somebodys));
    }

    /// <summary>
    /// A worker a sweep claims whose owner is recorded with no stamp - the time its process started, so a reused id cannot be told from it - is
    /// kept by a clean naming the way out a clean has: clean has no <c>--force-lock</c>, so the claim's owner file, removed
    /// once that sweep has ended, as removing it does (<see cref="DirectoryClaims.WayOutOf"/>), never an option it lacks.
    /// </summary>
    [Fact]
    public async Task AWorkerAnOlderBuildsSweepClaims_IsKeptByAClean_NamingTheClaimsFileToRemove_NeverForceLock()
    {
        using var temp = new TempDirectory();
        using var workers = new Workers(temp);
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var claimed = workers.Made(Variant(harness, config), 2, 10);
        var older = Substitute.For<IProcessIdentity>();

        older.CurrentMachine.Returns(harness.Identity.CurrentMachine);
        older.CurrentSystem.Returns(harness.Identity.CurrentSystem);
        older.CurrentId.Returns(Environment.ProcessId);
        older.Current.Returns((string?)null);

        var claims = new DirectoryClaims(harness.FileSystem, harness.Output, older, MutationWorkers.Claims(MutationService.CommandName));

        Assert.True(claims.Claim(claimed, RunId.New(), LockForce.Offered).Taken);

        var (_, leg) = await CleanAsync(temp, harness, config);
        var detail = leg.GetProperty("detail").GetString()!;
        var removing = DirectoryClaims.Removing;

        Assert.Equal("refused-locked", leg.GetProperty("verdict").GetString());
        Assert.Contains(
            $" (recorded without the time its process started, so a reused id cannot be told from it; once it has ended, '{claims.OwnerFile(claimed)}' may be removed: "
                + $"{char.ToLowerInvariant(removing[0])}{removing[1..].TrimEnd('.')})",
            detail,
            StringComparison.Ordinal);
        Assert.DoesNotContain("--force-lock", detail, StringComparison.Ordinal);
        Assert.True(Directory.Exists(claimed));
    }

    /// <summary>
    /// A leg whose build directory cannot be weighed, or whose copies of its tree cannot be listed, measured by a dry run -
    /// what an unfinished removal left aside among them - or all removed - a full disk, a denied path, a failure of a file
    /// the harness met - ends its clean in what that failure comes to (Verdicts.ForFailure): file-failed, and the clean
    /// exits 16, never failed, which is a wrapped command's (20). Red where any of them makes failed by hand.
    /// </summary>
    /// <param name="met">What could not be done: the build directory weighed, or the copies listed, measured or all removed.</param>
    /// <param name="denied">Whether the disk said no as a denied path, or as any other failure of a file.</param>
    [Theory]
    [InlineData("build", false)]
    [InlineData("build", true)]
    [InlineData("listed", false)]
    [InlineData("listed", true)]
    [InlineData("measured", false)]
    [InlineData("measured", true)]
    [InlineData("removed", false)]
    [InlineData("removed", true)]
    public async Task ALegsCleanThatMetAFileFailure_IsFileFailed_ItsCodeSixteen_NeverFailed(string met, bool denied)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var directory = BuildDirectory(temp, harness, config);
        var copy = Copy(temp, Variant(harness, config), 10);
        var aside = Workers.AsideOf(copy);

        Directory.CreateDirectory(directory);

        if (met == "measured")
        {
            File.WriteAllText(Written(Path.Combine(aside, "a.o")), "object");
        }

        var (outcome, leg) = await CleanAsync(
            temp,
            harness,
            config,
            dryRun: met is "build" or "measured",
            fileSystem: met switch
            {
                "build" => new CannotWeigh(harness.FileSystem, directory, denied),
                "listed" => new CannotList(harness.FileSystem, Path.Combine(temp.Path, HarnessLayout.LegsDirectoryName), denied),
                "measured" => new CannotWeigh(harness.FileSystem, aside, denied),
                _ => new CannotRemove(harness.FileSystem, Workers.AsideOf(copy), denied),
            });

        Assert.Equal(("file-failed", HarnessExit.FileFailed), (leg.GetProperty("verdict").GetString(), outcome.ExitCode));
        Assert.Contains(
            met switch
            {
                "build" => $"'{directory}' could not be measured: the disk would not say",
                "listed" => "the copies of its tree its legs work in could not be listed: the disk would not say",
                "measured" => $"'{aside}': what a removal left aside could not be measured: the disk would not say",
                _ => $"'{aside}': what a removal left aside could not be removed: the disk would not let go",
            },
            leg.GetProperty("detail").GetString(),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The copies of its tree a leg's legs work in are removed with its build directory - its own variant's, and those of
    /// a variant no leg builds any more, whatever the configuration says now: a copy made under a setting since changed
    /// is still the leg's. A dry run measures each; a copy a run holds is left, saying who, and that leg's clean is
    /// refused-locked.
    /// </summary>
    [Fact]
    public async Task TheCopiesOfItsTreeALegsLegsWorkIn_AreRemovedWithItsBuildDirectory()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var variant = Variant(harness, config);
        var runLock = new RunLock(harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord);
        var own = Copy(temp, variant, 100);
        var orphan = Copy(temp, variant with { Config = "relwithdebinfo" }, 40);

        // Listed by the name each copy is kept under, as the disk sorts them: the keys, which hash the processor too,
        // put either first.
        var holds = new Dictionary<string, int> { [own] = 100, [orphan] = 40 };
        var (measured, dry) = await CleanAsync(temp, harness, config, dryRun: true);

        Assert.Equal(HarnessExit.Success, measured.ExitCode);
        Assert.EndsWith(
            "; 2 leg copy(ies): "
            + string.Join(", ", new[] { own, orphan }.OrderBy(Path.GetFileName, StringComparer.Ordinal).Select(path => $"{DiskSpace.Size(Workers.Holding(holds[path]))} in '{path}'")),
            dry.GetProperty("detail").GetString(),
            StringComparison.Ordinal);
        Assert.Equal(Workers.Holding(100) + Workers.Holding(40), dry.GetProperty("space").GetProperty("copyBytes").GetInt64());
        Assert.All(new[] { own, orphan }, path => Assert.True(Directory.Exists(path), path));

        // A run building in one keeps it alone; the copy of the variant no leg builds any more still goes.
        await using (var held = await runLock.AcquireAsync(
            new HarnessLayout(temp.Path, temp.Path),
            PlacedLeg.BuildLock(HostId.Local, own, variant, RunId.New(), "test"),
            TestContext.Current.CancellationToken))
        {
            var (_, locked) = await CleanAsync(temp, harness, config, runLock: runLock);
            var detail = locked.GetProperty("detail").GetString()!;

            Assert.Equal("refused-locked", locked.GetProperty("verdict").GetString());
            Assert.Contains($"its copy '{own}' was left, as a run holds it: ", detail);
            Assert.Contains(held.Entry.Holder.RunId, detail, StringComparison.Ordinal);
            Assert.Equal(Workers.Holding(40), locked.GetProperty("space").GetProperty("copyBytes").GetInt64());
            Assert.True(Directory.Exists(own));
            Assert.False(Directory.Exists(orphan));
        }

        var (again, free) = await CleanAsync(temp, harness, config, runLock: runLock);

        Assert.Equal(HarnessExit.Success, again.ExitCode);
        Assert.EndsWith($"; removed 1 leg copy(ies), {DiskSpace.Size(Workers.Holding(100))}: '{own}'", free.GetProperty("detail").GetString(), StringComparison.Ordinal);
        Assert.False(Directory.Exists(own));
    }

    /// <summary>
    /// A copy its legs work in whose own run lock does not read - whether a run holds it cannot be told - is left alone by a
    /// clean, saying why, in that refusal's code (<see cref="WorkerLeft.Untold"/>): the leg failed and the clean exits 13 with
    /// no wait, and the copy beside it still cleaned; a dry run says and weighs it as the clean does, removing nothing. Red
    /// where the refusal ends the leg's whole clean, the copy beside it kept and unsaid, or where it is weighed as a hold.
    /// </summary>
    /// <param name="dryRun">Whether the clean only measures.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ALegCopyWhoseLockDoesNotRead_IsLeftAlone_TheCopyBesideItStillCleaned(bool dryRun)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var variant = Variant(harness, config);
        var own = Copy(temp, variant, 100);
        var orphan = Copy(temp, variant with { Config = "relwithdebinfo" }, 40);
        var lockFile = Path.GetFullPath(new HarnessLayout(own, own).LockFile);

        File.WriteAllText(lockFile, "{ this is no lock");

        var (outcome, leg) = await CleanAsync(temp, harness, config, dryRun: dryRun);
        var detail = leg.GetProperty("detail").GetString()!;

        Assert.Equal((HarnessExit.Refused, OutcomeCause.None), (outcome.ExitCode, outcome.Cause));
        Assert.Equal("failed", leg.GetProperty("verdict").GetString());
        Assert.Contains($"its copy was left: The run lock '{lockFile}' is not readable as JSON: ", detail, StringComparison.Ordinal);
        Assert.DoesNotContain("as a run holds it", detail, StringComparison.Ordinal);
        Assert.True(Directory.Exists(own));
        Assert.Equal(dryRun, Directory.Exists(orphan));

        if (!dryRun)
        {
            Assert.Contains($"removed 1 leg copy(ies), {DiskSpace.Size(Workers.Holding(40))}: '{orphan}'", detail, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The repository's own lock file that cannot be read, met asking who holds a leg copy, ends the clean where it is met, in
    /// its own code and words, and nothing goes: it is every run's, never that copy's own fact, whatever becomes of the leg's
    /// build directory - a link here, which no lock is asked for. A dry run ends as the clean does. Red where the failure is
    /// said as the copy's, the clean going on.
    /// </summary>
    /// <param name="denied">Whether the disk would not give the lock file, rather than it not reading as one.</param>
    /// <param name="dryRun">Whether the clean only measures.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task TheRepositorysLockFileThatCannotBeRead_MetAtALegCopy_EndsTheClean_NeverTheCopysOwnFact(bool denied, bool dryRun)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var directory = BuildDirectory(temp, harness, config);
        var elsewhere = temp.WriteFile(Path.Combine("elsewhere", "a.o"), "object");
        var own = Copy(temp, Variant(harness, config), 100);
        var locks = new HarnessLayout(temp.Path, temp.Path).LockFile;

        File.WriteAllText(Written(locks), denied ? "[]" : "{");
        Directory.CreateDirectory(Path.GetDirectoryName(directory)!);
        TestLinks.OrSkip(() => Directory.CreateSymbolicLink(directory, Path.GetDirectoryName(elsewhere)!));

        var outcome = await Service(
                temp,
                harness,
                config,
                runLock: denied ? new RunLock(new Held(harness.FileSystem, locks, denied: true), harness.Output, harness.Identity, harness.HostCopyRecord) : null)
            .ExecuteAsync(new CleanRequest(temp.Path, null, DryRun: dryRun), TestContext.Current.CancellationToken);

        Assert.Equal(denied ? HarnessExit.FileFailed : HarnessExit.Refused, outcome.ExitCode);
        Assert.StartsWith($"The run lock '{locks}' {(denied ? "could not be read" : "is not readable as JSON")}: ", outcome.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(outcome.Report.Lines, line => line.Detail?.Contains("its copy was left", StringComparison.Ordinal) == true);
        Assert.True(Directory.Exists(own));
    }

    /// <summary>
    /// A worker, or a copy a leg works in, whose files cannot be counted is left by a clean as its own problem, saying why in
    /// the code of what kept it (<see cref="WorkerLeft.Uncounted"/>): the leg file-failed, and the one beside it still
    /// removed; a dry run says and weighs it as the clean does, its size said unmeasured, removing nothing, and its answer gives
    /// no number of what they hold, but how many could not be counted. Red where one that cannot be counted ends the leg's
    /// whole removal, is removed as one that held nothing, or is left out of a dry run's number unsaid.
    /// </summary>
    /// <param name="worker">Whether it is a mutation worker, or a copy a leg works in.</param>
    /// <param name="dryRun">Whether the clean only measures.</param>
    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task AWorkerOrACopyThatCannotBeMeasured_IsLeftFileFailed_TheOneBesideItStillRemoved(bool worker, bool dryRun)
    {
        using var temp = new TempDirectory();
        using var workers = new Workers(temp);
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var variant = Variant(harness, config);
        var uncounted = worker ? workers.Made(variant, 1, 100) : Copy(temp, variant, 100);
        var beside = worker ? workers.Made(variant, 2, 40) : Copy(temp, variant with { Config = "relwithdebinfo" }, 40);

        var (outcome, leg) = await CleanAsync(temp, harness, config, dryRun: dryRun, fileSystem: new CannotWeigh(harness.FileSystem, uncounted, denied: true));
        var detail = leg.GetProperty("detail").GetString()!;

        Assert.Equal((HarnessExit.FileFailed, "file-failed"), (outcome.ExitCode, leg.GetProperty("verdict").GetString()));
        Assert.Contains(
            $"{(worker ? "worker 1" : "its copy")} was left: '{uncounted}': what it holds could not be measured: the disk would not say",
            detail,
            StringComparison.Ordinal);
        Assert.Equal(dryRun, detail.Contains($"an unmeasured size (the disk would not say) in '{uncounted}'", StringComparison.Ordinal));
        Assert.True(Directory.Exists(uncounted));
        Assert.Equal(dryRun, Directory.Exists(beside));
        Assert.Equal<(long?, long?)>((dryRun ? null : Workers.Holding(40), null), (Number(worker ? "workerBytes" : "copyBytes"), Number(worker ? "copyBytes" : "workerBytes")));
        Assert.Equal<(long?, long?)>((dryRun ? 1 : null, null), (Number(worker ? "workersUncounted" : "copiesUncounted"), Number(worker ? "copiesUncounted" : "workersUncounted")));

        long? Number(string member) => leg.GetProperty("space").TryGetProperty(member, out var said) && said.ValueKind == JsonValueKind.Number ? said.GetInt64() : null;
    }

    /// <summary>
    /// What a removal left aside and cannot be counted is its own problem alone, of the workers and of the copies legs work in
    /// alike: it is left, named with why, the leg file-failed, while a dry run says the size of every other and counts as
    /// uncounted only those that are, and a clean removes every other and gives what went. A copy that cannot be counted
    /// beside it is named and counted too. Red where one ends the weighing, or the removal, of its whole kind.
    /// </summary>
    /// <param name="worker">Whether they are mutation workers, or copies a leg works in.</param>
    /// <param name="dryRun">Whether the clean only measures.</param>
    /// <param name="both">Whether a copy beside it cannot be counted either.</param>
    [Theory]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, true)]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, true)]
    public async Task WhatARemovalLeftAside_ThatCannotBeCounted_IsLeftByItself_TheOthersWeighedOrRemoved(bool worker, bool dryRun, bool both)
    {
        using var temp = new TempDirectory();
        using var workers = new Workers(temp);
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var variant = Variant(harness, config);
        var counted = worker ? workers.Made(variant, 1, 40) : Copy(temp, variant, 40);
        var uncounted = worker ? workers.Made(variant, 2, 100) : Copy(temp, variant with { Config = "relwithdebinfo" }, 100);
        var (stuck, other) = worker
            ? (workers.Aside(variant, 3, 10), workers.Aside(variant, 4, 7))
            : (AsideCopy("minsizerel", 10), AsideCopy("asan", 7));
        IFileSystem files = new CannotWeigh(harness.FileSystem, stuck, denied: true);

        var (outcome, leg) = await CleanAsync(temp, harness, config, dryRun: dryRun, fileSystem: both ? new CannotWeigh(files, uncounted, denied: false) : files);
        var detail = leg.GetProperty("detail").GetString()!;
        var held = Workers.Holding(40) + 7 + (both ? 0 : Workers.Holding(100));

        Assert.Equal((HarnessExit.FileFailed, "file-failed"), (outcome.ExitCode, leg.GetProperty("verdict").GetString()));
        Assert.Contains($"'{stuck}': what a removal left aside could not be {(dryRun ? "measured" : "removed")}: the disk would not say", detail, StringComparison.Ordinal);
        Assert.Equal(both, detail.Contains($"'{uncounted}': what it holds could not be measured: the disk would not say", StringComparison.Ordinal));
        Assert.Equal(
            dryRun ? (null, both ? 2 : 1) : (held, null),
            SpaceSaid(leg, worker ? "workerBytes" : "copyBytes", worker ? "workersUncounted" : "copiesUncounted"));
        Assert.Equal(dryRun, detail.Contains($"{DiskSpace.Size(Workers.Holding(40))} in '{counted}'", StringComparison.Ordinal));
        Assert.Equal(dryRun, detail.Contains($", {DiskSpace.Size(7)} a removal that did not finish left aside", StringComparison.Ordinal));
        Assert.Equal(
            (true, dryRun, dryRun, dryRun || both),
            (Directory.Exists(stuck), Directory.Exists(counted), Directory.Exists(other), Directory.Exists(uncounted)));

        string AsideCopy(string built, int bytes)
        {
            var aside = Workers.AsideOf(LegCopies.PathOf(temp.Path, variant with { Config = built }));

            File.WriteAllText(Written(Path.Combine(aside, "a.o")), new string('a', bytes));

            return aside;
        }
    }

    /// <summary>The number, and how many could not be counted, the space of <paramref name="leg"/> gives; none for one it does not.</summary>
    private static (long? Bytes, long? Uncounted) SpaceSaid(JsonElement leg, string bytes, string uncounted)
    {
        return (Number(bytes), Number(uncounted));

        long? Number(string member) => leg.GetProperty("space").TryGetProperty(member, out var said) && said.ValueKind == JsonValueKind.Number ? said.GetInt64() : null;
    }

    /// <summary>
    /// A clean of a leg's copies, and its dry run alike, asks who holds them in one question, the record of the places of hosts'
    /// copies read once however many there are. Red where each copy is asked in a question of its own (CleanService,
    /// LegCopies.Asked).
    /// </summary>
    [Theory]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    public async Task ALegsCopies_AreAskedByACleanInOneReadingOfTheRecordOfPlaces_HoweverManyThereAre(int count, bool dryRun)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var variant = Variant(harness, config);
        var copies = new[] { variant, variant with { Config = "relwithdebinfo" } }.Take(count).Select(each => Copy(temp, each, 40)).ToList();
        var record = harness.HostCopyRecord();
        var disk = new RunLockTests.KindsAsked(harness.FileSystem, [Path.GetFullPath(record)]);

        var (outcome, _) = await CleanAsync(
            temp, harness, config, runLock: new RunLock(disk, harness.Output, harness.Identity, harness.HostCopyRecord), dryRun: dryRun);

        Assert.True(outcome.Succeeded, outcome.Message);
        Assert.Equal(1, disk.Count(record));
        Assert.All(copies, copy => Assert.Equal(dryRun, Directory.Exists(copy)));
    }

    /// <summary>
    /// A leg copy that cannot be moved aside once its lock is free ends the removal of the leg's copies as the removal's own
    /// failure, file-failed in 16 - never said as a copy whether a run holds cannot be told, which is what the asking alone
    /// raises (<see cref="WorkerLeft.Untold"/>). Red where what moving a copy raises is read as the asking's.
    /// </summary>
    [Fact]
    public async Task ALegCopyThatCannotBeMovedAside_EndsItsRemovalAsAFileFailure_NeverAsUntold()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var own = Copy(temp, Variant(harness, config), 100);

        var (outcome, leg) = await CleanAsync(temp, harness, config, fileSystem: new CannotMoveAside(harness.FileSystem, own));
        var detail = leg.GetProperty("detail").GetString()!;

        Assert.Equal(HarnessExit.FileFailed, outcome.ExitCode);
        Assert.Equal("file-failed", leg.GetProperty("verdict").GetString());
        Assert.Contains("the copies of its tree its legs work in could not all be removed: the disk would not let go", detail, StringComparison.Ordinal);
        Assert.DoesNotContain("its copy was left", detail, StringComparison.Ordinal);
        Assert.True(Directory.Exists(own));
    }

    /// <summary>
    /// A leg copy a run holds is still said, naming that run, where another of the leg's copies then cannot be moved aside, which
    /// ends their removal. Red where who holds each is said only once every copy was asked and moved (CleanService, LegCopies.Asked).
    /// </summary>
    [Fact]
    public async Task ACopyARunHolds_IsStillSaid_WhereAnotherCannotBeMovedAside()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var variant = Variant(harness, config);
        var copies = new[] { variant, variant with { Config = "relwithdebinfo" } }.Select(each => Copy(temp, each, 40)).Order(StringComparer.Ordinal).ToList();
        await using var held = await harness.RunLock.AcquireAsync(new HarnessLayout(temp.Path, temp.Path), LegCopies.Whole(copies[0], "build"), TestContext.Current.CancellationToken);

        var (outcome, leg) = await CleanAsync(temp, harness, config, fileSystem: new CannotMoveAside(harness.FileSystem, copies[1]));
        var detail = leg.GetProperty("detail").GetString()!;

        Assert.Equal(HarnessExit.FileFailed, outcome.ExitCode);
        Assert.Contains($"its copy '{copies[0]}' was left, as a run holds it: ", detail, StringComparison.Ordinal);
        Assert.Contains("the disk would not let go", detail, StringComparison.Ordinal);
        Assert.All(copies, copy => Assert.True(Directory.Exists(copy)));
    }

    /// <summary>The real file system, save that the directory <paramref name="copy"/> cannot be held to be moved: the disk would not let it go.</summary>
    private sealed class CannotMoveAside(IFileSystem inner, string copy) : PassThroughFileSystem(inner)
    {
        public override HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null)
            => string.Equals(asked, copy, StringComparison.Ordinal) ? throw new IOException("the disk would not let go.") : base.Hold(anchor, directory, make, asked);
    }

    /// <summary>
    /// A clean moves a leg copy aside while the copy's own lock is held off every run, not the repository's alone: a command
    /// another machine sends to run in that copy, asking as it is moved, waits for the move to end. Red where the copy is moved
    /// once its own lock was asked and let go: the run begins in a copy that is going.
    /// </summary>
    [Fact]
    public async Task ALegCopyACleanRemoves_IsMovedAsideWhileItsOwnLockIsHeldOff()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var own = Copy(temp, Variant(harness, config), 100);
        Task<string?>? asking = null;
        bool? answeredAsItMoved = null;
        var disk = new AsItIsRenamed(harness.FileSystem, () =>
        {
            asking = Task.Run(() => LegCopies.HeldInIt(new RunLock(harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord), own), CancellationToken.None);
            answeredAsItMoved = asking.Wait(TimeSpan.FromMilliseconds(500), CancellationToken.None);
        });

        var (outcome, _) = await CleanAsync(temp, harness, config, fileSystem: disk);

        Assert.Equal(false, answeredAsItMoved);
        Assert.Null(await asking!);
        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.False(Directory.Exists(own));
    }

    /// <summary>
    /// A copy its legs work in that a run holds under the copy's own lock - a command another machine sent here, run in
    /// the copy it was sent: a sweep in a copy of its own - is left by a clean, saying who holds it, as one a run of the
    /// tree's own holds is.
    /// </summary>
    [Fact]
    public async Task ACopyARunHoldsUnderTheCopysOwnLock_IsLeftByAClean()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var variant = Variant(harness, config);
        var runLock = new RunLock(harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord);
        var own = Copy(temp, variant, 100);

        await using var held = await runLock.AcquireAsync(
            new HarnessLayout(own, own),
            MutationWorkers.SweepLock(HostId.Local, own, variant, RunId.New(), MutationService.CommandName),
            TestContext.Current.CancellationToken);

        var (_, leg) = await CleanAsync(temp, harness, config, runLock: runLock);
        var detail = leg.GetProperty("detail").GetString()!;

        Assert.Equal("refused-locked", leg.GetProperty("verdict").GetString());
        Assert.Contains($"its copy '{own}' was left, as a run holds it: ", detail, StringComparison.Ordinal);
        Assert.Contains(held.Entry.Holder.RunId, detail, StringComparison.Ordinal);
        Assert.True(Directory.Exists(own));
    }

    /// <summary>
    /// A directory under the name of a copy its legs work in that no sync made is somebody's: a clean leaves it, and what
    /// is in it, and says so - as a dry run says the clean would.
    /// </summary>
    [Fact]
    public async Task ADirectoryUnderALegCopysNameThatNoSyncMade_IsLeftByAClean_AndSaidSo()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var somebodys = LegCopies.PathOf(temp.Path, Variant(harness, config));
        var file = Written(Path.Combine(somebodys, "mine", "a.c"));
        const string Unmarked = "nothing there says the harness made it, so it is yours to remove";

        File.WriteAllText(file, "int mine;");

        var (_, dry) = await CleanAsync(temp, harness, config, dryRun: true);

        Assert.EndsWith(
            $"; 1 leg copy(ies): {DiskSpace.Size(9)} in '{somebodys}', which a clean leaves: {Unmarked}",
            dry.GetProperty("detail").GetString(),
            StringComparison.Ordinal);

        var (outcome, leg) = await CleanAsync(temp, harness, config);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.EndsWith(
            $"; '{somebodys}' is named as a copy its legs work in, and was left: {Unmarked}",
            leg.GetProperty("detail").GetString(),
            StringComparison.Ordinal);
        Assert.Equal(0, leg.GetProperty("space").GetProperty("copyBytes").GetInt64());
        Assert.Equal("int mine;", File.ReadAllText(file));
    }

    /// <summary>
    /// A mutation worker, or a copy a leg works in, that cannot be looked at as a clean comes to move it is one that could
    /// not be removed, why said and the leg file-failed: never taken for one another leg of the clean removed meanwhile, the
    /// leg passing with it still there.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AWorkerOrACopyThatCannotBeLookedAt_IsSaidNotRemoved_NeverTakenForGone(bool worker)
    {
        using var temp = new TempDirectory();
        using var workers = new Workers(temp);
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var left = worker ? workers.Made(Variant(harness, config), 1, 100) : Copy(temp, Variant(harness, config), 100);

        var (outcome, leg) = await CleanAsync(temp, harness, config, fileSystem: new UnlookedAt(harness.FileSystem, left));

        Assert.Equal((HarnessExit.FileFailed, "file-failed"), (outcome.ExitCode, leg.GetProperty("verdict").GetString()));
        Assert.EndsWith(
            $"; {(worker ? "its mutation workers" : "the copies of its tree its legs work in")} could not all be removed: {UnlookedAt.Why}; "
            + "what is left of any moved aside is removed by the next clean of this leg",
            leg.GetProperty("detail").GetString(),
            StringComparison.Ordinal);
        Assert.True(Directory.Exists(left), left);
    }

    /// <summary>
    /// A dry run of a clean ends as the clean would: a leg a run is building is refused-locked in the dry run too, exit
    /// 13, the run named - with what the directory holds still said, and still in its space, and nothing removed or
    /// moved aside.
    /// </summary>
    [Fact]
    public async Task ADryRunOfAClean_EndsRefusedLockedForALegARunIsBuilding_WithWhatItHoldsStillSaid()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var directory = BuildDirectory(temp, harness, config);
        var runLock = new RunLock(harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord);

        File.WriteAllText(Written(Path.Combine(directory, "obj", "a.o")), new string('a', 1000));

        await using (var held = await runLock.AcquireAsync(
            new HarnessLayout(temp.Path, temp.Path),
            PlacedLeg.BuildLock(HostId.Local, temp.Path, Variant(harness, config), RunId.New(), "build"),
            TestContext.Current.CancellationToken))
        {
            var (outcome, leg) = await CleanAsync(temp, harness, config, runLock: runLock, dryRun: true);
            var detail = leg.GetProperty("detail").GetString()!;

            Assert.Equal("refused-locked", leg.GetProperty("verdict").GetString());
            Assert.Equal(HarnessExit.Refused, outcome.ExitCode);
            Assert.StartsWith($"'{temp.Path}' variant '{Variant(harness, config).DirectoryName}' on local is held by ", detail);
            Assert.Contains($"1000 bytes in '{directory}'", detail);
            Assert.False(detail.EndsWith('.'), "the room ends the detail as it ends a passed one, so a part joined after it reads on: " + detail);
            Assert.Equal(1000, leg.GetProperty("space").GetProperty("buildBytes").GetInt64());
            Assert.True(Directory.Exists(directory), "a dry run removes nothing");
        }

        var (after, freed) = await CleanAsync(temp, harness, config, runLock: runLock, dryRun: true);

        Assert.Equal(HarnessExit.Success, after.ExitCode);
        Assert.Equal("passed", freed.GetProperty("verdict").GetString());
        Assert.StartsWith($"1000 bytes in '{directory}'", freed.GetProperty("detail").GetString(), StringComparison.Ordinal);
        Assert.True(Directory.Exists(directory));
    }

    /// <summary>
    /// A dry run of a clean of a leg on a host ends as the clean would: a run of this machine building the leg there
    /// holds this machine's lock for it, so the dry run is refused-locked, the holder named - and the host is sent
    /// nothing, nor its copy asked.
    /// </summary>
    [Fact]
    public async Task ADryRunOfACleanOfALegOnAHostARunOfThisMachineIsBuilding_IsRefusedLocked_AndTheHostIsSentNothing()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var runLock = new RunLock(harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord);
        var hosts = new ScriptedHostCommands((_, command) => throw HostResults.Unexpected(command));
        var transports = Substitute.For<ISyncTransportFactory>();

        await using var held = await runLock.AcquireAsync(
            new HarnessLayout(temp.Path, temp.Path),
            PlacedLeg.BuildLock(HostId.Ssh(HostName), HostTree, VariantKey.For(OneHostLeg(), OneHostLeg().Legs["arm"], "linux"), RunId.New(), "test"),
            TestContext.Current.CancellationToken);

        var (outcome, leg) = await CleanAsync(temp, harness, OneHostLeg(), OnTheHost(), runLock, hosts, transports: transports, dryRun: true);

        Assert.Equal(Verdicts.ExitCodeFor(LegVerdict.RefusedLocked), outcome.ExitCode);
        Assert.Equal("refused-locked", leg.GetProperty("verdict").GetString());
        Assert.Contains(held.Entry.Holder.RunId, leg.GetProperty("detail").GetString(), StringComparison.Ordinal);
        Assert.Empty(hosts.Calls);
        transports.DidNotReceiveWithAnyArgs().For(default!);
    }

    /// <summary>
    /// A worker whether a sweep holds cannot be told - its claim does not read as one - is left by a clean, saying why, in
    /// the code of what kept it from being told (<see cref="WorkerLeft.Untold"/>): the leg failed and the clean exits 13 with
    /// no wait, the worker beside it still removed; a dry run says and weighs it as the clean does, removing nothing. Red
    /// where a claim that does not read is read as a hold - the leg refused-locked, a caller told to wait - or ends the clean
    /// in the failed verdict's own code (20).
    /// </summary>
    /// <param name="dryRun">Whether the clean only measures.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AWorkerWhoseClaimDoesNotRead_IsLeftFailedIn13_TheOthersStillGoing(bool dryRun)
    {
        using var temp = new TempDirectory();
        using var workers = new Workers(temp);
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var variant = Variant(harness, config);
        var free = workers.Made(variant, 1, 10);
        var untold = workers.Made(variant, 2, 10);
        var claim = DirectoryClaims.OwnerFile(untold, MutationWorkers.ClaimSuffix);

        File.WriteAllText(claim, "{ this is no claim");

        var (outcome, leg) = await CleanAsync(temp, harness, config, dryRun: dryRun);
        var detail = leg.GetProperty("detail").GetString()!;

        Assert.Equal((HarnessExit.Refused, OutcomeCause.None), (outcome.ExitCode, outcome.Cause));
        Assert.Equal("failed", leg.GetProperty("verdict").GetString());
        Assert.Contains($"worker 2 was left: The mutation worker's claim file '{claim}' could not be read: ", detail, StringComparison.Ordinal);
        Assert.DoesNotContain("is claimed by a sweep still running", detail, StringComparison.Ordinal);
        Assert.Equal(dryRun, Directory.Exists(free));
        Assert.True(Directory.Exists(untold));
    }

    /// <summary>
    /// A leg a host cleans, whose worker there whether a sweep holds cannot be told, ends the clean on this machine in the
    /// code the host's clean ended in, 13, its line failed with no wait - the host answers its line in that code
    /// (<see cref="LedgerDocumentLeg.ExitCode"/>), never by its verdict alone, which this machine read back as the failed
    /// verdict's 20. The host's answer is the one a real clean writes. Red where the host's line leaves its code out, or
    /// this machine reads the line without it.
    /// </summary>
    [Fact]
    public async Task ALegAHostCleaned_WhoseWorkerThereCannotBeTold_EndsTheCleanHereInTheHostsCode()
    {
        using var hostTemp = new TempDirectory();
        using var workers = new Workers(hostTemp);
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var untold = workers.Made(Variant(harness, config), 1, 10);

        File.WriteAllText(DirectoryClaims.OwnerFile(untold, MutationWorkers.ClaimSuffix), "{ this is no claim");

        var (there, thereLine) = await CleanAsync(hostTemp, harness, config);
        var hosts = new ScriptedHostCommands((_, command) =>
        {
            ScriptedHostCommands.Answer(command, Assert.Single(there.Data));
            return HostResults.Finished(command, there.ExitCode);
        });

        var (here, hereLine) = await CleanAsync(temp, harness, OneHostLeg(), OnTheHost(), hosts: hosts, copyThere: true);

        Assert.Equal(
            [(HarnessExit.Refused, OutcomeCause.None, "failed", (int?)HarnessExit.Refused), (HarnessExit.Refused, OutcomeCause.None, "failed", HarnessExit.Refused)],
            new[] { (there, thereLine), (here, hereLine) }.Select(
                cleaned => (
                    cleaned.Item1.ExitCode,
                    cleaned.Item1.Cause,
                    cleaned.Item2.GetProperty("verdict").GetString(),
                    cleaned.Item2.TryGetProperty("exitCode", out var code) ? code.GetInt32() : (int?)null)));
        Assert.Equal(thereLine.GetProperty("detail").GetString(), hereLine.GetProperty("detail").GetString());
        Assert.True(Directory.Exists(untold));
    }

    /// <summary>
    /// A leg a host cleaned, whose clean there a lock file the disk would not give ended once something of the leg had gone,
    /// ends the clean on this machine as it ended the host's: the leg's line says what went, and the clean ends 16 in the
    /// host's words, naming the lock file. The host's answer is the one a real clean writes. Red where a host's 16 leaves
    /// the leg a plain stopped one: 21 here, and why said by nothing.
    /// </summary>
    [Fact]
    public async Task ALegAHostCleaned_WhoseLockFileTheDiskThereWouldNotGive_EndsTheCleanHereInTheHostsCodeAndWords()
    {
        using var hostTemp = new TempDirectory();
        using var workers = new Workers(hostTemp);
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var aside = workers.Aside(Variant(harness, config), 1, 10);
        var locks = new HarnessLayout(hostTemp.Path, hostTemp.Path).LockFile;

        File.WriteAllText(Written(locks), "{}");

        var denied = new Held(harness.FileSystem, locks, denied: true);
        var (there, thereLine) = await CleanAsync(hostTemp, harness, config, runLock: new RunLock(denied, harness.Output, harness.Identity, harness.HostCopyRecord));
        var hosts = new ScriptedHostCommands((_, command) =>
        {
            command.OnErrorLine?.Invoke(FailureLine.For(CleanService.CommandName, there.Message));
            ScriptedHostCommands.Answer(command, Assert.Single(there.Data));
            return HostResults.Finished(command, there.ExitCode);
        });

        var (here, hereLine) = await CleanAsync(temp, harness, OneHostLeg(), OnTheHost(), hosts: hosts, copyThere: true);

        Assert.False(Directory.Exists(aside));
        Assert.StartsWith($"The run lock '{locks}' could not be read: ", there.Message, StringComparison.Ordinal);
        Assert.Equal((HarnessExit.FileFailed, HarnessExit.FileFailed), (there.ExitCode, here.ExitCode));
        Assert.Equal($"ssh {HostName} ended 'clean' for leg 'arm': {there.Message}", here.Message);
        Assert.Equal(("stopped", "stopped"), (thereLine.GetProperty("verdict").GetString(), hereLine.GetProperty("verdict").GetString()));
        Assert.Equal(
            $"removed what an earlier removal of its mutation workers left aside: {DiskSpace.Size(10)}; the rest of the leg's clean was not done, as what ended the command stopped it there",
            hereLine.GetProperty("detail").GetString());
        Assert.Equal(thereLine.GetProperty("detail").GetString(), hereLine.GetProperty("detail").GetString());
    }

    /// <summary>
    /// A clean two hosts ended, each for a cause of its own, says both: each leg's line, and each host's words, the first
    /// leg's first, in its code. Red where the first host's end is raised alone: why the second ended is said by nothing.
    /// </summary>
    [Fact]
    public async Task ACleanTwoHostsEnded_SaysWhyEachDid_AndKeepsEachLegsLine()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var one = OneHostLeg();
        var config = new HarnessConfig
        {
            BuildConfigs = one.BuildConfigs,
            Hosts = new HostsConfig { Ssh = { [HostName] = one.Hosts.Ssh[HostName], ["board"] = new SshHostConfig { RepositoryPath = HostTree } } },
            Legs = { ["arm"] = one.Legs["arm"], ["board"] = new LegConfig { Os = "linux", Processor = "arm64", Config = "debug", Ssh = "board" } },
        };
        var hosts = new ScriptedHostCommands((connection, command) =>
        {
            var (name, code, why) = connection.Host == HostId.Ssh(HostName)
                ? ("arm", HarnessExit.FileFailed, "the lock file there could not be read")
                : ("board", HarnessExit.Refused, "a place there could not be told");

            command.OnErrorLine?.Invoke(FailureLine.For(CleanService.CommandName, why));
            ScriptedHostCommands.Answer(command, $$"""{ "exitCode": {{code}}, "passed": false, "legs": [ { "leg": "{{name}}", "verdict": "stopped", "detail": "what went on {{name}}" } ] }""");
            return HostResults.Finished(command, code);
        });

        var (outcome, legs) = await CleanEveryLegAsync(temp, harness, config, OnTheHost(), hosts: hosts, copyThere: true);

        Assert.Equal(
            (HarnessExit.FileFailed, $"ssh {HostName} ended 'clean' for leg 'arm': the lock file there could not be read. "
                + "Then, met beside it: ssh board refused 'clean' for leg 'board': a place there could not be told."),
            (outcome.ExitCode, outcome.Message));
        Assert.Equal(
            [("arm", "stopped", "what went on arm"), ("board", "stopped", "what went on board")],
            legs.Select(leg => (leg.GetProperty("leg").GetString(), leg.GetProperty("verdict").GetString(), leg.GetProperty("detail").GetString())).Order());
    }

    /// <summary>
    /// A clean one leg of which is poisoned - its host's DssHarness failed as a defect - while another host refused its own
    /// leg ends as its ledger does, 70, as a build of those legs would: the refusal is said beside the ledger's summary, and
    /// hides no defect. Red where the clean ends in the refusal's 13, the poisoned line read past.
    /// </summary>
    [Fact]
    public async Task ACleanWithAPoisonedLeg_ThatAnotherHostsRefusalEnded_Ends70_TheRefusalSaidBeside()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var one = OneHostLeg();
        var config = new HarnessConfig
        {
            BuildConfigs = one.BuildConfigs,
            Hosts = new HostsConfig { Ssh = { [HostName] = one.Hosts.Ssh[HostName], ["board"] = new SshHostConfig { RepositoryPath = HostTree } } },
            Legs = { ["arm"] = one.Legs["arm"], ["board"] = new LegConfig { Os = "linux", Processor = "arm64", Config = "debug", Ssh = "board" } },
        };
        var hosts = new ScriptedHostCommands((connection, command) =>
        {
            var (code, why, legs) = connection.Host == HostId.Ssh(HostName)
                ? (HarnessExit.InternalError, "poisoned", """{ "leg": "arm", "verdict": "poisoned", "detail": "a hold was disposed" }""")
                : (HarnessExit.Refused, "a place there could not be told", string.Empty);

            command.OnErrorLine?.Invoke(FailureLine.For(CleanService.CommandName, why));
            ScriptedHostCommands.Answer(command, $$"""{ "exitCode": {{code}}, "passed": false, "legs": [ {{legs}} ] }""");
            return HostResults.Finished(command, code);
        });

        var (outcome, legs) = await CleanEveryLegAsync(temp, harness, config, OnTheHost(), hosts: hosts, copyThere: true);

        Assert.Equal([("arm", "poisoned")], legs.Select(leg => (leg.GetProperty("leg").GetString(), leg.GetProperty("verdict").GetString())));
        Assert.Equal(
            (HarnessExit.InternalError, $"poisoned: 1 of {ReportText.Counted(1, "leg")}. Then, met beside it: ssh board refused 'clean' for leg 'board': a place there could not be told."),
            (outcome.ExitCode, outcome.Message));
    }

    /// <summary>
    /// A clean one host ended for two of its legs alike - its lock file could not be read there - says why once, in the host's
    /// code, the two legs named together, and keeps each leg's line. Red where each leg's end is said by itself: the one
    /// cause is said twice, the legs' names alone apart.
    /// </summary>
    [Fact]
    public async Task ACleanOneHostEnded_ForTwoOfItsLegsAlike_SaysWhyOnce_NamingBoth()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = OneHostLeg();

        config.BuildConfigs["release"] = new BuildConfiguration();
        config.Legs["arm-release"] = new LegConfig { Os = "linux", Processor = "arm64", Config = "release", Ssh = HostName };

        var hosts = new ScriptedHostCommands((_, command) =>
        {
            command.OnErrorLine?.Invoke(FailureLine.For(CleanService.CommandName, "the lock file there could not be read"));
            ScriptedHostCommands.Answer(command, $$"""{ "exitCode": {{HarnessExit.FileFailed}}, "passed": false, "legs": [ { "leg": "there", "verdict": "stopped", "detail": "what went there" } ] }""");
            return HostResults.Finished(command, HarnessExit.FileFailed);
        });

        var (outcome, legs) = await CleanEveryLegAsync(temp, harness, config, OnTheHost(), hosts: hosts, copyThere: true);

        Assert.Equal(
            (HarnessExit.FileFailed, $"ssh {HostName} ended 'clean' for legs 'arm' and 'arm-release': the lock file there could not be read"),
            (outcome.ExitCode, outcome.Message));
        Assert.Equal(
            [("arm", "stopped", "what went there"), ("arm-release", "stopped", "what went there")],
            legs.Select(leg => (leg.GetProperty("leg").GetString(), leg.GetProperty("verdict").GetString(), leg.GetProperty("detail").GetString())).Order());
    }

    /// <summary>
    /// A clean one host refused for two of its legs alike, each once its first start there had failed before anything ran, says
    /// the refusal once, in the host's code, the two legs named together, and what the failed starts said once beside it. Red
    /// where an end said with the starts before it is no host's end any more: the one refusal is said twice, the legs' names
    /// alone apart.
    /// </summary>
    [Fact]
    public async Task ACleanOneHostRefused_ForTwoOfItsLegsStartedAgain_SaysWhyOnce_WithWhatTheFirstStartsSaid()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = OneHostLeg();

        config.BuildConfigs["release"] = new BuildConfiguration();
        config.Legs["arm-release"] = new LegConfig { Os = "linux", Processor = "arm64", Config = "release", Ssh = HostName };

        var started = new System.Collections.Concurrent.ConcurrentDictionary<string, bool>(StringComparer.Ordinal);
        var hosts = new ScriptedHostCommands((_, command) =>
        {
            var request = JsonSerializer.Deserialize<HostAgentRequest>(command.StandardInput.Read(), HostAgentProtocol.JsonOptions)!;

            // The first start of each leg's command fails as the host's DssHarness starts; the next is refused there.
            var first = started.TryAdd(string.Join(' ', request.Arguments.Select(argument => argument.Text)), true);

            command.OnErrorLine?.Invoke(FailureLine.For(CleanService.CommandName, first ? "a part of the runtime could not be loaded" : "the lock file there does not read"));
            return HostResults.Finished(command, first ? HarnessExit.InternalError : HarnessExit.Refused);
        });

        var (outcome, legs) = await CleanEveryLegAsync(temp, harness, config, OnTheHost(), hosts: hosts, copyThere: true, clock: new JumpingClock());

        Assert.Equal((2, 4), (started.Count, hosts.Calls.Count));
        Assert.Equal(
            (HarnessExit.Refused, $"ssh {HostName} refused 'clean' for legs 'arm' and 'arm-release': the lock file there does not read "
                + $"(each retried once: ssh {HostName}'s DssHarness exited 70 as it started, before anything ran there, saying: a part of the runtime could not be loaded)"),
            (outcome.ExitCode, outcome.Message));
        Assert.Empty(legs);
    }

    /// <summary>
    /// A clean interrupted here whose host had taken something of the leg away, and answered so, says it as a leg cleaned on
    /// this machine does: the host's line, stopped, with what went and its space, and the clean ends interrupted, 130, no leg
    /// left without a line. The host's answer is the one a real interrupted clean writes. Red where the stop drops the
    /// answer: the leg is named as left, and what went on the host is said by nothing.
    /// </summary>
    [Fact]
    public async Task ALegAHostWasCleaning_AsTheCleanWasInterrupted_SaysWhatWentThere_AndEndsInterrupted()
    {
        using var hostTemp = new TempDirectory();
        using var workers = new Workers(hostTemp);
        using var temp = new TempDirectory();
        using var interruptedThere = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        using var interruption = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var worker = workers.Made(Variant(harness, config), 1, 10);

        File.WriteAllText(Written(Path.Combine(BuildDirectory(hostTemp, harness, config), "a.o")), "object");

        var (there, thereLine) = await CleanAsync(
            hostTemp, harness, config, fileSystem: new InterruptsAsItGoes(harness.FileSystem, Workers.AsideOf(worker), interruptedThere), cancellationToken: interruptedThere.Token);
        var hosts = new ScriptedHostCommands((_, command) =>
        {
            interruption.Cancel();
            ScriptedHostCommands.Answer(command, Assert.Single(there.Data));
            return HostResults.Finished(command, there.ExitCode);
        });

        var (here, hereLine) = await CleanAsync(temp, harness, OneHostLeg(), OnTheHost(), hosts: hosts, copyThere: true, cancellationToken: interruption.Token);

        Assert.Equal((HarnessExit.Cancelled, HarnessExit.Cancelled), (there.ExitCode, here.ExitCode));
        Assert.Equal(
            ("stopped", $"removed 1 mutation worker(s), {DiskSpace.Size(Workers.Holding(10))}: '{worker}'; "
                + "the rest of the leg's clean was not done, as what ended the command stopped it there"),
            (hereLine.GetProperty("verdict").GetString(), hereLine.GetProperty("detail").GetString()));
        Assert.Equal(thereLine.GetProperty("space").GetRawText(), hereLine.GetProperty("space").GetRawText());
        Assert.DoesNotContain("reached no verdict", harness.StandardError.ToString(), StringComparison.Ordinal);
        Assert.False(Directory.Exists(worker));
    }

    /// <summary>
    /// A clean interrupted here whose host met a lock file it could not read ends interrupted, 130, the host's refusal said
    /// after the stop in the host's words: where that ended the host's clean, where the host had met it beside the stop it was
    /// told, and where it had no line for the leg by then, refused or stopped there - which is then named as left. Red where the
    /// host's refusal ends the stopped clean in its own code, where an answer with no line is dropped with the refusal it holds,
    /// by the code it ended in or beside the stop there, and where the host's document is read for its exit code alone: the
    /// refusal is said by nothing.
    /// </summary>
    [Theory]
    [InlineData("it ended the clean there")]
    [InlineData("it refused the clean there, with no line")]
    [InlineData("met beside the stop there")]
    [InlineData("met beside the stop there, with no line")]
    public async Task ACleanInterrupted_WhoseHostMetARefusal_EndsInterrupted_TheRefusalSaidAfterIt(string there)
    {
        using var temp = new TempDirectory();
        using var interruption = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var harness = new HarnessFactory();
        var refused = there.StartsWith("it refused", StringComparison.Ordinal);
        var ended = refused || there == "it ended the clean there";
        var met = refused ? HarnessExit.Refused : HarnessExit.FileFailed;
        var lined = !there.EndsWith("no line", StringComparison.Ordinal);
        const string Why = "the lock file there could not be read";
        var hosts = new ScriptedHostCommands((_, command) =>
        {
            interruption.Cancel();

            var code = ended ? met : HarnessExit.Cancelled;
            var legs = lined ? """{ "leg": "arm", "verdict": "stopped", "detail": "what went there" }""" : string.Empty;
            var beside = ended ? string.Empty : $$""", "metBesideTheStop": { "exitCode": {{met}}, "said": "{{Why}}" }""";

            command.OnErrorLine?.Invoke(FailureLine.For(CleanService.CommandName, ended ? Why : $"Interrupted before completion. Then, met beside it: {Why}."));
            ScriptedHostCommands.Answer(command, $$"""{ "exitCode": {{code}}, "passed": false, "legs": [ {{legs}} ]{{beside}} }""");
            return HostResults.Finished(command, code);
        });

        var (outcome, cleaned) = await CleanEveryLegAsync(
            temp, harness, OneHostLeg(), OnTheHost(), hosts: hosts, copyThere: true, cancellationToken: interruption.Token);

        using var document = JsonDocument.Parse(Assert.Single(outcome.Data));
        var said = $"ssh {HostName} {(refused ? "refused" : "ended")} 'clean' for leg 'arm'{(ended ? string.Empty : ", as it was stopped there")}: {Why}";

        Assert.Equal((HarnessExit.Cancelled, $"Interrupted before completion. Then, met beside it: {said}."), (outcome.ExitCode, outcome.Message));
        Assert.Equal(
            lined ? [("arm", "what went there")] : [],
            cleaned.Select(leg => (leg.GetProperty("leg").GetString(), leg.GetProperty("detail").GetString())));
        Assert.Equal(lined ? [] : ["arm"], document.RootElement.GetProperty("unfinished").EnumerateArray().Select(leg => leg.GetString()));
        Assert.Equal(
            (met, said),
            (document.RootElement.GetProperty("metBesideTheStop").GetProperty("exitCode").GetInt32(),
                document.RootElement.GetProperty("metBesideTheStop").GetProperty("said").GetString()));
        Assert.Equal(
            !lined,
            harness.StandardError.ToString().Contains("The run was interrupted; 1 leg(s) reached no verdict: arm", StringComparison.Ordinal));
    }

    /// <summary>
    /// A dry run of a clean whose leg's mutation workers a sweep holds ends as the clean would: refused-locked, the
    /// workers said as the clean says them, with what they hold still measured - and nothing removed.
    /// </summary>
    [Fact]
    public async Task ADryRunOfAClean_WhoseWorkersASweepHolds_IsRefusedLocked_WithEachStillMeasured()
    {
        using var temp = new TempDirectory();
        using var workers = new Workers(temp);
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var variant = Variant(harness, config);
        var runLock = new RunLock(harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord);
        var held = workers.Made(variant, 1, 1000);
        var sweep = RunId.New();

        await using var taken = await runLock.AcquireAsync(
            new HarnessLayout(temp.Path, temp.Path),
            MutationWorkers.SweepLock(HostId.Local, MutationWorkers.Of(temp.Path, variant), sweep, "check-mutations"),
            TestContext.Current.CancellationToken);

        var (outcome, leg) = await CleanAsync(temp, harness, config, runLock: runLock, dryRun: true);
        var detail = leg.GetProperty("detail").GetString()!;

        Assert.Equal(Verdicts.ExitCodeFor(LegVerdict.RefusedLocked), outcome.ExitCode);
        Assert.Equal("refused-locked", leg.GetProperty("verdict").GetString());
        Assert.Contains($"its mutation workers were left, as a sweep of the leg holds them: ", detail);
        Assert.Contains($"run {sweep.Value}", detail, StringComparison.Ordinal);
        Assert.Contains($"1 mutation worker(s): {DiskSpace.Size(Workers.Holding(1000))} in '{held}'", detail, StringComparison.Ordinal);
        Assert.Equal(Workers.Holding(1000), leg.GetProperty("space").GetProperty("workerBytes").GetInt64());
        Assert.True(Directory.Exists(held), "a dry run removes nothing");
    }

    /// <summary>
    /// A worker whose variant's lock a sweep holds is left for that alone, in a dry run as in the clean: its claim is asked
    /// in neither, so one the disk would not give is no cause of the leg's - refused-locked, 13, a wait, naming the sweep.
    /// Red where the dry run asks the claims of a variant a sweep holds: file-failed, 16, where the clean says wait.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AWorkerWhoseClaimTheDiskWouldNotGive_WhileASweepHoldsItsVariantsLock_IsAWait_InADryRunAsInTheClean(bool dryRun)
    {
        using var temp = new TempDirectory();
        using var workers = new Workers(temp);
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var variant = Variant(harness, config);
        var runLock = new RunLock(harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord);
        var held = workers.Made(variant, 1, 10);
        var claim = DirectoryClaims.OwnerFile(held, MutationWorkers.ClaimSuffix);
        var sweep = RunId.New();

        File.WriteAllText(claim, "{}");

        await using var taken = await runLock.AcquireAsync(
            new HarnessLayout(temp.Path, temp.Path),
            MutationWorkers.SweepLock(HostId.Local, MutationWorkers.Of(temp.Path, variant), sweep, "check-mutations"),
            TestContext.Current.CancellationToken);

        var (outcome, leg) = await CleanAsync(
            temp, harness, config, runLock: runLock, dryRun: dryRun, fileSystem: new Held(harness.FileSystem, claim, denied: true));
        var detail = leg.GetProperty("detail").GetString()!;

        Assert.Equal((Verdicts.ExitCodeFor(LegVerdict.RefusedLocked), OutcomeCause.LockHeld), (outcome.ExitCode, outcome.Cause));
        Assert.Equal("refused-locked", leg.GetProperty("verdict").GetString());
        Assert.Contains("its mutation workers were left, as a sweep of the leg holds them: ", detail, StringComparison.Ordinal);
        Assert.Contains($"run {sweep.Value}", detail, StringComparison.Ordinal);
        Assert.DoesNotContain("worker 1 was left", detail, StringComparison.Ordinal);
        Assert.DoesNotContain(claim, detail, StringComparison.Ordinal);
        Assert.True(Directory.Exists(held));
    }

    /// <summary>
    /// A dry run of a clean one of whose workers a sweep still running claims ends as the clean would: refused-locked, the
    /// worker and the run claiming it named as the clean names them, each worker still measured - and nothing removed.
    /// </summary>
    [Fact]
    public async Task ADryRunOfAClean_OneOfWhoseWorkersALiveSweepClaims_IsRefusedLocked_AsTheCleanIs()
    {
        using var temp = new TempDirectory();
        using var workers = new Workers(temp);
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var variant = Variant(harness, config);
        var free = workers.Made(variant, 1, 10);
        var claimed = workers.Made(variant, 2, 20);
        var claim = RunId.New();

        new DirectoryClaims(harness.FileSystem, harness.Output, harness.Identity, MutationWorkers.Claims(MutationService.CommandName)).Claim(claimed, claim, LockForce.Unoffered);

        var (dry, measured) = await CleanAsync(temp, harness, config, dryRun: true);
        var detail = measured.GetProperty("detail").GetString()!;

        Assert.Equal(Verdicts.ExitCodeFor(LegVerdict.RefusedLocked), dry.ExitCode);
        Assert.Equal("refused-locked", measured.GetProperty("verdict").GetString());
        Assert.Contains($"worker 2, '{claimed}', is claimed by a sweep still running: ", detail, StringComparison.Ordinal);
        Assert.Contains(claim.Value, detail, StringComparison.Ordinal);
        Assert.Contains(
            $"2 mutation worker(s): {DiskSpace.Size(Workers.Holding(10))} in '{free}', {DiskSpace.Size(Workers.Holding(20))} in '{claimed}'",
            detail,
            StringComparison.Ordinal);
        Assert.All(new[] { free, claimed }, path => Assert.True(Directory.Exists(path), path));

        // The clean it stands for ends the same way.
        var (cleaned, _) = await CleanAsync(temp, harness, config);

        Assert.Equal(dry.ExitCode, cleaned.ExitCode);
    }

    /// <summary>
    /// A dry run of a clean holding one of the leg's copies ends as the clean would: refused-locked, the copy said as
    /// left and who holds it, both copies' sizes still in its space - and nothing removed.
    /// </summary>
    [Fact]
    public async Task ADryRunOfAClean_HoldingALegCopy_IsRefusedLocked_WithEachStillMeasured()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = OneLocalLeg(harness);
        var variant = Variant(harness, config);
        var runLock = new RunLock(harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord);
        var own = Copy(temp, variant, 100);
        var orphan = Copy(temp, variant with { Config = "relwithdebinfo" }, 40);

        await using var held = await runLock.AcquireAsync(
            new HarnessLayout(temp.Path, temp.Path),
            PlacedLeg.BuildLock(HostId.Local, own, variant, RunId.New(), "test"),
            TestContext.Current.CancellationToken);

        var (outcome, leg) = await CleanAsync(temp, harness, config, runLock: runLock, dryRun: true);
        var detail = leg.GetProperty("detail").GetString()!;

        Assert.Equal(Verdicts.ExitCodeFor(LegVerdict.RefusedLocked), outcome.ExitCode);
        Assert.Equal("refused-locked", leg.GetProperty("verdict").GetString());
        Assert.Contains($"its copy '{own}' was left, as a run holds it: ", detail);
        Assert.Contains(held.Entry.Holder.RunId, detail, StringComparison.Ordinal);
        Assert.Equal(Workers.Holding(100) + Workers.Holding(40), leg.GetProperty("space").GetProperty("copyBytes").GetInt64());
        Assert.All(new[] { own, orphan }, path => Assert.True(Directory.Exists(path), path));
    }

    /// <summary>A copy of the tree its legs work in, marked as a sync makes one, its build holding <paramref name="bytes"/>.</summary>
    private static string Copy(TempDirectory temp, VariantKey variant, int bytes)
    {
        var copy = LegCopies.PathOf(temp.Path, variant);

        Directory.CreateDirectory(Path.Combine(copy, HarnessLayout.DirectoryName));
        File.WriteAllText(
            Path.Combine(copy, HarnessLayout.DirectoryName, HarnessLayout.SyncedCopyMarkerName),
            """{"CreatedUtc":"2026-10-07T12:00:00Z","CreatedBy":"builder","Adopted":false,"Completed":true}""");
        File.WriteAllText(Written(Path.Combine(variant.DirectoryUnder(copy), "a.o")), new string('a', bytes));

        return copy;
    }

    /// <summary>The variant the one leg of <paramref name="config"/> builds on this machine.</summary>
    private static VariantKey Variant(HarnessFactory harness, HarnessConfig config)
        => VariantKey.For(config, config.Legs.Single().Value, harness.Platform.PlatformKey);

    /// <summary>
    /// Mutation workers in a test's tree, in its slot for them, removed once the test is done, with whatever a removal
    /// left aside.
    /// </summary>
    private sealed class Workers(TempDirectory temp) : IDisposable
    {
        /// <summary>The marker a sync leaves in a copy it made.</summary>
        private const string Marker = """{"CreatedUtc":"2026-10-07T12:00:00Z","CreatedBy":"builder","Adopted":false,"Completed":true}""";

        private readonly List<string> _made = [];

        /// <summary>What a worker made holding <paramref name="bytes"/> in its build comes to, its marker with it.</summary>
        public static long Holding(long bytes) => bytes + Marker.Length;

        /// <summary>
        /// Worker <paramref name="number"/> of <paramref name="variant"/> - or of its self-test - as a sync makes one, its
        /// build holding <paramref name="bytes"/>.
        /// </summary>
        public string Made(VariantKey variant, int number, int bytes, bool selfTest = false)
        {
            var worker = Track(MutationWorkers.Of(temp.Path, variant, selfTest).PathOf(number));

            Write(Path.Combine(worker, HarnessLayout.DirectoryName, HarnessLayout.SyncedCopyMarkerName), Marker);
            Write(Path.Combine(MutationWorkers.Of(temp.Path, variant, selfTest).BuildDirectoryOf(number), "a.o"), new string('o', bytes));

            return worker;
        }

        /// <summary>A directory under worker <paramref name="number"/>'s name that no sync made, holding four bytes.</summary>
        public string Unmarked(VariantKey variant, int number)
        {
            var worker = Track(MutationWorkers.PathOf(temp.Path, variant, number));

            Write(Path.Combine(worker, "notes.txt"), "mine");

            return worker;
        }

        /// <summary>Where a removal moves <paramref name="worker"/> aside before it removes it.</summary>
        public static string AsideOf(string worker) => Path.Combine(Path.GetDirectoryName(worker)!, "." + Path.GetFileName(worker) + ".removing");

        /// <summary>What an earlier removal of worker <paramref name="number"/> left aside, holding <paramref name="bytes"/>.</summary>
        public string Aside(VariantKey variant, int number, int bytes) => Aside(temp.Path, variant, number, bytes);

        /// <summary>
        /// What an earlier removal left aside of worker <paramref name="number"/> of another tree beside this one, in that
        /// tree's own slot, whose name starts as this tree's does and goes on.
        /// </summary>
        public string AnotherTreesAside(VariantKey variant, int number, int bytes) => Aside(temp.Path + "x", variant, number, bytes);

        private string Aside(string tree, VariantKey variant, int number, int bytes)
        {
            var aside = Track(AsideOf(MutationWorkers.PathOf(tree, variant, number)));

            Write(Path.Combine(aside, "left.o"), new string('l', bytes));

            return aside;
        }

        public void Dispose()
        {
            foreach (var path in _made)
            {
                SyncKit.DeleteIfPresent(path);
                SyncKit.DeleteIfPresent(AsideOf(path));
                File.Delete(path + MutationWorkers.ClaimSuffix);
            }
        }

        private string Track(string path)
        {
            _made.Add(path);
            return path;
        }

        private static void Write(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
        }
    }

    private static HarnessConfig OneLocalLeg(HarnessFactory harness) => new()
    {
        BuildConfigs = { ["debug"] = new BuildConfiguration() },
        Legs = { ["native"] = HostDoubles.Leg(harness.Platform.PlatformKey, harness.Platform.Processor) },
    };

    /// <summary>
    /// A host that never says how a leg's clean finished skips that leg, and every other leg still has its line:
    /// the first leg to fail once ended the command, and the legs after it were never said at all.
    /// </summary>
    [Fact]
    public async Task AHostThatNeverAnswers_SkipsEachOfItsLegs_AndEveryLegHasItsLine()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = OneHostLeg();
        config.BuildConfigs["release"] = new BuildConfiguration();
        config.Legs["arm-release"] = new LegConfig { Os = "linux", Processor = "arm64", Config = "release", Ssh = HostName };

        // The connection ends before the agent says how the command finished.
        var hosts = new ScriptedHostCommands((_, _) => HostResults.Ok(string.Empty));

        var (outcome, legs) = await CleanEveryLegAsync(temp, harness, config, OnTheHost(), hosts: hosts);

        Assert.Equal(["arm", "arm-release"], legs.Select(leg => leg.GetProperty("leg").GetString()).Order(StringComparer.Ordinal));
        Assert.All(legs, leg => Assert.Equal("skipped-unavailable", leg.GetProperty("verdict").GetString()));
        Assert.NotEqual(HarnessExit.Success, outcome.ExitCode);
    }

    private static HarnessConfig OneHostLeg() => new()
    {
        BuildConfigs = { ["debug"] = new BuildConfiguration() },
        Hosts = new HostsConfig { Ssh = { [HostName] = new SshHostConfig { RepositoryPath = HostTree } } },
        Legs = { ["arm"] = new LegConfig { Os = "linux", Processor = "arm64", Config = "debug", Ssh = HostName } },
    };

    /// <summary>This machine as it is, and the ssh host as a Linux arm64 machine that answers.</summary>
    private static RecordingInspector OnTheHost() => new(host => host.Kind == HostKind.Local
        ? new HostReport { Host = host, Os = new HarnessFactory().Platform.PlatformKey, Processor = new HarnessFactory().Platform.Processor }
        : new HostReport
        {
            Host = host,
            Os = "linux",
            Processor = "arm64",
            Session = new HostSession(new HostConnection { Host = host, Address = "192.0.2.10" }, ".dotnet/tools/dssharness"),
        });

    /// <summary>The build directory the one leg of <paramref name="config"/> has on this machine.</summary>
    private static string BuildDirectory(TempDirectory temp, HarnessFactory harness, HarnessConfig config)
        => VariantKey.For(config, config.Legs.Single().Value, harness.Platform.PlatformKey).DirectoryUnder(temp.Path);

    /// <summary><paramref name="path"/>, with the directory it goes in made.</summary>
    private static string Written(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        return path;
    }

    /// <summary>What the host answers for the leg: its ledger, with what it removed and the room left there.</summary>
    private static string HostLedger() => """
        {
          "exitCode": 0,
          "legs": [
            {
              "leg": "arm",
              "verdict": "passed",
              "detail": "removed 8 GiB from '/home/pi/repo/build/arm64-none-debug'; 30 GiB free of 48 GiB on '/'",
              "durationSeconds": 1.5,
              "commandSeconds": 0,
              "space": {
                "directory": "/home/pi/repo/build/arm64-none-debug",
                "buildBytes": 8589934592,
                "removed": true,
                "disk": { "freeBytes": 32212254720, "totalBytes": 51539607552, "filesystem": "/" }
              }
            }
          ]
        }
        """;

    /// <summary>Runs clean over <paramref name="config"/> with --json, and returns how it ended and its one leg's line.</summary>
    private static async Task<(CommandOutcome Outcome, JsonElement Leg)> CleanAsync(
        TempDirectory temp,
        HarnessFactory harness,
        HarnessConfig config,
        RecordingInspector? inspector = null,
        RunLock? runLock = null,
        ScriptedHostCommands? hosts = null,
        bool dryRun = false,
        bool copyThere = true,
        ISyncTransportFactory? transports = null,
        IReadOnlyList<string>? legs = null,
        IFileSystem? fileSystem = null,
        IRepositoryTrees? trees = null,
        bool formerWorkers = false,
        string? mainCheckout = null,
        CancellationToken? cancellationToken = null,
        HostId? here = null,
        bool goneCopies = false,
        IHostCopyRemover? hostCopies = null,
        TimeProvider? clock = null)
    {
        var (outcome, cleaned) = await CleanEveryLegAsync(
            temp, harness, config, inspector, runLock, hosts, dryRun, copyThere, transports, legs, fileSystem, trees, formerWorkers, mainCheckout, cancellationToken, here, goneCopies, hostCopies, clock);

        return (outcome, Assert.Single(cleaned));
    }

    /// <summary>Cleans every leg of <paramref name="config"/>, and returns the outcome and each leg's line.</summary>
    private static async Task<(CommandOutcome Outcome, IReadOnlyList<JsonElement> Legs)> CleanEveryLegAsync(
        TempDirectory temp,
        HarnessFactory harness,
        HarnessConfig config,
        RecordingInspector? inspector = null,
        RunLock? runLock = null,
        ScriptedHostCommands? hosts = null,
        bool dryRun = false,
        bool copyThere = true,
        ISyncTransportFactory? transports = null,
        IReadOnlyList<string>? legs = null,
        IFileSystem? fileSystem = null,
        IRepositoryTrees? trees = null,
        bool formerWorkers = false,
        string? mainCheckout = null,
        CancellationToken? cancellationToken = null,
        HostId? here = null,
        bool goneCopies = false,
        IHostCopyRemover? hostCopies = null,
        TimeProvider? clock = null)
    {
        var service = Service(temp, harness, config, inspector, runLock, hosts, copyThere, transports, fileSystem, trees, mainCheckout, hostCopies, clock);

        var outcome = await service.RunAsync(
            new CleanRequest(temp.Path, legs, dryRun, Json: true, here) { FormerWorkers = formerWorkers, GoneCopies = goneCopies },
            cancellationToken ?? TestContext.Current.CancellationToken);

        using var document = JsonDocument.Parse(Assert.Single(outcome.Data));

        return (outcome, [.. document.RootElement.GetProperty("legs").EnumerateArray().Select(leg => leg.Clone())]);
    }

    /// <summary>The service as the command builds it, over <paramref name="config"/> in <paramref name="temp"/>.</summary>
    private static CleanService Service(
        TempDirectory temp,
        HarnessFactory harness,
        HarnessConfig config,
        RecordingInspector? inspector = null,
        RunLock? runLock = null,
        ScriptedHostCommands? hosts = null,
        bool copyThere = true,
        ISyncTransportFactory? transports = null,
        IFileSystem? fileSystem = null,
        IRepositoryTrees? trees = null,
        string? mainCheckout = null,
        IHostCopyRemover? hostCopies = null,
        TimeProvider? clock = null)
    {
        var loader = HostDoubles.Loader(config, temp.Path, mainCheckout);

        if (transports is null)
        {
            var transport = Substitute.For<ISyncTransport>();
            transport.RootExistsAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(copyThere);
            transport.ListCopiesAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Array.Empty<HostCopyFound>());
            transport.RemoveWorkersAsync(Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(WorkersRemoval.None);
            transport.ReadMarkerAsync(Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(new CopyMarkerRead(CopyOrigin.Made));
            transports = Substitute.For<ISyncTransportFactory>();
            transports.For(Arg.Any<HostReport>()).Returns(transport);
        }

        return new CleanService(
            loader,
            new LegsService(loader, inspector ?? new RecordingInspector(host => new HostReport
            {
                Host = host,
                Os = harness.Platform.PlatformKey,
                Processor = harness.Platform.Processor,
            }), new KnownTrees(), harness.Platform, harness.Output),
            runLock ?? new RunLock(harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord),
            transports,
            new RemoteLegRunner(hosts ?? new ScriptedHostCommands((_, command) => throw HostResults.Unexpected(command)), harness.Output, clock: clock),
            new LegExecutor(harness.Platform, harness.Output),
            SyncKit.Service(harness, loader),
            SyncKit.Transport(harness, fileSystem),
            harness.Identity,
            fileSystem ?? harness.FileSystem,
            harness.Platform,
            harness.Output,
            trees ?? new KnownTrees(),
            hostCopies ?? new NoHostCopies());
    }
}
