using System.Text.Json;
using System.Text.Json.Serialization;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Output;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;
using DssHarness.Core.Sync;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>
/// Each record a released build reads, as this build writes it, read by that release's own shape of it - strictly, as that
/// release reads every record, refusing a member it does not know - so two releases side by side on one machine keep
/// reading each other's records. What this build learnt to record since - the system a process runs on, the place a tree
/// lies on Windows - stands beside the record (<see cref="BesideRecord"/>), and a record with nothing beside it reads as
/// untold.
/// </summary>
public sealed class ReleasedRecordsTests
{
    /// <summary>
    /// The lock a run takes is read by 0.7.2's shape of the lock file, its holder's system beside it; with nothing beside
    /// it, untold.
    /// </summary>
    [Fact]
    public async Task TheRunLock_ReadsAsTheReleaseBeforeWroteIt_ItsHoldersSystemBesideIt()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var runLock = new RunLock(factory.FileSystem, factory.Output, factory.Identity, factory.HostCopyRecord);
        var attempt = await runLock.TryAcquireAsync(
            layout,
            new LockRequest { Host = "local", Tree = "/repo", Scope = LockScope.TreeExclusive, RunId = RunId.New(), Command = "build" },
            TestContext.Current.CancellationToken);

        await using (HeldLock.Of(attempt))
        {
            var holder = Assert.Single(ReadBy072<List<LockEntryOf072>>(layout.LockFile)).Holder;

            Assert.Equal(Environment.ProcessId, holder.ProcessId);
            Assert.Equal(factory.Identity.CurrentSystem, SystemBeside(factory, layout.LockFile, holder.Machine, holder.ProcessId, holder.ProcessStamp));

            File.Delete(RecordedSystems.FileOf(layout.LockFile));
            Assert.Null(SystemBeside(factory, layout.LockFile, holder.Machine, holder.ProcessId, holder.ProcessStamp));
        }
    }

    /// <summary>
    /// A hold on a host's copy, kept in this machine's record of such holds, is written as well where 0.7.2 looks for it - the
    /// repository's own lock file, in 0.7.2's shape - and given back from both; and a hold 0.7.2 keeps on a copy there is
    /// honoured, so neither build takes a copy the other holds.
    /// </summary>
    [Fact]
    public async Task AHoldOnAHostsCopy_IsWrittenWhereTheReleaseBeforeLooks_AndOneItKeepsIsHonoured()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var factory = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var machine = Path.Combine(state.Path, "host-copy-locks.json");
        var runLock = new RunLock(factory.FileSystem, factory.Output, factory.Identity, () => machine);
        var copy = new LockRequest { Host = "ssh pi", Tree = "~/src/app", Scope = LockScope.TreeExclusive, RunId = RunId.New(), Command = "build" };
        var attempt = await runLock.TryAcquireAsync(layout, copy, TestContext.Current.CancellationToken);

        await using (HeldLock.Of(attempt))
        {
            var held = Assert.Single(ReadBy072<List<LockEntryOf072>>(layout.LockFile));

            Assert.Equal(("ssh pi", "~/src/app", copy.RunId.Value), (held.Host, held.Tree, held.Holder.RunId));
            Assert.Single(ReadBy072<List<LockEntryOf072>>(machine));
        }

        Assert.Empty(ReadBy072<List<LockEntryOf072>>(layout.LockFile));
        Assert.Empty(ReadBy072<List<LockEntryOf072>>(machine));

        // A hold 0.7.2 took on the copy, in the repository's own file alone, by a process that stands.
        File.WriteAllText(
            layout.LockFile,
            JsonSerializer.Serialize(new[] { new LockEntryOf072("ssh pi", "~/src/app", LockScope.TreeExclusive, new LockHolderOf072(factory.Identity.CurrentMachine, Environment.ProcessId, "20261219-101500-1a2b3c4d", DateTimeOffset.UtcNow, "build", factory.Identity.Current)) }, JsonStateFile.Options));

        var refused = await runLock.TryAcquireAsync(layout, copy with { RunId = RunId.New() }, TestContext.Current.CancellationToken);

        Assert.Null(refused.Handle);
        Assert.Equal("20261219-101500-1a2b3c4d", refused.Holder?.Holder.RunId);
        Assert.Empty(ReadBy072<List<LockEntryOf072>>(machine));

        // Asked who holds it, or what is in its way, the hold 0.7.2 keeps is named as well.
        Assert.NotNull(runLock.HeldBy(layout, copy with { RunId = RunId.New() }));
        Assert.Equal("20261219-101500-1a2b3c4d", Assert.Single(runLock.Holders(layout, [copy with { RunId = RunId.New() }])).Entry.Holder.RunId);
    }

    /// <summary>
    /// What the repository's own lock file has to say of its change inside the change of this machine's record of holds on
    /// hosts' copies - a dead run's hold reclaimed there - is said once both are let go, never while the record or its claim
    /// is held: said while held, a console that blocks would hold every process of both systems that changes the record.
    /// </summary>
    [Fact]
    public async Task WhatTheRepositorysLockFileSays_InsideTheRecordOfHolds_IsSaidOnceBothAreLetGo()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var factory = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var machine = Path.Combine(state.Path, "host-copy-locks.json");
        var claim = SystemsClaim.Of(machine);
        var said = new List<(string Line, bool ClaimHeld)>();
        var output = Substitute.For<IHarnessOutput>();
        output.When(o => o.Info(RunLock.CommandName, Arg.Any<string>()))
            .Do(call => said.Add((call.ArgAt<string>(1), File.Exists(claim))));
        var runLock = new RunLock(factory.FileSystem, output, factory.Identity, () => machine);
        var copy = new LockRequest { Host = "ssh pi", Tree = "~/src/app", Scope = LockScope.TreeExclusive, RunId = RunId.New(), Command = "build" };

        Directory.CreateDirectory(Path.GetDirectoryName(layout.LockFile)!);
        File.WriteAllText(
            layout.LockFile,
            JsonSerializer.Serialize(new[] { new LockEntryOf072("ssh pi", "~/src/app", LockScope.TreeExclusive, new LockHolderOf072(factory.Identity.CurrentMachine, int.MaxValue - 11, "20261219-101500-1a2b3c4d", DateTimeOffset.UtcNow, "build", "never-started")) }, JsonStateFile.Options));

        var attempt = await runLock.TryAcquireAsync(layout, copy, TestContext.Current.CancellationToken);

        await using (HeldLock.Of(attempt))
        {
            var line = Assert.Single(said);

            Assert.Contains("20261219-101500-1a2b3c4d", line.Line, StringComparison.Ordinal);
            Assert.False(line.ClaimHeld);
        }
    }

    /// <summary>
    /// A take refused by a live holder writes nothing, so it says nothing of what it would have reclaimed: a dead run's hold
    /// it passed on the way stays in the file, never said taken back, as the file it was never written to still holds it.
    /// </summary>
    [Fact]
    public async Task ATakeRefused_SaysNothingOfAHoldItWouldHaveReclaimed()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var output = Substitute.For<IHarnessOutput>();
        var runLock = new RunLock(factory.FileSystem, output, factory.Identity, factory.HostCopyRecord);
        var copy = new LockRequest { Host = "ssh pi", Tree = "~/src/app", Scope = LockScope.TreeExclusive, RunId = RunId.New(), Command = "build" };

        Directory.CreateDirectory(Path.GetDirectoryName(layout.LockFile)!);
        File.WriteAllText(
            layout.LockFile,
            JsonSerializer.Serialize(
                new[]
                {
                    new LockEntryOf072("ssh pi", "~/src/app", LockScope.TreeExclusive, new LockHolderOf072(factory.Identity.CurrentMachine, int.MaxValue - 11, "20261219-101500-deaddead", DateTimeOffset.UtcNow, "build", "never-started")),
                    new LockEntryOf072("ssh pi", "~/src/app", LockScope.TreeExclusive, new LockHolderOf072(factory.Identity.CurrentMachine, Environment.ProcessId, "20261219-101500-1a2b3c4d", DateTimeOffset.UtcNow, "build", factory.Identity.Current)),
                },
                JsonStateFile.Options));

        var refused = await runLock.TryAcquireAsync(layout, copy, TestContext.Current.CancellationToken);

        Assert.Null(refused.Handle);
        Assert.Equal(2, ReadBy072<List<LockEntryOf072>>(layout.LockFile).Count);
        output.DidNotReceive().Info(Arg.Any<string>(), Arg.Any<string>());
        output.DidNotReceive().Warn(Arg.Any<string>(), Arg.Any<string>());
    }

    /// <summary>
    /// The files kept beside the run lock and a host copy's marker - records in a tree's harness directory itself, whose files
    /// 0.7.2's managed block ignores by name - lie in its sync pieces directory, which that block ignores whole, which nothing
    /// links elsewhere - never the runs directory, which a user keeps on another disk through a link two checkouts may share -
    /// and which is the tool's own state, so no sync carries them and no digest of a tree counts them; the file kept beside any
    /// other record lies beside it.
    /// </summary>
    [Fact]
    public void TheFilesBesideTheLockAndTheMarker_LieInTheSyncPiecesDirectory_AndEveryOtherBesideItsRecord()
    {
        var tree = Path.Combine(Path.GetTempPath(), "tree");
        var harness = Path.Combine(tree, HarnessLayout.DirectoryName);
        var runs = Path.Combine(harness, HarnessLayout.SyncPiecesDirectoryName);
        var owner = Path.Combine(tree, HarnessLayout.OrchestratorsDirectoryName, "o1.owner.json");
        var copies = Path.Combine(harness, HarnessLayout.HostCopiesDirectoryName, "copies.json");

        Assert.Equal(
            [
                Path.Combine(runs, "lock.json.systems"),
                Path.Combine(runs, "synced-copy.json.origin"),
                owner + ".systems",
                copies + ".places",
                "lock.json.systems",
            ],
            [
                RecordedSystems.FileOf(Path.Combine(harness, HarnessLayout.LockFileName)),
                BesideRecord.FileOf(Path.Combine(harness, HarnessLayout.SyncedCopyMarkerName), LocalSyncTransport.OriginKind),
                RecordedSystems.FileOf(owner),
                BesideRecord.FileOf(copies, HostCopyRecord.PlacesKind),
                RecordedSystems.FileOf(HarnessLayout.LockFileName),
            ]);
        Assert.Contains(HarnessLayout.SyncPiecesDirectoryRelative, HarnessLayout.StatePaths(".worktrees"));
        Assert.Equal([HarnessLayout.LockFileName, HarnessLayout.SyncedCopyMarkerName], HarnessLayout.StateFileNames);
    }

    /// <summary>
    /// A log directory's owner is read by 0.7.2's shape of it, and this build reads its system from beside it; with nothing
    /// beside it, untold.
    /// </summary>
    [Fact]
    public async Task ALogsOwner_ReadsAsTheReleaseBeforeWroteIt_ItsSystemBesideIt()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var logs = Path.Combine(temp.Path, "logs");
        var ownership = new LogOwnership(factory.FileSystem, factory.Output, factory.Identity);

        await ownership.ClaimAsync(logs, RunId.New(), cancellationToken: TestContext.Current.CancellationToken);

        var file = LogOwnership.OwnerFile(logs);
        var owner = ReadBy072<LogOwnerOf072>(file);

        Assert.Equal(Environment.ProcessId, owner.ProcessId);
        Assert.Equal(factory.Identity.CurrentSystem, ownership.Owner(logs)?.System);

        File.Delete(RecordedSystems.FileOf(file));
        Assert.Null(ownership.Owner(logs)?.System);
        Assert.Equal(Environment.ProcessId, ownership.Owner(logs)?.ProcessId);
    }

    /// <summary>
    /// A log directory's owner whose systems file beside it does not read is refused naming that file as the one beside the
    /// owner file, with what removing it does - never as the owner file, whose remedy is not its own.
    /// </summary>
    [Fact]
    public async Task ALogsOwnersSystemsFile_ThatDoesNotRead_IsRefusedNamingItself()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var logs = Path.Combine(temp.Path, "logs");
        var ownership = new LogOwnership(factory.FileSystem, factory.Output, factory.Identity);

        await ownership.ClaimAsync(logs, RunId.New(), cancellationToken: TestContext.Current.CancellationToken);

        var file = LogOwnership.OwnerFile(logs);
        File.WriteAllText(RecordedSystems.FileOf(file), "not json");

        var refused = Assert.Throws<HarnessException>(() => ownership.Owner(logs));

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.StartsWith(
            $"The file beside the log owner file '{file}' that tells the system of its owner, '{RecordedSystems.FileOf(file)}', could not be read:",
            refused.Message,
            StringComparison.Ordinal);
        Assert.EndsWith(BesideRecord.Removing(RecordedSystems.Kind), refused.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A run's owner whose systems file beside it does not read is refused naming that file, with what removing it does -
    /// never as the owner file that does not read as one.
    /// </summary>
    [Fact]
    public void ARunsOwnersSystemsFile_ThatDoesNotRead_IsRefusedNamingItself()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var store = factory.OrchestrationStore;
        var file = Path.Combine(temp.Path, "owner.json");

        store.WriteOwner(file, OrchestrationStore.OwnerKind, new ProcessOwner(store, factory.Identity).Mine());
        File.WriteAllText(RecordedSystems.FileOf(file), "not json");

        var refused = Assert.Throws<HarnessException>(() => store.ReadOwner(file, OrchestrationStore.OwnerKind));

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.StartsWith($"'{RecordedSystems.FileOf(file)}', beside '{file}', does not read as this build writes it:", refused.Message, StringComparison.Ordinal);
        Assert.EndsWith(BesideRecord.Removing(RecordedSystems.Kind), refused.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A child's session record whose systems file beside it does not read is said naming that file, with what removing it
    /// does, and left with nothing it names ended - never said as the record, which reads.
    /// </summary>
    [Fact]
    public async Task AChildsSessionSystemsFile_ThatDoesNotRead_IsSaidNamingItself()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();

        factory.ChildSessions.For(temp.Path).Placed(Environment.ProcessId, "started", "program", group: false);

        var file = OrchestratorLayout.ChildFile(temp.Path, Environment.ProcessId);
        File.WriteAllText(RecordedSystems.FileOf(file), "not json");

        await factory.ChildSessions.SweepRemovingAsync(temp.Path, "the run", "sweep");

        Assert.Contains(
            $"sweep: WARN - '{RecordedSystems.FileOf(file)}', beside '{file}', does not read as this build writes it:",
            factory.StandardError.ToString(),
            StringComparison.Ordinal);
        Assert.Contains(
            $"{BesideRecord.Removing(RecordedSystems.Kind)} The record was left as it is, and nothing it names was ended.",
            factory.StandardError.ToString(),
            StringComparison.Ordinal);
        Assert.DoesNotContain($"'{file}' is {ChildSessions.RecordKind}", factory.StandardError.ToString(), StringComparison.Ordinal);
        Assert.True(File.Exists(file));
    }

    /// <summary>
    /// An agent's record whose file of its own changes kept beside it does not read is refused naming that file, with what
    /// removing it does - never opening with the agent's record not reading as one.
    /// </summary>
    [Fact]
    public async Task AnAgentsChangesKeptFile_ThatDoesNotRead_IsRefusedNamingItself()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("ag");
        var file = kit.Layout.AgentRecordFile("ag");
        var kept = BesideRecord.FileOf(file, OrchestrationStore.ChangesKeptKind);
        File.WriteAllText(kept, "not json");

        var refused = Assert.Throws<HarnessException>(() => kit.Record("ag"));

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.StartsWith($"'{kept}', beside '{file}', does not read as this build writes it:", refused.Message, StringComparison.Ordinal);
        Assert.EndsWith(BesideRecord.Removing(OrchestrationStore.ChangesKeptKind), refused.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A request to stop a run is read by 0.7.2's shape of it, its asker's system beside it; with nothing beside it, untold.
    /// The run's record of the stop it took holds the request in that shape too, its system never in it.
    /// </summary>
    [Fact]
    public void AStopRequest_ReadsAsTheReleaseBeforeWroteIt_ItsAskersSystemBesideIt()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var run = Path.Combine(temp.Path, "run");
        Directory.CreateDirectory(run);
        var stops = new RunStops(factory.FileSystem, factory.Identity, factory.Output, new LogOwnership(factory.FileSystem, factory.Output, factory.Identity));

        stops.Ask(run);

        var file = RunStops.FileOf(run);
        var asked = ReadBy072<RunStopRequestOf072>(file);

        Assert.Equal(Environment.ProcessId, asked.ProcessId);
        Assert.Equal(factory.Identity.CurrentSystem, SystemBeside(factory, file, asked.Machine, asked.ProcessId, asked.ProcessStamp));

        File.Delete(RecordedSystems.FileOf(file));
        Assert.Null(SystemBeside(factory, file, asked.Machine, asked.ProcessId, asked.ProcessStamp));

        Assert.NotNull(stops.Take(run, "stop"));
        Assert.Equal(asked, ReadBy072<RunStopTakenOf072>(RunStops.TakenFileOf(run)).Asked);
    }

    /// <summary>
    /// A run's owner is read by 0.7.2's shape of it, and this build reads its system from beside it; with nothing beside
    /// it, untold - and removed with the owner.
    /// </summary>
    [Fact]
    public void ARunsOwner_ReadsAsTheReleaseBeforeWroteIt_ItsSystemBesideIt()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var store = factory.OrchestrationStore;
        var file = Path.Combine(temp.Path, "owner.json");

        store.WriteOwner(file, OrchestrationStore.OwnerKind, new ProcessOwner(store, factory.Identity).Mine());

        Assert.Equal(Environment.ProcessId, ReadBy072<RunOwnerOf072>(file).ProcessId);
        Assert.Equal(factory.Identity.CurrentSystem, store.ReadOwner(file, OrchestrationStore.OwnerKind)?.System);

        File.Delete(RecordedSystems.FileOf(file));
        Assert.Null(store.ReadOwner(file, OrchestrationStore.OwnerKind)?.System);

        store.WriteOwner(file, OrchestrationStore.OwnerKind, new ProcessOwner(store, factory.Identity).Mine());
        store.RemoveOwner(file);
        Assert.False(File.Exists(RecordedSystems.FileOf(file)));
    }

    /// <summary>
    /// A child's session record is read by 0.7.2's shape of it, its owner's system beside it - kept, as every record of a
    /// process this build writes keeps it - and removed with the record once the child has ended.
    /// </summary>
    [Fact]
    public void AChildsSessionRecord_ReadsAsTheReleaseBeforeWroteIt_ItsOwnersSystemBesideIt()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var recorder = factory.ChildSessions.For(temp.Path);

        recorder.Placed(Environment.ProcessId, "started", "program", group: false);

        var file = OrchestratorLayout.ChildFile(temp.Path, Environment.ProcessId);
        var owner = ReadBy072<ChildSessionRecordOf072>(file).Owner;

        Assert.Equal(Environment.ProcessId, owner.ProcessId);
        Assert.Equal(factory.Identity.CurrentSystem, SystemBeside(factory, file, owner.Machine, owner.ProcessId, owner.Stamp));

        recorder.Ended();
        Assert.False(File.Exists(file));
        Assert.False(File.Exists(RecordedSystems.FileOf(file)));
    }

    /// <summary>
    /// The record of which hosts hold a copy of which worktree is read by 0.7.2's shape of it, each entry's place beside
    /// it; with nothing beside it, each entry's tree is named as the system that synced it spells it.
    /// </summary>
    [Fact]
    public void TheHostCopiesRecord_ReadsAsTheReleaseBeforeWroteIt_EachPlaceBesideIt()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var record = new HostCopyRecord(factory.FileSystem, StringComparison.Ordinal);
        var placed = new HostCopyEntry("feature", "ssh pi", "/home/dev/repo.worktree-feature", "/mnt/d/src/repo-feature") { Place = @"D:\src\repo-feature" };
        var file = HostCopyRecord.PathOf(layout);

        record.Claim(layout, placed);

        Assert.Equal(
            [new HostCopyEntryOf072(placed.Worktree, placed.Host, placed.Path, placed.Tree)],
            ReadBy072<HostCopiesOf072>(file).Copies);
        Assert.Equal([placed], record.All(layout));

        File.Delete(BesideRecord.FileOf(file, HostCopyRecord.PlacesKind));
        Assert.Equal([placed with { Place = null }], record.All(layout));
    }

    /// <summary>
    /// A host copy's marker is read by 0.7.2's shape of it - a host an older client brings back to that release reads it -
    /// its tree's machine and place beside it; with nothing beside it, or beside a marker an earlier build rewrote, untold,
    /// and the copy's listing says the tree alone.
    /// </summary>
    [Fact]
    public async Task AHostCopysMarker_ReadsAsTheReleaseBeforeWroteIt_ItsTreesMachineAndPlaceBesideIt()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();
        var transport = SyncKit.Transport(harness);
        var copy = temp.Combine("copy");
        var copied = new CopiedFrom("/mnt/d/work/repo", "a-machine", @"D:\work\repo");
        var marker = Path.Combine(copy, HarnessLayout.DirectoryName, LocalSyncTransport.MarkerFileName);

        await transport.MarkFinishedAsync(copy, new CopyReading("20261219-101500-1a2b3c4d", null, 0), copied, cancellationToken);

        Assert.Equal(
            new SyncedCopyMarkerOf072("ignored", "ignored", Adopted: false, Completed: true, ReadBy: "20261219-101500-1a2b3c4d", UncommittedChanges: 0, Tree: copied.Tree),
            ReadBy072<SyncedCopyMarkerOf072>(marker, MarkerOf072) with { CreatedUtc = "ignored", CreatedBy = "ignored" });
        Assert.Equal(copied, (await transport.InspectAsync(copy, cancellationToken: cancellationToken)).From);

        // An earlier build rewrites the marker as it reads it, leaving what stands beside it: that names another marker.
        File.WriteAllText(marker, File.ReadAllText(marker).Replace("20261219-101500-1a2b3c4d", "20261219-111500-5e6f7a8b", StringComparison.Ordinal));
        Assert.Equal(copied with { Machine = null, Place = null }, (await transport.InspectAsync(copy, cancellationToken: cancellationToken)).From);

        await transport.MarkFinishedAsync(copy, new CopyReading("20261219-121500-9c0d1e2f", null, 0), copied, cancellationToken);
        File.Delete(BesideRecord.FileOf(marker, LocalSyncTransport.OriginKind));
        Assert.Equal(copied with { Machine = null, Place = null }, (await transport.InspectAsync(copy, cancellationToken: cancellationToken)).From);
    }

    /// <summary>
    /// An agent's record is read by 0.7.2's shape of it - a release that lists the agent as unreadable over a member it does
    /// not know - whether its own changes are kept beside it; with nothing beside it, or beside a record an earlier build
    /// rewrote, not said.
    /// </summary>
    [Fact]
    public async Task AnAgentsRecord_ReadsAsTheReleaseBeforeWroteIt_ItsOwnChangesKeptBesideIt()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("ag");
        var file = kit.Layout.AgentRecordFile("ag");

        Assert.Equal("ag", ReadBy072<AgentRecordOf072>(file).Name);
        Assert.True(kit.Record("ag").ChangesKept);

        // An earlier build rewrites the record as it reads it, leaving what stands beside it: that names another record.
        File.WriteAllText(file, File.ReadAllText(file).Replace("\"model\": \"model-b\"", "\"model\": \"model-c\"", StringComparison.Ordinal));
        Assert.Null(kit.Record("ag").ChangesKept);

        kit.Harness.OrchestrationStore.WriteAgent(kit.Layout, kit.Record("ag") with { ChangesKept = true });
        Assert.True(kit.Record("ag").ChangesKept);

        File.Delete(BesideRecord.FileOf(file, OrchestrationStore.ChangesKeptKind));
        Assert.Null(kit.Record("ag").ChangesKept);
        Assert.Equal("ag", ReadBy072<AgentRecordOf072>(file).Name);
    }

    /// <summary>
    /// A fold, a refresh or a seed 0.7.2 runs by hand on an agent this build made leaves the agent's record as it was and
    /// rewrites its seed, recording nothing of what it took: the agent's own changes are then no longer said kept, and this
    /// build's next write of the seed does not say them kept again. This build's own write of the seed keeps them said kept.
    /// </summary>
    [Fact]
    public async Task AnAgentsOwnChangesKept_AreUnsaid_OnceTheReleaseBeforeRewritesItsSeed()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("ag");
        var store = kit.Harness.OrchestrationStore;
        var seedFile = kit.Layout.SeedFile("ag");
        var seed = store.ReadSeed(kit.Layout, "ag")!;

        store.WriteSeed(kit.Layout, "ag", seed with { SeededAt = seed.SeededAt.AddMinutes(1) });
        Assert.True(kit.Record("ag").ChangesKept);

        // 0.7.2 writes the seed as its store writes every record, in its own shape, and leaves the agent's record as it was.
        var record = File.ReadAllText(kit.Layout.AgentRecordFile("ag"));
        var of072 = ReadBy072<SeedRecordOf072>(seedFile);
        using (var written = File.Create(seedFile))
        {
            JsonStateFile.Encode(written, of072 with { SeededAt = of072.SeededAt.AddMinutes(2) });
        }

        Assert.Equal(record, File.ReadAllText(kit.Layout.AgentRecordFile("ag")));
        Assert.Null(kit.Record("ag").ChangesKept);

        store.WriteSeed(kit.Layout, "ag", store.ReadSeed(kit.Layout, "ag")!);
        Assert.Null(kit.Record("ag").ChangesKept);
    }

    /// <summary>
    /// The mark of an orchestrator's deletion begun stands beside its record, named as every file kept beside a record is -
    /// by the record and what it holds - so no listing of a release meets it, and the folder it alone is left in stands empty.
    /// </summary>
    [Fact]
    public async Task TheMarkOfADeletionBegun_IsNamedAsEveryFileBesideARecordIs()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var record = kit.Harness.OrchestrationStore.ReadOrchestrator(kit.Layout)!;

        kit.Harness.OrchestrationStore.MarkDeleting(kit.Layout, record, deleteEvidence: false);

        Assert.Equal(BesideRecord.FileOf(kit.Layout.RecordFile, OrchestratorLayout.DeletionKind), kit.Layout.DeletionMarkFile);
        Assert.True(File.Exists(kit.Layout.DeletionMarkFile));
        Assert.NotNull(kit.Harness.OrchestrationStore.DeletionMark(kit.Layout, record));
    }

    /// <summary>
    /// What a hand-made orchestrator and its agents keep - the orchestrator's record, an agent's seed, the rows its folds
    /// applied, and each line of their logs, appended - is read by 0.7.2's shape of each, strictly, as that release reads it.
    /// </summary>
    [Fact]
    public async Task AHandMadeOrchestratorsRecords_ReadAsTheReleaseBeforeWroteThem()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        await kit.CreateAgentAsync("ag");
        var row = new DssHarness.Core.Anchors.AnchorRowDeclaration("D-AREA-TOPIC-ONE", "closed", $"{DssHarness.Core.Anchors.AnchorStatus.ClosedMark} closed", "work", "refs");

        kit.Harness.OrchestrationStore.WriteAppliedRows(kit.Layout, "ag", new AppliedRowsRecord { Rows = [row] });

        Assert.Equal(kit.Layout.Name, ReadBy072<OrchestratorRecordOf072>(kit.Layout.RecordFile).Name);
        Assert.False(ReadBy072<SeedRecordOf072>(kit.Layout.SeedFile("ag")).Empty);
        Assert.Equal(
            [new AnchorRowOf072(row.Id, row.Status, row.Trigger, row.ClosingWork, row.CrossRefs)],
            ReadBy072<AppliedRowsOf072>(kit.Layout.AppliedRowsFile("ag")).Rows);

        foreach (var subject in new[] { kit.Layout.Name, "ag" })
        {
            var lines = File.ReadAllText(kit.Layout.LogFile(subject)).Split('\n');

            // Each line whole, the last ended, as 0.7.2 reads each: none it would refuse.
            Assert.Equal(string.Empty, lines[^1]);
            Assert.All(lines[..^1], line => Assert.Equal(0, JsonSerializer.Deserialize<OrchestrationEventOf072>(line, JsonStateFile.LineOptions)!.ExitCode));
        }
    }

    /// <summary>A launch's git work record keeps the system its process runs on, as every record of a process this build writes does.</summary>
    [Fact]
    public void AGitWorkRecord_KeepsItsProcesssSystem()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var file = Path.Combine(temp.Path, "git-work.json");

        new GitWorkRecords(factory.FileSystem, factory.Identity, file).Record([], writes: null);

        var mine = Assert.Single(JsonSerializer.Deserialize<GitWorkRecordFile>(File.ReadAllText(file), JsonStateFile.Options)!.Records);

        Assert.Equal(Environment.ProcessId, mine.ProcessId);
        Assert.Equal(factory.Identity.CurrentSystem, mine.System);
    }

    /// <summary><paramref name="file"/>, read strictly as a release reads it: refused where it holds a member <typeparamref name="T"/> does not know.</summary>
    internal static T ReadBy072<T>(string file, JsonSerializerOptions? options = null)
        => JsonSerializer.Deserialize<T>(File.ReadAllText(file), options ?? JsonStateFile.Options)
            ?? throw new InvalidOperationException($"'{file}' holds null.");

    /// <summary>How 0.7.2 reads a host copy's marker: its members by their own names, refusing one it does not know.</summary>
    private static readonly JsonSerializerOptions MarkerOf072 = new() { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };

    /// <summary>
    /// The file beside a record telling its processes' systems is indexed once as it is read: each of many processes is told
    /// its system by one lookup, its process id read once, never the whole file scanned over again for each - a reader of a
    /// record of many holders read each holder's id once for every process the file told before it.
    /// </summary>
    [Fact]
    public void TheSystemsBesideARecord_TellEachProcessByOneLookup()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var record = temp.Combine("owners.json");
        var processes = Enumerable.Range(1, 200).Select(id => new Counted("pc", id, $"stamp-{id}", $"system-{id % 3}")).ToList();

        RecordedSystems.Write(factory.FileSystem, record, processes, () => { }, CancellationToken.None);

        var told = RecordedSystems.Read(factory.FileSystem, record);

        processes.ForEach(process => process.IdReads = 0);

        Assert.Equal(processes.Select(process => process.System), processes.Select(told.Of));
        Assert.Equal(processes.Count, processes.Sum(process => process.IdReads));
    }

    /// <summary>
    /// A record that cannot be written, with none standing there, leaves nothing beside it: the file written before it is taken
    /// back, and the record's own failure raised as it came, where its file was written first and left for nobody to remove.
    /// Where an earlier record stands, the file beside it stays, for that record is still there to stand beside. And where
    /// the file cannot be taken back, which file and why is said after the record's own failure, never in its place, and the
    /// two are one file failure still. Red where what was left is raised as a second failure, whose words name no file and
    /// which whoever answers the record's own failure no longer answers.
    /// </summary>
    /// <param name="stands">Whether a record of an earlier write stands there.</param>
    /// <param name="removable">Whether the file beside the record can be removed.</param>
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void ARecordThatCannotBeWritten_LeavesNothingBesideIt_UnlessOneStandsThere(bool stands, bool removable)
    {
        const string Held = "Another program holds the file.";
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var record = temp.Combine("kept.owner.json");
        var unwritten = new IOException("There is not enough space on the disk.");
        var files = new BesideKept(factory.FileSystem, RecordedSystems.FileOf(record), removable ? null : new IOException(Held));

        if (stands)
        {
            File.WriteAllText(record, "{}");
        }

        var raised = Assert.ThrowsAny<Exception>(() => RecordedSystems.Write(
            files, record, [new Counted("pc", 1, "stamp", "system")], () => throw unwritten, CancellationToken.None));

        if (removable)
        {
            Assert.Same(unwritten, raised);
        }
        else
        {
            Assert.Equal(
                $"{unwritten.Message} Then, met beside it: '{RecordedSystems.FileOf(record)}', written to stand beside '{record}', could not be removed: {Held}",
                raised.Message);
            Assert.True(KnownCauses.FileFailure(raised), $"a file failure whose file beside it was left came as {raised.GetType()}, no file failure");
        }

        Assert.Equal(stands || !removable, File.Exists(RecordedSystems.FileOf(record)));
    }

    /// <summary>
    /// A record whose write a stop ends, its file beside it not to be taken back, ends as the stop it is, on the same token,
    /// carrying which file it left and why. Red where the two are raised together, which no reader takes for a stop.
    /// </summary>
    [Fact]
    public async Task ARecordWhoseWriteAStopEnds_StaysAStop_SayingWhatItLeftBesideIt()
    {
        using var temp = new TempDirectory();
        using var stop = new CancellationTokenSource();
        await stop.CancelAsync();
        var factory = new HarnessFactory();
        var record = temp.Combine("kept.owner.json");
        var files = new BesideKept(factory.FileSystem, RecordedSystems.FileOf(record), new IOException("Another program holds the file."));

        var raised = Assert.Throws<StoppedLeavingException>(() => RecordedSystems.Write(
            files, record, [new Counted("pc", 1, "stamp", "system")], () => throw new OperationCanceledException(stop.Token), CancellationToken.None));

        Assert.True(KnownCauses.Stop(raised), "a stop that left a file beside a record is read as no stop");
        Assert.Equal(stop.Token, raised.CancellationToken);
        Assert.Equal($"'{RecordedSystems.FileOf(record)}', written to stand beside '{record}', could not be removed: Another program holds the file", raised.Left);
    }

    /// <summary>
    /// A record that cannot be written, at a place nothing can be told of when its file beside it is to be taken back, says
    /// its own failure first, then the place, which is carried on for whoever reads what was raised; the file beside it
    /// stays, for whether a record stands there was never told. Red where the place is raised in the failure's stead.
    /// </summary>
    [Fact]
    public void ARecordThatCannotBeWritten_WhoseStandingIsUntold_SaysItsOwnFailureFirst_AndCarriesThePlace()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var record = temp.Combine("kept.owner.json");
        var unwritten = new IOException("There is not enough space on the disk.");
        var untold = new UntoldPathException(record, temp.Path, "is a directory this process may not look in");
        var files = new LegRunServiceTests.RecordUntold(factory.FileSystem, record, untold);
        files.Arm(stays: true);

        var raised = Assert.Throws<HarnessException>(() => RecordedSystems.Write(
            files, record, [new Counted("pc", 1, "stamp", "system")], () => throw unwritten, CancellationToken.None));

        Assert.StartsWith($"{unwritten.Message} Then, met beside it: ", raised.Message, StringComparison.Ordinal);
        Assert.Same(untold, raised.Untold);
        Assert.True(File.Exists(RecordedSystems.FileOf(record)), "a file was removed beside a record nothing told the standing of");
    }

    /// <summary>The file system, but the removal of <paramref name="beside"/> meets <paramref name="held"/>, where one is given.</summary>
    internal sealed class BesideKept(IFileSystem inner, string beside, Exception? held) : PassThroughFileSystem(inner)
    {
        public override void DeleteFile(string path)
        {
            if (held is not null && string.Equals(path, beside, StringComparison.Ordinal))
            {
                throw held;
            }

            base.DeleteFile(path);
        }
    }

    /// <summary>
    /// What a file beside a record holds - a record of copies' places among them, each entry's place looked up by the entry it
    /// names - is indexed once as read: each item's key taken once, however many entries are looked up after, the first item
    /// of a key kept where two name one.
    /// </summary>
    [Fact]
    public void WhatAFileBesideARecordHolds_IsIndexedOnceAsRead()
    {
        var keyed = 0;
        var items = Enumerable.Range(0, 300).Select(at => $"place-{at % 299}").ToList();
        var index = new BesideIndex<string, string>(items, item => { keyed++; return item; });

        Assert.Equal([.. items.Take(299)], items.Take(299).Select(item => index.Of(item)));
        Assert.Null(index.Of("place-none"));
        Assert.Equal(items.Count, keyed);
    }

    /// <summary>A process a record names, counting each read of its process id.</summary>
    private sealed class Counted(string machine, int processId, string? stamp, string? system) : IRecordedProcess
    {
        public int IdReads { get; set; }

        public string Machine => machine;

        public int ProcessId
        {
            get
            {
                IdReads++;
                return processId;
            }
        }

        public string? ProcessStamp => stamp;

        public string? System => system;
    }

    /// <summary>The system the file beside <paramref name="record"/> tells of the process it names; null where it tells none.</summary>
    private static string? SystemBeside(HarnessFactory factory, string record, string machine, int processId, string? stamp)
        => RecordedSystems.Read(factory.FileSystem, record).Of(new LockHolder(machine, processId, "run", DateTimeOffset.UnixEpoch, "c", stamp));

    /// <summary>A lock file's entry as 0.7.2 reads it.</summary>
    private sealed record LockEntryOf072(string Host, string Tree, LockScope Scope, LockHolderOf072 Holder, string? Variant = null);

    /// <summary>A lock's holder as 0.7.2 reads it.</summary>
    private sealed record LockHolderOf072(string Machine, int ProcessId, string RunId, DateTimeOffset TakenUtc, string Command, string? ProcessStamp = null)
    {
        [JsonPropertyName("processStartedUtc")]
        public DateTimeOffset? LegacyStartedUtc { get; init; }
    }

    /// <summary>A log directory's owner as 0.7.2 reads it.</summary>
    private sealed record LogOwnerOf072(string Machine, int ProcessId, string RunId, DateTimeOffset TakenUtc, string? ProcessStamp = null)
    {
        [JsonPropertyName("processStartedUtc")]
        public DateTimeOffset? LegacyStartedUtc { get; init; }
    }

    /// <summary>A request to stop a run as 0.7.2 reads it.</summary>
    private sealed record RunStopRequestOf072(int Schema, DateTimeOffset AskedUtc, string Machine, int ProcessId, string? ProcessStamp = null);

    /// <summary>A run's record of the stop it took as 0.7.2 reads it.</summary>
    private sealed record RunStopTakenOf072(int Schema, DateTimeOffset TakenUtc, RunStopRequestOf072 Asked);

    /// <summary>A run's owner as 0.7.2 reads it.</summary>
    private sealed record RunOwnerOf072(string Machine, int ProcessId, [property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset StartedAt, string? Stamp = null);

    /// <summary>A child's session record as 0.7.2 reads it.</summary>
    private sealed record ChildSessionRecordOf072
    {
        public required int Session { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool Group { get; init; }

        public required string Started { get; init; }

        public required string Program { get; init; }

        public required ChildSessionOwnerOf072 Owner { get; init; }
    }

    /// <summary>A child's owner as 0.7.2 reads it.</summary>
    private sealed record ChildSessionOwnerOf072(string Machine, int ProcessId, string? Stamp = null);

    /// <summary>The record of host copies as 0.7.2 reads it.</summary>
    private sealed record HostCopiesOf072(IReadOnlyList<HostCopyEntryOf072> Copies);

    /// <summary>One host copy as 0.7.2 reads it.</summary>
    private sealed record HostCopyEntryOf072(string Worktree, string Host, string Path, string Tree);

    /// <summary>An agent's record as 0.7.2 reads it, strictly at its top; what it holds of a step or a closing read whole.</summary>
    private sealed record AgentRecordOf072
    {
        public required string Kind { get; init; }

        public required string Name { get; init; }

        public required string Orchestrator { get; init; }

        public required string Model { get; init; }

        public required DateTimeOffset CreatedAt { get; init; }

        public string? Access { get; init; }

        public string? Worktree { get; init; }

        public string? Tree { get; init; }

        public string? WorktreesRoot { get; init; }

        public string? Base { get; init; }

        public JsonElement? ReadiedFor { get; init; }

        public string? Moving { get; init; }

        public IReadOnlyList<string>? MovingWith { get; init; }

        public IReadOnlyList<string>? MovingRemoved { get; init; }

        public string? Session { get; init; }

        public required string State { get; init; }

        public JsonElement? Closing { get; init; }

        public DateTimeOffset? DeletedAt { get; init; }

        public bool? Abandoned { get; init; }
    }

    /// <summary>An orchestrator's record as 0.7.2 reads it.</summary>
    private sealed record OrchestratorRecordOf072
    {
        public required string Kind { get; init; }

        public required string Name { get; init; }

        public required string Model { get; init; }

        public required DateTimeOffset CreatedAt { get; init; }

        public required int Parallel { get; init; }

        public string? Session { get; init; }
    }

    /// <summary>An agent's seed as 0.7.2 reads it.</summary>
    private sealed record SeedRecordOf072
    {
        public required DateTimeOffset SeededAt { get; init; }

        public required bool Empty { get; init; }

        public required Dictionary<string, string> Paths { get; init; }

        public List<string>? Executable { get; init; }

        public List<string>? Absent { get; init; }

        public bool? HandOverStopped { get; init; }
    }

    /// <summary>The record of an agent's applied rows as 0.7.2 reads it.</summary>
    private sealed record AppliedRowsOf072(List<AnchorRowOf072> Rows);

    /// <summary>One applied row as 0.7.2 reads it.</summary>
    private sealed record AnchorRowOf072(string Id, string Status, string Trigger, string ClosingWork, string CrossRefs)
    {
        public string? Priority { get; init; }

        public string? Closure { get; init; }
    }

    /// <summary>A line of an orchestrator's log as 0.7.2 reads it.</summary>
    private sealed record OrchestrationEventOf072(DateTimeOffset At, string Command, string Outcome, int ExitCode, string Message, IReadOnlyList<string>? Details = null);

    /// <summary>A host copy's marker as 0.7.2 reads it.</summary>
    private sealed record SyncedCopyMarkerOf072(
        string? CreatedUtc,
        string? CreatedBy,
        bool Adopted,
        bool Completed,
        bool Unfinished = false,
        [property: JsonPropertyName("readBy")] string? ReadBy = null,
        [property: JsonPropertyName("commit")] string? Commit = null,
        [property: JsonPropertyName("uncommittedChanges")] int? UncommittedChanges = null,
        [property: JsonPropertyName("tree")] string? Tree = null);
}
