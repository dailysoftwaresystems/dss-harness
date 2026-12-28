using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Results;
using DssHarness.Core.Worktrees;

namespace DssHarness.Tests;

/// <summary>
/// The room on the disk a run asks before it makes a worktree for an agent: those started together never count the same room, one short of it
/// waits in no seat and says why, what frees it has it start, and a wait nothing in the run can end is told.
/// </summary>
public sealed partial class FlowCoordinatorTests
{
    private const string OneTree = "an agent's worktree needs ~1 GiB, as its files come to, and 0 GiB is free";

    /// <summary>What a step short of room waits on, word for word.</summary>
    private const string ShortOfRoom = $"room on the disk: {OneTree}; an agent of a run deleted, a build ended or anything removed there frees it ('dssharness clean' says what can go)";

    /// <summary>Two agents made at once, and work in the first.</summary>
    private const string MakesTwo = """
        name: flow
        maxOpenAgents: 2
        steps:
          - name: make-x
            type: create-agent
            agent: x
          - name: make-y
            type: create-agent
            agent: y
          - name: work
            type: build
            in: make-x
        """;

    /// <summary>A disk with room for so many worktrees, what is claimed of it counted beside what is on it.</summary>
    internal sealed class Trees(int room) : IAgentTreeRoom
    {
        private readonly Lock _gate = new();
        private readonly HashSet<string> _claimed = new(StringComparer.Ordinal);
        private int _room = room;

        private string[] _others = [];

        /// <summary>Whether the run was last told at work.</summary>
        public bool AtWork { get; private set; }

        /// <summary>What the run said of itself, and what a row waits for it to say, in order: whichever comes first makes the place, and a wait has it as it is said, before the run can be seen to have gone quiet.</summary>
        private readonly List<TaskCompletionSource<bool>> _told = [];

        private int _said;
        private int _read;

        /// <summary>The next thing the run says of itself: whether it is at work. The row fails, saying <paramref name="never"/>, where the run goes quiet without it.</summary>
        public RunWait<bool> Told(StepStarts starts, string never) => starts.Until(Place(ref _read).Task, never);

        private TaskCompletionSource<bool> Place(ref int at)
        {
            lock (_gate)
            {
                if (at == _told.Count)
                {
                    _told.Add(new());
                }

                return _told[at++];
            }
        }

        /// <summary>How often the room was asked for since others came to hold it, or let it go.</summary>
        public int Asked { get; private set; }

        /// <summary>Other runs and builds that hold the room; none for this run alone.</summary>
        public void HeldBy(params string[] others)
        {
            lock (_gate)
            {
                (_others, Asked) = (others, 0);
            }
        }

        /// <summary>The steps the room was claimed for, in order.</summary>
        public List<string> Taken { get; } = [];

        /// <summary>Whether what each step claimed was given back.</summary>
        public bool AllGivenBack
        {
            get
            {
                lock (_gate)
                {
                    return _claimed.Count == 0;
                }
            }
        }

        /// <summary>A worktree made on the disk, or, below none, removed from it.</summary>
        public void Made(int trees)
        {
            lock (_gate)
            {
                _room -= trees;
            }
        }

        public bool Holds(string agent) => false;

        public void Works(bool atWork)
        {
            lock (_gate)
            {
                AtWork = atWork;
            }

            Place(ref _said).TrySetResult(atWork);
        }

        public TreeRoomShort? Short()
        {
            lock (_gate)
            {
                Asked++;
                return _room - _claimed.Count > 0 ? null : TooLittle();
            }
        }

        private TreeRoomShort TooLittle() => new($"{(_others.Length == 0 ? OneTree : $"{OneTree}, beside what {string.Join(" and ", _others)} holds")}", _others);

        public TreeRoomShort? Take(string step)
        {
            lock (_gate)
            {
                if (_room - _claimed.Count <= 0)
                {
                    return TooLittle();
                }

                _ = _claimed.Add(step);
                Taken.Add(step);
                return null;
            }
        }

        public void GiveBack(string step)
        {
            lock (_gate)
            {
                _ = _claimed.Remove(step);
            }
        }
    }

    /// <summary>A run's facts whose disk is <paramref name="trees"/>.</summary>
    private sealed class DiskFacts(Trees trees) : IFlowRunnerFacts
    {
        public IAgentTreeRoom? TreeRoom => trees;

        public bool WritesTree(string runner) => false;
    }

    /// <summary>A runner whose agents' worktrees fill <paramref name="trees"/> as they are made, and leave it as they are deleted.</summary>
    private static FakeRunner Making(Trees trees, params string[] deletions)
    {
        var runner = new FakeRunner();

        foreach (var name in new[] { "make-x", "make-y" })
        {
            _ = runner.On(name, _ =>
            {
                trees.Made(1);
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });
        }

        foreach (var name in deletions)
        {
            _ = runner.On(name, _ =>
            {
                trees.Made(-1);
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });
        }

        return runner;
    }

    /// <summary>
    /// Two agents made at once, with room on the disk for one worktree: the second waits, saying what a worktree needs and what is free, while a seat of
    /// <c>maxOpenAgents</c> stands free, and starts once the first agent's deletion freed the room. Red where both count the same free room.
    /// </summary>
    [Fact]
    public async Task TwoWorktreesAskedAtOnce_NeverCountTheSameRoom_AndTheSecondWaitsInNoSeat()
    {
        var definition = Parse("""
            name: flow
            maxOpenAgents: 2
            steps:
              - name: make-x
                type: create-agent
                agent: x
              - name: make-y
                type: create-agent
                agent: y
              - name: work
                type: build
                in: make-x
              - name: delete-x
                type: delete-agent
                of: make-x
                dependsOn: [work]
            """);
        var cancel = TestContext.Current.CancellationToken;
        var trees = new Trees(1);
        var runner = Making(trees, "delete-x");
        var work = runner.Hold("work");
        var records = new Snapshots(runner.Starts);
        var coordinator = TestAdvice.Coordinator(definition, runner, new DiskFacts(trees), new TimerClock(), records: records);
        var waits = records.SeenAsync(snapshot => snapshot.Steps.Any(step => step is { Instance: "make-y", WaitsOn: [ShortOfRoom] }));

        var session = coordinator.RunAsync(cancel);
        await runner.StartedAsync("work", session);
        _ = await waits;
        Assert.Equal(["make-x", "work"], runner.Started);
        Assert.Equal([coordinator.Instances["make-x"].Id], trees.Taken);
        work.Done();

        Assert.Equal(FlowRunStatus.Done, (await coordinator.Ends(session)).Status);
        Assert.Equal(["make-x", "work", "delete-x", "make-y"], runner.Started);
        Assert.Equal(2, trees.Taken.Count);
        Assert.True(trees.AllGivenBack);
    }

    /// <summary>Room that something outside the run freed tells the run nothing: it is read again a while later, and the step that waited starts beside the work that goes on. Red where only what the run ends asks again.</summary>
    [Fact]
    public async Task RoomFreedOutsideTheRun_IsSeen_WhileItsWorkGoesOn()
    {
        var definition = Parse(MakesTwo);
        var cancel = TestContext.Current.CancellationToken;
        var trees = new Trees(1);
        var runner = Making(trees);
        var work = runner.Hold("work");
        var records = new Snapshots(runner.Starts);
        var clock = new TimerClock();
        var coordinator = TestAdvice.Coordinator(definition, runner, new DiskFacts(trees), clock, records: records);
        var waits = records.SeenAsync(snapshot => snapshot.Steps.Any(step => step is { Instance: "make-y", WaitsOn: [ShortOfRoom] }));

        var session = coordinator.RunAsync(cancel);
        await runner.StartedAsync("work", session);
        _ = await waits;
        trees.Made(-1);
        await clock.WaitingAsync().WaitAsync(cancel);
        await clock.AdvanceAsync(Core.Execution.RoomFloorWatch.Every);
        await runner.StartedAsync("make-y", session);
        work.Done();

        Assert.Equal(FlowRunStatus.Done, (await coordinator.Ends(session)).Status);
        Assert.Equal(["make-x", "work", "make-y"], runner.Started);
    }

    /// <summary>
    /// A step short of room that nothing left in the run frees fails, saying what it waited on, and its failure asks: the run neither stands still nor makes the
    /// worktree. Once the person freed the room and says to try again, it is asked anew and the agent made.
    /// </summary>
    [Fact]
    public async Task AWaitForTheDiskNothingInTheRunFrees_IsTold_AndAskedAnewAsThePersonTriesAgain()
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: make-x
                type: create-agent
                agent: x
                onFailure: pause
            """);
        var cancel = TestContext.Current.CancellationToken;
        var trees = new Trees(0);
        var runner = Making(trees);
        var coordinator = TestAdvice.Coordinator(definition, runner, new DiskFacts(trees), new TimerClock(), records: new Snapshots(runner.Starts));

        Assert.Equal(FlowRunStatus.Paused, (await coordinator.EndsAsync(cancel)).Status);
        Assert.Empty(runner.Started);
        Assert.Equal(HarnessExit.Refused, coordinator.Instances["make-x"].Exit);
        Assert.Equal($"it could not start: it waits on {ShortOfRoom}, and nothing left in the run frees it", coordinator.Instances["make-x"].Error);

        trees.Made(-1);
        Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "retry", null, out var refused), refused);
        Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(cancel)).Status);
        Assert.Equal(["make-x"], runner.Started);
    }

    /// <summary>A step that waited for room as its run was paused is asked anew by the session that goes on: the room was freed meanwhile, so it starts at once.</summary>
    [Fact]
    public async Task ASessionThatGoesOn_AsksForTheDiskAnew()
    {
        var definition = Parse(MakesTwo);
        var cancel = TestContext.Current.CancellationToken;
        var trees = new Trees(1);
        var runner = Making(trees);
        var work = runner.Hold("work");
        var records = new Snapshots(runner.Starts);
        var coordinator = TestAdvice.Coordinator(definition, runner, new DiskFacts(trees), new TimerClock(), records: records);
        var waits = records.SeenAsync(snapshot => snapshot.Steps.Any(step => step is { Instance: "make-y", WaitsOn: [ShortOfRoom] }));

        var session = coordinator.RunAsync(cancel);
        await runner.StartedAsync("work", session);
        _ = await waits;
        coordinator.RequestPause("interrupt");
        work.Done();
        Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
        Assert.Equal(["make-x", "work"], runner.Started);

        trees.Made(-1);
        Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(cancel)).Status);
        Assert.Equal(["make-x", "work", "make-y"], runner.Started);
    }

    /// <summary>
    /// Nothing of the run is at work and another build holds the room: the step waits for it, saying which, others are told that this run frees nothing meanwhile, and it is asked again
    /// every little while. As that build ends it starts; or, where the disk stays short with none left to free it, it fails, saying what was read then. Red where it fails while the other holds the room, or
    /// says at last what held it at first.
    /// </summary>
    /// <param name="freed">Whether the room is there once the other let go.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARoomAnotherBuildHolds_IsWaitedFor_ThoughNothingOfTheRunIsAtWork(bool freed)
    {
        var definition = Parse("""
            name: flow
            steps:
              - name: make-x
                type: create-agent
                agent: x
            """);
        var cancel = TestContext.Current.CancellationToken;
        var trees = new Trees(0);
        trees.HeldBy("build one");
        var runner = Making(trees);
        var records = new Snapshots(runner.Starts);
        var clock = new TimerClock();
        var coordinator = TestAdvice.Coordinator(definition, runner, new DiskFacts(trees), clock, records: records);
        var waits = records.SeenAsync(snapshot => snapshot.Steps.Any(step => step is { Instance: "make-x", WaitsOn: [var first] } && first.Contains("build one", StringComparison.Ordinal)));
        var turned = records.SeenAsync(snapshot => snapshot.Steps.Any(step => step is { Instance: "make-x", WaitsOn: [var then] } && then.Contains("build two", StringComparison.Ordinal)));

        var session = coordinator.RunAsync(cancel);
        _ = await waits;
        await clock.WaitingAsync().WaitAsync(cancel);
        Assert.Empty(runner.Started);
        Assert.False(trees.AtWork);

        // Another holds it since: still waited for, and said.
        trees.HeldBy("build two");
        await clock.AdvanceAsync(Core.Execution.RoomFloorWatch.Every);
        _ = await turned;
        await clock.WaitingAsync().WaitAsync(cancel);
        Assert.Empty(runner.Started);

        trees.HeldBy();
        trees.Made(freed ? -1 : 0);
        await clock.AdvanceAsync(Core.Execution.RoomFloorWatch.Every);
        var end = await coordinator.Ends(session);

        Assert.Equal(freed ? FlowRunStatus.Done : FlowRunStatus.Failed, end.Status);
        Assert.Equal(freed ? ["make-x"] : [], runner.Started);
        Assert.Equal(freed ? null : $"it could not start: it waits on {ShortOfRoom}, and nothing left in the run frees it", coordinator.Instances["make-x"].Error);
        Assert.False(trees.AtWork);
    }

    /// <summary>
    /// A step that waits, while it runs, for room for a copy of its own frees none: while another of the run works, it is told that something may free some; once all that runs
    /// waits so, it is told that nothing does, and other runs that this one frees nothing. Red where a step that waits counts as at work: two would wait for each other for ever.
    /// </summary>
    [Fact]
    public async Task AStepThatWaitsForItsCopysRoom_IsNothingThatFreesSome()
    {
        var definition = Parse("""
            name: flow
            maxParallelProcesses: 2
            steps:
              - name: one
                type: check-mutations
                base: HEAD
              - name: two
                type: check-mutations
                base: HEAD
            """);
        var cancel = TestContext.Current.CancellationToken;
        var trees = new Trees(1);
        var runner = new FakeRunner();
        var (first, second) = (runner.Hold("one"), runner.Hold("two"));
        var records = new Snapshots(runner.Starts);
        var coordinator = TestAdvice.Coordinator(definition, runner, new DiskFacts(trees), new TimerClock(), records: records);
        var waits = records.SeenAsync(snapshot => snapshot.Steps.Any(step => step is { Instance: "one", WaitsOn: [ShortOfRoom] }));

        var session = coordinator.RunAsync(cancel);
        await runner.StartedAsync("one", session);
        await runner.StartedAsync("two", session);
        Assert.True(await trees.Told(runner.Starts, "the run never said that it is at work"));
        var (one, two) = (runner.Runs.Single(run => run.Step.Name == "one"), runner.Runs.Single(run => run.Step.Name == "two"));

        one.Events.Held([ShortOfRoom], []);
        _ = await waits;
        Assert.True(one.OthersFreeTheDisk!());
        Assert.True(trees.AtWork);

        two.Events.Held([ShortOfRoom], []);
        Assert.False(await trees.Told(runner.Starts, "the run never said that nothing of it is at work"));
        Assert.False(one.OthersFreeTheDisk());
        Assert.False(two.OthersFreeTheDisk!());

        two.Events.Held([], []);
        Assert.True(await trees.Told(runner.Starts, "the run never said that it is at work"));
        Assert.True(one.OthersFreeTheDisk());

        first.Done();
        second.Done();
        Assert.Equal(FlowRunStatus.Done, (await coordinator.Ends(session)).Status);
    }
}
