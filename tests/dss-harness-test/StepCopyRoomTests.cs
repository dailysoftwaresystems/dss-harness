using DssHarness.Core.Anchors;
using DssHarness.Core.Application;
using DssHarness.Core.Application.Legs;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.Mutations;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;
using DssHarness.Core.Worktrees;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>
/// The room on the disk a copy takes that a step makes while it runs - a sweep's, the one red tests are run again in - weighed before it is made (<see cref="StepCopyRoom"/>):
/// waited for while anything may free it, saying why, and refused, saying so, once nothing does.
/// </summary>
public sealed class StepCopyRoomTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// A sweep short of room waits while another run holds it, its record saying on what, and sweeps once that one lets go; where none is left to free it, it sweeps nothing
    /// and says what was lacking. Red where the copy is made with no room, or the step fails at once.
    /// </summary>
    /// <param name="freed">Whether the room is there once the other let go.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ASweepShortOfRoom_WaitsWhileAnotherHoldsIt_AndIsRefusedOnceNothingFreesIt(bool freed)
    {
        using var temp = new TempDirectory();
        var (kit, _) = await AdvisorRunnerTests.ReadyAsync(temp);
        var harness = kit.Harness;
        var context = await harness.ContextLoader.LoadAsync(kit.Main, Token);
        var head = (await harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token))!;
        var located = Substitute.For<IRepositoryLocator>();
        var rooms = CopyRoomKit.Of(kit, temp, head, out var disk, out var bytes, located);
        disk.FreeBytes = bytes + (bytes / 2);
        var anothers = await rooms.ForACopyAsync(context, "anothers-run", "test", temp.Combine("another"), head, "a worktree", _ => { }, Token);
        var sweeps = new Sweeps();
        var read = 0;
        var events = new Waits(() =>
        {
            Assert.Empty(sweeps.Trees);
            read = located.ReceivedCalls().Count();
            disk.FreeBytes = freed ? disk.FreeBytes : 0;
            anothers.Claim.Dispose();
        });
        var clock = new JumpingClock();

        // git is at the copy for a while: what is told of it is no wait of the step's, however long it takes.
        var worktrees = Substitute.For<IWorktreeService>();
        _ = worktrees.CreateCopyAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(async asked =>
        {
            for (var turn = 0; turn < 1000; turn++)
            {
                await Task.Yield();
            }

            return await harness.WorktreeService.CreateCopyAsync(asked.ArgAt<string>(0), asked.ArgAt<string>(1), asked.ArgAt<string>(2), asked.ArgAt<CancellationToken>(3));
        });
        _ = worktrees.RemoveCopyAsync(Arg.Any<string>(), Arg.Any<string>()).Returns(asked => harness.WorktreeService.RemoveCopyAsync(asked.ArgAt<string>(0), asked.ArgAt<string>(1)));
        var runner = new SweepStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, sweeps, new TestIsolation(), worktrees, harness.GraphSyncs, rooms, clock);

        var result = await runner.RunAsync(Run(kit, events, new WorkflowStep { Name = "arms", Type = "check-mutations", Base = head }), Token);

        Assert.Equal(freed, result.Passed);
        Assert.Equal(freed ? 1 : 0, sweeps.Trees.Count);
        Assert.Equal(2, events.On.Count);
        Assert.StartsWith("room on the disk: the copy its arms are swept on needs ", events.On[0], StringComparison.Ordinal);
        Assert.Contains("anothers-run", events.On[0], StringComparison.Ordinal);
        Assert.Equal(string.Empty, events.On[1]);
        Assert.Equal([RoomFloorWatch.Every], clock.Waits);

        // What the copy takes is read once, however often its room is asked for.
        Assert.NotEqual(0, read);
        Assert.Equal(read, located.ReceivedCalls().Count());

        if (!freed)
        {
            Assert.StartsWith($"'arms' has no room on the disk for its copy of commit '{head}' to sweep on, and nothing at work frees any: the copy its arms are swept on needs ", result.Error, StringComparison.Ordinal);
            Assert.EndsWith("Nothing was swept.", result.Error, StringComparison.Ordinal);
        }

        // What it claimed is given back once the copy stands: another copy finds the whole room.
        disk.FreeBytes = bytes + (bytes / 2);
        Assert.Null((await rooms.ForACopyAsync(context, "r1", "test", temp.Combine("next"), head, "a worktree", _ => { }, Token)).Short);
    }

    /// <summary>
    /// A copy an earlier attempt of a sweep left is taken away before the room for the new one is asked for, as its room is the new one's. Red where the room is asked first: the
    /// sweep is refused for what its own copy takes.
    /// </summary>
    [Fact]
    public async Task ASweep_TakesAwayTheCopyItLeft_BeforeItsRoomIsAskedFor()
    {
        using var temp = new TempDirectory();
        var (kit, _) = await AdvisorRunnerTests.ReadyAsync(temp);
        var harness = kit.Harness;
        var head = (await harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token))!;
        var rooms = CopyRoomKit.Of(kit, temp, head, out var disk, out var bytes);
        var left = await PlaceOfAsync(kit);
        Assert.True((await harness.WorktreeService.CreateCopyAsync(kit.Main, left, head, Token)).Succeeded);
        File.WriteAllText(Path.Combine(left, "left.txt"), "of the attempt before\n");
        disk.FreeBytes = 0;
        disk.FreedBesides = () => File.Exists(Path.Combine(left, "left.txt")) ? 0 : bytes;
        var sweeps = new Sweeps();
        var events = new Waits(() => { });
        var runner = new SweepStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, sweeps, new TestIsolation(), harness.WorktreeService, harness.GraphSyncs, rooms, new JumpingClock());

        var result = await runner.RunAsync(Run(kit, events, new WorkflowStep { Name = "arms", Type = "check-mutations", Base = head }), Token);

        Assert.True(result.Passed, result.Error);
        Assert.Equal([left], sweeps.Trees);
        Assert.Empty(events.On);
    }

    /// <summary>A sweep refused for want of room says so of the copy it left where that one could not be taken away, and why. Red where the refusal says that the room is short alone.</summary>
    [Fact]
    public async Task ASweepShortOfRoom_SaysWhyTheCopyItLeftStays()
    {
        using var temp = new TempDirectory();
        var (kit, _) = await AdvisorRunnerTests.ReadyAsync(temp);
        var harness = kit.Harness;
        var head = (await harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token))!;
        var rooms = CopyRoomKit.Of(kit, temp, head, out var disk, out _);
        var left = await PlaceOfAsync(kit);
        _ = Directory.CreateDirectory(left);
        disk.FreeBytes = 0;
        var worktrees = Substitute.For<IWorktreeService>();
        _ = worktrees.RemoveCopyAsync(kit.Main, left).Returns(new WorktreeOutcome(CommandOutcome.Failed(HarnessExit.FileFailed, "a program holds 'a.txt' in it open"), "arms", left));
        var sweeps = new Sweeps();
        var runner = new SweepStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, sweeps, new TestIsolation(), worktrees, harness.GraphSyncs, rooms, new JumpingClock());

        var result = await runner.RunAsync(Run(kit, new Waits(() => { }), new WorkflowStep { Name = "arms", Type = "check-mutations", Base = head }), Token);

        Assert.False(result.Passed);
        Assert.EndsWith($" The copy an earlier attempt of it left at '{left}' holds room there, and could not be taken away: a program holds 'a.txt' in it open. Nothing was swept.", result.Error, StringComparison.Ordinal);
        Assert.Empty(sweeps.Trees);
    }

    /// <summary>
    /// The copy red tests are run again in waits for its room holding no lock of the main tree, whose folds may free it, and stands once there is some; one that stands already
    /// asks for none. Red where it is made with no room, or a fold waits for it.
    /// </summary>
    [Fact]
    public async Task TheRedTestsCopy_WaitsForItsRoom_HoldingNoLockOfTheMainTree()
    {
        using var temp = new TempDirectory();
        var (kit, _) = await AdvisorRunnerTests.ReadyAsync(temp);
        var harness = kit.Harness;
        var context = await harness.ContextLoader.LoadAsync(kit.Main, Token);
        var head = (await harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token))!;
        var rooms = CopyRoomKit.Of(kit, temp, head, out var disk, out var bytes);
        disk.FreeBytes = bytes + (bytes / 2);
        var anothers = await rooms.ForACopyAsync(context, "anothers-run", "test", temp.Combine("another"), head, "a worktree", _ => { }, Token);
        var events = new Waits(() =>
        {
            Assert.False(Directory.Exists(kit.Layout.RerunCopy(null)));
            MainTreeWriteLock.TakeAsync(kit.Main, Token).WaitAsync(TestBound.Hang, Token).GetAwaiter().GetResult().Dispose();
            anothers.Claim.Dispose();
        });
        var run = Run(kit, events, new WorkflowStep { Name = "test", Type = "test" });
        var room = StepCopyRoom.Of(rooms, run, run.Place!, context, "test", harness.Output, new JumpingClock());
        var copies = new RerunTree(harness.WorktreeService, harness.GitClient, harness.FileSystem, harness.FilePermissions, harness.Platform, harness.Output, new OwnTakeOut(harness.GitClient, harness.FileSystem, harness.FilePermissions));
        Task<RerunView> ViewAsync() => copies.ViewAsync(kit.Layout, kit.Main, kit.Main, null, head, [new ItemOwnChanges("i", [], [], [], [], [])], AnchorIdRules.From(new AnchorSettings()), Token, room);

        var view = await ViewAsync();

        Assert.True(Directory.Exists(Path.Combine(view.Copy, ".git")));
        Assert.Equal(2, events.On.Count);
        Assert.StartsWith("room on the disk: the copy red tests are run again in needs ", events.On[0], StringComparison.Ordinal);

        disk.FreeBytes = 0;
        _ = await ViewAsync();
        Assert.Equal(2, events.On.Count);
    }

    /// <summary>Where the sweep of <see cref="Run"/> has its copy: in the temp of its own run.</summary>
    private static async Task<string> PlaceOfAsync(OrchestrationKit kit)
        => OrchestratorLayout.InstancePlace(kit.Harness.FileSystem, OrchestratorLayout.Of((await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token)).Layout, "r1").TempDirectory, SweepStepRunner.CopyPrefix, "arms");

    private static FlowStepRun Run(OrchestrationKit kit, IFlowRunEvents events, WorkflowStep step)
    {
        var place = new FlowRunPlace(kit.Main, "r1", null, WorkflowFileParser.Parse("workflows/flow/flow.yml", "name: flow\nsteps:\n  - name: arms\n    type: check-mutations\n"));
        return new(step, step.Name, 1, FlowValue.Missing, null, null, [], events, Place: place) { Held = SpeltRun.HeldOf(place), OthersFreeTheDisk = static () => false };
    }

    /// <summary>What a step is told to wait on, in order, the test's act done as its first wait begins.</summary>
    private sealed class Waits(Action first) : IFlowRunEvents
    {
        public List<string> On { get; } = [];

        public void LegPlaced(string leg, bool inACopy)
        {
        }

        public void EveryLegPlaced()
        {
        }

        public void LegCopyMade(string leg)
        {
        }

        public void LegEnded(string leg)
        {
        }

        public void Used(FlowTurnSpend turn)
        {
        }

        public void Held(IReadOnlyList<string> on, IReadOnlyList<QueueAhead> ahead)
        {
            On.Add(string.Join("; ", on));

            if (On.Count == 1)
            {
                first();
            }
        }

        public void HandoffTaken()
        {
        }

        public void PlanToldTaken()
        {
        }
    }

    /// <summary>The sweeps' service, each of whose sweeps passes.</summary>
    private sealed class Sweeps : IMutationLegs
    {
        public List<string> Trees { get; } = [];

        public Task<UseCaseResult<ArmListing>> ListAsync(MutationLegsRequest request, CancellationToken cancellationToken = default)
            => throw new NotSupportedException("a step never lists arms");

        public Task<LegRunResult> RunAsync(MutationLegsRequest request, RunId run, CancellationToken cancellationToken = default)
        {
            Trees.Add(request.Directory!);
            return Task.FromResult(new LegRunResult("check-mutations", run, "/runs/r", LedgerReport.From([new LegEntry { Leg = "native", Verdict = LegVerdict.Passed }], 0), HarnessExit.Success, "passed", false, [], []));
        }
    }
}

/// <summary>The room on a disk of a test's own, for the copies a run makes.</summary>
internal static class CopyRoomKit
{
    /// <summary>The rooms of <paramref name="kit"/>'s repository on a disk with room for one copy of <paramref name="commit"/>.</summary>
    /// <param name="kit">The repository.</param>
    /// <param name="temp">Holds the machine's record of claims.</param>
    /// <param name="commit">The commit.</param>
    /// <param name="disk">The disk, whose free room the test sets.</param>
    /// <param name="bytes">What one copy takes.</param>
    /// <param name="locator">Finds the repository, asked as often as what a copy takes is read; one of the kit's own where null.</param>
    public static AgentTreeRooms Of(OrchestrationKit kit, TempDirectory temp, string commit, out ScriptedRoom disk, out long bytes, IRepositoryLocator? locator = null)
    {
        var harness = kit.Harness;
        bytes = harness.GitClient.SizeOfCheckOutAsync(kit.Main, commit, TestContext.Current.CancellationToken).GetAwaiter().GetResult().Bytes;
        disk = new ScriptedRoom(harness.FileSystem, bytes);
        locator ??= Substitute.For<IRepositoryLocator>();
        _ = locator.LocateAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<HarnessLayout?>(new HarnessLayout(kit.Main, kit.Main)));

        return new AgentTreeRooms(
            new MachineDispatchQueue(disk, harness.Output, harness.Identity, temp.Combine("state", "admission.json")),
            disk,
            harness.GitClient,
            new TreeAdmission(HostDoubles.MachineSettings(harness.FileSystem), locator, harness.ContextLoader));
    }
}
