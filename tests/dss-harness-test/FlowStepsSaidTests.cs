using System.Text.Json.Nodes;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// What a change of a run says of its steps (<see cref="FlowStepsSaid"/>): the steps that changed and no other, the rest the
/// very ones the change before held, so a change costs what changed and never the run's length; what one whose write was
/// never made said, told by the next; and the run's counts kept as its steps change (<see cref="FlowStepTally"/>).
/// </summary>
public sealed class FlowStepsSaidTests
{
    /// <summary>How long a row waits for what its run is to do before it fails.</summary>
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(30);

    /// <summary>
    /// A runner that does each step as asked, at once - but a held one (<see cref="Holds"/>), which ends only once the step
    /// <see cref="Frees"/> names is asked - and fails the named ones the first time each is asked; a reason step answers
    /// <c>n</c> 1.
    /// </summary>
    /// <param name="failsOnce">The steps that fail on their first asking.</param>
    private sealed class Runner(params string[] failsOnce) : IFlowStepRunner
    {
        private readonly HashSet<string> _fails = new(failsOnce, StringComparer.Ordinal);
        private readonly TaskCompletionSource _freed = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>What a step says, by its name, where it is not a reason step's one number.</summary>
        public Dictionary<string, Func<JsonObject>> Says { get; } = new(StringComparer.Ordinal);

        /// <summary>What the names of the steps held begin with; null where none is.</summary>
        public string? Holds { get; set; }

        /// <summary>The step whose asking ends the run of every held one.</summary>
        public string? Frees { get; set; }

        /// <summary>The steps that end only once the row lets each go, by name.</summary>
        public Dictionary<string, TaskCompletionSource> LetGo { get; } = new(StringComparer.Ordinal);


        public async Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
        {
            try
            {
                return await AnswerAsync(run, cancellationToken);
            }
            finally
            {
                // A launch began on the prompt that holds what plan updates told the work: a reason step's runner says so
                // as its run ends, whether it answered or raised.
                if (run.PlanTold is not null)
                {
                    run.Events.PlanToldTaken();
                }
            }
        }

        private async Task<FlowStepResult> AnswerAsync(FlowStepRun run, CancellationToken cancellationToken)
        {
            if (string.Equals(run.Step.Name, Frees, StringComparison.Ordinal))
            {
                _ = _freed.TrySetResult();
            }
            else if (Holds is { } held && run.Step.Name.StartsWith(held, StringComparison.Ordinal))
            {
                await _freed.Task.WaitAsync(cancellationToken);
            }

            if (LetGo.TryGetValue(run.Step.Name, out var letGo))
            {
                await letGo.Task.WaitAsync(cancellationToken);
            }

            return _fails.Remove(run.Step.Name)
                ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it broke")
                : FlowStepResult.Ended(
                    passed: true,
                    HarnessExit.Success,
                    output: Says.TryGetValue(run.Step.Name, out var says) ? says() : run.Step.Type == "reason" ? new JsonObject { ["n"] = 1 } : null);
        }

        public Task<string?> HandoffAsync(FlowStepRun run, CancellationToken cancellationToken) => Task.FromResult<string?>(null);
    }

    /// <summary>The facts of runners no row here names.</summary>
    private sealed class RunnerFacts : IFlowRunnerFacts
    {
        public bool WritesTree(string runner) => false;
    }

    /// <summary>A run's records that keep every snapshot handed to them, in order.</summary>
    private sealed class Records : IFlowRecords
    {
        /// <summary>Every change written, in order.</summary>
        public List<FlowSnapshot> Written { get; } = [];

        /// <summary>What is told of each change as it is written, after it is kept; null for nothing.</summary>
        public Action<FlowSnapshot>? Told { get; set; }

        public void Write(FlowChangeKind kind, FlowSnapshot snapshot, string? instance = null, string? from = null, string? to = null, int? attempt = null, string? detail = null)
        {
            Written.Add(snapshot);
            Told?.Invoke(snapshot);
        }

        /// <inheritdoc/>
        public bool Owes(string instance) => false;

        public void Question(IReadOnlyList<FlowQuestionEntry> questions, IReadOnlyList<FlowRefusedAnswer>? refused)
        {
        }

        public void Updates(FlowUpdatesFile updates)
        {
        }

        public void AffectedTests(FlowInstanceTree ids, IReadOnlyList<FlowAffectedTests> entries, bool beganSchema1, IReadOnlyList<string> unknownsSaid)
        {
        }
    }

    /// <summary>A run of <paramref name="workflow"/>, driven to its end: every change of it, as its records were handed them.</summary>
    private static Task<IReadOnlyList<FlowSnapshot>> ChangesOfAsync(string workflow, params string[] failsOnce) => TimedAsync(workflow, new JumpingClock(), failsOnce);

    /// <summary>As <see cref="ChangesOfAsync"/>, timed by <paramref name="clock"/>.</summary>
    private static async Task<IReadOnlyList<FlowSnapshot>> TimedAsync(string workflow, TimeProvider clock, params string[] failsOnce)
    {
        var records = new Records();
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", workflow);
        var end = await TestAdvice.Coordinator(definition, new Runner(failsOnce), new RunnerFacts(), clock, records: records).RunAsync(TestContext.Current.CancellationToken);

        Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        return records.Written;
    }

    /// <summary>Each of <paramref name="changes"/> with the steps it says since the one before it.</summary>
    private static IEnumerable<(FlowSnapshot Change, IReadOnlyList<FlowSnapshotStep> Said)> Said(IReadOnlyList<FlowSnapshot> changes)
        => changes.Select((change, at) => (change, change.Since(at == 0 ? null : changes[at - 1]).Put));

    /// <summary>A chain of <paramref name="length"/> steps, each after the one before it.</summary>
    private static string Chain(int length) => "name: flow\nsteps:\n" + Links("s", length, "orient");

    /// <summary>
    /// <paramref name="length"/> steps of <paramref name="type"/>, each after the one before it, the first after
    /// <paramref name="after"/> where one is named, and each run only where <paramref name="when"/> holds, where one is given:
    /// their names, made of <paramref name="name"/>, all as long, so a text made of one takes as many steps as one of another.
    /// </summary>
    private static string Links(string name, int length, string type, string? after = null, string? when = null)
        => string.Concat(Enumerable.Range(1, length).Select(at =>
            $"  - name: {Link(name, at)}\n    type: {type}\n"
                + ((at > 1 ? Link(name, at - 1) : after) is { } before ? $"    dependsOn: [{before}]\n" : string.Empty)
                + (when is null ? string.Empty : $"    when: {when}\n")));

    private static string Link(string name, int at) => name + at.ToString("00", System.Globalization.CultureInfo.InvariantCulture);

    private static string Numbered(int at) => at.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>A group of two steps after a step that fails once and is mended by a handler, and a step after them.</summary>
    private const string Grouped = """
        name: flow
        steps:
          - name: build
            type: orient
          - name: mend
            type: orient
            on: {step: build, outcome: failure}
            then: build
          - name: pair
            dependsOn: [build]
            steps:
              - name: one
                type: orient
              - name: two
                type: orient
                dependsOn: [one]
          - name: after
            type: orient
            dependsOn: [pair]
        """;

    /// <summary>
    /// A change says the steps it changed alone, in the order the run made them, and holds every other as the very step the
    /// change before held: the whole run by value, at the cost of what changed of it. Along a chain, whose steps the run makes
    /// as each is freed, no change says a step before the one that just ended.
    /// </summary>
    [Fact]
    public async Task AChange_SaysTheStepsItChangedAlone_AndHoldsEveryOtherAsTheOneBeforeDid()
    {
        var changes = await ChangesOfAsync(Grouped, "build");
        FlowSnapshot? before = null;

        foreach (var change in changes)
        {
            var held = (before?.Recorded ?? []).ToDictionary(step => step.Instance, StringComparer.Ordinal);
            var other = change.Recorded.Where(step => !held.TryGetValue(step.Instance, out var was) || !ReferenceEquals(was, step)).ToList();

            Assert.Equal(other, change.Since(before).Put, ReferenceEqualityComparer.Instance);
            before = change;
        }

        Assert.Equal(["build", "mend", "build+2", "pair", "pair.one", "pair.two", "after"], changes[^1].Said().Steps.Select(step => step.Instance));

        foreach (var (change, said) in Said(await ChangesOfAsync(Chain(6))))
        {
            Assert.Empty(said.Intersect(change.Recorded.SkipLast(2), ReferenceEqualityComparer.Instance));
        }
    }

    /// <summary>
    /// What the changes of a run say together grows as the run does - a chain twice as long says twice as many steps - for a
    /// change says what it changed, however many steps the run has made. Counted at three lengths, never by a clock. Red where
    /// a change says every step again.
    /// </summary>
    [Fact]
    public async Task WhatARunsChangesSay_GrowsAsTheRun_NeverByEveryStepAtEachChange()
    {
        const int Size = 6;
        var said = new Dictionary<int, long>();

        foreach (var length in new[] { Size, 2 * Size, 3 * Size })
        {
            said[length] = Said(await ChangesOfAsync(Chain(length))).Sum(change => (long)change.Said.Count);
        }

        _ = LinearWork.Grows(length => said[length], Size, "the steps a run's changes say");
    }

    /// <summary>
    /// What the run's changes take grows as the run does, however many of its steps have ended: each step as its records read
    /// it made again only as it changes, the run's status asked of no instance that ended owing nothing, what runs read of
    /// what runs, where an instance was made looked up at once, and a round of the schedule looking at what turned alone -
    /// the steps a member's end frees, the groups whose work came to an end (<c>FlowSchedule</c>) - along a chain; along one
    /// whose every step reads the latest answer of the work of two steps, drawn behind as many that ended; at a commit that
    /// carries every check that ended at the moment the commit before it did; across a scope as wide as the run, every step
    /// of it after one and one after them all - each pass's admission walk reading what runs of the room the run keeps, never
    /// of every step that runs; beside a chain, as many steps that run until its last link is asked, so each of the chain's
    /// passes has them all running and a pass that read every step that runs would cost the square of the length; over as
    /// many items of a <c>forEach</c>, each two steps; and in an always phase of as many always steps behind one, each walk
    /// asking once for all of them what work on the run's issues they wait for, never once for each. Counted at three
    /// lengths, never by a clock. Not counted here: a shape that keeps many steps held - each is asked again only as its
    /// cause turns (<see cref="FlowHolds{TStep}"/>), which the rows of <see cref="FlowHoldsTests"/> count.
    /// </summary>
    /// <param name="shape">The run's shape.</param>
    [Theory]
    [InlineData("chain")]
    [InlineData("latest")]
    [InlineData("carried")]
    [InlineData("wide")]
    [InlineData("running")]
    [InlineData("items")]
    [InlineData("always")]
    public async Task WhatARunsChangesTake_GrowsAsTheRun_NeverByEveryStepThatEnded(string shape)
    {
        const string Work = "    type: reason\n    prompt: work.md\n    outputs: work.json\n";

        // An item's id carries its index (items[10].one), one digit for the first ten items and two for the next ninety: so at
        // 6, 12 and 18 items the ids grow faster than the count, and the work made of their text with them. From 10 items to
        // 30 every index past the first ten is two digits long, and the ids grow as the count does.
        _ = await LinearWork.HoldsAsync(
            length =>
            {
                var definition = TestAdvice.Named(WorkflowFileParser.Parse("workflows/flow/flow.yml", shape switch
                {
                    "chain" => Chain(length),
                    "latest" => Chain(length)
                        + $"  - name: work\n{Work}    dependsOn: [{Link("s", length)}]\n"
                        + $"  - name: again\n{Work}    resume: work\n    dependsOn: [work]\n"
                        + Links("r", length, "orient", "again", "'work.latest.n == 1'"),
                    "carried" => "name: flow\nsteps:\n  - name: first\n    type: commit\n    message: checkpoint\n"
                        + Links("s", length, "build", "first")
                        + $"  - name: last\n    type: commit\n    message: '{{carried.ran}}'\n    dependsOn: [{Link("s", length)}]\n",
                    "wide" => "name: flow\nsteps:\n  - name: first\n    type: orient\n"
                        + string.Concat(Enumerable.Range(1, length).Select(at => $"  - name: {Link("w", at)}\n    type: orient\n    dependsOn: [first]\n"))
                        + $"  - name: last\n    type: orient\n    dependsOn: [{string.Join(", ", Enumerable.Range(1, length).Select(at => Link("w", at)))}]\n",
                    "running" => "name: flow\nsteps:\n"
                        + string.Concat(Enumerable.Range(1, length).Select(at => $"  - name: {Link("h", at)}\n    type: orient\n"))
                        + Links("s", length, "orient"),
                    "always" => "name: flow\nsteps:\n  - name: work\n    type: orient\n  - name: first\n    type: orient\n    always: true\n"
                        + string.Concat(Enumerable.Range(1, length).Select(at => $"  - name: {Link("a", at)}\n    type: orient\n    always: true\n    dependsOn: [first]\n")),
                    _ => "name: flow\nsteps:\n  - name: plan\n    type: orient\n"
                        + "  - name: items\n    forEach: plan.list\n    dependsOn: [plan]\n    steps:\n"
                        + "      - name: one\n        type: orient\n      - name: two\n        type: orient\n        dependsOn: [one]\n"
                        + "  - name: last\n    type: orient\n    dependsOn: [items]\n",
                }));

                // What waits for what is a fact of the definition, found once for it: no change of a run takes it.
                var tree = FlowScope.Of(definition);
                _ = FlowGraph.WaitsOn(tree, tree.Top[^1], tree.Top[0]);
                var runner = shape == "running" ? new Runner { Holds = "h", Frees = Link("s", length) } : new Runner();
                runner.Says["plan"] = () => new JsonObject { ["list"] = new JsonArray([.. Enumerable.Range(1, length).Select(at => JsonValue.Create(Link("i", at)))]) };
                var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), shape == "carried" ? new ManualClock() : new JumpingClock(), records: new Records());

                return async () =>
                {
                    var end = await coordinator.RunAsync(TestContext.Current.CancellationToken);
                    Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
                    Assert.All(coordinator.Instances.Values, instance => Assert.Equal(FlowInstanceState.Done, instance.State));
                };
            },
            size: shape == "items" ? 10 : 6,
            operations: true);
    }

    /// <summary>
    /// What a run's changes take is the same however the endings of its steps come into the loop's passes: a step the
    /// admission walk before decided that has started or ended since is no step whose record may differ, so the walk after
    /// its ending never keeps it to be told (<c>QueueWalk.TurnedSince</c>), and a change after that walk asks nothing of it.
    /// Here <c>s</c>, admitted behind <c>first</c>, ends before <c>h</c>, admitted with <c>first</c>, or after it - each
    /// ending taken in a pass of its own, the other let go only once the first's ending is written. Red where the walk after
    /// a step's ending keeps the step to be told: the run whose <c>s</c> ends first takes one step more.
    /// </summary>
    [Fact]
    public async Task WhatARunsChangesTake_IsTheSame_HoweverItsEndingsComeIntoTheLoopsPasses()
    {
        var taken = new List<long>();

        // The bound read once before any count, so what this class sets up as it is first read is counted in neither run.
        var bound = Bound;

        foreach (var first in new[] { "h", "s" })
        {
            var definition = TestAdvice.Named(WorkflowFileParser.Parse(
                "workflows/flow/flow.yml",
                "name: flow\nsteps:\n  - name: first\n    type: orient\n  - name: h\n    type: orient\n  - name: s\n    type: orient\n    dependsOn: [first]\n"));
            var runner = new Runner();
            runner.LetGo["h"] = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            runner.LetGo["s"] = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var then = first == "h" ? "s" : "h";
            var bothRun = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var firstEnded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var records = new Records
            {
                // Told by the steps' states alone, which take nothing of the count: first ended and two running are h and
                // s; then two ended are first and the one let go.
                Told = snapshot =>
                {
                    var done = snapshot.Steps.Count(step => step.State == FlowInstanceState.Done);

                    if (done == 1 && snapshot.Steps.Count(step => step.State == FlowInstanceState.Running) == 2)
                    {
                        _ = bothRun.TrySetResult();
                    }

                    if (done == 2)
                    {
                        _ = firstEnded.TrySetResult();
                    }
                },
            };
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), records: records);

            taken.Add(await DssHarness.Core.Work.CountedAsync(
                async () =>
                {
                    var session = coordinator.RunAsync(TestContext.Current.CancellationToken);
                    await bothRun.Task.WaitAsync(bound, TestContext.Current.CancellationToken);
                    _ = runner.LetGo[first].TrySetResult();
                    await firstEnded.Task.WaitAsync(bound, TestContext.Current.CancellationToken);
                    _ = runner.LetGo[then].TrySetResult();

                    Assert.Equal(FlowRunStatus.Done, (await session.WaitAsync(bound, TestContext.Current.CancellationToken)).Status);
                },
                operations: true));
        }

        Assert.Equal(taken[0], taken[1]);
    }

    /// <summary>
    /// A run that took as many plan updates before as it has reason steps - each update done, each telling one step of the
    /// chain something - costs what its length does: each step that starts finds what told its work by the ids of that
    /// work, and is told exactly once, by the update that named it, never by looking through every update the run took.
    /// The record's updates are read through a counted view (<see cref="FlowUpdatesFile.Updates"/>), so an engine that
    /// looked through them all at a step's start would take the square of the length here.
    /// </summary>
    [Fact]
    public async Task AChainOfReasonSteps_OverAsManyUpdatesThatToldThem_CostsWhatItsLengthDoes()
    {
        const string Work = "    type: reason\n    prompt: work.md\n    outputs: work.json\n";

        _ = await LinearWork.HoldsAsync(
            length =>
            {
                var definition = TestAdvice.Named(WorkflowFileParser.Parse(
                    "workflows/flow/flow.yml",
                    "name: flow\nsteps:\n" + string.Concat(Enumerable.Range(1, length).Select(at =>
                        $"  - name: {Link("s", at)}\n{Work}" + (at > 1 ? $"    dependsOn: [{Link("s", at - 1)}]\n" : string.Empty)))));
                var updates = FlowUpdatesFile.Begun("r1").Put(
                    [.. Enumerable.Range(1, length).Select(at => new FlowUpdateEntry(FlowUpdateIds.Of(at), FlowUpdateCauses.Amendment, FlowUpdateStates.Done, DateTimeOffset.UnixEpoch, Amendment: "more")
                    {
                        Pieces = [new FlowUpdatePiece(FlowUpdatePieceKinds.Told, For: Link("s", at), Changed: "the parser moved")],
                    })],
                    new FlowInstanceTree(keyed: true));
                var coordinator = TestAdvice.Coordinator(definition, new Runner(), new RunnerFacts(), new JumpingClock(), records: new Records(), updates: () => updates);

                return async () =>
                {
                    var end = await coordinator.RunAsync(TestContext.Current.CancellationToken);
                    Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
                    Assert.All(coordinator.Instances.Values, instance => Assert.Equal(
                        [FlowUpdateIds.Of(int.Parse(instance.Step.Name[1..], System.Globalization.CultureInfo.InvariantCulture))],
                        instance.ToldEntries.Select(told => told.Update)));
                };
            },
            size: 6);
    }

    /// <summary>
    /// An engine whose run holds no records hands its snapshots to what looks at each as one whose run does: the same
    /// changes, each once, of the same steps.
    /// </summary>
    [Fact]
    public async Task ARunThatHoldsNoRecords_HandsEachSnapshotToWhatLooks_AsOneThatHoldsThem()
    {
        var held = await LookedAsync(new Records());

        Assert.NotEmpty(held);
        Assert.Equal(held, await LookedAsync(null));

        static async Task<List<string>> LookedAsync(IFlowRecords? records)
        {
            var looked = new List<string>();
            var coordinator = TestAdvice.Held(new Runner("build"), (runner, looks) => new FlowCoordinator(
                TestAdvice.Named(WorkflowFileParser.Parse("workflows/flow/flow.yml", Grouped)),
                runner,
                new RunnerFacts(),
                new JumpingClock(),
                records: records,
                advisor: TestAdvice.None)
            {
                Looks = looks with { Taken = (taken, _) => looked.Add(taken.About is { } step ? $"{taken.Ids.Spelt(step.Instance)} {step.State}" : "the run") },
            });

            Assert.Equal(FlowRunStatus.Done, (await coordinator.RunAsync(TestContext.Current.CancellationToken)).Status);
            return looked;
        }
    }

    /// <summary>
    /// A change that says otherwise than the steps every change before it said - its counts, its plan at a place it changed, or
    /// a step it is about that it does not hold - is seen at that very change, at the cost of what it says changed, whatever the
    /// changes after it say (<see cref="NothingUnsaid"/>): it fails over what a look at that change alone, read whole, fails
    /// over. Red where the look leaves the change to the read the engine is given once it is done with, which reads its last.
    /// </summary>
    /// <param name="otherwise">What the change says otherwise.</param>
    [Theory]
    [InlineData("counts")]
    [InlineData("plan")]
    [InlineData("about")]
    public async Task AChangeThatSaysOtherwiseThanItsSteps_IsSeenAtThatChange(string otherwise)
    {
        var unsaid = new NothingUnsaid();
        var (looked, seen, alone) = (0, (Exception?)null, (Exception?)null);
        var coordinator = new FlowCoordinator(
            TestAdvice.Named(WorkflowFileParser.Parse("workflows/flow/flow.yml", Grouped)),
            new Runner("build"),
            new RunnerFacts(),
            new JumpingClock(),
            advisor: TestAdvice.None)
        {
            Looks = new FlowLooks(Scheduled: null, Taken: (taken, read) =>
            {
                if (seen is not null)
                {
                    return;
                }

                // The second change of a step that stands at a place of its own, after one the look saw as it was.
                if (taken.About is { } about && taken.Ids.LoopOf(about.Instance) is null && ++looked == 2)
                {
                    var told = otherwise switch
                    {
                        "counts" => taken with { Progress = taken.Progress with { Done = taken.Progress.Done + 1 } },
                        "plan" => taken with { Plan = taken.Plan.With(about.Place.Index, taken.Plan.At(about.Place.Index) with { Done = taken.Plan.At(about.Place.Index).Done + 1 }) },
                        _ => taken with { About = about with { } },
                    };

                    alone = Record.Exception(() => new NothingUnsaid().Look(told, read));
                    seen = Record.Exception(() => unsaid.Look(told, read)) ?? new InvalidOperationException("the change was looked at and nothing was seen");
                    return;
                }

                unsaid.Look(taken, read);
            }),
        };

        Assert.Equal(FlowRunStatus.Done, (await coordinator.RunAsync(TestContext.Current.CancellationToken)).Status);
        Assert.Equal(2, looked);
        Assert.NotNull(alone);
        Assert.Equal(alone.Message, seen!.Message);
        Assert.True(otherwise != "about" || seen.Message == "the step a change is about is none the run holds", seen.Message);
    }

    /// <summary>
    /// The steps that would start next are worked out of the records in the very order the engine would start them: here
    /// three that wait on nothing, seen while more than one of them has not started. Every engine the kit makes is held so at
    /// each change (<see cref="NothingUnsaid"/>), which ends the run's session where the two differ.
    /// </summary>
    [Fact]
    public async Task WhatARecordsReaderSaysStartsNext_IsWhatTheEngineWouldStart_InItsOrder()
    {
        var changes = await ChangesOfAsync("name: flow\nsteps:\n  - name: one\n    type: orient\n  - name: two\n    type: orient\n  - name: three\n    type: orient\n");

        Assert.Contains(changes, change => change.Steps.Where(step => step is { State: FlowInstanceState.NotStarted, WaitsOn: [] }).Select(step => step.Step).SequenceEqual(["two", "three"]));
    }

    /// <summary>A clock that moves a second each time it is read.</summary>
    private sealed class MovingClock : ManualClock
    {
        private readonly Lock _gate = new();

        public override DateTimeOffset GetUtcNow()
        {
            lock (_gate)
            {
                Advance(TimeSpan.FromSeconds(1));
                return base.GetUtcNow();
            }
        }
    }

    /// <summary>
    /// Every wait a change opens begins at the one moment the change was taken (<see cref="FlowSnapshot.At"/>), by a clock
    /// that moves each time it is read: here three steps that each take the only process the run may, each said to wait from
    /// the change that first says it - the first too, which its draw's record says waiting in its queue, for a record says
    /// what the last admission walk said and the walk that lets it start comes after that record.
    /// </summary>
    [Fact]
    public async Task EveryWaitAChangeOpens_BeginsAtTheMomentTheChangeWasTaken()
    {
        var changes = await TimedAsync("name: flow\nsteps:\n  - name: one\n    type: build\n  - name: two\n    type: build\n  - name: three\n    type: build\n", new MovingClock());
        var said = new HashSet<string>(StringComparer.Ordinal);
        var opened = new List<string>();

        foreach (var (change, steps) in Said(changes))
        {
            foreach (var step in steps.Where(step => said.Add(step.Instance) && step.Measure?.WaitingSince is not null))
            {
                Assert.Equal(change.At, step.Measure!.WaitingSince);
                opened.Add(step.Step);
            }
        }

        Assert.Equal(["one", "two", "three"], opened);
    }

    /// <summary>
    /// A write that was never made - it failed, or a session's start that held it was dropped - is said by the next one that
    /// is: whichever change the records last wrote, what a later one says since it makes the later one's steps of the written
    /// one's, each in its place.
    /// </summary>
    [Fact]
    public async Task AWriteThatWasNeverMade_IsSaidByTheNextThatIs()
    {
        var changes = await ChangesOfAsync(Grouped, "build");

        for (var written = 0; written < changes.Count; written++)
        {
            for (var next = written + 1; next < changes.Count; next++)
            {
                Assert.Equal(changes[next].Recorded, NothingUnsaid.Folded(changes[written], changes[next]), ReferenceEqualityComparer.Instance);
            }
        }

        // One over what another engine wrote, or over nothing, is compared whole.
        var (last, before) = (changes[^1], changes[^2]);
        Assert.Equal(last.Recorded, last.Since(before with { Ids = new FlowInstanceTree(keyed: true), Recorded = [] }).Put, ReferenceEqualityComparer.Instance);
        Assert.Equal(last.Recorded, last.Since(null).Put, ReferenceEqualityComparer.Instance);

        var (dropped, put) = changes[0].Since(changes[0] with { Recorded = [.. changes[0].Recorded, Step("gone", FlowInstanceState.Done)] });
        Assert.Equal(["gone"], dropped);
        Assert.Empty(put);
    }

    /// <summary>
    /// A step the run takes back is dropped by its id at the next change, every step after it one place nearer, and one made
    /// again under that id is put after every other: the change says both, and so does a later one over a write that never
    /// knew of it. One taken back before any change said it is never spoken of.
    /// </summary>
    [Fact]
    public void AStepTakenBack_IsDropped_AndOneMadeAgainUnderItsId_IsPutLast()
    {
        var ids = new FlowInstanceTree(keyed: false);
        var kept = new FlowRunKept(ids);
        FlowInstance Made(string name)
        {
            var made = new FlowInstance(name, DeclaredSteps.Alone(name), ids);
            kept.Take(made);
            return made;
        }

        FlowSnapshot? before = null;

        // What a change tells the engine it changed is what its snapshot says since the one before it.
        FlowSnapshot Taken()
        {
            var change = kept.Say(instance => Step(instance.Id, instance.State));
            var taken = Snapshot(change.Steps) with { Ids = ids, Progress = change.Progress };
            var (dropped, put) = taken.Since(before);
            Assert.Equal(dropped, change.Dropped);
            Assert.Equal(put, change.Changed, ReferenceEqualityComparer.Instance);
            before = taken;
            return taken;
        }

        var (one, two, three) = (Made("one"), Made("two"), Made("three"));
        var first = Taken();
        var unsaid = Made("unsaid");

        kept.Forget(new HashSet<FlowInstance> { two, unsaid }, _ => null);
        var again = Made("two");
        three.State = FlowInstanceState.Running;
        var second = Taken();

        Assert.Equal(["two"], second.Since(first).Dropped);
        Assert.Equal([("three", FlowInstanceState.Running), ("two", FlowInstanceState.NotStarted)], second.Since(first).Put.Select(step => (step.Instance, step.State)));
        Assert.Equal(["one", "three", "two"], second.Recorded.Select(step => step.Instance));
        Assert.Same(first.Recorded[0], second.Recorded[0]);
        Assert.Null(unsaid.Kept);

        one.State = FlowInstanceState.Done;
        again.State = FlowInstanceState.Failed;
        var third = Taken();

        Assert.Empty(third.Since(second).Dropped);
        Assert.Equal(["one", "two"], third.Since(second).Put.Select(step => step.Instance));

        foreach (var (written, next) in new[] { (first, second), (second, third), (first, third) })
        {
            Assert.Equal(next.Recorded, NothingUnsaid.Folded(written, next), ReferenceEqualityComparer.Instance);
        }

        Assert.Equal(["two"], third.Since(first).Dropped);
        Assert.Equal(["one", "three", "two"], third.Since(first).Put.Select(step => step.Instance));
        Assert.Equal((3, 1, 1, 1), (third.Progress.Steps, third.Progress.Done, third.Progress.Running, third.Progress.Failed));
    }

    /// <summary>
    /// A step taken back to be drawn again as the attempt its earlier ones go on in stays as it was said, and counted, until
    /// the step made again under its id is said: that change drops it and puts the new one after every other, in one write,
    /// so no write in between leaves the run without it. One no change said yet is said as it is given, and stays so.
    /// </summary>
    [Fact]
    public void AStepTakenBackToBeDrawnAgain_StaysSaidUntilTheStepMadeUnderItsIdIs_ThenBothAreSaidInThatChange()
    {
        var ids = new FlowInstanceTree(keyed: false);
        var kept = new FlowRunKept(ids);
        FlowInstance Made(string name)
        {
            var made = new FlowInstance(name, DeclaredSteps.Alone(name), ids);
            kept.Take(made);
            return made;
        }

        FlowSnapshot? before = null;

        FlowSnapshot Taken()
        {
            var change = kept.Say(instance => Step(instance.Id, instance.State));
            var taken = Snapshot(change.Steps) with { Ids = ids, Progress = change.Progress };
            var (dropped, put) = taken.Since(before);
            Assert.Equal(dropped, change.Dropped);
            Assert.Equal(put, change.Changed, ReferenceEqualityComparer.Instance);
            before = taken;
            return taken;
        }

        var (one, two, three) = (Made("one"), Made("two"), Made("three"));
        two.State = FlowInstanceState.NotRun;
        var first = Taken();
        var unsaid = Made("unsaid");
        var given = Step("unsaid", FlowInstanceState.NotRun);

        // What is given for one said already is not what is kept: the record said is.
        kept.Forget(new HashSet<FlowInstance> { two, unsaid }, instance => ReferenceEquals(instance, two) ? Step("two", FlowInstanceState.Done) : given);
        three.State = FlowInstanceState.Running;
        var second = Taken();

        Assert.Empty(second.Since(first).Dropped);
        Assert.Equal(["three", "unsaid"], second.Since(first).Put.Select(step => step.Instance));
        Assert.Equal(["one", "two", "three", "unsaid"], second.Recorded.Select(step => step.Instance));
        Assert.Same(first.Recorded[1], second.Recorded[1]);
        Assert.Same(given, second.Recorded[3]);
        Assert.Equal((4, 1, 1, 2), (second.Progress.Steps, second.Progress.NotStarted, second.Progress.Running, second.Progress.NotRun));

        var again = Made("two");
        var third = Taken();

        Assert.Equal(["two"], third.Since(second).Dropped);
        Assert.Equal(["two"], third.Since(second).Put.Select(step => step.Instance));
        Assert.Equal(["one", "three", "unsaid", "two"], third.Recorded.Select(step => step.Instance));
        Assert.Equal((4, 2, 1, 1), (third.Progress.Steps, third.Progress.NotStarted, third.Progress.Running, third.Progress.NotRun));

        // Said once, it is the step drawn in its place: a later change drops nothing of it.
        one.State = FlowInstanceState.Done;
        again.State = FlowInstanceState.Running;
        var fourth = Taken();

        Assert.Empty(fourth.Since(third).Dropped);
        Assert.Equal(["one", "two"], fourth.Since(third).Put.Select(step => step.Instance));

        foreach (var (written, next) in new[] { (first, second), (second, third), (first, third), (first, fourth) })
        {
            Assert.Equal(next.Recorded, NothingUnsaid.Folded(written, next), ReferenceEqualityComparer.Instance);
        }
    }

    /// <summary>
    /// The run's counts, kept as its steps change, are those of its steps counted from nothing at every one of 2,000 changes:
    /// each state, and the failed steps a visit of the recovery is at work on - one or more visits of it, whichever of the two
    /// changed first, a visit ended for a plan update over, one that asks a person at work though it failed.
    /// </summary>
    [Fact]
    public void TheCountsKeptAsStepsChange_AreThoseOfTheSteps_AtEveryChange()
    {
        var random = new Random(20261212);
        var states = Enum.GetValues<FlowInstanceState>();
        var tally = new FlowStepTally();
        var steps = new List<FlowSnapshotStep>();

        for (var change = 0; change < 2_000; change++)
        {
            var at = random.Next(steps.Count + 1);
            var state = states[random.Next(states.Length)];

            if (at == 12)
            {
                // One of twelve is taken back.
                at = random.Next(steps.Count);
                tally.Take(steps[at]);
                steps.RemoveAt(at);
            }
            else if (at == steps.Count)
            {
                var id = $"s{Numbered(change)}";
                steps.Add(steps.Count > 0 && random.Next(2) == 0 ? Visit(id, state, steps[random.Next(steps.Count)].Instance) : Step(id, state));
                tally.Put(steps[^1]);
            }
            else
            {
                tally.Take(steps[at]);
                steps[at] = steps[at] with
                {
                    State = state,
                    EndedFor = random.Next(4) == 0 ? "u1" : null,
                    Question = state is FlowInstanceState.Paused or FlowInstanceState.Failed && random.Next(3) == 0 ? "q1" : null,
                };
                tally.Put(steps[at]);
            }

            int Standing(FlowInstanceState held) => steps.Count(step => step.State == held);
            var recovering = steps.Count(step => step.State is FlowInstanceState.Failed
                && steps.Any(visit => visit.Group && visit.Step is "recover" or "part.recover" && visit.RaisedBy == step.Instance && FlowInstance.IsAtWork(visit.State, visit.EndedFor, visit.Question)));
            var counted = new WorkflowProgress(
                steps.Count,
                Standing(FlowInstanceState.NotStarted),
                Standing(FlowInstanceState.Running),
                recovering,
                Standing(FlowInstanceState.Paused),
                Standing(FlowInstanceState.Done),
                Standing(FlowInstanceState.Failed),
                Standing(FlowInstanceState.Skipped),
                Standing(FlowInstanceState.Stopped),
                Standing(FlowInstanceState.NotRun));

            Assert.Equal(counted, tally.Progress(null));
            Assert.Equal(counted, Snapshot(steps).Progress);
        }
    }

    /// <summary>
    /// The counts a snapshot says with some of its steps said another way - each as it was said before, or nowhere - are those
    /// of the run counted from nothing with those steps so: each state, each place of the definition, and the failed steps a
    /// visit of the recovery is at work on, whichever of the two is the one said another way. Asked of 300 runs of 40 steps.
    /// Red where the count goes on from the snapshot's numbers without its failed steps and what is at work on them
    /// (FlowStepTally.Instead).
    /// </summary>
    [Fact]
    public void TheCountsOfASnapshot_WithSomeStepsSaidAnotherWay_AreThoseOfTheRunCountedSo()
    {
        var random = new Random(20261221);
        var states = Enum.GetValues<FlowInstanceState>();
        var recovering = 0;

        for (var run = 0; run < 300; run++)
        {
            var steps = new List<FlowSnapshotStep>();

            for (var at = 0; at < 40; at++)
            {
                var id = $"s{Numbered(at)}";
                steps.Add(at > 0 && random.Next(2) == 0 ? Visit(id, Any(), steps[random.Next(at)].Instance) : Step(id, Any()));
            }

            var held = Snapshot(steps);
            var instead = steps.Where(_ => random.Next(4) == 0).ToDictionary(step => step.Instance, step => random.Next(5) == 0 ? null : step with { State = Any() }, StringComparer.Ordinal);
            var (progress, plan) = FlowStepTally.Instead(held, [.. steps.Where(step => instead.ContainsKey(step.Instance)).Select(step => (step, instead[step.Instance]))]);
            List<FlowSnapshotStep> said = [.. steps.Select(step => instead.TryGetValue(step.Instance, out var other) ? other : step).OfType<FlowSnapshotStep>()];

            Assert.Equal(FlowStepTally.Of(said, null), progress);
            var whole = FlowStepTally.PlanOf(said, OrchestrationKit.Spelt);
            Assert.All(plan.Places.Concat(whole.Places).Distinct(), place => Assert.Equal(whole.At(place), plan.At(place)));
            recovering += progress.Recovering;
        }

        Assert.True(recovering > 200, $"the 300 runs held {Numbered(recovering)} failed steps a visit is at work on, too few to tell anything of them");

        FlowInstanceState Any() => states[random.Next(states.Length)];
    }

    private static FlowSnapshotStep Step(string id, FlowInstanceState state)
        => new(id, DeclaredSteps.Alone(id), "orient", false, state, 1, 1, null, null, null, null, null, null, null, null, null, null, null, null, null, FlowValue.Missing, null, null, [], []);

    /// <summary>A visit of a recovery, of the failure of <paramref name="source"/>: the flow's own, or a used workflow's.</summary>
    private static FlowSnapshotStep Visit(string id, FlowInstanceState state, string source)
        => Step(id, state) with { Place = Recovering.PlaceOf(id.Length % 2 == 0 ? "recover" : "part.recover"), Type = null, Group = true, RaisedBy = source };

    /// <summary>A flow with a recovery of its own, that uses a workflow with one of its own.</summary>
    private static readonly WorkflowDefinition Recovering = WorkflowValidatorTests.Resolved(
        "name: flow\nrecover:\n  onSuccess: failed-step\n  onFailure: pause\n  steps:\n    - name: mend\n      type: orient\nsteps:\n  - name: part\n    use: ./part/part.yml\n",
        ("flow/part/part.yml", "name: part\nrecover:\n  onSuccess: failed-step\n  onFailure: pause\n  steps:\n    - name: heal\n      type: orient\nsteps:\n  - name: work\n    type: orient\n"));

    private static FlowSnapshot Snapshot(IReadOnlyList<FlowSnapshotStep> steps)
        => new(FlowRunStatus.Running, null, new FlowBudgetRecord(0, 0, 0), 0, null, steps, []) { Ids = OrchestrationKit.Spelt };
}
