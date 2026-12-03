using System.Text.Json.Nodes;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// The pieces of a plan update: the planning step's scope read once the updated plan stands, and each piece placed -
/// one more work item of the round, a waiting instance given the piece's item in the place of its own or withdrawn
/// before it began, one under way brought to rest with the handoff turn's bound and record and visited again in its
/// place with its agent, one that has ended made again with new agents - the three alternatives at one place of the
/// work-item group, the one that carries the instance running under the add step's name and every other but the add
/// step skipped with the reason, a place the run never runs drawn as those same steps under the same names, the step that carries it held under the add step's name by every lookup - its handlers, a retry, a rerun, a changed answer, a live agent - the place drawn once though a resume comes between, and the pieces a round that has not opened waits for joining at the check that opens it, over that
/// round's own items and the owed ones as one list. All over fake step runners and the run's real records in a
/// directory of their own.
/// </summary>
public sealed class FlowPlanPiecesTests
{
    /// <summary>Every bound a test of a session waits for: a session that hangs fails the test rather than the run's minutes.</summary>
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(30);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// The flow these tests update the plan of: a planning block whose <c>planupdate</c> step is raised by an update
    /// alone, going on with <c>plan</c>'s work, beside <c>check</c>, the step the block's <c>then</c> names - and a
    /// round of work items: <c>item-check</c> opens it, <c>items</c> expands from what it checked, and each item is
    /// built by one of the three alternatives the <c>amend</c> block names, the agent its <c>make</c> step makes,
    /// asked at a <c>probe</c> that reads the piece it carries, and closed by a <c>drop</c> when it is over.
    /// </summary>
    private const string Flow = """
        name: flow
        inputs:
          - name: request
        steps:
          - name: ask
            type: pause
            question: '{input.request}'
            options: [stay, go]
          - name: planning
            dependsOn: [ask]
            steps:
              - name: plan
                type: reason
                agent: planner
                resume: plan
                prompt: plan.md
                outputs: plan.json
              - name: planupdate
                type: reason
                agent: planner
                resume: plan
                prompt: plan-update.md
                outputs: plan.json
              - name: check
                type: validate-plan
                items: 'planning.plan.latest.items'
                scope: 'planning.plan.latest.scope'
                dependsOn: [plan]
          - name: rounds
            dependsOn: [planning]
            steps:
              - name: item-check
                type: validate-plan
                items: 'planning.plan.latest.items'
              - name: items
                dependsOn: [item-check]
                forEach: 'item-check.items'
                steps:
                  - name: make
                    type: create-agent
                    agent: builder
                  - name: build
                    type: reason
                    agent: builder
                    in: make
                    dependsOn: [make]
                    prompt: build.md
                    outputs: out.json
                  - name: rebuild
                    type: reason
                    agent: builder
                    in: make
                    prompt: rebuild.md
                    outputs: out.json
                  - name: withdraw
                    type: reason
                    agent: builder
                    in: make
                    prompt: withdraw.md
                    outputs: out.json
                  - name: probe
                    type: pause
                    question: '{piece.kind}|{piece.changed}|{piece.before}'
                    options: [go, stop]
                    dependsOn: [build]
                  - name: drop
                    type: delete-agent
                    of: make
                    dependsOn: [probe]
        """;

    private static WorkflowDefinition Parse(string text = Flow)
        => WorkflowFileParser.Parse("workflows/flow/flow.yml", text) with
        {
            Amend = new FlowAmend("request", 5, null, "planning.planupdate", "check", "planning.plan.latest.scope", "rounds.items.build", "rounds.items.rebuild", "rounds.items.withdraw", null),
        };

    /// <summary>The flow of <see cref="Flow"/> that holds one agent open at a time, so the second work item waits.</summary>
    private static WorkflowDefinition OneAgentAtATime()
        => Parse() with { MaxOpenAgents = 1 };

    /// <summary>A work item of the plan.</summary>
    private static JsonObject Item(string name)
        => new()
        {
            ["name"] = name,
            ["title"] = $"The {name} item",
            ["ownedPaths"] = new JsonArray($"src/{name}/**"),
            ["classes"] = new JsonArray(),
            ["noClass"] = $"the {name} item decides nothing: it adds a file",
        };

    /// <summary>One piece of the plan's scope, as the planning step concluded it.</summary>
    private static JsonObject Piece(string kind, JsonNode item, string changed)
        => new() { ["kind"] = kind, ["item"] = item, ["changed"] = changed, ["keep"] = "what stays", ["undo"] = "what is taken back", ["instead"] = "what is done instead" };

    /// <summary>What a planning step concluded: the plan's items, and the pieces of its scope.</summary>
    private static JsonNode? Concluded(params JsonNode?[] items)
        => new JsonObject { ["items"] = new JsonArray(items), ["scope"] = new JsonArray() };

    /// <summary>What a planning step concluded for an update: the plan's items and the pieces of its scope.</summary>
    private static JsonNode? Concluded(JsonArray scope, params JsonNode?[] items)
        => new JsonObject { ["items"] = new JsonArray(items), ["scope"] = scope };

    /// <summary>The run's records in a directory of their own.</summary>
    private static (HarnessFactory Harness, OrchestratorLayout Layout, FlowRunRecords Records) Records(string run, string directory, WorkflowDefinition definition)
    {
        var harness = new HarnessFactory();
        var layout = OrchestratorLayout.Of(new HarnessLayout(directory, directory), run);
        return (harness, layout, new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of(run, definition)));
    }

    /// <summary>A runner that answers each step as its test scripted it, holds one open where the test asks, and tells the test each start.</summary>
    private sealed class FakeRunner : IFlowStepRunner
    {
        private readonly Dictionary<string, Func<FlowStepRun, FlowStepResult>> _scripts = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Func<FlowStepRun, Task<FlowStepResult>>> _slow = new(StringComparer.Ordinal);
        private readonly Dictionary<string, TaskCompletionSource<FlowStepResult>> _gates = new(StringComparer.Ordinal);
        private readonly Dictionary<string, TaskCompletionSource> _starts = new(StringComparer.Ordinal);

        /// <summary>Every instance asked, in the order the coordinator started it.</summary>
        public List<string> Started { get; } = [];

        private readonly Dictionary<string, FlowStepRun> _asked = new(StringComparer.Ordinal);

        /// <summary>What <paramref name="instance"/> was last asked with: the step as it ran.</summary>
        public FlowStepRun Asked(string instance) => _asked[instance];

        /// <summary>Waits until the coordinator has asked for <paramref name="instance"/> once.</summary>
        public Task StartedAsync(string instance)
        {
            lock (_starts)
            {
                if (!_starts.TryGetValue(instance, out var started))
                {
                    started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    _starts.Add(instance, started);
                }

                return started.Task;
            }
        }

        /// <summary>Answers <paramref name="step"/> by its script, every time it is asked.</summary>
        public FakeRunner On(string step, Func<FlowStepRun, FlowStepResult> script)
        {
            _scripts[step] = script;
            return this;
        }

        /// <summary>Answers <paramref name="step"/> with one result, every time it is asked.</summary>
        public FakeRunner On(string step, FlowStepResult result)
            => On(step, _ => result);

        /// <summary>Answers <paramref name="step"/> by its script, which is handed the run and the attempt's token and answers when it will.</summary>
        public FakeRunner OnAsync(string step, Func<FlowStepRun, CancellationToken, Task<FlowStepResult>> script)
        {
            _withToken[step] = script;
            return this;
        }

        private readonly Dictionary<string, Func<FlowStepRun, CancellationToken, Task<FlowStepResult>>> _withToken = new(StringComparer.Ordinal);

        /// <summary>Answers <paramref name="step"/> after <paramref name="after"/>, so other steps start beside it.</summary>
        public FakeRunner OnIn(string step, TimeSpan after, FlowStepResult result)
        {
            _slow[step] = _ => Task.Delay(after).ContinueWith(_ => result, TaskScheduler.Default);
            return this;
        }

        /// <summary>Holds <paramref name="step"/> open until the test completes it, or a stop cancels it.</summary>
        public TaskCompletionSource<FlowStepResult> Hold(string step)
        {
            var gate = new TaskCompletionSource<FlowStepResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            _gates[step] = gate;
            return gate;
        }

        /// <summary>Holds the first run of <paramref name="step"/> open until the test completes it, deaf to every cancellation - a runner that outlives its stop; the runs after it answer at once.</summary>
        public TaskCompletionSource<FlowStepResult> HoldPastItsStop(string step)
        {
            var gate = new TaskCompletionSource<FlowStepResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            var runs = 0;
            _slow[step] = _ => Interlocked.Increment(ref runs) == 1 ? gate.Task : Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            return gate;
        }

        /// <inheritdoc/>
        public async Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
        {
            lock (_starts)
            {
                if (!_starts.TryGetValue(run.Instance, out var started))
                {
                    started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    _starts.Add(run.Instance, started);
                }

                started.TrySetResult();
            }

            Started.Add(run.Instance);
            _asked[run.Instance] = run;

            if (_scripts.TryGetValue(run.Step.Name, out var script))
            {
                return script(run);
            }

            if (_withToken.TryGetValue(run.Step.Name, out var withToken))
            {
                return await withToken(run, cancellationToken).ConfigureAwait(false);
            }

            if (_slow.TryGetValue(run.Step.Name, out var slow))
            {
                return await slow(run).ConfigureAwait(false);
            }

            if (_gates.TryGetValue(run.Step.Name, out var gate))
            {
                return await gate.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }

            return FlowStepResult.Ended(passed: true, HarnessExit.Success);
        }

        /// <inheritdoc/>
        public Task<string?> HandoffAsync(FlowStepRun run, CancellationToken cancellationToken)
            => Task.FromResult<string?>("what I did, what is left, what I was in the middle of");
    }

    /// <summary>The runners a workflow names, as a test answers them.</summary>
    private sealed class RunnerFacts : IFlowRunnerFacts
    {
        /// <inheritdoc/>
        public bool WritesTree(string runner) => false;
    }

    /// <summary>The one list the check that opens a round answers: its own items and every work item plan updates owe it, none named twice.</summary>
    private static JsonNode UnionOf(FlowStepRun run)
    {
        var items = (run.Read!["items"]!.ToNode() as JsonArray)!;
        var owed = run.Read.TryGetValue("owed", out var owing) && !owing!.IsMissing ? (owing.ToNode() as JsonArray)! : null;

        if (owed is null)
        {
            return items.DeepClone();
        }

        var names = items.Select(item => (item as JsonObject)?["name"]?.GetValue<string>()).ToList();
        return new JsonArray([.. items.Select(item => item?.DeepClone()), .. owed.Where(item => (item as JsonObject)?["name"]?.GetValue<string>() is { } named && !names.Contains(named, StringComparer.Ordinal)).Select(item => item?.DeepClone())]);
    }
    /// <summary>The run's updates, read whole from the store.</summary>
    private static FlowUpdatesFile UpdatesOf(HarnessFactory harness, OrchestratorLayout layout)
        => harness.OrchestrationStore.ReadFlowUpdates(layout)!;

    /// <summary>
    /// An added piece makes one more work item of the round, of the kind <c>added</c>: the step the
    /// <c>whenAddScope</c> key names builds it, under its own name, and the two alternatives are Skipped in its
    /// instance, saying why - as they are in every instance the group's own expression made. The step of its own
    /// instance reads the piece it carries, and the update's entry says where the piece was placed and what carries it.
    /// </summary>
    [Fact]
    public async Task AnAddedPiece_MakesOneMoreWorkItemOfTheRound_AndTheOtherTwoAreSkipped()
    {
        using var temp = new TempDirectory();
        var definition = Parse();
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner()
            .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"))))
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(
                new JsonArray(Piece("added", Item("two"), "the parser is a second work item")),
                Item("one"),
                Item("two"))));

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            // To the first item's probe, where the round is under way.
            _ = await coordinator.RunAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            _ = await coordinator.RunAsync(Token);
            var firstProbe = coordinator.OpenQuestions.Single().Id;
            Assert.Equal("added||", coordinator.OpenQuestions.Single().Problem);

            // The amendment, between two sessions: the update is planned whole - the planner concludes a second work
            // item, the check it sends the run back to runs again, and once that scope rests the plan stands.
            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("build the parser too", "amend-orchestrator-request", out var problem), problem ?? "taken");
            Assert.True(coordinator.TryAnswer(firstProbe, "go", null, out _));

            _ = await coordinator.RunAsync(Token);

            // The new item's probe asks with the piece it carries, and answering it ends the run.
            Assert.Equal("added|the parser is a second work item|", coordinator.OpenQuestions.Single().Problem);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            var end = await coordinator.RunAsync(Token);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);

            var update = UpdatesOf(harness, layout).Updates.Single();
            Assert.Equal(FlowUpdateStates.Done, update.State);
            var piece = update.ThePieces.Single();
            Assert.Equal(("added", "two", "rounds.items[1]", "rounds.items[1].build"), (piece.Kind, piece.ItemName(), piece.Placed, piece.CarriedBy));

            var steps = harness.OrchestrationStore.ReadFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);

            foreach (var item in new[] { "rounds.items[0]", "rounds.items[1]" })
            {
                Assert.Equal(nameof(FlowInstanceState.Done), steps[$"{item}.build"].State);

                foreach (var other in new[] { "rebuild", "withdraw" })
                {
                    Assert.Equal((nameof(FlowInstanceState.Skipped), $"not this work item's: it is 'added', and 'build' carries it"), (steps[$"{item}.{other}"].State, steps[$"{item}.{other}"].SkippedBecause));
                }
            }

            Assert.Equal("rounds.items.build", steps["rounds.items[1].build"].Step);
            Assert.Contains("rounds.items[1].make", steps.Keys, StringComparer.Ordinal);
            Assert.NotEqual(steps["rounds.items[0].make"].Made, steps["rounds.items[1].make"].Made);
        }
    }

    /// <summary>
    /// A changed piece against a waiting instance is given the piece's item in the place of its own, and runs as it
    /// would have: the step the <c>whenChangeScope</c> key names runs in the place of the one <c>whenAddScope</c>
    /// names - under its name, with its dependencies - and the other two are Skipped in its instance, saying why.
    /// </summary>
    [Fact]
    public async Task AChangedPieceAgainstAWaitingInstance_IsGivenTheItemInThePlaceOfItsOwn()
    {
        using var temp = new TempDirectory();
        var definition = OneAgentAtATime();
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var differently = Item("two");
        differently["title"] = "The two item, done differently";

        var runner = new FakeRunner()
            .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"), Item("two"))))
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = run.Read!["items"]!.ToNode()!.DeepClone(),
            }))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(
                new JsonArray(Piece("changed", differently.DeepClone(), "the two item is done differently")),
                Item("one"),
                differently)));

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            // To the first item's probe: the second item waits, its agent held back by the run's one open agent.
            _ = await coordinator.RunAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            _ = await coordinator.RunAsync(Token);
            var firstProbe = coordinator.OpenQuestions.Single().Id;

            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("the two item is different", "amend-orchestrator-request", out var problem), problem ?? "taken");
            Assert.True(coordinator.TryAnswer(firstProbe, "go", null, out _));
            _ = await coordinator.RunAsync(Token);

            var update = UpdatesOf(harness, layout).Updates.Single();
            Assert.Equal(FlowUpdateStates.Done, update.State);
            var piece = update.ThePieces.Single();
            Assert.Equal(("changed", "two", "rounds.items[1]", "rounds.items[1].build"), (piece.Kind, piece.ItemName(), piece.Placed, piece.CarriedBy));

            // The waiting instance was given the piece's item in the place of its own, and its build is the step the
            // whenChangeScope key names, under the add step's name; the alternative that does not carry it is Skipped
            // in its instance, saying why.
            var steps = harness.OrchestrationStore.ReadFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
            Assert.Equal("rounds.items.rebuild", steps["rounds.items[1].build"].Step);
            Assert.Equal((nameof(FlowInstanceState.Skipped), "not this work item's: it is 'changed', and 'rebuild' carries it"), (steps["rounds.items[1].withdraw"].State, steps["rounds.items[1].withdraw"].SkippedBecause));
            Assert.DoesNotContain("rounds.items[1].rebuild", steps.Keys, StringComparer.Ordinal);

            // The changed item's probe reads the piece, and answering it ends the run.
            Assert.Equal("changed|the two item is done differently|", coordinator.OpenQuestions.Single().Problem);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            var end = await coordinator.RunAsync(Token);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);

            // Nothing of the waiting instance had started: its agent was made only at its own turn, after the first
            // item's was closed.
            Assert.NotEqual(steps["rounds.items[0].make"].Made, steps["rounds.items[1].make"].Made);
        }
    }

    /// <summary>
    /// Placing a removed or changed piece against a waiting instance is durable as one step too: whichever write the
    /// process ends at - every write of the run's state, its questions and its updates from the one that decides the
    /// update's pieces to the one that says the update done, each tried in its turn - the session that takes the run up
    /// places the update once and runs to its end as the run would have: the removed item withdrawn before it began,
    /// the changed item given the piece's item and its probe asking of the piece, nothing of either made twice.
    /// </summary>
    [Theory]
    [InlineData("removed")]
    [InlineData("changed")]
    public async Task APlacementAgainstAWaitingInstanceTheProcessEndsInTheMiddleOf_IsCompletedByTheResume_AtEveryWriteItMakes(string kind)
    {
        var points = new List<string>();
        var failed = new List<string>();
        var differently = Item("two");
        differently["title"] = "The two item, done differently";

        for (var point = 0; points.LastOrDefault() != "done"; point++)
        {
            using var temp = new TempDirectory();
            var definition = OneAgentAtATime();
            var (harness, layout, records) = Records("r1", temp.Path, definition);
            var runner = new FakeRunner()
                .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"), Item("two"))))
                .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
                {
                    ["ok"] = true,
                    ["problems"] = new JsonArray(),
                    ["items"] = run.Read!["items"]!.ToNode()!.DeepClone(),
                }))
                .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: kind == "removed"
                    ? Concluded(new JsonArray(Piece("removed", Item("two"), "the second item is withdrawn")), Item("one"))
                    : Concluded(new JsonArray(Piece("changed", differently.DeepClone(), "the two item is done differently")), Item("one"), differently.DeepClone())));
            var decided = false;
            var writes = 0;
            string? crashedAt = null;
            var crashing = new CrashingRecords(
                records,
                updates =>
                {
                    decided |= updates.Updates.Any(update => update is { State: FlowUpdateStates.UnderWay, Pieces: not null });
                    return At(() => updates.Updates.Any(update => update.State == FlowUpdateStates.Done) ? "done" : "updates");
                },
                picksRun: _ => At(() => "state"),
                picksQuestions: _ => At(() => "questions"));

            bool At(Func<string> what)
            {
                if (!decided || writes++ != point)
                {
                    return false;
                }

                crashedAt = what();
                return true;
            }

            using (records)
            {
                var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: crashing, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));
                _ = await coordinator.RunAsync(Token);
                Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
                _ = await coordinator.RunAsync(Token);
                var firstProbe = coordinator.OpenQuestions.Single().Id;
                Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("leave the second item out", "amend-orchestrator-request", out var problem), problem ?? "taken");
                Assert.True(coordinator.TryAnswer(firstProbe, "go", null, out _));
                _ = await coordinator.RunAsync(Token);
                Assert.True(crashing.Ended, $"the process never ended at write {point}: {string.Join(",", points)}");
            }

            points.Add(crashedAt!);

            try
            {
                var (_, _, again) = Records("r1", temp.Path, definition);

                using (again)
                {
                    var resumed = CoordinatorOf(definition, runner, again, harness, layout, ResumeOf(harness, layout, definition));
                    var end = await resumed.RunAsync(Token).WaitAsync(Bound, Token);

                    if (kind == "changed")
                    {
                        Assert.Equal("changed|the two item is done differently|", resumed.OpenQuestions.Single().Problem);
                        Assert.True(resumed.TryAnswer(resumed.OpenQuestions.Single().Id, "go", null, out _));
                        end = await resumed.RunAsync(Token).WaitAsync(Bound, Token);
                    }

                    Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
                }

                var update = UpdatesOf(harness, layout).Updates.Single();
                Assert.Equal(FlowUpdateStates.Done, update.State);
                var piece = update.ThePieces.Single();
                Assert.Equal(kind == "removed" ? ("removed", "rounds.items[1]", "withdrawn before it began") : ("changed", "rounds.items[1]", "done"), (piece.Kind, piece.Placed, piece.Ended));
                var steps = harness.OrchestrationStore.ReadFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
                Assert.Equal(kind == "removed" ? nameof(FlowInstanceState.Skipped) : nameof(FlowInstanceState.Done), steps["rounds.items[1]"].State);
                Assert.DoesNotContain("rounds.items[2]", steps.Keys);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                failed.Add($"write {point} ({crashedAt}): {ex.Message}");
            }
        }

        Assert.True(failed.Count == 0, string.Join(Environment.NewLine, failed) + " | " + string.Join(",", points));
    }

    /// <summary>
    /// A removed piece against a waiting instance is withdrawn before it began: the instance is Skipped with the
    /// reason, nothing of it runs, and the piece is recorded as needing no step beyond that.
    /// </summary>
    [Fact]
    public async Task ARemovedPieceAgainstAWaitingInstance_IsWithdrawnBeforeItBegan()
    {
        using var temp = new TempDirectory();
        var definition = OneAgentAtATime();
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner()
            .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"), Item("two"))))
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = run.Read!["items"]!.ToNode()!.DeepClone(),
            }))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(
                new JsonArray(Piece("removed", Item("two"), "the second item is withdrawn")),
                Item("one"))));

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.RunAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            _ = await coordinator.RunAsync(Token);
            var firstProbe = coordinator.OpenQuestions.Single().Id;

            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("leave the second item out", "amend-orchestrator-request", out var problem), problem ?? "taken");
            Assert.True(coordinator.TryAnswer(firstProbe, "go", null, out _));

            var end = await coordinator.RunAsync(Token);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);

            var update = UpdatesOf(harness, layout).Updates.Single();
            var piece = update.ThePieces.Single();
            Assert.Equal(("removed", "rounds.items[1]", "withdrawn before it began"), (piece.Kind, piece.Placed, piece.Ended));

            var steps = harness.OrchestrationStore.ReadFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
            Assert.Equal(nameof(FlowInstanceState.Skipped), steps["rounds.items[1]"].State);
            Assert.Equal("withdrawn by update u1 before it began", steps["rounds.items[1]"].SkippedBecause);
        }
    }

    /// <summary>
    /// A changed piece against an instance that has begun brings it to rest and visits it again, in its place and with
    /// its agent: nothing more is started in it and what it owed is dropped, its steps that never started are skipped
    /// with the reason, its own group instance ends Stopped, ended for the update, and the instance is visited again -
    /// a new scope of the piece's kind, in which the agent its create-agent step made, and that is live, is taken and
    /// not made again. The new visit reads the engine's account of the work it starts from.
    /// </summary>
    [Fact]
    public async Task AChangedPieceAgainstAnInstanceThatHasBegun_IsBroughtToRest_AndVisitedAgainWithItsAgent()
    {
        using var temp = new TempDirectory();
        var definition = Parse();
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var again = Item("one");
        again["title"] = "The one item, done differently";

        var runner = new FakeRunner()
            .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"))))
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = run.Read!["items"]!.ToNode()!.DeepClone(),
            }))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(
                new JsonArray(Piece("changed", again.DeepClone(), "the one item is done differently")),
                again)));

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            // To the item's probe, where the instance has begun: its agent is made and its builder has run.
            _ = await coordinator.RunAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            _ = await coordinator.RunAsync(Token);
            var firstProbe = coordinator.OpenQuestions.Single().Id;

            // The amendment, between two sessions: the update is planned whole, and its changed piece finds the
            // instance begun - the instance is brought to rest, nothing more started in it, and visited again in its
            // place, with its agent, of the piece's kind.
            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("the one item is different", "amend-orchestrator-request", out var problem), problem ?? "taken");
            Assert.True(coordinator.TryAnswer(firstProbe, "go", null, out _));
            _ = await coordinator.RunAsync(Token);

            // The visited-again instance's probe reads the piece and the engine's account of the work it starts from.
            var asked = coordinator.OpenQuestions.Single();
            Assert.Equal(VisitedAgainProbe, asked.Problem);

            Assert.True(coordinator.TryAnswer(asked.Id, "go", null, out _));
            var end = await coordinator.RunAsync(Token);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);

            var update = UpdatesOf(harness, layout).Updates.Single();
            var piece = update.ThePieces.Single();
            Assert.Equal(("changed", "rounds.items[0]", "rounds.items[1].build"), (piece.Kind, piece.Placed, piece.CarriedBy));

            var steps = harness.OrchestrationStore.ReadFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);

            // The old instance is over - stopped, ended for the update, its work done again in the visited-again one -
            // and the session after the visit took it for no stopped step to go on with.
            Assert.Equal((nameof(FlowInstanceState.Stopped), "u1"), (steps["rounds.items[0]"].State, steps["rounds.items[0]"].EndedFor));
            Assert.Equal(("u1", "rounds.items[0]"), (steps["rounds.items[1]"].PieceOf, steps["rounds.items[1]"].AgainOf));

            // The agent was taken into the new visit: its make is Done at once with the same agent, and the step
            // that carries the item is the one the whenChangeScope key names, under the add step's name.
            Assert.Equal((steps["rounds.items[0].make"].Made, nameof(FlowInstanceState.Done)), (steps["rounds.items[1].make"].Made, steps["rounds.items[1].make"].State));
            Assert.Equal("rounds.items.rebuild", steps["rounds.items[1].build"].Step);
            Assert.Equal(nameof(FlowInstanceState.Done), steps["rounds.items[1].build"].State);
            Assert.Equal((nameof(FlowInstanceState.Skipped), "not this work item's: it is 'changed', and 'rebuild' carries it"), (steps["rounds.items[1].withdraw"].State, steps["rounds.items[1].withdraw"].SkippedBecause));
        }
    }

    /// <summary>
    /// A piece against a round that has not opened is owed to it: the check that opens the round is handed the owed
    /// items with its own, checks them as one list, and its output items is that list - so the group expands from what
    /// was checked and the owed item joins the round, of its kind.
    /// </summary>
    [Fact]
    public async Task APieceAgainstARoundThatHasNotOpened_IsOwedToIt_AndJoinsAtTheCheckThatOpensIt()
    {
        using var temp = new TempDirectory();
        var definition = Parse();
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner()
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(
                new JsonArray(Piece("added", Item("three"), "the registry is a third work item")),
                Item("one"),
                Item("two"))));

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new ManualClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));
            var plan = runner.Hold("plan");

            // To the planning step, held open by the test: the scope an update is planned in has begun, and no round
            // has opened.
            _ = await coordinator.RunAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("planning.plan");

            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("add the registry too", "amend-orchestrator-request", out var problem), problem ?? "taken");

            // The first plan ends with two items, and the update is planned whole: its piece - a third item, which
            // the plan's own list does not read - is owed to the round that has not opened.
            plan.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"), Item("two"))));
            await session;

            var update = UpdatesOf(harness, layout).Updates.Single();
            Assert.Equal(FlowUpdateStates.Done, update.State);
            var piece = update.ThePieces.Single();
            Assert.Equal(("added", "three"), (piece.Kind, piece.ItemName()));
            Assert.NotNull(piece.OwedTo);
            Assert.Contains("when it opens", piece.OwedTo, StringComparison.Ordinal);

            // The round opens over its own item and the owed one, as one list, and both are built.
            FlowSessionEnd? end = null;

            while (true)
            {
                end = await coordinator.RunAsync(Token);

                if (end.Status == FlowRunStatus.Done)
                {
                    break;
                }

                var open = coordinator.OpenQuestions.ToList();

                if (open.Count == 0)
                {
                    break;
                }

                foreach (var asked in open)
                {
                    Assert.StartsWith("added|", asked.Problem, StringComparison.Ordinal);
                    Assert.True(coordinator.TryAnswer(asked.Id, "go", null, out _));
                }
            }

            Assert.True(FlowRunStatus.Done == end!.Status, end.Summary);

            var steps = harness.OrchestrationStore.ReadFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
            var built = steps.Values.Where(step => step.Step == "rounds.items.build" && step.State == nameof(FlowInstanceState.Done)).ToList();
            var names = built.Select(built => (built.Item as JsonObject)?["name"]?.GetValue<string>()).OrderBy(name => name, StringComparer.Ordinal).ToList();
            Assert.Equal(["one", "three", "two"], names);

            // The check that opened the round checked one list, and its output items is that list.
            var opened = steps.Values.Single(step => step.Step == "rounds.item-check");
            Assert.Equal(["one", "two", "three"], ((opened.Output?["items"] as JsonArray) ?? []).Select(item => (item as JsonObject)?["name"]?.GetValue<string>()).ToList());
        }
    }

    /// <summary>What the probe of the instance visited again for the changed piece of "one" asks: the piece's kind, what changed, and the engine's account of the work it starts from.</summary>
    private const string VisitedAgainProbe =
        "changed|the one item is done differently|the work item was carried by 'rounds.items[0]'; 'rounds.items[0].build' (build): done; "
        + "'rounds.items[0].drop' (drop): skipped (withdrawn before it started: ended for update u1); 'rounds.items[0].make' (make): done; "
        + "'rounds.items[0].probe' (probe): done; 'rounds.items[0].rebuild' (rebuild): skipped (not this work item's: it is 'added', and 'build' carries it); "
        + "'rounds.items[0].withdraw' (withdraw): skipped (not this work item's: it is 'added', and 'build' carries it); "
        + "the newest output of the work, of 'rounds.items[0].probe': {\"answer\":\"go\",\"text\":\"\"}; the work now is in the worktree you are in, with what was not folded";

    /// <summary>
    /// The engine's account of the work a piece starts from quotes the work's newest output as it was written - JSON's own
    /// escapes alone - so what a person answered, an angle bracket, an ampersand, an apostrophe and a letter past ASCII
    /// among it, reaches the visit that reads it as the person wrote it.
    /// </summary>
    [Fact]
    public async Task ThePiecesBefore_QuotesTheNewestOutputOfTheWork_AsItWasWritten()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Flow.Replace("            options: [go, stop]\n", "            options: [go, stop]\n            text: [go]\n", StringComparison.Ordinal));
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            var coordinator = CoordinatorOf(definition, ChangingOne(), records, harness, layout);

            _ = await coordinator.RunAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            _ = await coordinator.RunAsync(Token);
            var firstProbe = coordinator.OpenQuestions.Single().Id;

            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("the one item is different", "amend-orchestrator-request", out var problem), problem ?? "taken");
            Assert.True(coordinator.TryAnswer(firstProbe, "go", "keep <List<T>> & the 'café'", out var refused), refused);
            _ = await coordinator.RunAsync(Token);

            Assert.Contains(
                "the newest output of the work, of 'rounds.items[0].probe': {\"answer\":\"go\",\"text\":\"keep <List<T>> & the 'café'\"}; the work now is in",
                coordinator.OpenQuestions.Single().Problem,
                StringComparison.Ordinal);
        }
    }

    /// <summary>The runner of <see cref="Flow"/> whose planner concludes "one" and whose update changes it: the shape most tests of an instance brought to rest drive.</summary>
    private static FakeRunner ChangingOne()
    {
        var again = Item("one");
        again["title"] = "The one item, done differently";

        return new FakeRunner()
            .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"))))
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = run.Read!["items"]!.ToNode()!.DeepClone(),
            }))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(
                new JsonArray(Piece("changed", again.DeepClone(), "the one item is done differently")),
                again)));
    }

    /// <summary>A coordinator over the run's records, as every test of this class makes one: on a clock whose every wait passes at once, where the test gives none.</summary>
    private static FlowCoordinator CoordinatorOf(WorkflowDefinition definition, IFlowStepRunner runner, IFlowRecords records, HarnessFactory harness, OrchestratorLayout layout, FlowResumeState? resume = null, TimeProvider? clock = null)
        => TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock ?? new JumpingClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, resume: resume, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

    /// <summary>The run as its records stand on disk, for a coordinator that takes it up.</summary>
    private static FlowResumeState ResumeOf(HarnessFactory harness, OrchestratorLayout layout, WorkflowDefinition definition)
        => new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition);

    /// <summary>Waits, within the test's bound, until the run's records on disk hold what <paramref name="holds"/> looks for.</summary>
    private static async Task<FlowFile> UntilAsync(HarnessFactory harness, OrchestratorLayout layout, Func<FlowFile, bool> holds)
    {
        using var bound = CancellationTokenSource.CreateLinkedTokenSource(Token);
        bound.CancelAfter(Bound);

        while (true)
        {
            if (harness.OrchestrationStore.ReadFlow(layout) is { } flow && holds(flow))
            {
                return flow;
            }

            await Task.Delay(10, bound.Token);
        }
    }

    /// <summary>
    /// An instance ended for an update stays ended: its record says so - stopped, ended for the update - and no session
    /// after takes it for a stopped step to go on with, so the step the update ended in order never runs in it again,
    /// and nothing of it closes the agent the instance visited again in its place took over.
    /// </summary>
    [Fact]
    public async Task AnInstanceEndedForAnUpdate_StaysEnded_AtEverySessionAfter()
    {
        using var temp = new TempDirectory();
        var definition = Parse();
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = ChangingOne();
        var build = runner.Hold("build");

        using (records)
        {
            var coordinator = CoordinatorOf(definition, runner, records, harness, layout);

            _ = await coordinator.RunAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            // The amendment reaches the session while the item's build is in flight: the build is ended in order, and
            // the instance is visited again, whose probe the session ends paused on.
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("rounds.items[0].build");
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.OfferAmendmentAsync("the one item is different").WaitAsync(Bound, Token)).How);
            _ = await session.WaitAsync(Bound, Token);

            var asked = coordinator.OpenQuestions.Single();
            Assert.Equal("rounds.items[1].probe", asked.Instance);

            // Anything that ran the ended build again would find it answering at once now.
            build.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            Assert.True(coordinator.TryAnswer(asked.Id, "go", null, out _));
            var end = await coordinator.RunAsync(Token).WaitAsync(Bound, Token);

            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
            Assert.Equal(["rounds.items[0].build"], runner.Started.Where(started => started.StartsWith("rounds.items[0].", StringComparison.Ordinal) && started != "rounds.items[0].make"));

            var steps = harness.OrchestrationStore.ReadFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
            Assert.Equal(
                [
                    ("rounds.items[0]", nameof(FlowInstanceState.Stopped), "u1"),
                    ("rounds.items[0].build", nameof(FlowInstanceState.Stopped), "u1"),
                    ("rounds.items[0].probe", nameof(FlowInstanceState.Skipped), null),
                    ("rounds.items[0].drop", nameof(FlowInstanceState.Skipped), null),
                ],
                new[] { "rounds.items[0]", "rounds.items[0].build", "rounds.items[0].probe", "rounds.items[0].drop" }.Select(id => (id, steps[id].State, steps[id].EndedFor)));
            Assert.Equal(nameof(FlowInstanceState.Done), steps["rounds.items[1].drop"].State);

            // A visit the update ended waits on nothing - not the resume, for none runs it again - and the run's status
            // counts it among what ended, never among what is left.
            Assert.Equal([("rounds.items[0]", 0), ("rounds.items[0].build", 0)], new[] { "rounds.items[0]", "rounds.items[0].build" }.Select(id => (id, steps[id].WaitsOn?.Count ?? 0)));
            var facts = FlowStatus.Facts(definition, harness.OrchestrationStore.ReadFlow(layout)!, harness.OrchestrationStore.ReadFlowQuestions(layout), UpdatesOf(harness, layout), new FlowEngineState(FlowEngineState.None, null, []), DateTimeOffset.UtcNow);
            Assert.Equal(StaysEndedLeft, facts.First(fact => fact.StartsWith("left", StringComparison.Ordinal)));
            Assert.Equal(StaysEndedDone, facts.First(fact => fact.StartsWith("done", StringComparison.Ordinal)));
        }
    }

    /// <summary>What the status of the run <see cref="AnInstanceEndedForAnUpdate_StaysEnded_AtEverySessionAfter"/> drives says is left: nothing, the visits the update ended among what ended.</summary>
    private const string StaysEndedLeft = "left      at least 0 step instances, at most 0 step instances (nothing more can come)";

    /// <summary>What the status of that run says is done: every instance, the two the update ended among them.</summary>
    private const string StaysEndedDone = "done      22 step instances ended; 0.00 USD, 0 tokens spent";

    /// <summary>The flow of <see cref="Flow"/> whose work item is linted beside its build, by a machine step that runs to its own end.</summary>
    private static string WithLint()
        => Flow.Replace(
            "          - name: probe\n",
            "          - name: lint\n            type: orient\n            dependsOn: [make]\n          - name: probe\n",
            StringComparison.Ordinal);

    /// <summary>The flow of <see cref="WithLint"/> whose build waits for the lint, so a lint whose retry waits holds the item's work.</summary>
    private static string LintedFirst()
        => WithLint().Replace(
            "            dependsOn: [make]\n            prompt: build.md\n",
            "            dependsOn: [make, lint]\n            prompt: build.md\n",
            StringComparison.Ordinal);

    /// <summary>
    /// A clock that moves only when told, whose waits pass only when a test passes them: so a test orders what the engine
    /// does against the waits it asks - a retry's, a time limit's, a drain's - and knows when each was asked.
    /// </summary>
    private sealed class HeldClock : ManualClock
    {
        private readonly Lock _gate = new();
        private readonly List<Held> _held = [];
        private readonly Dictionary<TimeSpan, TaskCompletionSource> _asked = [];

        /// <summary>Waits until a wait of <paramref name="due"/> has been asked of the clock.</summary>
        public Task AskedAsync(TimeSpan due)
        {
            lock (_gate)
            {
                return AskedOf(due).Task;
            }
        }

        /// <summary>Moves the clock on by <paramref name="due"/>, and passes every wait of that length asked of it and neither passed nor given up yet.</summary>
        public void Pass(TimeSpan due)
        {
            List<Held> passing;

            lock (_gate)
            {
                passing = [.. _held.Where(held => held.Due == due)];
                _ = _held.RemoveAll(held => held.Due == due);
                Advance(due);
            }

            // Each wait's end is posted to the thread pool rather than run here, as a timer's is.
            foreach (var held in passing)
            {
                _ = ThreadPool.QueueUserWorkItem(_ => held.Callback(held.State));
            }
        }

        public override DateTimeOffset GetUtcNow()
        {
            lock (_gate)
            {
                return base.GetUtcNow();
            }
        }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var held = new Held(this, callback, state, dueTime);

            lock (_gate)
            {
                _held.Add(held);
                _ = AskedOf(dueTime).TrySetResult();
            }

            return held;
        }

        /// <summary>The signal of a wait of <paramref name="due"/> asked, made the first time it is looked for; under the gate.</summary>
        private TaskCompletionSource AskedOf(TimeSpan due)
        {
            if (!_asked.TryGetValue(due, out var asked))
            {
                asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _asked.Add(due, asked);
            }

            return asked;
        }

        /// <summary>One wait asked of the clock, passed only by <see cref="Pass"/>; given up by its owner's dispose.</summary>
        private sealed class Held(HeldClock clock, TimerCallback callback, object? state, TimeSpan due) : ITimer
        {
            public TimeSpan Due => due;

            public TimerCallback Callback => callback;

            public object? State => state;

            public bool Change(TimeSpan dueTime, TimeSpan period) => false;

            public void Dispose()
            {
                lock (clock._gate)
                {
                    _ = clock._held.Remove(this);
                }
            }

            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }

    /// <summary>
    /// A step of an instance a plan update brings to rest that waits on its retry when the piece is placed is never given
    /// that retry: the retry is dropped with what the instance owed, the step ends stopped for the update as the piece is
    /// placed, and the instance comes to rest and is visited again in its place. The order is the clock's: the amendment
    /// is handed over once the retry's wait is asked, and that wait is passed once the piece is placed. A step that fails
    /// after the piece is placed ends by the step's own answer
    /// (<see cref="AStepThatFailsInAnInstanceBroughtToRest_IsNeverRetried_AndTheInstanceComesToRest"/>).
    /// </summary>
    [Fact]
    public async Task AStepWaitingOnItsRetry_InAnInstanceBroughtToRest_IsStoppedForTheUpdate()
    {
        using var temp = new TempDirectory();
        var definition = Parse(LintedFirst());
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var again = Item("one");
        again["title"] = "The one item, done differently";
        var clock = new HeldClock();

        // The first item's lint meets inputs that moved, which the retry table runs again after 10 s.
        var runner = new FakeRunner()
            .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"))))
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = run.Read!["items"]!.ToNode()!.DeepClone(),
            }))
            .On("lint", run => run.Instance == "rounds.items[0].lint"
                ? FlowStepResult.Ended(passed: false, DssHarness.Core.Execution.LegExit.InputsMoved, error: "the inputs moved")
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(
                new JsonArray(Piece("changed", again.DeepClone(), "the one item is done differently")),
                again)));

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.RunAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            // The lint waits on its retry before the amendment is handed over.
            var session = coordinator.RunAsync(Token);
            await clock.AskedAsync(TimeSpan.FromSeconds(10)).WaitAsync(Bound, Token);
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.OfferAmendmentAsync("the one item is different").WaitAsync(Bound, Token)).How);
            _ = await UntilAsync(harness, layout, flow => flow.Steps.Any(step => step.Instance == "rounds.items[0]" && step.EndedFor == "u1"));

            // The retry's wait passes once the piece is placed: a retry still owed would run the lint again now.
            clock.Pass(TimeSpan.FromSeconds(10));
            _ = await session.WaitAsync(Bound, Token);

            Assert.Equal("rounds.items[1].probe", coordinator.OpenQuestions.Single().Instance);
            var steps = harness.OrchestrationStore.ReadFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
            Assert.Equal((nameof(FlowInstanceState.Stopped), "u1", 1), (steps["rounds.items[0].lint"].State, steps["rounds.items[0].lint"].EndedFor, steps["rounds.items[0].lint"].Attempt));
            Assert.Single(runner.Started, started => started == "rounds.items[0].lint");
        }
    }

    /// <summary>The flow of <see cref="WithLint"/> whose lint has a time limit of one minute.</summary>
    private static string TimedLint()
        => WithLint().Replace(
            "            type: orient\n            dependsOn: [make]\n",
            "            type: orient\n            dependsOn: [make]\n            timeoutMinutes: 1\n",
            StringComparison.Ordinal);

    /// <summary>
    /// A step of an instance a plan update is bringing to rest that passes its time limit, and whose runner does not end
    /// within the drain's bound, ends stopped for the update as every step there does: no failure is decided for it - no
    /// retry, no question and no policy - and the instance comes to rest and is visited again in its place.
    /// </summary>
    [Fact]
    public async Task AStepPastItsTimeLimit_InAnInstanceBroughtToRest_EndsStoppedForTheUpdate()
    {
        using var temp = new TempDirectory();
        var definition = Parse(TimedLint());
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var clock = new HeldClock();
        var runner = ChangingOne();
        var lint = runner.HoldPastItsStop("lint");

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.RunAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            // The amendment reaches the session while the item's lint is in flight; once its piece is placed, the lint
            // passes its time limit, and its runner outlives the drain's bound.
            var session = coordinator.RunAsync(Token);
            await clock.AskedAsync(TimeSpan.FromMinutes(1)).WaitAsync(Bound, Token);
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.OfferAmendmentAsync("the one item is different").WaitAsync(Bound, Token)).How);
            _ = await UntilAsync(harness, layout, flow => flow.Steps.Any(step => step.Instance == "rounds.items[0]" && step.EndedFor == "u1"));

            clock.Pass(TimeSpan.FromMinutes(1));
            await clock.AskedAsync(DssHarness.Core.Execution.PointOfNoReturn.SafePauseDrain).WaitAsync(Bound, Token);
            clock.Pass(DssHarness.Core.Execution.PointOfNoReturn.SafePauseDrain);
            _ = await session.WaitAsync(Bound, Token);

            Assert.Equal("rounds.items[1].probe", coordinator.OpenQuestions.Single().Instance);
            var steps = harness.OrchestrationStore.ReadFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
            Assert.Equal((nameof(FlowInstanceState.Stopped), "u1", (string?)null), (steps["rounds.items[0].lint"].State, steps["rounds.items[0].lint"].EndedFor, steps["rounds.items[0].lint"].Failure));

            // The runner that outlived its stop answers at last, and says nothing of the run.
            lint.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
        }
    }

    /// <summary>
    /// The flow of <see cref="WithReconcile"/> whose nested group holds a handler raised by its catch-up's success, as a
    /// step's ending raises one.
    /// </summary>
    private static string CatchUpHandled()
        => WithReconcile().Replace(
            "              - name: catch-up\n                type: orient\n",
            "              - name: catch-up\n                type: orient\n              - name: after-catch-up\n                type: orient\n                on:\n                  step: catch-up\n                  outcome: success\n",
            StringComparison.Ordinal);

    /// <summary>
    /// What a step's ending raises or frees in a group nested in an instance a plan update is bringing to rest never starts
    /// there: a handler its success raises is held and skipped as what never started in the instance is, a step that
    /// waited on it is never drawn, the group ends stopped for the update once the instance has come to rest, and the
    /// instance is visited again in its place, where the handler runs for the catch-up of that visit.
    /// </summary>
    [Fact]
    public async Task AHandlerRaisedInANestedGroupOfAnInstanceBroughtToRest_NeverStarts_AndTheInstanceComesToRest()
    {
        using var temp = new TempDirectory();
        var definition = Parse(CatchUpHandled());
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = ChangingOne();
        var catchUp = runner.Hold("catch-up");

        using (records)
        {
            var coordinator = CoordinatorOf(definition, runner, records, harness, layout);

            _ = await coordinator.RunAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            // The catch-up runs to its own end once the piece is placed, and its success raises the handler.
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("rounds.items[0].reconcile.catch-up").WaitAsync(Bound, Token);
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.OfferAmendmentAsync("the one item is different").WaitAsync(Bound, Token)).How);
            _ = await UntilAsync(harness, layout, flow => flow.Steps.Any(step => step.Instance == "rounds.items[0]" && step.EndedFor == "u1"));
            catchUp.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            _ = await session.WaitAsync(Bound, Token);

            Assert.Equal("rounds.items[1].probe", coordinator.OpenQuestions.Single().Instance);
            var steps = harness.OrchestrationStore.ReadFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
            Assert.Equal(
                [
                    ("rounds.items[0].reconcile", nameof(FlowInstanceState.Stopped), null, "u1"),
                    ("rounds.items[0].reconcile.catch-up", nameof(FlowInstanceState.Done), null, null),
                    ("rounds.items[0].reconcile.after-catch-up", nameof(FlowInstanceState.Skipped), "withdrawn before it started: ended for update u1", null),
                    ("rounds.items[0].reconcile.settle", nameof(FlowInstanceState.Skipped), "ended for update u1", null),
                ],
                new[] { "rounds.items[0].reconcile", "rounds.items[0].reconcile.catch-up", "rounds.items[0].reconcile.after-catch-up", "rounds.items[0].reconcile.settle" }
                    .Select(id => (id, steps[id].State, steps[id].SkippedBecause, steps[id].EndedFor)));
            Assert.DoesNotContain(runner.Started, started => started is "rounds.items[0].reconcile.after-catch-up" or "rounds.items[0].reconcile.settle");
            Assert.Equal(nameof(FlowInstanceState.Done), steps["rounds.items[1].reconcile.after-catch-up"].State);
        }
    }

    /// <summary>
    /// A step of an instance a plan update is bringing to rest is never given a new attempt: a machine step there that
    /// fails with a retry left ends stopped for the update rather than waiting on its retry, and the instance comes to
    /// rest and is visited again in its place.
    /// </summary>
    [Fact]
    public async Task AStepThatFailsInAnInstanceBroughtToRest_IsNeverRetried_AndTheInstanceComesToRest()
    {
        using var temp = new TempDirectory();
        var definition = Parse(WithLint());
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = ChangingOne();
        var lint = runner.HoldPastItsStop("lint");

        using (records)
        {
            var coordinator = CoordinatorOf(definition, runner, records, harness, layout);

            _ = await coordinator.RunAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            // The amendment reaches the session while the item's lint is in flight: the item is brought to rest, and
            // the lint runs to its own end there - which is a failure the retry table would run again.
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("rounds.items[0].lint").WaitAsync(Bound, Token);
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.OfferAmendmentAsync("the one item is different").WaitAsync(Bound, Token)).How);
            _ = await UntilAsync(harness, layout, flow => flow.Steps.Any(step => step.Instance == "rounds.items[0].probe" && step.State == nameof(FlowInstanceState.Skipped)));

            lint.TrySetResult(FlowStepResult.Ended(passed: false, HarnessExit.Incomplete, error: "the linter was cut off"));
            _ = await session.WaitAsync(Bound, Token);

            // The lint ended stopped for the update at its first attempt, and the instance visited again asks.
            Assert.Equal("rounds.items[1].probe", coordinator.OpenQuestions.Single().Instance);
            var steps = harness.OrchestrationStore.ReadFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
            Assert.Equal((nameof(FlowInstanceState.Stopped), "u1", 1), (steps["rounds.items[0].lint"].State, steps["rounds.items[0].lint"].EndedFor, steps["rounds.items[0].lint"].Attempt));
            Assert.Single(runner.Started, started => started == "rounds.items[0].lint");

            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            var end = await coordinator.RunAsync(Token).WaitAsync(Bound, Token);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        }
    }

    /// <summary>
    /// The flow of <see cref="LintedFirst"/> whose lint gives its failure to the recovery, whose diagnosis reports what it
    /// meets to the triage of the flow's top level: a failure in a work item is taken by a visit of the recovery inside
    /// that item, and an issue that visit reports and the triage sends to fix waits for the visit to end, for the
    /// recovery never calls itself.
    /// </summary>
    private static string WithARecoveryThatMeetsAnIssue()
        => LintedFirst().Replace(
            "          - name: lint\n            type: orient\n            dependsOn: [make]\n",
            "          - name: lint\n            type: orient\n            dependsOn: [make]\n            onFailure: recover\n",
            StringComparison.Ordinal)
            + "\n"
            + """
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: diagnose
                  type: reason
                  prompt: diagnose.md
                  outputs: diagnosis.json
                  onPreExisting: triage
                - name: mend
                  type: orient
                  dependsOn: [diagnose]
            """;

    /// <summary>
    /// A visit of the recovery in a work item a plan update brings to rest is over once the item is at rest - stopped for
    /// the update, by the one rule of what is left of a run (<see cref="FlowInstance.IsLeft"/>) - and no longer at work: the
    /// fix an issue its diagnosis reported waited for it is given to the recovery then, and the issue is fixed, where a
    /// visit read as at work for as long as it stands stopped would hold that fix for ever, and the run would end with the
    /// issue it sent to fix never fixed.
    /// </summary>
    [Fact]
    public async Task AFixWaitingForARecoveryVisitInAWorkItemBroughtToRest_IsTakenOnceTheItemIsAtRest()
    {
        using var temp = new TempDirectory();
        var definition = Parse(WithARecoveryThatMeetsAnIssue());
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = ChangingOne()
            .On("lint", run => run.Instance == "rounds.items[0].lint"
                ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "the lint met a hole")
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("diagnose", run => run.Instance == "rounds.items[0].recover.diagnose"
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [new FlowPreExistingReport("a hole the diagnosis met", "what it is", "src/Parser.cs", "read the file and saw it", false)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("triage", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["course"] = "fix",
                ["title"] = run.Issue!.Title,
                ["description"] = "what it is",
                ["why"] = "it is in the work's way",
                ["where"] = new JsonArray("src/Parser.cs"),
            }));
        var mend = runner.HoldPastItsStop("mend");

        using (records)
        {
            var coordinator = CoordinatorOf(definition, runner, records, harness, layout);

            _ = await coordinator.RunAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            // The item's lint fails and a visit of the recovery inside the item takes it; its diagnosis reports an issue
            // the triage sends to fix, which waits for that visit while its mend works.
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("rounds.items[0].recover.mend").WaitAsync(Bound, Token);
            _ = await UntilAsync(harness, layout, flow => flow.Steps.Any(step => step.Instance == "triage" && step.State == nameof(FlowInstanceState.Done)));
            Assert.False(coordinator.Instances.ContainsKey("recover"));

            // The amendment brings the item to rest: its mend runs to its own end, and the visit around it ends stopped
            // for the update with the item.
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.OfferAmendmentAsync("the one item is different").WaitAsync(Bound, Token)).How);
            _ = await UntilAsync(harness, layout, flow => flow.Steps.Any(step => step.Instance == "rounds.items[0]" && step.EndedFor == "u1"));
            mend.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            _ = await session.WaitAsync(Bound, Token);

            // The visit is over, and the fix that waited for it was given to the recovery at the flow's top level, which
            // fixed the issue; the item visited again asks at its probe.
            var steps = harness.OrchestrationStore.ReadFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
            Assert.Equal((nameof(FlowInstanceState.Stopped), "u1"), (steps["rounds.items[0].recover"].State, steps["rounds.items[0].recover"].EndedFor));
            Assert.Equal((nameof(FlowInstanceState.Done), "triage"), (steps["recover"].State, steps["recover"].RaisedBy));
            Assert.Equal("rounds.items[1].probe", coordinator.OpenQuestions.Single().Instance);

            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            var end = await coordinator.RunAsync(Token).WaitAsync(Bound, Token);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        }
    }

    /// <summary>
    /// A step a stop stopped in an instance a plan update is bringing to rest is not run again at the resume: it ends
    /// stopped for the update, the instance comes to rest, and the session visits it again in its place.
    /// </summary>
    [Fact]
    public async Task AStepAStopStoppedInAnInstanceBroughtToRest_IsNotRunAgainAtTheResume()
    {
        using var temp = new TempDirectory();
        var definition = Parse(WithLint());
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = ChangingOne();
        _ = runner.Hold("lint");

        using (records)
        {
            var coordinator = CoordinatorOf(definition, runner, records, harness, layout);

            _ = await coordinator.RunAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            // The item is being brought to rest, its lint in flight, when the run is stopped.
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("rounds.items[0].lint").WaitAsync(Bound, Token);
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.OfferAmendmentAsync("the one item is different").WaitAsync(Bound, Token)).How);
            _ = await UntilAsync(harness, layout, flow => flow.Steps.Any(step => step.Instance == "rounds.items[0].probe" && step.State == nameof(FlowInstanceState.Skipped)));

            coordinator.RequestStop();
            var stopped = await session.WaitAsync(Bound, Token);
            Assert.True(FlowRunStatus.Stopped == stopped.Status, stopped.Summary);
        }

        var (_, _, again) = Records("r1", temp.Path, definition);
        var resumedRunner = ChangingOne();

        using (again)
        {
            var resumed = CoordinatorOf(definition, resumedRunner, again, harness, layout, ResumeOf(harness, layout, definition));
            _ = await resumed.RunAsync(Token).WaitAsync(Bound, Token);

            Assert.Equal("rounds.items[1].probe", resumed.OpenQuestions.Single().Instance);
            Assert.DoesNotContain("rounds.items[0].lint", resumedRunner.Started);

            var steps = harness.OrchestrationStore.ReadFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
            Assert.Equal((nameof(FlowInstanceState.Stopped), "u1"), (steps["rounds.items[0].lint"].State, steps["rounds.items[0].lint"].EndedFor));
            Assert.Equal((nameof(FlowInstanceState.Stopped), "u1"), (steps["rounds.items[0]"].State, steps["rounds.items[0]"].EndedFor));
        }
    }

    /// <summary>
    /// The flow of <see cref="Flow"/> whose work item runs <c>tidy</c> in the item's agent - in its tree, never the main
    /// one - beside a group that makes an agent of its own and fails to the recovery: the visit of the recovery that puts it
    /// right sends the run back to it, which would leave that agent open, and asks - or, without that agent, goes without
    /// asking.
    /// </summary>
    /// <param name="withItsAgent">Whether the group makes an agent of its own.</param>
    private static string WithAGroupTheRecoverySendsBack(bool withItsAgent = true)
        => Flow.Replace(
            "          - name: probe\n",
            "          - name: tidy\n            type: run\n            runner: tidy\n            in: make\n            dependsOn: [make]\n          - name: fixit\n            dependsOn: [make]\n            onFailure: recover\n            steps:\n"
                + (withItsAgent
                    ? "              - name: helper\n                type: create-agent\n                agent: helper\n              - name: verify\n                type: orient\n                dependsOn: [helper]\n"
                    : "              - name: verify\n                type: orient\n")
                + "          - name: probe\n",
            StringComparison.Ordinal)
            + "\n"
            + """
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: mend
                  type: orient
            """;

    /// <summary>
    /// A rerun a visit of the recovery decided in a work item while a plan update held the run, the update then bringing the
    /// item to rest, is dropped with what the item owed and stays decided: the redirect that asked whether to leave an agent
    /// open is dropped with its question, withdrawn, and the session that takes the run up before the item comes to rest - a
    /// stop came first - decides it no more, for the visit's own record said it with the redirect, and nothing inside an
    /// item being brought to rest is sent back. The item comes to rest and is visited again; no question asks of the
    /// redirect the update dropped, and nothing of the item at rest is reset for it. Whether the session before ended by a
    /// stop, which leaves the item stopped for the update, or by a crash once the update was done, which leaves it running.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARecoveryRerunAPlanUpdateDropped_IsNeverDecidedAgain_AtTheResumeBeforeTheItemIsAtRest(bool crash)
    {
        using var temp = new TempDirectory();
        var definition = Parse(WithAGroupTheRecoverySendsBack()) with { MaxOpenAgents = 3 };
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var mended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var checkedAgain = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var checking = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var checks = 0;
        var runner = ChangingOne()
            .OnAsync("tidy", async (run, token) =>
            {
                if (run.Instance == "rounds.items[0].tidy")
                {
                    await Task.Delay(Timeout.Infinite, token);
                }

                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            })
            .On("verify", run => run.Instance == "rounds.items[0].fixit.verify"
                ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)")
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .OnAsync("mend", async (run, token) =>
            {
                await mended.Task.WaitAsync(token);
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            })
            .OnAsync("check", async (run, token) =>
            {
                if (Interlocked.Increment(ref checks) > 1)
                {
                    checking.TrySetResult();
                    await checkedAgain.Task.WaitAsync(token);
                }

                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });

        var crashing = new CrashingRecords(records, updates => crash && updates.Updates.Any(update => update.State == FlowUpdateStates.Done));

        using (records)
        {
            var coordinator = CoordinatorOf(definition, runner, crashing, harness, layout);

            _ = await coordinator.RunAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            // The item's group fails and the recovery takes it, while the item's tidy is in flight; the amendment is taken
            // and its plan is being checked when the recovery's mend puts the group right, so the visit's redirect back to
            // the group - which would leave the group's agent open - asks while the update holds the run.
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("rounds.items[0].recover.mend").WaitAsync(Bound, Token);
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.OfferAmendmentAsync("the one item is different").WaitAsync(Bound, Token)).How);
            await checking.Task.WaitAsync(Bound, Token);
            mended.TrySetResult();
            _ = await UntilAsync(harness, layout, flow => flow.Redirects is [{ Handler: "rounds.items[0].recover", Question: not null }]);

            // The plan stands: the item is brought to rest, dropping the redirect with its question, and the run is stopped -
            // or the process ends once the update is done - before the item is at rest, its tidy still in flight.
            checkedAgain.TrySetResult();
            _ = await UntilAsync(harness, layout, flow => flow.Redirects is null or [] && (!crash || crashing.Ended));
            Assert.Equal(FlowInstanceState.Running, coordinator.Instances["rounds.items[0].tidy"].State);

            coordinator.RequestStop();
            var stopped = await session.WaitAsync(Bound, Token);
            Assert.True(crash || FlowRunStatus.Stopped == stopped.Status, stopped.Summary);
        }

        Assert.Equal(crash ? nameof(FlowInstanceState.Running) : nameof(FlowInstanceState.Stopped), harness.OrchestrationStore.ReadFlow(layout)!.Steps.Single(step => step.Instance == "rounds.items[0]").State);

        // On disk: the visit's record says the rerun it decided, the redirect is gone, and its question was withdrawn with it.
        var visitAgent = harness.OrchestrationStore.ReadFlow(layout)!.Steps.Single(step => step.Instance == "rounds.items[0].recover").Agent;
        var visit = harness.OrchestrationStore.ReadStepRecord(Path.Combine(layout.InstanceDirectory("rounds.items[0].recover", visitAgent), OrchestratorLayout.StepRecordFileName))!;
        Assert.Equal(["rounds.items[0].fixit"], visit.Reruns);
        Assert.True(harness.OrchestrationStore.ReadFlow(layout)!.Redirects is null or []);
        Assert.Equal("withdrawn", Assert.Single(harness.OrchestrationStore.ReadFlowQuestions(layout)!.Questions, question => question.Kind == "openAgents").State);

        var (_, _, again) = Records("r1", temp.Path, definition);
        var resumedRunner = ChangingOne();

        using (again)
        {
            var resumed = CoordinatorOf(definition, resumedRunner, again, harness, layout, ResumeOf(harness, layout, definition));
            _ = await resumed.RunAsync(Token).WaitAsync(Bound, Token);

            // The item came to rest and was visited again, whose probe asks; nothing asks of the dropped redirect again.
            Assert.Equal("rounds.items[1].probe", resumed.OpenQuestions.Single().Instance);
            Assert.Null(resumed.Instances["rounds.items[0].fixit"].LeftBy);
        }

        Assert.Single(harness.OrchestrationStore.ReadFlowQuestions(layout)!.Questions, question => question.Kind == "openAgents");
    }

    /// <summary>
    /// A rerun a visit of the recovery an older build recorded decided inside a work item, which a plan update then dropped
    /// with what the item owed, is decided, though the visit's record keeps no list of reruns and its redirect asked
    /// nothing: the step is inside a work item the update is bringing to rest, which dropped it. So the session that takes
    /// the run up once the update is done - the process ended there, the item's tidy still in flight - sends nothing back
    /// into the item: no redirect is decided again, and the item comes to rest and is visited again.
    /// </summary>
    [Fact]
    public async Task AnOlderBuildsRerunAPlanUpdateDroppedWithoutAQuestion_IsNeverDecidedAgain_InsideTheItemBeingBroughtToRest()
    {
        using var temp = new TempDirectory();
        var definition = Parse(WithAGroupTheRecoverySendsBack(withItsAgent: false));
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var mended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var checkedAgain = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var checking = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var checks = 0;
        var runner = ChangingOne()
            .OnAsync("tidy", async (run, token) =>
            {
                if (run.Instance == "rounds.items[0].tidy")
                {
                    await Task.Delay(Timeout.Infinite, token);
                }

                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            })
            .On("verify", run => run.Instance == "rounds.items[0].fixit.verify"
                ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)")
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .OnAsync("mend", async (run, token) =>
            {
                await mended.Task.WaitAsync(token);
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            })
            .OnAsync("check", async (run, token) =>
            {
                if (Interlocked.Increment(ref checks) > 1)
                {
                    checking.TrySetResult();
                    await checkedAgain.Task.WaitAsync(token);
                }

                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });

        // The process ends once the update is done, the item still being brought to rest.
        var crashing = new CrashingRecords(records, updates => updates.Updates.Any(update => update.State == FlowUpdateStates.Done));

        using (records)
        {
            var coordinator = CoordinatorOf(definition, runner, crashing, harness, layout);

            _ = await coordinator.RunAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            // The recovery puts the item's group right while the update's plan is being checked: its redirect back to the
            // group waits, outside the scope the update holds the run in; the plan stands, and the item is brought to rest,
            // dropping it.
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("rounds.items[0].recover.mend").WaitAsync(Bound, Token);
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.OfferAmendmentAsync("the one item is different").WaitAsync(Bound, Token)).How);
            await checking.Task.WaitAsync(Bound, Token);
            mended.TrySetResult();
            _ = await UntilAsync(harness, layout, flow => flow.Redirects is [{ Handler: "rounds.items[0].recover", Question: null }]);
            checkedAgain.TrySetResult();
            _ = await UntilAsync(harness, layout, _ => crashing.Ended);

            coordinator.RequestStop();
            _ = await session.WaitAsync(Bound, Token);
        }

        // The records as the older build left them: the visit's record keeps no list of reruns.
        var flow = harness.OrchestrationStore.ReadFlow(layout)!;
        Assert.Equal(nameof(FlowInstanceState.Running), flow.Steps.Single(step => step.Instance == "rounds.items[0]").State);
        Assert.True(flow.Redirects is null or []);
        harness.OrchestrationStore.WriteFlow(layout, flow with { Steps = [.. flow.Steps.Select(step => step with { Reruns = null })] });
        var visitFile = Path.Combine(layout.InstanceDirectory("rounds.items[0].recover", flow.Steps.Single(step => step.Instance == "rounds.items[0].recover").Agent), OrchestratorLayout.StepRecordFileName);
        harness.OrchestrationStore.WriteStepRecord(visitFile, harness.OrchestrationStore.ReadStepRecord(visitFile)! with { Reruns = null });

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var resumed = CoordinatorOf(definition, ChangingOne(), again, harness, layout, ResumeOf(harness, layout, definition));
            _ = await resumed.RunAsync(Token).WaitAsync(Bound, Token);

            // The item came to rest and was visited again, whose probe asks; nothing was sent back into it.
            Assert.Equal("rounds.items[1].probe", resumed.OpenQuestions.Single().Instance);
            Assert.Null(resumed.Instances["rounds.items[0].fixit"].LeftBy);
        }

        // No redirect was decided again: the visit's record still names none, and the one decision is the first session's.
        Assert.Null(harness.OrchestrationStore.ReadStepRecord(visitFile)!.Reruns);
        Assert.Single(
            FlowEventLog.Read(harness.FileSystem, layout.EventsFile).Events.Select(read => read.Detail),
            detail => detail?.StartsWith("the run is sent to 'fixit'", StringComparison.Ordinal) == true);
    }

    /// <summary>
    /// A redirect and the question it asks are one fact, so the redirect a plan update drops with a work item it brings to
    /// rest leaves the run's records before its question is withdrawn: a crash right after the question's withdrawal finds
    /// the redirect gone from the records already - never one owed beside a question withdrawn, which a resume would restore
    /// asking nothing - and a crash between the two, the drop written and the withdrawal not, leaves a question that asks of
    /// no redirect, which the resume withdraws, never one left open for a person to answer to no effect. Either way the
    /// resume asks nothing of the dropped redirect and never makes it - nothing is reset for it - and the one question it
    /// asked stands withdrawn; nor is it refused over the item's own probe, whose question the placement withdraws after
    /// the drop: the item's record said it was being ended for the update before the drop was written, so the resume
    /// brings it to rest, withdrawing that question with it. Records an older build left read the same: v0.6.18 to v0.6.23
    /// dropped the redirect and left its question open, the visit keeping no list of reruns, and the resume, withdrawing the
    /// question and starting that list empty, still sends nothing back into the item being brought to rest.
    /// </summary>
    [Theory]
    [InlineData("the question's withdrawal")]
    [InlineData("the drop")]
    [InlineData("the drop, as an older build left it")]
    public async Task ARedirectAPlanUpdateDrops_LeavesTheRecordsBeforeItsQuestionIsWithdrawn_AndTheResumeNeverMakesIt(string crashAfter)
    {
        using var temp = new TempDirectory();
        var definition = Parse(WithAGroupTheRecoverySendsBack()) with { MaxOpenAgents = 3 };
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        // The process ends at the write that withdraws the redirect's question, or at the first write of the run's state
        // that no longer holds the redirect once it was owed asking.
        var owed = false;
        var crashing = crashAfter.StartsWith("the drop", StringComparison.Ordinal)
            ? new CrashingRecords(records, _ => false, picksRun: run =>
            {
                var held = run.Redirects?.Any(redirect => redirect.Handler == "rounds.items[0].recover") == true;
                owed |= held;
                return owed && !held;
            })
            : new CrashingRecords(records, _ => false, picksQuestions: questions => questions.Any(question => question is { Kind: "openAgents", State: "withdrawn" }));

        await UntilThePlacementCrashesAsync(definition, records, crashing, harness, layout);

        // On disk: the redirect is gone, and its question withdrawn or still open as the crash left it.
        var flow = harness.OrchestrationStore.ReadFlow(layout)!;
        Assert.True(flow.Redirects is null or []);
        Assert.Equal(
            crashAfter.StartsWith("the drop", StringComparison.Ordinal) ? "open" : "withdrawn",
            Assert.Single(harness.OrchestrationStore.ReadFlowQuestions(layout)!.Questions, question => question.Kind == "openAgents").State);

        if (crashAfter == "the drop, as an older build left it")
        {
            // The records as the older build left them: the visit's record keeps no list of reruns.
            harness.OrchestrationStore.WriteFlow(layout, flow with { Steps = [.. flow.Steps.Select(step => step with { Reruns = null })] });
            var visitFile = Path.Combine(layout.InstanceDirectory("rounds.items[0].recover", flow.Steps.Single(step => step.Instance == "rounds.items[0].recover").Agent), OrchestratorLayout.StepRecordFileName);
            harness.OrchestrationStore.WriteStepRecord(visitFile, harness.OrchestrationStore.ReadStepRecord(visitFile)! with { Reruns = null });
        }

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            // The resume asks nothing of the dropped redirect, and nothing the placement withdrew: the item's own records
            // said it was being brought to rest before the drop, so the resume brings it to rest - its probe's question
            // withdrawn with the step that asked it - and its visit again in its place is what asks.
            var resumed = CoordinatorOf(definition, ChangingOne(), again, harness, layout, ResumeOf(harness, layout, definition));
            _ = await resumed.RunAsync(Token).WaitAsync(Bound, Token);
            Assert.Equal("rounds.items[1].probe", Assert.Single(resumed.OpenQuestions).Instance);

            // No redirect was made for the one dropped: the group it would reset stands as it was, its agent never left open
            // by a reset no one answered.
            Assert.Null(resumed.Instances["rounds.items[0].fixit"].LeftBy);
            Assert.DoesNotContain(resumed.Instances.Keys, id => id == "rounds.items[0].fixit+2");
        }

        Assert.Equal("withdrawn", Assert.Single(harness.OrchestrationStore.ReadFlowQuestions(layout)!.Questions, question => question.Kind == "openAgents").State);
        Assert.DoesNotContain(
            FlowEventLog.Read(harness.FileSystem, layout.EventsFile).Events.Select(read => read.Detail),
            detail => detail?.StartsWith("the run was sent to 'fixit'", StringComparison.Ordinal) == true);
    }

    /// <summary>
    /// Placing a plan update's piece against a work item under way is durable as one step: whichever write the process
    /// ends at - every write of the run's state, its questions and its updates from the one that decides the update's
    /// pieces to the one that says the update done, each tried in its turn - the session that takes the run up neither
    /// refuses nor asks a question the placement withdrew. The item's own record says first that it is being ended for
    /// the update, so a resume after that write completes what bringing it to rest does - the probe's question withdrawn
    /// with the step that asked it, the recovery's redirect dropped with the question it asked - and one before it finds
    /// the placement not begun and makes it. Either way the update is placed once, and the item is brought to rest once
    /// and visited again once, whose own probe is what the run then asks. So too where a stop is pending as the session
    /// that takes the run up begins - asked between sessions, or left in the records for the resume to take: its start
    /// completes the placement before the stop is applied, so the session the stop ends leaves the item at rest - nothing
    /// it owed still owed, no question of it open for a person to answer, what the crash cut off in it stopped for the
    /// update - and the session after reads it in that one state, never refused over a question of the item.
    /// </summary>
    /// <param name="aStopPending">Whether a stop is pending as the first session that takes the run up begins.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APlacementTheProcessEndsInTheMiddleOf_IsCompletedByTheResume_AtEveryWriteItMakes(bool aStopPending)
    {
        var points = new List<string>();
        var failed = new List<string>();

        for (var point = 0; points.LastOrDefault() != "the update done"; point++)
        {
            using var temp = new TempDirectory();
            var definition = Parse(WithAGroupTheRecoverySendsBack()) with { MaxOpenAgents = 3 };
            var (harness, layout, records) = Records("r1", temp.Path, definition);

            // The process ends at the point-th write of the run's records counted from the one that decides the update's
            // pieces, which is the 0th: of its state, its questions or its updates, each a write of its own - the item
            // marked where the state says it is being ended for the update while the redirect it owed is still owed.
            var decided = false;
            var writes = 0;
            string? crashedAt = null;
            var crashing = new CrashingRecords(
                records,
                updates =>
                {
                    decided |= updates.Updates.Any(update => update is { State: FlowUpdateStates.UnderWay, Pieces: not null });
                    return At(() => updates.Updates.Any(update => update.State == FlowUpdateStates.Done) ? "the update done" : "the update's pieces");
                },
                picksRun: run => At(() => run.Steps.Single(step => step.Instance == "rounds.items[0]").EndedFor is not null && run.Redirects is [_, ..]
                    ? "the item marked"
                    : "the run's state"),
                picksQuestions: _ => At(() => "the run's questions"));

            bool At(Func<string> what)
            {
                if (!decided || writes++ != point)
                {
                    return false;
                }

                crashedAt = what();
                return true;
            }

            await UntilThePlacementCrashesAsync(definition, records, crashing, harness, layout);
            points.Add(crashedAt!);

            try
            {
                if (aStopPending)
                {
                    var (_, _, stopping) = Records("r1", temp.Path, definition);
                    var taken = ResumeOf(harness, layout, definition);

                    // The session the stop ends begins a day after the crash, so a measure taken to its moment is told
                    // apart from one taken to where the crash stopped the work.
                    var aDayLater = new JumpingClock();
                    aDayLater.Advance(taken.LastRecordAt!.Value.AddDays(1) - aDayLater.GetUtcNow());

                    using (stopping)
                    {
                        // The stop ends the session where the run stands, the placement completed first: nothing of the
                        // item is left asking, and nothing it owed is owed.
                        var stopped = CoordinatorOf(definition, ChangingOne(), stopping, harness, layout, taken, aDayLater);
                        stopped.RequestStop();
                        Assert.Equal(FlowRunStatus.Stopped, (await stopped.RunAsync(Token).WaitAsync(Bound, Token)).Status);
                        Assert.Empty(stopped.OpenQuestions);
                    }

                    var left = harness.OrchestrationStore.ReadFlow(layout)!;
                    Assert.True(left.Redirects is null or [], "no redirect of the item is owed once the stop has ended the session");
                    Assert.DoesNotContain(harness.OrchestrationStore.ReadFlowQuestions(layout)!.Questions, question => question.State == "open");
                    var cut = left.Steps.Single(step => step.Instance == "rounds.items[0].tidy");
                    Assert.Equal((nameof(FlowInstanceState.Stopped), 1, "u1"), (cut.State, cut.Attempt, cut.EndedFor));

                    // What the crash cut off was measured to where the crash stopped it, as the start completes it before
                    // the stop is applied - never to the moment of the stop, a day later.
                    Assert.Equal(taken.LastRecordAt, Assert.Single(cut.Measure!.Attempts!).FinishedAt);
                }

                var (_, _, again) = Records("r1", temp.Path, definition);

                using (again)
                {
                    // Never refused, and nothing withdrawn is asked again: the one question open is the visit again's probe.
                    var resumed = CoordinatorOf(definition, ChangingOne(), again, harness, layout, ResumeOf(harness, layout, definition));
                    _ = await resumed.RunAsync(Token).WaitAsync(Bound, Token);
                    Assert.Equal("rounds.items[1].probe", Assert.Single(resumed.OpenQuestions).Instance);
                    Assert.Equal(FlowInstanceState.Stopped, resumed.Instances["rounds.items[0]"].State);
                    Assert.Equal("u1", resumed.Instances["rounds.items[0]"].EndedFor);

                    // What the crash cut off in an item its records say is being ended for the update is stopped for it,
                    // its one attempt over - and so is what a stop stopped there before the item was marked; before the
                    // item was marked, and with no stop, it is drawn again as a new attempt, which the placement then
                    // skips before it starts.
                    var tidy = resumed.Instances["rounds.items[0].tidy"];
                    Assert.Equal(
                        point == 0 && !aStopPending ? (FlowInstanceState.Skipped, 2, null) : (FlowInstanceState.Stopped, 1, "u1"),
                        (tidy.State, tidy.Attempt, tidy.EndedFor));

                    // Nothing is sent back into the item, and it is visited again once.
                    Assert.Null(resumed.Instances["rounds.items[0].fixit"].LeftBy);
                    Assert.DoesNotContain(resumed.Instances.Keys, id => id is "rounds.items[0].fixit+2" or "rounds.items[2]");
                }

                var questions = harness.OrchestrationStore.ReadFlowQuestions(layout)!.Questions;
                Assert.Equal("withdrawn", Assert.Single(questions, question => question.RaisedBy?.Step == "rounds.items[0].probe").State);
                Assert.Equal("withdrawn", Assert.Single(questions, question => question.Kind == "openAgents").State);

                // The update is placed once: done, its one piece placed against the item and visited again in its place.
                var update = Assert.Single(harness.OrchestrationStore.ReadFlowUpdates(layout)!.Updates);
                Assert.Equal(FlowUpdateStates.Done, update.State);
                var piece = Assert.Single(update.ThePieces);
                Assert.Equal(("rounds.items[0]", "rounds.items[1]"), (piece.Placed, piece.Again));

                // The item was ended for the update once and visited again once, whichever session did each.
                var details = FlowEventLog.Read(harness.FileSystem, layout.EventsFile).Events.Select(read => read.Detail).ToList();
                _ = Assert.Single(details, detail => detail?.StartsWith("ended for update u1:", StringComparison.Ordinal) == true);
                _ = Assert.Single(details, detail => detail?.StartsWith("visited again in its place for update u1:", StringComparison.Ordinal) == true);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Every crash point is tried, and each one the resume does not complete is named.
                failed.Add($"write {point.ToString(System.Globalization.CultureInfo.InvariantCulture)} ({crashedAt}): {ex.Message}");
            }
        }

        Assert.True(failed.Count == 0, string.Join(Environment.NewLine, failed));

        // Every write the placement makes was a crash point, in the order it makes them: the update's pieces decided; the
        // item's own record saying it is being ended for the update, before anything it owed is dropped; the redirect's
        // drop and its question's withdrawal; the probe's question withdrawn and the probe skipped; the update done.
        Assert.Equal(["the update's pieces", "the item marked", "the run's state", "the run's questions", "the run's questions", "the run's state", "the update done"], points);
    }

    /// <summary>
    /// The flow of <see cref="Flow"/> whose work item runs <c>tidy</c>, a machine step in the item's agent, beside its probe -
    /// with a handler of its ending where <paramref name="handled"/> names the outcome it answers.
    /// </summary>
    /// <param name="handled">The outcome <c>after-tidy</c> answers, <c>failure</c> or <c>success</c>; null for no handler.</param>
    private static string WithATidy(string? handled)
        => Flow.Replace(
            "          - name: probe\n",
            "          - name: tidy\n            type: run\n            runner: tidy\n            in: make\n            dependsOn: [make]\n"
                + (handled is null ? string.Empty : $"          - name: after-tidy\n            type: orient\n            on: {{step: tidy, outcome: {handled}}}\n")
                + "          - name: probe\n",
            StringComparison.Ordinal);

    /// <summary>
    /// What a step's ending owes inside a work item a plan update brings to rest is given up with what the item owes, never
    /// decided or raised into the item at rest: a machine step a safe pause left running that ends while the pause records
    /// what it left - failed before the piece was placed, its failure owed to the next session with the handler of its
    /// failure, or done once the item was being ended, the handler of its success owed - is ended with the item: the
    /// failure owed no more and never settled, the handler left. So the status of the run's records counts nothing owed
    /// of the item, and the session that takes the run up raises nothing into the item at rest and never takes the failure
    /// to the item's group - which would fail the round its visit again runs in - but runs that visit again. Records an
    /// older build left holding the failure and its handler owed in the item at rest read the same: the session's start
    /// gives them up before anything runs.
    /// </summary>
    /// <param name="shape">What the step's ending owes, and whose records hold it.</param>
    [Theory]
    [InlineData("a failure owed")]
    [InlineData("a failure owed, with its handler")]
    [InlineData("a success, its handler owed")]
    [InlineData("a failure owed, with its handler, in an older build's records")]
    public async Task WhatAStepsEndingOwesInsideAWorkItemBroughtToRest_IsGivenUpWithTheItem_NeverRaisedIntoItAtRest(string shape)
    {
        using var temp = new TempDirectory();
        var succeeds = shape.StartsWith("a success", StringComparison.Ordinal);
        var handled = shape.Contains("handler", StringComparison.Ordinal);
        var definition = Parse(WithATidy(handled ? succeeds ? "success" : "failure" : null));
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var tidyEnds = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var checkedAgain = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var checking = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var checks = 0;
        var runner = ChangingOne()
            .OnAsync("tidy", async (run, token) =>
            {
                if (run.Instance == "rounds.items[0].tidy")
                {
                    await tidyEnds.Task.WaitAsync(token);
                    return succeeds ? FlowStepResult.Ended(passed: true, HarnessExit.Success) : FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "the tidy failed");
                }

                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            })
            .OnAsync("check", async (run, token) =>
            {
                if (Interlocked.Increment(ref checks) > 1)
                {
                    checking.TrySetResult();
                    await checkedAgain.Task.WaitAsync(token);
                }

                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });

        using (records)
        {
            var coordinator = CoordinatorOf(definition, runner, records, harness, layout);
            _ = await coordinator.RunAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            // The update's plan is checked while the item's tidy runs; a safe pause is asked, which leaves the tidy running
            // and records how it ends - before the piece is placed against the item, where it fails, and once the item is
            // being ended for the update, where it succeeds.
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("rounds.items[0].tidy").WaitAsync(Bound, Token);
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.OfferAmendmentAsync("the one item is different").WaitAsync(Bound, Token)).How);
            await checking.Task.WaitAsync(Bound, Token);

            if (succeeds)
            {
                checkedAgain.TrySetResult();
                _ = await UntilAsync(harness, layout, flow => flow.Steps.Single(step => step.Instance == "rounds.items[0]").EndedFor == "u1");
            }

            coordinator.RequestPause("command");
            _ = await UntilAsync(harness, layout, flow => flow.Pause is not null);
            tidyEnds.TrySetResult();
            _ = await UntilAsync(harness, layout, flow => flow.Steps.Single(step => step.Instance == "rounds.items[0].tidy").State != nameof(FlowInstanceState.Running));
            checkedAgain.TrySetResult();
            Assert.Equal(FlowRunStatus.Paused, (await session.WaitAsync(Bound, Token)).Status);
        }

        // The item came to rest, the tidy's ending given up with it: its failure owed no more, its handler left.
        var flow = harness.OrchestrationStore.ReadFlow(layout)!;
        Assert.Equal((nameof(FlowInstanceState.Stopped), "u1"), (flow.Steps.Single(step => step.Instance == "rounds.items[0]").State, flow.Steps.Single(step => step.Instance == "rounds.items[0]").EndedFor));
        var tidy = flow.Steps.Single(step => step.Instance == "rounds.items[0].tidy");
        Assert.Equal((succeeds ? nameof(FlowInstanceState.Done) : nameof(FlowInstanceState.Failed), null), (tidy.State, tidy.Failure));
        Assert.Equal<IEnumerable<FlowHandlerState>>(handled ? [new FlowHandlerState("after-tidy", "left")] : [], tidy.Handlers ?? []);

        // The status of the records counts nothing the item owes: no failure owed, no raise owed.
        var facts = FlowStatus.Facts(definition, flow, harness.OrchestrationStore.ReadFlowQuestions(layout), UpdatesOf(harness, layout), new FlowEngineState(FlowEngineState.None, null, []), DateTimeOffset.UtcNow);
        Assert.DoesNotContain(facts, line => line.Contains("owed to the session that goes on", StringComparison.Ordinal) || line.Contains("an ending owes a raise", StringComparison.Ordinal));

        if (shape.EndsWith("in an older build's records", StringComparison.Ordinal))
        {
            // The records as an older build left them: the failure owed in the item at rest, and its handler owed.
            var owedFile = Path.Combine(layout.InstanceDirectory("rounds.items[0].tidy", tidy.Agent), OrchestratorLayout.StepRecordFileName);
            var owed = tidy with { Failure = FlowStepRecord.NameOf(FlowFailure.Owed), Handlers = [new FlowHandlerState("after-tidy", "owed")] };
            harness.OrchestrationStore.WriteFlow(layout, flow with { Steps = [.. flow.Steps.Select(step => step.Instance == tidy.Instance ? owed : step)] });
            harness.OrchestrationStore.WriteStepRecord(owedFile, harness.OrchestrationStore.ReadStepRecord(owedFile)! with { Failure = owed.Failure, Handlers = owed.Handlers });
        }

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            // The visit again runs in the item's place and asks at its probe: nothing is raised into the item at rest, and the
            // failure never reaches the item's group, which would fail the round.
            var resumed = CoordinatorOf(definition, ChangingOne(), again, harness, layout, ResumeOf(harness, layout, definition));
            var end = await resumed.RunAsync(Token).WaitAsync(Bound, Token);
            Assert.True(FlowRunStatus.Paused == end.Status, end.Summary);
            Assert.Equal("rounds.items[1].probe", Assert.Single(resumed.OpenQuestions).Instance);
            Assert.Equal(FlowInstanceState.Running, resumed.Instances["rounds.items"].State);
            Assert.DoesNotContain(resumed.Instances.Keys, id => id.StartsWith("rounds.items[0].after-tidy+", StringComparison.Ordinal));
            Assert.Equal(FlowInstanceState.Done, resumed.Instances["rounds.items[1].tidy"].State);
        }

        var after = harness.OrchestrationStore.ReadFlow(layout)!.Steps.Single(step => step.Instance == "rounds.items[0].tidy");
        Assert.Equal((null, null), (after.Failure, after.HandledBy));
        Assert.Equal<IEnumerable<FlowHandlerState>>(handled ? [new FlowHandlerState("after-tidy", "left")] : [], after.Handlers ?? []);
    }

    /// <summary>
    /// A redirect a visit of the recovery an older build recorded owes, asking, which a plan update then drops with the work
    /// item it brings to rest, is said decided by the visit's own record in the drop's own write: the drop starts the list
    /// that visit kept none of, naming what the redirect sent back - so a crash between the drop and the question's
    /// withdrawal leaves a question asking of nothing beside a visit whose record says what it decided, never one the
    /// resume would read as a rerun its redirect never wrote. The session that takes the run up after asks nothing of it
    /// and sends nothing back into the item, which comes to rest and is visited again.
    /// </summary>
    [Fact]
    public async Task AnOlderBuildsRedirectAPlanUpdateDrops_IsSaidDecidedByItsVisitsRecord_InTheDropsOwnWrite()
    {
        using var temp = new TempDirectory();
        var definition = Parse(WithAGroupTheRecoverySendsBack()) with { MaxOpenAgents = 3 };
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        // The first session is stopped while the update's plan is checked, the redirect owed asking.
        await UntilThePlacementCrashesAsync(definition, records, new CrashingRecords(records, _ => false), harness, layout, planStands: false);

        // The records as the older build left them: the visit's record keeps no list of reruns.
        var flow = harness.OrchestrationStore.ReadFlow(layout)!;
        Assert.True(flow.Redirects is [{ Handler: "rounds.items[0].recover", Question: not null }]);
        harness.OrchestrationStore.WriteFlow(layout, flow with { Steps = [.. flow.Steps.Select(step => step with { Reruns = null })] });
        var visitFile = Path.Combine(layout.InstanceDirectory("rounds.items[0].recover", flow.Steps.Single(step => step.Instance == "rounds.items[0].recover").Agent), OrchestratorLayout.StepRecordFileName);
        harness.OrchestrationStore.WriteStepRecord(visitFile, harness.OrchestrationStore.ReadStepRecord(visitFile)! with { Reruns = null });

        // The session that takes the run up places the piece once the plan stands, and the process ends at the drop's write.
        var (_, _, second) = Records("r1", temp.Path, definition);
        var owed = false;
        var crashing = new CrashingRecords(second, _ => false, picksRun: run =>
        {
            var held = run.Redirects?.Any(redirect => redirect.Handler == "rounds.items[0].recover") == true;
            owed |= held;
            return owed && !held;
        });

        using (second)
        {
            _ = await CoordinatorOf(definition, ChangingOne(), crashing, harness, layout, ResumeOf(harness, layout, definition)).RunAsync(Token).WaitAsync(Bound, Token);
            Assert.True(crashing.Ended);
        }

        // The drop's own write said the rerun decided, in the visit's record; the question it asked is open still.
        Assert.Equal<IEnumerable<string>>(["rounds.items[0].fixit"], harness.OrchestrationStore.ReadStepRecord(visitFile)!.Reruns!);
        Assert.Equal("open", Assert.Single(harness.OrchestrationStore.ReadFlowQuestions(layout)!.Questions, question => question.Kind == "openAgents").State);

        var (_, _, third) = Records("r1", temp.Path, definition);

        using (third)
        {
            var resumed = CoordinatorOf(definition, ChangingOne(), third, harness, layout, ResumeOf(harness, layout, definition));
            _ = await resumed.RunAsync(Token).WaitAsync(Bound, Token);
            Assert.Equal("rounds.items[1].probe", Assert.Single(resumed.OpenQuestions).Instance);
            Assert.Null(resumed.Instances["rounds.items[0].fixit"].LeftBy);
            Assert.DoesNotContain(resumed.Instances.Keys, id => id == "rounds.items[0].fixit+2");
        }

        Assert.Equal("withdrawn", Assert.Single(harness.OrchestrationStore.ReadFlowQuestions(layout)!.Questions, question => question.Kind == "openAgents").State);
        Assert.Equal<IEnumerable<string>>(["rounds.items[0].fixit"], harness.OrchestrationStore.ReadStepRecord(visitFile)!.Reruns!);
    }

    /// <summary>
    /// The first session of a run of <see cref="WithAGroupTheRecoverySendsBack"/>, over <paramref name="crashing"/>, until
    /// the process ends where they say: the item's group fails to the recovery, whose visit puts it right while the plan
    /// update the session is offered is being checked - its redirect back to the group, which would leave the group's agent
    /// open, asks - beside the item's probe, which asks, and its tidy, which runs on; then the plan stands, and its one
    /// piece is placed against the item, under way, which is brought to rest. Or, where the plan is not to stand, the session
    /// is stopped there, the redirect owed asking and the plan still being checked.
    /// </summary>
    /// <param name="definition">The run's definition, which holds one agent more than the item's.</param>
    /// <param name="records">The run's records, closed once the session has ended.</param>
    /// <param name="crashing">The records the session writes through, which end the process.</param>
    /// <param name="harness">The run's services.</param>
    /// <param name="layout">The run's layout.</param>
    /// <param name="planStands">Whether the plan stands in the session, or the session is stopped while it is checked.</param>
    private static async Task UntilThePlacementCrashesAsync(WorkflowDefinition definition, FlowRunRecords records, CrashingRecords crashing, HarnessFactory harness, OrchestratorLayout layout, bool planStands = true)
    {
        var mended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var checkedAgain = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var checking = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var checks = 0;
        var runner = ChangingOne()
            .OnAsync("tidy", async (run, token) =>
            {
                if (run.Instance == "rounds.items[0].tidy")
                {
                    await Task.Delay(Timeout.Infinite, token);
                }

                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            })
            .On("verify", run => run.Instance == "rounds.items[0].fixit.verify"
                ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)")
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .OnAsync("mend", async (run, token) =>
            {
                await mended.Task.WaitAsync(token);
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            })
            .OnAsync("check", async (run, token) =>
            {
                if (Interlocked.Increment(ref checks) > 1)
                {
                    checking.TrySetResult();
                    await checkedAgain.Task.WaitAsync(token);
                }

                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });

        using (records)
        {
            var coordinator = CoordinatorOf(definition, runner, crashing, harness, layout);

            _ = await coordinator.RunAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            // The recovery puts the item's group right while the update's plan is being checked: the visit's redirect back to
            // the group, which would leave the group's agent open, asks; the plan stands, and the item is brought to rest.
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("rounds.items[0].recover.mend").WaitAsync(Bound, Token);
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.OfferAmendmentAsync("the one item is different").WaitAsync(Bound, Token)).How);
            await checking.Task.WaitAsync(Bound, Token);
            mended.TrySetResult();
            _ = await UntilAsync(harness, layout, flow => flow.Redirects is [{ Handler: "rounds.items[0].recover", Question: not null }]);

            if (planStands)
            {
                checkedAgain.TrySetResult();
                _ = await UntilAsync(harness, layout, _ => crashing.Ended);
            }

            coordinator.RequestStop();
            _ = await session.WaitAsync(Bound, Token);
        }
    }

    /// <summary>
    /// The flow of <see cref="WithLint"/> whose work item holds <c>review</c>, a reason step in the item's agent after its
    /// build that reports what it meets to the triage of the flow's top level, whose fix the recovery there makes.
    /// </summary>
    private static string WithAReviewThatReports()
        => WithLint().Replace(
            "          - name: probe\n",
            "          - name: review\n            type: reason\n            agent: builder\n            in: make\n            dependsOn: [build]\n            prompt: review.md\n            outputs: review.json\n            onPreExisting: triage\n          - name: probe\n",
            StringComparison.Ordinal)
            + "\n"
            + """
              - name: triage
                type: reason
                prompt: triage.md
                outputs: pre-existing.json
                raised: preExisting
                onAddress: recover
            recover:
              onSuccess: failed-step
              onFailure: pause
              steps:
                - name: mend
                  type: orient
            """;

    /// <summary>
    /// A reporter in a work item a plan update is bringing to rest is not run again when the fix of what it reported ends:
    /// the visit of the recovery that fixed it ends done while the item's lint is still in flight, and its work is done
    /// again in the item visited in its place - nothing is sent back into an item being brought to rest. The item comes to
    /// rest and is visited again, its review run once there.
    /// </summary>
    [Fact]
    public async Task AReporterInAWorkItemBeingBroughtToRest_IsNotRunAgainWhenItsFixEnds()
    {
        using var temp = new TempDirectory();
        var definition = Parse(WithAReviewThatReports());
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var lint = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var mended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runner = ChangingOne()
            .OnAsync("lint", async (run, token) =>
            {
                if (run.Instance == "rounds.items[0].lint")
                {
                    await lint.Task.WaitAsync(token);
                }

                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            })
            .On("review", run => run.Instance == "rounds.items[0].review"
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [new FlowPreExistingReport("a hole the review met", "what it is", "src/Parser.cs", "read the file and saw it", true)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("triage", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["course"] = "fix",
                ["title"] = run.Issue!.Title,
                ["description"] = "what it is",
                ["why"] = "it is in the work's way",
                ["where"] = new JsonArray("src/Parser.cs"),
            }))
            .OnAsync("mend", async (run, token) =>
            {
                await mended.Task.WaitAsync(token);
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });

        using (records)
        {
            var coordinator = CoordinatorOf(definition, runner, records, harness, layout);

            _ = await coordinator.RunAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            // The item's review reports an issue the triage sends to fix, and the recovery's mend works on it while the
            // item's lint is in flight; the amendment brings the item to rest, and the fix ends done before it is at rest.
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("recover.mend").WaitAsync(Bound, Token);
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.OfferAmendmentAsync("the one item is different").WaitAsync(Bound, Token)).How);
            _ = await UntilAsync(harness, layout, flow => flow.Steps.Any(step => step.Instance == "rounds.items[0]" && step.EndedFor == "u1"));
            mended.TrySetResult();
            _ = await UntilAsync(harness, layout, flow => flow.Steps.Any(step => step.Instance == "recover" && step.State == nameof(FlowInstanceState.Done)));

            // Nothing of the item is sent back; it comes to rest once its lint ends, and is visited again.
            Assert.True(harness.OrchestrationStore.ReadFlow(layout)!.Redirects is null or []);
            Assert.Null(coordinator.Instances["rounds.items[0].review"].LeftBy);
            lint.TrySetResult();
            _ = await session.WaitAsync(Bound, Token);

            Assert.Equal("rounds.items[1].probe", coordinator.OpenQuestions.Single().Instance);
            Assert.Equal(["rounds.items[0].review", "rounds.items[1].review"], runner.Started.Where(started => started.Contains(".review", StringComparison.Ordinal)));
            Assert.Equal((nameof(FlowInstanceState.Stopped), "u1"), (coordinator.Instances["rounds.items[0]"].State.ToString(), coordinator.Instances["rounds.items[0]"].EndedFor));
        }
    }

    /// <summary>
    /// The flow of <see cref="Flow"/> whose work item holds a nested group before its build, as the shipped workflow's
    /// reconcile does: <c>catch-up</c>, a machine step, then <c>settle</c>, a reason step in the item's agent; the build
    /// waits for the group.
    /// </summary>
    private static string WithReconcile()
        => Flow.Replace(
            "          - name: probe\n",
            "          - name: reconcile\n            dependsOn: [make]\n            steps:\n              - name: catch-up\n                type: orient\n              - name: settle\n                type: reason\n                agent: builder\n                in: make\n                dependsOn: [catch-up]\n                prompt: settle.md\n                outputs: out.json\n          - name: probe\n",
            StringComparison.Ordinal).Replace(
            "            dependsOn: [make]\n            prompt: build.md\n",
            "            dependsOn: [make, reconcile]\n            prompt: build.md\n",
            StringComparison.Ordinal);

    /// <summary>The runner of <see cref="WithReconcile"/> that changes "one", whose first run of <paramref name="held"/> stays in flight until its attempt is ended, and every later run answers at once.</summary>
    private static FakeRunner HoldingFirst(string held)
    {
        var runs = 0;

        return ChangingOne().OnAsync(held, async (_, token) =>
        {
            if (Interlocked.Increment(ref runs) == 1)
            {
                await Task.Delay(Timeout.Infinite, token);
            }

            return FlowStepResult.Ended(passed: true, HarnessExit.Success);
        });
    }

    /// <summary>How every instance of the first item's nested group, and the item itself, stands in the run's records: its state, and the update it was ended for.</summary>
    private static IReadOnlyList<(string Instance, string State, string? EndedFor)> NestedOf(HarnessFactory harness, OrchestratorLayout layout)
    {
        var steps = harness.OrchestrationStore.ReadFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);

        return [.. new[] { "rounds.items[0]", "rounds.items[0].reconcile", "rounds.items[0].reconcile.catch-up", "rounds.items[0].reconcile.settle" }
            .Select(id => (id, steps[id].State, steps[id].EndedFor))];
    }

    /// <summary>
    /// A group nested in an instance a plan update is bringing to rest whose every step has ended while another step of
    /// the instance is still in flight stays open: it never ends done over work the update takes back, and ends stopped
    /// for the update with the instance once the instance has come to rest.
    /// </summary>
    [Fact]
    public async Task ANestedGroupWhoseStepsHaveEnded_InAnInstanceBroughtToRest_EndsStoppedForTheUpdate_NeverDone()
    {
        using var temp = new TempDirectory();
        var definition = Parse(WithLint().Replace(
            "          - name: probe\n",
            "          - name: reconcile\n            dependsOn: [make]\n            steps:\n              - name: catch-up\n                type: orient\n          - name: probe\n",
            StringComparison.Ordinal));
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = ChangingOne();
        var lint = runner.Hold("lint");
        var catchUp = runner.Hold("catch-up");

        using (records)
        {
            var coordinator = CoordinatorOf(definition, runner, records, harness, layout);

            _ = await coordinator.RunAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            // The piece is placed while the lint and the nested catch-up are in flight; the catch-up ends first, which
            // ends every step of its group, and the lint after it.
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("rounds.items[0].lint").WaitAsync(Bound, Token);
            await runner.StartedAsync("rounds.items[0].reconcile.catch-up").WaitAsync(Bound, Token);
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.OfferAmendmentAsync("the one item is different").WaitAsync(Bound, Token)).How);
            _ = await UntilAsync(harness, layout, flow => flow.Steps.Any(step => step.Instance == "rounds.items[0]" && step.EndedFor == "u1"));
            catchUp.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            _ = await UntilAsync(harness, layout, flow => flow.Steps.Any(step => step.Instance == "rounds.items[0].reconcile.catch-up" && step.State == nameof(FlowInstanceState.Done)));
            lint.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            _ = await session.WaitAsync(Bound, Token);

            Assert.Equal("rounds.items[1].probe", coordinator.OpenQuestions.Single().Instance);
            var steps = harness.OrchestrationStore.ReadFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
            Assert.Equal((nameof(FlowInstanceState.Stopped), "u1"), (steps["rounds.items[0].reconcile"].State, steps["rounds.items[0].reconcile"].EndedFor));
        }
    }

    /// <summary>
    /// An instance of the work-item group whose only step under way is one of a group nested in it has begun: a changed
    /// piece against it brings it to rest and visits it again in its place, never gives it the piece's item in the place
    /// of its own while that step works on the item it had. The second item's nested catch-up starts while its agent waits
    /// for the first item's to close.
    /// </summary>
    [Fact]
    public async Task AnInstanceWhoseNestedStepHasStarted_HasBegun_AndIsBroughtToRestForAChangedPiece()
    {
        using var temp = new TempDirectory();
        var definition = Parse(WithReconcile().Replace(
            "          - name: reconcile\n            dependsOn: [make]\n",
            "          - name: reconcile\n",
            StringComparison.Ordinal)) with { MaxOpenAgents = 1 };
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var two = Item("two");
        two["title"] = "The two item, done differently";
        var caughtUp = new TaskCompletionSource<FlowStepResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var runner = new FakeRunner()
            .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"), Item("two"))))
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = run.Read!["items"]!.ToNode()!.DeepClone(),
            }))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(
                new JsonArray(Piece("changed", two.DeepClone(), "the two item is done differently")),
                Item("one"),
                two)))
            .OnAsync("catch-up", (run, _) => run.Instance == "rounds.items[1].reconcile.catch-up" ? caughtUp.Task : Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success)));

        using (records)
        {
            var coordinator = CoordinatorOf(definition, runner, records, harness, layout);

            _ = await coordinator.RunAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("rounds.items[1].reconcile.catch-up").WaitAsync(Bound, Token);
            Assert.Equal(nameof(FlowInstanceState.NotStarted), harness.OrchestrationStore.ReadFlow(layout)!.Steps.Single(step => step.Instance == "rounds.items[1].make").State);
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.OfferAmendmentAsync("the two item is different").WaitAsync(Bound, Token)).How);

            // The piece brings the second item to rest; its catch-up runs to its own end there, and it is visited again.
            _ = await UntilAsync(harness, layout, flow => flow.Steps.Any(step => step.Instance == "rounds.items[1]" && step.EndedFor == "u1"));
            caughtUp.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            _ = await session.WaitAsync(Bound, Token);

            var steps = harness.OrchestrationStore.ReadFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
            Assert.Equal((nameof(FlowInstanceState.Stopped), "u1"), (steps["rounds.items[1]"].State, steps["rounds.items[1]"].EndedFor));
            Assert.Equal("The two item", (steps["rounds.items[1]"].Item as JsonObject)?["title"]?.GetValue<string>());
            Assert.Equal("The two item, done differently", (steps["rounds.items[2]"].Item as JsonObject)?["title"]?.GetValue<string>());
            var piece = UpdatesOf(harness, layout).Updates.Single().ThePieces.Single();
            Assert.Equal(("rounds.items[1]", "rounds.items[2]"), (piece.Placed, piece.Again));
        }
    }

    /// <summary>
    /// A reason step of a group nested in an instance a plan update brings to rest is one of the instance's steps: it is
    /// asked for its handoff in its own conversation and stopped for the update, the group around it ends stopped for
    /// the update once every step of the instance has ended, and the instance comes to rest and is visited again in its
    /// place.
    /// </summary>
    [Fact]
    public async Task AReasonStepOfANestedGroup_InAnInstanceBroughtToRest_IsAskedForItsHandoff_AndTheInstanceComesToRest()
    {
        using var temp = new TempDirectory();
        var definition = Parse(WithReconcile());
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = HoldingFirst("settle");

        using (records)
        {
            var coordinator = CoordinatorOf(definition, runner, records, harness, layout);

            _ = await coordinator.RunAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            // The amendment reaches the session while the nested settle is in flight.
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("rounds.items[0].reconcile.settle").WaitAsync(Bound, Token);
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.OfferAmendmentAsync("the one item is different").WaitAsync(Bound, Token)).How);
            _ = await session.WaitAsync(Bound, Token);

            Assert.Equal("rounds.items[1].probe", coordinator.OpenQuestions.Single().Instance);
            Assert.Equal(
                [
                    ("rounds.items[0]", nameof(FlowInstanceState.Stopped), "u1"),
                    ("rounds.items[0].reconcile", nameof(FlowInstanceState.Stopped), "u1"),
                    ("rounds.items[0].reconcile.catch-up", nameof(FlowInstanceState.Done), null),
                    ("rounds.items[0].reconcile.settle", nameof(FlowInstanceState.Stopped), "u1"),
                ],
                NestedOf(harness, layout));

            var steps = harness.OrchestrationStore.ReadFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
            Assert.Equal("agent", steps["rounds.items[0].reconcile.settle"].Handoff?.By);
            Assert.Equal((nameof(FlowInstanceState.Skipped), "ended for update u1"), (steps["rounds.items[0].build"].State, steps["rounds.items[0].build"].SkippedBecause));
            Assert.Single(runner.Started, started => started == "rounds.items[0].reconcile.settle");

            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            var end = await coordinator.RunAsync(Token).WaitAsync(Bound, Token);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        }
    }

    /// <summary>
    /// A session its cancellation token ends while a plan update's handoff turn runs ends once the turn has answered,
    /// keeping what the turn gave - the step stopped for the update, its handoff written - and decides nothing more: the
    /// instance is neither brought to rest nor visited again, and nothing of a visit again is made or started, for a
    /// session its token ends draws and starts nothing once it has. The next session does both, and asks the visit
    /// again's probe.
    /// </summary>
    [Fact]
    public async Task ASessionItsTokenEndsWhileAPlanUpdatesHandoffTurnRuns_VisitsNothingAgainUntilTheNextSession()
    {
        using var temp = new TempDirectory();
        var definition = Parse(WithReconcile());
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var handingOff = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handedOff = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runs = 0;
        var runner = ChangingOne().OnAsync("settle", async (run, _) =>
        {
            if (Interlocked.Increment(ref runs) > 1)
            {
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            }

            // Its handoff turn, answered only once the test lets it: the session waits on it as the token ends it.
            await run.Telling!.Handoff.WhenAsked.WaitAsync(Token);
            handingOff.TrySetResult();
            await handedOff.Task.WaitAsync(Token);
            return FlowStepResult.Ended(passed: false, HarnessExit.Incomplete, "handed off");
        });

        using (records)
        {
            // A clock that passes no bound of its own: the turn ends only as the step's runner answers it.
            var coordinator = CoordinatorOf(definition, runner, records, harness, layout, clock: new TimerClock());

            _ = await coordinator.RunAsync(Token).WaitAsync(Bound, Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            using var ending = CancellationTokenSource.CreateLinkedTokenSource(Token);
            var session = coordinator.RunAsync(ending.Token);
            await runner.StartedAsync("rounds.items[0].reconcile.settle").WaitAsync(Bound, Token);
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.OfferAmendmentAsync("the one item is different").WaitAsync(Bound, Token)).How);
            await handingOff.Task.WaitAsync(Bound, Token);
            List<string> startedBefore = [.. runner.Started];

            await ending.CancelAsync();
            handedOff.SetResult();

            _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.WaitAsync(Bound, Token));

            var steps = harness.OrchestrationStore.ReadFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);

            Assert.Equal(startedBefore, runner.Started);
            Assert.DoesNotContain(steps.Keys, id => id.StartsWith("rounds.items[1]", StringComparison.Ordinal));
            Assert.Equal(
                [
                    ("rounds.items[0]", nameof(FlowInstanceState.Running), "u1"),
                    ("rounds.items[0].reconcile", nameof(FlowInstanceState.Running), null),
                    ("rounds.items[0].reconcile.catch-up", nameof(FlowInstanceState.Done), null),
                    ("rounds.items[0].reconcile.settle", nameof(FlowInstanceState.Stopped), "u1"),
                ],
                NestedOf(harness, layout));
            Assert.Equal("agent", steps["rounds.items[0].reconcile.settle"].Handoff?.By);
            Assert.DoesNotContain("rounds.items[0].build", steps.Keys);

            _ = await coordinator.RunAsync(Token).WaitAsync(Bound, Token);

            Assert.Equal("rounds.items[1].probe", coordinator.OpenQuestions.Single().Instance);
            Assert.Equal(
                [
                    ("rounds.items[0]", nameof(FlowInstanceState.Stopped), "u1"),
                    ("rounds.items[0].reconcile", nameof(FlowInstanceState.Stopped), "u1"),
                    ("rounds.items[0].reconcile.catch-up", nameof(FlowInstanceState.Done), null),
                    ("rounds.items[0].reconcile.settle", nameof(FlowInstanceState.Stopped), "u1"),
                ],
                NestedOf(harness, layout));
        }
    }

    /// <summary>
    /// A machine step of a group nested in an instance a plan update is bringing to rest, which a stop stopped, is not run
    /// again at the resume: it ends stopped for the update, the group around it too, and the session visits the instance
    /// again in its place.
    /// </summary>
    [Fact]
    public async Task AStepOfANestedGroupAStopStopped_InAnInstanceBroughtToRest_IsNotRunAgainAtTheResume()
    {
        using var temp = new TempDirectory();
        var definition = Parse(WithReconcile());
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = HoldingFirst("catch-up");

        using (records)
        {
            var coordinator = CoordinatorOf(definition, runner, records, harness, layout);

            _ = await coordinator.RunAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            // The item is being brought to rest, the nested catch-up in flight, when the run is stopped.
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("rounds.items[0].reconcile.catch-up").WaitAsync(Bound, Token);
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.OfferAmendmentAsync("the one item is different").WaitAsync(Bound, Token)).How);
            _ = await UntilAsync(harness, layout, flow => flow.Steps.Any(step => step.Instance == "rounds.items[0]" && step.EndedFor == "u1"));

            coordinator.RequestStop();
            var stopped = await session.WaitAsync(Bound, Token);
            Assert.True(FlowRunStatus.Stopped == stopped.Status, stopped.Summary);
        }

        var (_, _, again) = Records("r1", temp.Path, definition);
        var resumedRunner = ChangingOne();

        using (again)
        {
            var resumed = CoordinatorOf(definition, resumedRunner, again, harness, layout, ResumeOf(harness, layout, definition));
            _ = await resumed.RunAsync(Token).WaitAsync(Bound, Token);

            Assert.Equal("rounds.items[1].probe", resumed.OpenQuestions.Single().Instance);
            Assert.DoesNotContain(resumedRunner.Started, started => started.StartsWith("rounds.items[0].", StringComparison.Ordinal));
            Assert.Equal(
                [
                    ("rounds.items[0]", nameof(FlowInstanceState.Stopped), "u1"),
                    ("rounds.items[0].reconcile", nameof(FlowInstanceState.Stopped), "u1"),
                    ("rounds.items[0].reconcile.catch-up", nameof(FlowInstanceState.Stopped), "u1"),
                    ("rounds.items[0].reconcile.settle", nameof(FlowInstanceState.Skipped), null),
                ],
                NestedOf(harness, layout));
        }
    }

    /// <summary>
    /// A crash while an instance with a step of a nested group in flight is brought to rest loses nothing: the session
    /// that takes the run up ends that step stopped for the update - it never runs again, and nothing waits on a runner
    /// the crash ended - and the instance comes to rest and is visited again in its place.
    /// </summary>
    [Fact]
    public async Task ACrashWithAStepOfANestedGroupInFlight_InAnInstanceBroughtToRest_IsGoneOnFromByTheResume()
    {
        using var temp = new TempDirectory();
        var definition = Parse(WithReconcile());
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = HoldingFirst("catch-up");
        var crashing = new CrashingRecords(records, updates => updates.Updates.Any(update => update.State == FlowUpdateStates.Done));

        using (records)
        {
            var coordinator = CoordinatorOf(definition, runner, crashing, harness, layout);

            _ = await coordinator.RunAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            // The process ends once the update is done, the nested catch-up still in flight; the session's own end is
            // never written.
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("rounds.items[0].reconcile.catch-up").WaitAsync(Bound, Token);
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.OfferAmendmentAsync("the one item is different").WaitAsync(Bound, Token)).How);
            _ = await UntilAsync(harness, layout, _ => crashing.Ended);
            coordinator.RequestStop();
            _ = await session.WaitAsync(Bound, Token);
        }

        // On disk: the nested catch-up in flight, as the crash left it.
        var cut = harness.OrchestrationStore.ReadFlow(layout)!.Steps.Single(step => step.Instance == "rounds.items[0].reconcile.catch-up");
        Assert.Equal((nameof(FlowInstanceState.Running), (string?)null), (cut.State, cut.EndedFor));

        var (_, _, again) = Records("r1", temp.Path, definition);
        var resumedRunner = ChangingOne();

        using (again)
        {
            var resumed = CoordinatorOf(definition, resumedRunner, again, harness, layout, ResumeOf(harness, layout, definition));
            _ = await resumed.RunAsync(Token).WaitAsync(Bound, Token);

            Assert.Equal("rounds.items[1].probe", resumed.OpenQuestions.Single().Instance);
            Assert.DoesNotContain(resumedRunner.Started, started => started.StartsWith("rounds.items[0].", StringComparison.Ordinal));
            Assert.Equal(
                [
                    ("rounds.items[0]", nameof(FlowInstanceState.Stopped), "u1"),
                    ("rounds.items[0].reconcile", nameof(FlowInstanceState.Stopped), "u1"),
                    ("rounds.items[0].reconcile.catch-up", nameof(FlowInstanceState.Stopped), "u1"),
                    ("rounds.items[0].reconcile.settle", nameof(FlowInstanceState.Skipped), null),
                ],
                NestedOf(harness, layout));
        }
    }

    /// <summary>
    /// A reason step of a nested group that a safe pause stopped, and that the resume gives a new attempt, never starts in
    /// an instance a plan update taken meanwhile brings to rest: it is held while the update is planned, skipped as the
    /// piece is placed, and the instance comes to rest and is visited again in its place.
    /// </summary>
    [Fact]
    public async Task AStepOfANestedGroupAPauseStopped_NeverStartsInAnInstanceBroughtToRest()
    {
        using var temp = new TempDirectory();
        var definition = Parse(WithReconcile());
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = HoldingFirst("settle");

        using (records)
        {
            var coordinator = CoordinatorOf(definition, runner, records, harness, layout);

            _ = await coordinator.RunAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            // The run is paused safely while the nested settle is in flight: it hands off and stops.
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("rounds.items[0].reconcile.settle").WaitAsync(Bound, Token);
            coordinator.RequestPause("command");
            var paused = await session.WaitAsync(Bound, Token);
            Assert.True(FlowRunStatus.Paused == paused.Status, paused.Summary);

            // The amendment is taken while the run is paused, and the next session plans it and places its piece.
            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("the one item is different", "amend-orchestrator-request", out var problem), problem ?? "taken");
            _ = await coordinator.RunAsync(Token).WaitAsync(Bound, Token);

            Assert.Equal("rounds.items[1].probe", coordinator.OpenQuestions.Single().Instance);
            Assert.Single(runner.Started, started => started == "rounds.items[0].reconcile.settle");

            var steps = harness.OrchestrationStore.ReadFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
            Assert.Equal(
                (nameof(FlowInstanceState.Skipped), "withdrawn before it started: ended for update u1"),
                (steps["rounds.items[0].reconcile.settle"].State, steps["rounds.items[0].reconcile.settle"].SkippedBecause));
            Assert.Equal(
                [("rounds.items[0]", nameof(FlowInstanceState.Stopped), "u1"), ("rounds.items[0].reconcile", nameof(FlowInstanceState.Stopped), "u1")],
                NestedOf(harness, layout).Take(2));
        }
    }

    /// <summary>
    /// A crash after the instance visited again in the place of one brought to rest is made, before its entry names it,
    /// loses nothing: the instance brought to rest is still being brought to rest at the resume, the visit made again is
    /// found by what it visits again - never made twice - and the piece's entry names it.
    /// </summary>
    [Fact]
    public async Task ACrashOnceTheVisitMadeAgainIsMade_BeforeTheOldInstanceEnds_LosesNothing()
    {
        using var temp = new TempDirectory();
        var definition = Parse();
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = ChangingOne();
        _ = runner.Hold("build");
        var crashing = new CrashingRecords(records, updates => updates.Updates.Any(update => update.ThePieces.Any(piece => piece.Again is not null)), lands: false);

        using (records)
        {
            var coordinator = CoordinatorOf(definition, runner, crashing, harness, layout);

            _ = await coordinator.RunAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("rounds.items[0].build");
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.OfferAmendmentAsync("the one item is different").WaitAsync(Bound, Token)).How);
            _ = await session.WaitAsync(Bound, Token);
            Assert.True(crashing.Ended);
        }

        // On disk: the old instance still being brought to rest, and its piece's entry naming no visit made again.
        Assert.Null(UpdatesOf(harness, layout).Updates.Single().ThePieces.Single().Again);
        var before = harness.OrchestrationStore.ReadFlow(layout)!.Steps.Single(step => step.Instance == "rounds.items[0]");
        Assert.Equal((nameof(FlowInstanceState.Running), "u1"), (before.State, before.EndedFor));

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var resumed = CoordinatorOf(definition, ChangingOne(), again, harness, layout, ResumeOf(harness, layout, definition));
            _ = await resumed.RunAsync(Token).WaitAsync(Bound, Token);

            Assert.Equal("rounds.items[1].probe", resumed.OpenQuestions.Single().Instance);
            Assert.True(resumed.TryAnswer(resumed.OpenQuestions.Single().Id, "go", null, out _));
            var end = await resumed.RunAsync(Token).WaitAsync(Bound, Token);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);

            var piece = UpdatesOf(harness, layout).Updates.Single().ThePieces.Single();
            Assert.Equal(("rounds.items[0]", "rounds.items[1]", "rounds.items[1].build", "done"), (piece.Placed, piece.Again, piece.CarriedBy, piece.Ended));
            var steps = harness.OrchestrationStore.ReadFlow(layout)!.Steps;
            Assert.Equal((nameof(FlowInstanceState.Stopped), "u1"), steps.Where(step => step.Instance == "rounds.items[0]").Select(step => (step.State, step.EndedFor)).Single());
            Assert.DoesNotContain(steps, step => step.Instance == "rounds.items[2]");
        }
    }

    /// <summary>
    /// Placing the pieces of a second update is made once from its entry, however often it is called, against an
    /// instance an earlier update visited again too: a crash after the second update brought that instance to rest, and
    /// before it was done, leaves the instance its own - the resume neither withdraws it as never begun nor makes another
    /// work item for the piece - and it comes to rest and is visited again for the second update's piece.
    /// </summary>
    [Fact]
    public async Task ASecondUpdateAgainstAnInstanceVisitedAgain_IsPlacedOnce_AcrossACrash()
    {
        using var temp = new TempDirectory();
        var definition = Parse();
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var crashing = new CrashingRecords(records, updates => updates.Updates.Any(update => update.Id == "u2" && update.State == FlowUpdateStates.Done), lands: false);

        using (records)
        {
            var coordinator = CoordinatorOf(definition, ChangingThenRemovingOne(), crashing, harness, layout);

            // To the first item's probe; the first update changes it, and it is visited again.
            _ = await coordinator.RunAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            _ = await coordinator.RunAsync(Token);
            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("the one item is different", "amend-orchestrator-request", out var problem), problem ?? "taken");
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            _ = await coordinator.RunAsync(Token);
            Assert.Equal("rounds.items[1].probe", coordinator.OpenQuestions.Single().Instance);

            // The second update takes the item back while the visit made again is begun, and the process ends before
            // the update is done.
            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("leave the one item out", "amend-orchestrator-request", out problem), problem ?? "taken");
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            _ = await coordinator.RunAsync(Token).WaitAsync(Bound, Token);
            Assert.True(crashing.Ended);
        }

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var resumed = CoordinatorOf(definition, ChangingThenRemovingOne(), again, harness, layout, ResumeOf(harness, layout, definition));
            _ = await resumed.RunAsync(Token).WaitAsync(Bound, Token);

            // The instance the second update brought to rest is visited again for its piece, which takes the work back.
            var asked = resumed.OpenQuestions.Single();
            Assert.Equal(("rounds.items[2].probe", "removed|the one item is taken back"), (asked.Instance, string.Join('|', asked.Problem.Split('|')[..2])));
            Assert.True(resumed.TryAnswer(asked.Id, "go", null, out _));
            var end = await resumed.RunAsync(Token).WaitAsync(Bound, Token);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);

            var piece = UpdatesOf(harness, layout).Updates.Single(update => update.Id == "u2").ThePieces.Single();
            Assert.Equal(("removed", "rounds.items[1]", "rounds.items[2]", "rounds.items[2].build", "done"), (piece.Kind, piece.Placed, piece.Again, piece.CarriedBy, piece.Ended));

            var steps = harness.OrchestrationStore.ReadFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
            Assert.Equal((nameof(FlowInstanceState.Stopped), "u2"), (steps["rounds.items[1]"].State, steps["rounds.items[1]"].EndedFor));
            Assert.Equal("rounds.items.withdraw", steps["rounds.items[2].build"].Step);
            Assert.DoesNotContain("rounds.items[3]", steps.Keys, StringComparer.Ordinal);
        }
    }

    /// <summary>The runner of <see cref="Flow"/> whose planner concludes "one", whose first update changes it and whose second takes it back.</summary>
    private static FakeRunner ChangingThenRemovingOne()
    {
        var again = Item("one");
        again["title"] = "The one item, done differently";
        var updates = 0;

        return ChangingOne()
            .On("planupdate", _ => Interlocked.Increment(ref updates) == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(new JsonArray(Piece("changed", again.DeepClone(), "the one item is done differently")), again.DeepClone()))
                : FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(new JsonArray(Piece("removed", again.DeepClone(), "the one item is taken back")))));
    }

    /// <summary>
    /// A crash while an instance is being brought to rest for an update - the update done, its piece placed, the step
    /// in flight not yet ended - loses nothing: the session that takes the run up reads the ending from the instance's
    /// own record, never runs the old step again, and visits the instance again in its place, of the piece's kind.
    /// </summary>
    [Fact]
    public async Task ACrashWhileAnInstanceIsBroughtToRest_IsGoneOnFromByTheResume()
    {
        using var temp = new TempDirectory();
        var definition = Parse();
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = ChangingOne();
        _ = runner.Hold("build");
        var crashing = new CrashingRecords(records, updates => updates.Updates.Any(update => update.State == FlowUpdateStates.Done));

        using (records)
        {
            var coordinator = CoordinatorOf(definition, runner, crashing, harness, layout);

            _ = await coordinator.RunAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("rounds.items[0].build");
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.OfferAmendmentAsync("the one item is different").WaitAsync(Bound, Token)).How);
            _ = await session.WaitAsync(Bound, Token);
            Assert.True(crashing.Ended);
        }

        // On disk: the update done, its piece placed in the instance that was being brought to rest, nothing visited
        // again yet.
        var placed = UpdatesOf(harness, layout).Updates.Single().ThePieces.Single();
        Assert.Equal(("rounds.items[0]", null, null), (placed.Placed, placed.Again, placed.CarriedBy));

        var (_, _, again) = Records("r1", temp.Path, definition);
        var resumedRunner = ChangingOne();

        using (again)
        {
            var resumed = CoordinatorOf(definition, resumedRunner, again, harness, layout, ResumeOf(harness, layout, definition));
            _ = await resumed.RunAsync(Token).WaitAsync(Bound, Token);

            var asked = resumed.OpenQuestions.Single();
            Assert.Equal("rounds.items[1].probe", asked.Instance);
            Assert.Equal(["changed", "the one item is done differently"], asked.Problem.Split('|')[..2]);
            Assert.DoesNotContain("rounds.items[0].build", resumedRunner.Started);

            Assert.True(resumed.TryAnswer(asked.Id, "go", null, out _));
            var end = await resumed.RunAsync(Token).WaitAsync(Bound, Token);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);

            var piece = UpdatesOf(harness, layout).Updates.Single().ThePieces.Single();
            Assert.Equal(("rounds.items[0]", "rounds.items[1]", "rounds.items[1].build", "done"), (piece.Placed, piece.Again, piece.CarriedBy, piece.Ended));
            var steps = harness.OrchestrationStore.ReadFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
            Assert.Equal((nameof(FlowInstanceState.Stopped), "u1"), (steps["rounds.items[0]"].State, steps["rounds.items[0]"].EndedFor));
            Assert.Equal("rounds.items.rebuild", steps["rounds.items[1].build"].Step);
        }
    }

    /// <summary>
    /// A crash once the instance visited again has drawn the step that carries the piece loses nothing of the visit:
    /// the session that takes the run up reads the piece, its kind and the instance it replaces from the visit's own
    /// record, so its steps read the piece as they did before the crash.
    /// </summary>
    [Fact]
    public async Task ACrashOnceTheCarrierIsDrawn_KeepsWhatTheVisitedAgainInstanceReads()
    {
        using var temp = new TempDirectory();
        var definition = Parse();
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = ChangingOne();
        _ = runner.Hold("build");
        var crashing = new CrashingRecords(records, updates => updates.Updates.Any(update => update.ThePieces.Any(piece => piece.CarriedBy is not null)));
        string before;

        using (records)
        {
            var coordinator = CoordinatorOf(definition, runner, crashing, harness, layout);

            _ = await coordinator.RunAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("rounds.items[0].build");
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.OfferAmendmentAsync("the one item is different").WaitAsync(Bound, Token)).How);
            _ = await session.WaitAsync(Bound, Token);
            Assert.True(crashing.Ended);

            // What the visit's probe asked in the process that crashed - after the crash, so never written.
            before = coordinator.OpenQuestions.Single().Problem;
            Assert.Equal(["changed", "the one item is done differently"], before.Split('|')[..2]);
        }

        var (_, _, again) = Records("r1", temp.Path, definition);
        var resumedRunner = ChangingOne();

        using (again)
        {
            var resumed = CoordinatorOf(definition, resumedRunner, again, harness, layout, ResumeOf(harness, layout, definition));
            _ = await resumed.RunAsync(Token).WaitAsync(Bound, Token);

            // The resumed visit asks word for word as the crashed one did: the piece, its kind and the account of the
            // instance it replaces all read back from the visit's own record.
            var asked = resumed.OpenQuestions.Single();
            Assert.Equal(("rounds.items[1].probe", before), (asked.Instance, asked.Problem));

            Assert.True(resumed.TryAnswer(asked.Id, "go", null, out _));
            var end = await resumed.RunAsync(Token).WaitAsync(Bound, Token);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
            Assert.Equal("done", UpdatesOf(harness, layout).Updates.Single().ThePieces.Single().Ended);
        }
    }

    /// <summary>
    /// A crash after the pieces of an update were placed and before its entry was written done places nothing twice:
    /// the session that takes the run up finds the instance the run's records name as the piece's and leaves it as it
    /// was placed - an added item stays added, carried by the step its kind names, and no second one is made.
    /// </summary>
    [Fact]
    public async Task ACrashBetweenPlacingThePiecesAndTheUpdatesEnd_PlacesNothingTwice()
    {
        using var temp = new TempDirectory();
        var definition = Parse();
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner()
            .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"))))
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(
                new JsonArray(Piece("added", Item("two"), "the parser is a second work item")),
                Item("one"),
                Item("two"))));
        var crashing = new CrashingRecords(records, updates => updates.Updates.Any(update => update.State == FlowUpdateStates.Done), lands: false);

        using (records)
        {
            var coordinator = CoordinatorOf(definition, runner, crashing, harness, layout);

            _ = await coordinator.RunAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            _ = await coordinator.RunAsync(Token);

            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("build the parser too", "amend-orchestrator-request", out var problem), problem ?? "taken");
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            _ = await coordinator.RunAsync(Token);
            Assert.True(crashing.Ended);
        }

        // On disk: the new item made for the piece, and the update still under way.
        Assert.Equal(FlowUpdateStates.UnderWay, UpdatesOf(harness, layout).Updates.Single().State);
        Assert.Contains("rounds.items[1]", harness.OrchestrationStore.ReadFlow(layout)!.Steps.Select(step => step.Instance));

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var resumed = CoordinatorOf(definition, runner, again, harness, layout, ResumeOf(harness, layout, definition));
            _ = await resumed.RunAsync(Token).WaitAsync(Bound, Token);

            Assert.Equal(("rounds.items[1].probe", "added|the parser is a second work item|"), (resumed.OpenQuestions.Single().Instance, resumed.OpenQuestions.Single().Problem));
            Assert.True(resumed.TryAnswer(resumed.OpenQuestions.Single().Id, "go", null, out _));
            var end = await resumed.RunAsync(Token).WaitAsync(Bound, Token);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);

            var update = UpdatesOf(harness, layout).Updates.Single();
            var piece = update.ThePieces.Single();
            Assert.Equal((FlowUpdateStates.Done, "added", "rounds.items[1]", "rounds.items[1].build", "done"), (update.State, piece.Kind, piece.Placed, piece.CarriedBy, piece.Ended));

            var steps = harness.OrchestrationStore.ReadFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
            Assert.Equal("rounds.items.build", steps["rounds.items[1].build"].Step);
            Assert.DoesNotContain("rounds.items[2]", steps.Keys, StringComparer.Ordinal);
        }
    }

    /// <summary>
    /// A step ended in order for an update whose runner outlives its stop keeps what it claimed until it answers: the
    /// instance visited again in its place, which writes the same agent's tree, waits on that claim - its record saying
    /// so - and starts only once the old runner has answered, so two agents never write one worktree at once.
    /// </summary>
    [Fact]
    public async Task ARunnerThatOutlivesItsStop_KeepsItsClaimUntilItAnswers()
    {
        using var temp = new TempDirectory();
        var definition = Parse(Flow
            .Replace("prompt: build.md\n", "access: write\n            prompt: build.md\n", StringComparison.Ordinal)
            .Replace("prompt: rebuild.md\n", "access: write\n            prompt: rebuild.md\n", StringComparison.Ordinal));
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = ChangingOne();
        var deaf = runner.HoldPastItsStop("build");

        using (records)
        {
            var coordinator = CoordinatorOf(definition, runner, records, harness, layout);

            _ = await coordinator.RunAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("rounds.items[0].build");
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.OfferAmendmentAsync("the one item is different").WaitAsync(Bound, Token)).How);

            // The old build is ended for the update, its runner still running: the visit made again waits on the claim
            // it still holds.
            var waiting = await UntilAsync(harness, layout, flow => flow.Steps.Any(step => step.Instance == "rounds.items[1].build" && step.WaitsOn.Contains(FlowWaits.Claim)));
            Assert.Equal((nameof(FlowInstanceState.Stopped), "u1"), waiting.Steps.Where(step => step.Instance == "rounds.items[0].build").Select(step => (step.State, step.EndedFor)).Single());
            Assert.DoesNotContain("rounds.items[1].build", runner.Started);

            // The old runner answers, and gives its claim back: the visit made again starts.
            deaf.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            _ = await session.WaitAsync(Bound, Token);

            Assert.Equal("rounds.items[1].probe", coordinator.OpenQuestions.Single().Instance);
            Assert.Contains("rounds.items[1].build", runner.Started);
        }
    }

    /// <summary>
    /// Every reason step in flight in the instances an update brings to rest is asked for its handoff at once, as a safe
    /// pause asks its own: none goes on working on the plan the update replaced while another's turn is answered. Each
    /// agent, asked, finds the other asked too - with a clock that never ends a turn on its own - and both write their
    /// own handoffs.
    /// </summary>
    [Fact]
    public async Task TheStepsAnUpdateEndsInOrder_AreAskedForTheirHandoffsAtOnce()
    {
        using var temp = new TempDirectory();

        // Room for both builds and the update's planning at once.
        var definition = Parse() with { MaxReasoningAgents = 3 };
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var one = Item("one");
        one["title"] = "The one item, done differently";
        var two = Item("two");
        two["title"] = "The two item, done differently";
        var inFlight = new System.Collections.Concurrent.ConcurrentDictionary<string, FlowStepRun>(StringComparer.Ordinal);
        var sawTheOtherAsked = new System.Collections.Concurrent.ConcurrentDictionary<string, bool>(StringComparer.Ordinal);
        const string First = "rounds.items[0].build";
        const string Second = "rounds.items[1].build";

        var runner = new FakeRunner()
            .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"), Item("two"))))
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = run.Read!["items"]!.ToNode()!.DeepClone(),
            }))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(
                new JsonArray(Piece("changed", one.DeepClone(), "the one item is done differently"), Piece("changed", two.DeepClone(), "the two item is done differently")),
                one.DeepClone(),
                two.DeepClone())))
            .OnAsync("build", async (run, token) =>
            {
                if (run.Instance is not (First or Second))
                {
                    return FlowStepResult.Ended(passed: true, HarnessExit.Success);
                }

                inFlight[run.Instance] = run;
                _ = await run.Telling!.Handoff.WhenAsked.WaitAsync(Bound, Token);

                // Asked: the other is looked for asked too, for a few seconds - one asked after this turn ended never is.
                var other = run.Instance == First ? Second : First;
                var asked = false;

                for (var tries = 0; tries < 300 && !asked; tries++)
                {
                    asked = inFlight.TryGetValue(other, out var theOther) && theOther.Telling?.Asked is not null;

                    if (!asked)
                    {
                        await Task.Delay(10, Token);
                    }
                }

                sawTheOtherAsked[run.Instance] = asked;
                return FlowStepResult.Ended(passed: false, HarnessExit.Incomplete, "handed off");
            });

        using (records)
        {
            // A clock that ends no handoff turn by its bound: each turn ends as its agent answers.
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new TimerClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.RunAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync(First).WaitAsync(Bound, Token);
            await runner.StartedAsync(Second).WaitAsync(Bound, Token);
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.OfferAmendmentAsync("both items are different").WaitAsync(Bound, Token)).How);
            _ = await session.WaitAsync(Bound, Token);

            Assert.Equal([(First, true), (Second, true)], sawTheOtherAsked.OrderBy(seen => seen.Key, StringComparer.Ordinal).Select(seen => (seen.Key, seen.Value)));
            Assert.Equal(
                [(First, "agent"), (Second, "agent")],
                new[] { First, Second }.Select(instance => (instance, coordinator.Instances[instance].Handoff?.By)));
        }
    }

    /// <summary>
    /// The check of a later update is handed the round as it lives: one item a name, never the instance an earlier
    /// update ended beside the one visited again in its place - so a second update after a visit made again is checked
    /// against the round's own items, and nothing is said to be named twice.
    /// </summary>
    [Fact]
    public async Task TheCheckOfALaterUpdate_IsHandedTheRoundsLiveItems()
    {
        using var temp = new TempDirectory();
        var definition = Parse();
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var differently = Item("one");
        differently["title"] = "The one item, done differently";
        var plannings = 0;
        var rounds = new List<IReadOnlyList<string?>?>();

        var runner = new FakeRunner()
            .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"))))
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = run.Read!["items"]!.ToNode()!.DeepClone(),
            }))
            .On("check", run =>
            {
                rounds.Add(run.Read!.TryGetValue("round", out var round) && !round.IsMissing ? [.. (round.ToNode() as JsonArray)!.Select(FlowWorkItems.NameOf)] : null);
                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["ok"] = true, ["problems"] = new JsonArray(), ["items"] = run.Read!["items"]!.ToNode()!.DeepClone() });
            })
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Interlocked.Increment(ref plannings) == 1
                ? Concluded(new JsonArray(Piece("changed", differently.DeepClone(), "the one item is done differently")), differently.DeepClone())
                : Concluded(new JsonArray(Piece("added", Item("two"), "the parser is a second work item")), differently.DeepClone(), Item("two"))));

        using (records)
        {
            var coordinator = CoordinatorOf(definition, runner, records, harness, layout);

            _ = await coordinator.RunAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            _ = await coordinator.RunAsync(Token);

            // The first update changes the item under way: it is ended and visited again.
            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("the one item is different", "amend-orchestrator-request", out var first), first ?? "taken");
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            _ = await coordinator.RunAsync(Token);
            Assert.Equal("rounds.items[1].probe", coordinator.OpenQuestions.Single().Instance);

            // The second adds an item, the visit made again still waiting on its probe: its check is handed the round
            // with the one item visited again, once.
            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("build the parser too", "amend-orchestrator-request", out var second), second ?? "taken");
            _ = await coordinator.RunAsync(Token);

            Assert.Equal(["one"], rounds[^1]!);

            // Both items end, and the run with them: each update done, its piece said done where it was placed.
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single(asked => asked.Instance == "rounds.items[2].probe").Id, "go", null, out _));
            _ = await coordinator.RunAsync(Token).WaitAsync(Bound, Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single(asked => asked.Instance == "rounds.items[1].probe").Id, "go", null, out _));
            var end = await coordinator.RunAsync(Token).WaitAsync(Bound, Token);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
            Assert.Equal(
                [("u1", FlowUpdateStates.Done, "rounds.items[0]", "done"), ("u2", FlowUpdateStates.Done, "rounds.items[2]", "done")],
                UpdatesOf(harness, layout).Updates.Select(update => (update.Id, update.State, update.ThePieces.Single().Placed, update.ThePieces.Single().Ended)));
        }
    }

    /// <summary>
    /// Answers what <paramref name="instance"/> asks with go, and runs the session to its end by what the run did, never by a
    /// clock: it is held to the <paramref name="steps"/> it asks for (<see cref="SessionSteps.EndedAsync(FlowCoordinator, int)"/>).
    /// </summary>
    /// <param name="coordinator">The coordinator whose session runs.</param>
    /// <param name="counting">The run's steps, counting.</param>
    /// <param name="instance">The instance whose question is answered.</param>
    /// <param name="steps">How many steps the session asks for.</param>
    private static async Task<FlowSessionEnd> GoAsync(FlowCoordinator coordinator, SessionSteps counting, string instance, int steps)
    {
        Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single(asked => asked.Instance == instance).Id, "go", null, out var refused), refused);
        return await counting.EndedAsync(coordinator, steps);
    }

    /// <summary>
    /// Hands the run a change to what it was asked, and runs the session to its end by the <paramref name="steps"/> it asks
    /// for, never by a clock.
    /// </summary>
    /// <param name="coordinator">The coordinator whose session runs.</param>
    /// <param name="counting">The run's steps, counting.</param>
    /// <param name="request">The change handed to the run.</param>
    /// <param name="steps">How many steps the session asks for.</param>
    private static async Task AmendAsync(FlowCoordinator coordinator, SessionSteps counting, string request, int steps)
    {
        Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver(request, "amend-orchestrator-request", out var problem), problem ?? "taken");
        _ = await counting.EndedAsync(coordinator, steps);
    }

    /// <summary>What <paramref name="instance"/> asks.</summary>
    private static string AskedBy(FlowCoordinator coordinator, string instance)
        => coordinator.OpenQuestions.Single(asked => asked.Instance == instance).Problem;

    /// <summary>
    /// Whose work item an instance carries on is its record's from the first piece it is given, and a name says none of
    /// it: work an update adds under the name of an item whose work is over is its own, with an agent of its own, though
    /// the round both are in goes on; one that was there before any piece is its own; and one that visits another again,
    /// to do its work again or take it back, carries that one's on. Each is kept across a resume, and is what each
    /// instance is counted as.
    /// </summary>
    [Fact]
    public async Task WhoseWorkItemAnInstanceCarriesOn_IsRecordedWithItsFirstPiece_AndANameSaysNoneOfIt()
    {
        using var temp = new TempDirectory();
        var definition = Parse();
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var again = Item("one");
        again["title"] = "The added item, done differently";
        var updates = 0;
        var runner = new FakeRunner()
            .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"), Item("two"))))
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = run.Read!["items"]!.ToNode()!.DeepClone(),
            }))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Interlocked.Increment(ref updates) switch
            {
                1 => Concluded(new JsonArray(Piece("added", Item("one"), "another item is named one")), Item("one"), Item("two")),
                2 => Concluded(new JsonArray(Piece("changed", again.DeepClone(), "the added item is done differently")), again.DeepClone(), Item("two")),
                _ => Concluded(new JsonArray(Piece("removed", again.DeepClone(), "the added item is taken back"), Piece("removed", Item("two"), "the two item is taken back"))),
            }));
        using var counting = new SessionSteps(runner, Token);

        using (records)
        {
            var coordinator = CoordinatorOf(definition, counting, records, harness, layout);

            // The pause asks the runner for nothing: nothing runs before it is answered.
            _ = await counting.EndedAsync(coordinator, 0);

            // The first item ends, and the second waits at its probe, so the round goes on throughout.
            _ = await GoAsync(coordinator, counting, "ask", 7);
            _ = await GoAsync(coordinator, counting, "rounds.items[0].probe", 1);

            await AmendAsync(coordinator, counting, "build another one", 4);
            Assert.Equal("added|another item is named one|", AskedBy(coordinator, "rounds.items[2].probe"));
            _ = await GoAsync(coordinator, counting, "rounds.items[2].probe", 1);

            await AmendAsync(coordinator, counting, "do that one differently", 4);
            Assert.StartsWith("changed|the added item is done differently|the work item was carried by 'rounds.items[2]'; ", AskedBy(coordinator, "rounds.items[3].probe"), StringComparison.Ordinal);
        }

        var (_, _, resumedRecords) = Records("r1", temp.Path, definition);

        using (resumedRecords)
        {
            var resumed = CoordinatorOf(definition, counting, resumedRecords, harness, layout, ResumeOf(harness, layout, definition));

            // The session that takes the run up ends the redo, which writes its record again, and then takes back both
            // items: each is visited again, in the order they were made. The redo's build, which its rebuild carried under
            // the build's name, is never run again for the resume: answering its probe asks for its drop alone.
            _ = await GoAsync(resumed, counting, "rounds.items[3].probe", 1);

            // The update and its check; the two takes-back, each in its add step's name: the one of the item at its probe
            // works in that item's agent, which passes to it with no step asked, and the one of the item over makes its own.
            await AmendAsync(resumed, counting, "leave both out", 5);
            Assert.StartsWith("removed|the two item is taken back|the work item was carried by 'rounds.items[1]'; ", AskedBy(resumed, "rounds.items[4].probe"), StringComparison.Ordinal);
            Assert.StartsWith("removed|the added item is taken back|the work item was carried by 'rounds.items[3]'; ", AskedBy(resumed, "rounds.items[5].probe"), StringComparison.Ordinal);
            _ = await GoAsync(resumed, counting, "rounds.items[4].probe", 1);
            var end = await GoAsync(resumed, counting, "rounds.items[5].probe", 1);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        }

        var flow = harness.OrchestrationStore.ReadFlow(layout)!;
        var counted = FlowItems.Of(flow);
        string? MadeIn(string item) => flow.Steps.Single(step => step.Instance == $"{item}.make").Made;

        Assert.Equal(
            [
                ("rounds.items[0]", "one", null, null, null, "rounds.items[0]"),
                ("rounds.items[1]", "two", "u3", "rounds.items[1]", null, "rounds.items[1]"),
                ("rounds.items[2]", "one", "u2", "rounds.items[2]", null, "rounds.items[2]"),
                ("rounds.items[3]", "one", "u3", "rounds.items[2]", "rounds.items[2]", "rounds.items[2]"),
                ("rounds.items[4]", "two", "u3", "rounds.items[1]", "rounds.items[1]", "rounds.items[1]"),
                ("rounds.items[5]", "one", "u3", "rounds.items[3]", "rounds.items[3]", "rounds.items[2]"),
            ],
            flow.Steps
                .Where(step => step.Group && step.Instance.StartsWith("rounds.items[", StringComparison.Ordinal))
                .OrderBy(step => step.Instance, StringComparer.Ordinal)
                .Select(step => (step.Instance, FlowWorkItems.NameOf(step.Item), step.PieceOf, step.CarriesOn, step.AgainOf, counted.ItemOf(step.Instance))));
        Assert.NotEqual(MadeIn("rounds.items[0]"), MadeIn("rounds.items[2]"));
        Assert.Equal(("rounds.items[0]", "rounds.items[2]"), (counted.OwnerOf(MadeIn("rounds.items[0]")!), counted.OwnerOf(MadeIn("rounds.items[2]")!)));

        // The redo's place was drawn once, though a resume came between: its rebuild ran in the build's name, once, and
        // the withdraw beside it was skipped once.
        Assert.Equal(
            [
                ("rounds.items[3].build", "rounds.items.rebuild", 1),
                ("rounds.items[3].drop", "rounds.items.drop", 1),
                ("rounds.items[3].make", "rounds.items.make", 1),
                ("rounds.items[3].probe", "rounds.items.probe", 1),
                ("rounds.items[3].withdraw", "rounds.items.withdraw", 1),
            ],
            flow.Steps
                .Where(step => step.Instance.StartsWith("rounds.items[3].", StringComparison.Ordinal))
                .OrderBy(step => step.Instance, StringComparer.Ordinal)
                .Select(step => (step.Instance, step.Step, step.Visit)));

        // The help and the architecture say it where they say how the pieces are placed.
        Assert.Contains(
            "an added piece makes one more work item of the work-item group, though one whose work is over is named alike - named as one that waits or is at "
                + "work, it is placed as a changed piece is - and a changed or a removed piece finds the instance that carries its work item",
            Prose.Words(DssHarness.Core.Help.HelpTopics.Render("orchestrators")),
            StringComparison.Ordinal);
        Assert.Contains(
            "Which work item an instance carries is what its record says, never its name: what a piece adds is an item of its own though "
                + "one whose work is over is named alike, and a piece that does work again or takes it back carries on the item whose work it starts from.",
            Prose.Words(DssHarness.Core.Help.HelpTopics.Render("orchestrators")),
            StringComparison.Ordinal);
        Assert.Contains(
            "One named as an instance of the group whose work is not over - a flow need not check its pieces - is placed against it as a `changed` piece is; one "
                + "named as an instance whose steps have all ended is one more item still, while that instance's round goes on as once it has ended "
                + "(`FlowCoordinator.OneMoreItem`)",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            "What its name never says is which work item an instance carries: a flow need not check its pieces, so work a piece adds may be named as an item "
                + "whose work is over. Its record says it (`FlowStepRecord.CarriesOn`), settled once and changed by none after. The first piece it is given "
                + "settles it (`FlowCoordinator.Give`, the one owner of what a piece makes of an instance):",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            "and no record of the add step's own; and that place is drawn once, a resume running nothing of it again;",
            Prose.Words(DssHarness.Core.Help.HelpTopics.Render("orchestrators")),
            StringComparison.Ordinal);
        Assert.Contains(
            "The place is drawn once: a resume that reads the carrier's record back under the add step's name holds the place drawn and runs nothing of it "
                + "again (`FlowCoordinator.Create`),",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// Whose work item a piece carries on where the item of its name is not over, or never began: work added under the
    /// name of one at work is that one's, visited again in its place and with its agent, and under that of one that waits
    /// it is given to it; under that of one withdrawn before it began, work added is its own, and work done again is that
    /// one's.
    /// </summary>
    /// <param name="name">The item named: "one" is at work, and "two" waits.</param>
    /// <param name="withdrawn">Whether an update before withdrew it.</param>
    /// <param name="kind">The piece's kind.</param>
    /// <param name="instance">The instance that carries the piece.</param>
    /// <param name="carriesOn">Whose work item its record says it carries on.</param>
    /// <param name="againOf">The instance it visits again; null where it visits none.</param>
    [Theory]
    [InlineData("one", false, "added", "rounds.items[2]", "rounds.items[0]", "rounds.items[0]")]
    [InlineData("two", false, "added", "rounds.items[1]", "rounds.items[1]", null)]
    [InlineData("two", true, "added", "rounds.items[2]", "rounds.items[2]", null)]
    [InlineData("two", true, "changed", "rounds.items[2]", "rounds.items[1]", null)]
    public async Task APieceNamedAsAnItemNotOver_OrNeverBegun_SaysWhoseWorkItemItCarriesOn(
        string name,
        bool withdrawn,
        string kind,
        string instance,
        string carriesOn,
        string? againOf)
    {
        using var temp = new TempDirectory();
        var definition = OneAgentAtATime();
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var updates = 0;
        var runner = new FakeRunner()
            .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"), Item("two"))))
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = run.Read!["items"]!.ToNode()!.DeepClone(),
            }))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Interlocked.Increment(ref updates) == 1 && withdrawn
                ? Concluded(new JsonArray(Piece("removed", Item(name), "it is left out")), Item("one"))
                : Concluded(new JsonArray(Piece(kind, Item(name), "it is built")), Item("one"), Item("two"))));
        using var counting = new SessionSteps(runner, Token);

        using (records)
        {
            var coordinator = CoordinatorOf(definition, counting, records, harness, layout);

            // The pause asks the runner for nothing: nothing runs before it is answered.
            _ = await counting.EndedAsync(coordinator, 0);

            // The first item is at its probe with the run's one open agent, so the second waits.
            _ = await GoAsync(coordinator, counting, "ask", 5);

            if (withdrawn)
            {
                await AmendAsync(coordinator, counting, "leave it out", 2);
            }

            // A visit again with its agent asks for its build alone, and makes none; an added or a changed piece that waits for the agent asks for the update and the check alone.
            await AmendAsync(coordinator, counting, "build it", againOf is not null ? 3 : 2);
        }

        var flow = harness.OrchestrationStore.ReadFlow(layout)!;
        var carrying = flow.Steps.Last(step => step.Group && FlowWorkItems.NameOf(step.Item) == name);
        Assert.Equal((instance, withdrawn ? "u2" : "u1", carriesOn, againOf), (carrying.Instance, carrying.PieceOf, carrying.CarriesOn, carrying.AgainOf));
        Assert.Equal(carriesOn, FlowItems.Of(flow).ItemOf($"{instance}.build"));

        if (againOf is not null)
        {
            Assert.Equal(
                flow.Steps.Single(step => step.Instance == $"{againOf}.make").Made,
                flow.Steps.Single(step => step.Instance == $"{instance}.make").Made);
        }
    }

    /// <summary>
    /// Work an update adds under the name of an item that ended is its own from the piece that made it on, whatever it is
    /// given next: changed while it waits, it is its own still, and it reads no account of the item named as it is, whose
    /// work it does not do again.
    /// </summary>
    [Fact]
    public async Task AddedWorkChangedWhileItWaits_IsItsOwnStill_AndReadsNoAccountOfTheItemNamedAsItIs()
    {
        using var temp = new TempDirectory();
        var definition = OneAgentAtATime();
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var again = Item("one");
        again["title"] = "The added item, done differently";
        var updates = 0;
        var runner = new FakeRunner()
            .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"), Item("two"))))
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = run.Read!["items"]!.ToNode()!.DeepClone(),
            }))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Interlocked.Increment(ref updates) == 1
                ? Concluded(new JsonArray(Piece("added", Item("one"), "another item is named one")), Item("one"), Item("two"))
                : Concluded(new JsonArray(Piece("changed", again.DeepClone(), "the added item is done differently")), again.DeepClone(), Item("two"))));
        using var counting = new SessionSteps(runner, Token);

        using (records)
        {
            var coordinator = CoordinatorOf(definition, counting, records, harness, layout);

            // The pause asks the runner for nothing: nothing runs before it is answered.
            _ = await counting.EndedAsync(coordinator, 0);

            // The first item ends, and the second holds the run's one open agent at its probe: the added one waits.
            _ = await GoAsync(coordinator, counting, "ask", 5);
            _ = await GoAsync(coordinator, counting, "rounds.items[0].probe", 3);
            await AmendAsync(coordinator, counting, "build another one", 2);
            await AmendAsync(coordinator, counting, "do that one differently", 2);
            Assert.Equal("rounds.items[1].probe", coordinator.OpenQuestions.Single().Instance);
            _ = await GoAsync(coordinator, counting, "rounds.items[1].probe", 3);

            Assert.Equal("changed|the added item is done differently|", AskedBy(coordinator, "rounds.items[2].probe"));
            var end = await GoAsync(coordinator, counting, "rounds.items[2].probe", 1);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        }

        var added = harness.OrchestrationStore.ReadFlow(layout)!.Steps.Single(step => step.Instance == "rounds.items[2]");
        Assert.Equal(("u2", "rounds.items[2]", null), (added.PieceOf, added.CarriesOn, added.AgainOf));
    }

    /// <summary>
    /// A work item an update has visited again is carried on once its group is opened anew, whole: the instance its list
    /// makes of the very item the plan had carries on the visit again, the newest instance of that work item, though only
    /// the one it visits holds that item as the list does.
    /// </summary>
    [Fact]
    public async Task AWorkItemVisitedAgain_IsCarriedOn_OnceItsGroupIsOpenedAnew()
    {
        using var temp = new TempDirectory();

        // The agents of the visit that fails stay open, and there is room for those of the next.
        var definition = Parse(Flow.Replace("        forEach: 'item-check.items'\n", "        forEach: 'item-check.items'\n        onFailure: pause\n", StringComparison.Ordinal)) with
        {
            MaxOpenAgents = 9,
        };
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var again = Item("one");
        again["title"] = "The one item, done differently";
        var runner = new FakeRunner()
            .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"), Item("two"))))
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = run.Read!["items"]!.ToNode()!.DeepClone(),
            }))
            .On("rebuild", _ => FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "it did not build"))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output:
                Concluded(new JsonArray(Piece("changed", again.DeepClone(), "the one item is done differently")), again.DeepClone(), Item("two"))));
        using var counting = new SessionSteps(runner, Token);

        using (records)
        {
            var coordinator = CoordinatorOf(definition, counting, records, harness, layout);

            // The pause asks the runner for nothing: nothing runs before it is answered.
            _ = await counting.EndedAsync(coordinator, 0);

            // The first item is done differently, and fails at that; the other ends, and so the group fails and asks. The
            // other's drop is never asked: once a member failed and the group took it, nothing more of the group starts.
            _ = await GoAsync(coordinator, counting, "ask", 7);
            await AmendAsync(coordinator, counting, "do the one item differently", 3);
            _ = await GoAsync(coordinator, counting, "rounds.items[1].probe", 0);

            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single(asked => asked.Instance == "rounds.items").Id, "retry", null, out var refused), refused);

            // The retry's visit makes an agent for each of its two items, and builds each.
            _ = await counting.EndedAsync(coordinator, 4);
            _ = await GoAsync(coordinator, counting, "rounds.items+2[0].probe", 1);
            var end = await GoAsync(coordinator, counting, "rounds.items+2[1].probe", 1);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        }

        var flow = harness.OrchestrationStore.ReadFlow(layout)!;
        var counted = FlowItems.Of(flow);

        Assert.Equal("rounds.items", flow.Steps.Single(step => step.Instance == "rounds.items+2").InPlaceOf);
        Assert.Equal(
            [
                ("rounds.items+2[0]", "one", "rounds.items[2]", "rounds.items[0]"),
                ("rounds.items+2[1]", "two", "rounds.items[1]", "rounds.items[1]"),
                ("rounds.items[0]", "one", "rounds.items[0]", "rounds.items[0]"),
                ("rounds.items[1]", "two", null, "rounds.items[1]"),
                ("rounds.items[2]", "one", "rounds.items[0]", "rounds.items[0]"),
            ],
            flow.Steps
                .Where(step => FlowInstanceId.ItemOrNone(step.Instance) == step.Instance)
                .OrderBy(step => step.Instance, StringComparer.Ordinal)
                .Select(step => (step.Instance, FlowWorkItems.NameOf(step.Item), step.CarriesOn, counted.OwnerNamed(step.Instance))));
    }

    /// <summary>
    /// The records of <paramref name="item"/>'s work-item place: every step of it the three alternatives drew there, by
    /// instance, with why it never ran - its NotRun cause, or why it was skipped.
    /// </summary>
    private static IEnumerable<(string Instance, string Step, string State, int Visit, string? Why)> PlaceOf(FlowFile flow, string item)
        => flow.Steps
            .Where(step => step.Instance.StartsWith($"{item}.", StringComparison.Ordinal) && step.Step is "rounds.items.build" or "rounds.items.rebuild" or "rounds.items.withdraw")
            .OrderBy(step => step.Instance, StringComparer.Ordinal)
            .Select(step => (step.Instance, step.Step, step.State, step.Visit, step.NotRunCause ?? step.SkippedBecause));

    /// <summary>
    /// A work item done again whose place the run never runs - its group took a failure before it, a stop came first, a
    /// step it depends on never ran, or the place's <c>when</c> read false - is drawn as a place the run runs is: the step
    /// that carries it under the add step's name and the other alternative beside it under its own, each saying why it
    /// never ran, and no record of the add step's own. One whose <c>when</c> cannot be read is drawn as it runs: its
    /// carrier alone fails, and the other alternative is skipped as not the item's, never failed beside it. A place a stop
    /// left is drawn again whole by the session that takes the run up, under the same names, its carrier run once.
    /// </summary>
    /// <param name="path">How the place is reached.</param>
    /// <param name="state">How each step of the place ended.</param>
    /// <param name="why">Why each never ran, as its record says.</param>
    [Theory]
    [InlineData("the group took the failure", "NotRun", "GroupFailed")]
    [InlineData("a stop", "NotRun", "DependencyFailed")]
    [InlineData("a step it depends on never ran", "NotRun", "DependencyFailed")]
    [InlineData("its when read false", "Skipped", "its when read false")]
    [InlineData("its when unreadable", "Failed", null)]
    public async Task AChangedItemsPlaceTheRunNeverRuns_IsDrawnAsOneItRuns_WithNoRecordOfTheAddStepsOwn(string path, string state, string? why)
    {
        using var temp = new TempDirectory();
        var text = path switch
        {
            "a stop" => Flow.Replace("            agent: builder\n          - name: build\n", "            agent: builder\n            onFailure: stop\n          - name: build\n", StringComparison.Ordinal),
            "its when read false" => Flow.Replace("          - name: build\n            type: reason\n", "          - name: build\n            type: reason\n            when: piece.kind == 'added'\n", StringComparison.Ordinal),

            // An added item reads the first term alone; a changed one reads the second, a step no scope declares.
            "its when unreadable" => Flow.Replace("          - name: build\n            type: reason\n", "          - name: build\n            type: reason\n            when: piece.kind == 'added' || nowhere.ok\n", StringComparison.Ordinal),

            // The make's failure is passed over, so the step the place depends on, which works in the agent it makes,
            // never runs, its agent never made: nothing the place depends on can be met while the run goes on.
            "a step it depends on never ran" => Flow
                .Replace("            agent: builder\n          - name: build\n", "            agent: builder\n            onFailure: continue\n          - name: prep\n            type: reason\n            agent: builder\n            in: make\n            dependsOn: [make]\n            prompt: prep.md\n            outputs: out.json\n          - name: build\n", StringComparison.Ordinal)
                .Replace("            dependsOn: [make]\n            prompt: build.md\n", "            dependsOn: [prep]\n            prompt: build.md\n", StringComparison.Ordinal),
            _ => Flow,
        };
        var makeFails = path is "the group took the failure" or "a stop" or "a step it depends on never ran";
        var prepared = path == "a step it depends on never ran" ? 2 : 0;
        Assert.Equal(path == "the group took the failure", string.Equals(text, Flow, StringComparison.Ordinal));
        var definition = Parse(text);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var again = Item("one");
        again["title"] = "The one item, done differently";
        var making = 0;
        var runner = new FakeRunner()
            .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"), Item("two"))))
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = run.Read!["items"]!.ToNode()!.DeepClone(),
            }))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output:
                Concluded(new JsonArray(Piece("changed", again.DeepClone(), "the one item is done differently")), again.DeepClone(), Item("two"))))
            .On("make", run => run.Instance == "rounds.items[2].make" && makeFails && Interlocked.Increment(ref making) == 1
                ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "no agent could be made")
                : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        using var counting = new SessionSteps(runner, Token);

        using (records)
        {
            var coordinator = CoordinatorOf(definition, counting, records, harness, layout);

            // The pause asks the runner for nothing: nothing runs before it is answered.
            _ = await counting.EndedAsync(coordinator, 0);

            // The first item ends, and the second waits at its probe, so the round goes on.
            _ = await GoAsync(coordinator, counting, "ask", 7 + prepared);
            _ = await GoAsync(coordinator, counting, "rounds.items[0].probe", 1);

            // The update and its check, and the make of the visit again: nothing of its place is asked.
            await AmendAsync(coordinator, counting, "do the one item differently", 3);
        }

        // Only the carrier is ever the item's step: where the when cannot be read it alone fails.
        var (besideState, besideWhy) = path == "its when unreadable"
            ? (nameof(FlowInstanceState.Skipped), (string?)"not this work item's: it is 'changed', and 'rebuild' carries it")
            : (state, why);
        Assert.Equal(
            [
                ("rounds.items[2].build", "rounds.items.rebuild", state, 1, why),
                ("rounds.items[2].withdraw", "rounds.items.withdraw", besideState, 1, besideWhy),
            ],
            PlaceOf(harness.OrchestrationStore.ReadFlow(layout)!, "rounds.items[2]"));

        if (path == "a stop")
        {
            // The session that takes the run up makes the agent again, and draws the place the stop left again whole,
            // under the same names: the step that carries it runs once, in the add step's name.
            var (_, _, resumedRecords) = Records("r1", temp.Path, definition);

            using (resumedRecords)
            {
                var resumed = CoordinatorOf(definition, counting, resumedRecords, harness, layout, ResumeOf(harness, layout, definition));
                _ = await counting.EndedAsync(resumed, "rounds.items[2].make", "rounds.items[2].build");
            }

            Assert.Equal(
                [
                    ("rounds.items[2].build", "rounds.items.rebuild", nameof(FlowInstanceState.Done), 1, null),
                    ("rounds.items[2].withdraw", "rounds.items.withdraw", nameof(FlowInstanceState.Skipped), 1, "not this work item's: it is 'changed', and 'rebuild' carries it"),
                ],
                PlaceOf(harness.OrchestrationStore.ReadFlow(layout)!, "rounds.items[2]"));
        }

        // The help and the architecture say it where they say how the place is drawn.
        Assert.Contains(
            "under its name, every other alternative but the add step skipped saying why; a place the run never runs - its group took a failure, the run "
                + "stopped, its when read false, or an update withdrew its instance or ended it - is those same steps under the same names, each saying why it "
                + "never ran, and no record of the add step's own;",
            Prose.Words(DssHarness.Core.Help.HelpTopics.Render("orchestrators")),
            StringComparison.Ordinal);
        Assert.Contains(
            "where its when cannot be read the step that carries the item alone fails, every other alternative skipped as not the item's, so a retry or a "
                + "resume never runs a step that is not the item's;",
            Prose.Words(DssHarness.Core.Help.HelpTopics.Render("orchestrators")),
            StringComparison.Ordinal);
        Assert.Contains(
            "every other alternative but the add step skipped in its instance, saying why. A place the run never runs - its group took a failure, the run "
                + "stopped, a step it depends on failed or never ran, its `when` is false, its loop decided, or an update withdrew its instance or ended "
                + "it - is those same steps under the same names, each saying why it never ran, and never a record of the add step's own beside the "
                + "carrier's (`FlowCoordinator.DrawPlace`, which every sweep that ends what is left undrawn draws a place through: "
                + "`FlowCoordinator.DrawUndrawn`). One whose `when` cannot be read is drawn as it runs, its carrier failed in place of running and every "
                + "other alternative skipped as not the item's: only the carrier is ever the item's step, so no step that is not is ever failed, retried or "
                + "run again at a resume.",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            "and a place a stop left is drawn again whole by the session that takes the run up, its carrier held under the add step's name and waiting on "
                + "what the add step waits on (`FlowCoordinator.RedrawWhatTheStopLeft`), the steps the same drawing made beside a carrier the stop caught "
                + "before it started taken back with it, under the same ids.",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A place drawn as it runs, its carrier held back from starting - a step before it in the item takes the one room for
    /// reasoning, the two items' agents open beside each other as ever - and the run stopped by that step's failure before
    /// the carrier started, is drawn again as one by the session
    /// that takes the run up: the carrier and the alternative skipped beside it, each under the same id, the visit it was
    /// drawn as - never the carrier at its first visit beside a second visit of the skipped one, as if the place had been
    /// drawn twice. The carrier runs once.
    /// </summary>
    [Fact]
    public async Task AChangedItemsPlaceAStopCaughtBeforeItsCarrierStarted_IsDrawnAgainAsOneUnderTheSameIds()
    {
        using var temp = new TempDirectory();
        var definition = Parse(FlowWithPlace(
            "          - name: busy\n            type: reason\n            dependsOn: [make]\n            when: piece.kind == 'changed'\n"
            + "            onFailure: stop\n            prompt: busy.md\n            outputs: out.json\n"
            + PlaceSteps)) with { MaxReasoningAgents = 1, MaxOpenAgents = 2 };
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var busied = 0;
        var runner = DoingTheOneItemAgain()
            .On("busy", _ => Interlocked.Increment(ref busied) == 1
                ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "the busy step broke")
                : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        using var counting = new SessionSteps(runner, Token);

        using (records)
        {
            var coordinator = CoordinatorOf(definition, counting, records, harness, layout);

            // The pause asks the runner for nothing: nothing runs before it is answered.
            _ = await counting.EndedAsync(coordinator, 0);

            // The first item ends, and the second waits at its probe, so the round goes on; neither item is busy.
            _ = await GoAsync(coordinator, counting, "ask", 7);
            _ = await GoAsync(coordinator, counting, "rounds.items[0].probe", 1);

            // The update, its check and the make of the visit again; busy and the place are freed together, busy - declared
            // first - takes the one room, the carrier waits for it, and busy's failure stops the run before the carrier began.
            await AmendAsync(coordinator, counting, "do the one item differently", 4);
        }

        Assert.Equal(
            [
                ("rounds.items[2].build", "rounds.items.rebuild", nameof(FlowInstanceState.NotRun), 1, nameof(FlowNotRunCause.RunEnded)),
                ("rounds.items[2].withdraw", "rounds.items.withdraw", nameof(FlowInstanceState.Skipped), 1, "not this work item's: it is 'changed', and 'rebuild' carries it"),
            ],
            PlaceOf(harness.OrchestrationStore.ReadFlow(layout)!, "rounds.items[2]"));

        var (_, _, resumedRecords) = Records("r1", temp.Path, definition);

        using (resumedRecords)
        {
            // busy runs again, and the place is drawn again as one: the carrier runs once, in the add step's name.
            var resumed = CoordinatorOf(definition, counting, resumedRecords, harness, layout, ResumeOf(harness, layout, definition));
            _ = await counting.EndedAsync(resumed, "rounds.items[2].busy", "rounds.items[2].build");
        }

        Assert.Equal(
            [
                ("rounds.items[2].build", "rounds.items.rebuild", nameof(FlowInstanceState.Done), 1, null),
                ("rounds.items[2].withdraw", "rounds.items.withdraw", nameof(FlowInstanceState.Skipped), 1, "not this work item's: it is 'changed', and 'rebuild' carries it"),
            ],
            PlaceOf(harness.OrchestrationStore.ReadFlow(layout)!, "rounds.items[2]"));
    }

    /// <summary>
    /// A place whose <c>when</c> cannot be read fails its carrier alone, the other alternative skipped as not the item's -
    /// never failed beside it, where its own <c>onFailure: stop</c> would have the session that takes the run up run it
    /// again; and the carrier's own failure, which stopped the run, is admitted by that <c>when</c> read again as that
    /// session gives it a new attempt, as a retry admits one: still unreadable, it fails again, never run past a
    /// <c>when</c> nobody read - so nothing of the place can run, and the session, beside the other item's open question,
    /// is refused.
    /// </summary>
    [Fact]
    public async Task AChangedItemsPlaceWhoseWhenCannotBeRead_FailsItsCarrierAlone_AndTheResumeRunsNothingOfIt()
    {
        using var temp = new TempDirectory();
        const string Built = "          - name: build\n            type: reason\n";
        const string Rebuilt = "            prompt: rebuild.md\n";
        const string Withdrawn = "            prompt: withdraw.md\n";
        Assert.Contains(Built, Flow, StringComparison.Ordinal);
        Assert.Contains(Rebuilt, Flow, StringComparison.Ordinal);
        Assert.Contains(Withdrawn, Flow, StringComparison.Ordinal);

        // An added item reads the first term alone; a changed one reads the second, a step no scope declares.
        var definition = Parse(Flow
            .Replace(Built, Built + "            when: piece.kind == 'added' || nowhere.ok\n", StringComparison.Ordinal)
            .Replace(Rebuilt, "            onFailure: stop\n" + Rebuilt, StringComparison.Ordinal)
            .Replace(Withdrawn, "            onFailure: stop\n" + Withdrawn, StringComparison.Ordinal));
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        using var counting = new SessionSteps(DoingTheOneItemAgain(), Token);

        using (records)
        {
            var coordinator = CoordinatorOf(definition, counting, records, harness, layout);

            // The pause asks the runner for nothing: nothing runs before it is answered.
            _ = await counting.EndedAsync(coordinator, 0);

            // The first item ends, and the second waits at its probe, so the round goes on.
            _ = await GoAsync(coordinator, counting, "ask", 7);
            _ = await GoAsync(coordinator, counting, "rounds.items[0].probe", 1);

            // The update, its check and the make of the visit again: the place's when cannot be read, and its carrier's
            // failure stops the run.
            await AmendAsync(coordinator, counting, "do the one item differently", 3);
        }

        Assert.Equal(
            [
                ("rounds.items[2].build", "rounds.items.rebuild", nameof(FlowInstanceState.Failed), 1, null),
                ("rounds.items[2].withdraw", "rounds.items.withdraw", nameof(FlowInstanceState.Skipped), 1, "not this work item's: it is 'changed', and 'rebuild' carries it"),
            ],
            PlaceOf(harness.OrchestrationStore.ReadFlow(layout)!, "rounds.items[2]"));

        var (_, _, resumedRecords) = Records("r1", temp.Path, definition);

        using (resumedRecords)
        {
            // The carrier's new attempt reads the when again, which still reads nothing: it fails again, and nothing runs.
            var resumed = CoordinatorOf(definition, counting, resumedRecords, harness, layout, ResumeOf(harness, layout, definition));
            counting.WorkIs(0);
            var refused = await Assert.ThrowsAsync<HarnessException>(() => counting.Ended(resumed.RunAsync(counting.Token)));
            Assert.Equal(
                (HarnessExit.Refused, "nothing of this run can run until the question of step 'rounds.items[1].probe' is answered; answer-orchestrator answers it"),
                (refused.ExitCode, refused.Message));
        }
    }

    /// <summary>
    /// The runner of <see cref="Flow"/> whose planner concludes "one" and "two", whose round's check opens with what it is
    /// given, and whose every update concludes <paramref name="update"/>; where none is given, the test answers the update.
    /// </summary>
    private static FakeRunner Planning(Func<JsonNode?>? update)
    {
        var runner = new FakeRunner()
            .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"), Item("two"))))
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = run.Read!["items"]!.ToNode()!.DeepClone(),
            }));

        return update is null ? runner : runner.On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: update()));
    }

    /// <summary>What an update that does the "two" item differently concludes.</summary>
    private static JsonNode? TwoDoneDifferently()
    {
        var differently = Item("two");
        differently["title"] = "The two item, done differently";
        return Concluded(new JsonArray(Piece("changed", differently.DeepClone(), "the two item is done differently")), Item("one"), differently);
    }

    /// <summary>
    /// A work item that waits - its make held back for the run's one open agent - its place drawn NotRun by a stop under the
    /// kind it had, the stop another item's, and given a changed piece by the plan update in flight beside that stop, has
    /// that place drawn again for its new kind in the same session: the old drawing stands NotRun, no member of the place
    /// any more, and the new one - the step the changed kind names under the add step's name, the other alternative beside
    /// it - is a new visit of the place, NotRun too. The session that takes the run up draws the new one again as the stop
    /// left it, under the same ids, and runs its carrier once, never going round a drawing read under a kind it was not
    /// drawn for; where the process ended before the new drawing was written, that session draws it first, before the
    /// stop's redraw, and the same place stands at the end. Each order is forced: the first build and the planning step are
    /// held by gates the test opens, the stop's drawing settled before the second is opened.
    /// </summary>
    /// <param name="crash">Whether the process ends at the new drawing's first write.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AWaitingItemsPlaceAStopDrewForItsOldKind_IsDrawnAgainForTheKindAPieceGaveIt_AndRunsOnceAtTheResume(bool crash)
    {
        using var temp = new TempDirectory();
        const string Built = "          - name: build\n            type: reason\n";
        Assert.Contains(Built, Flow, StringComparison.Ordinal);
        var parsed = Parse(Flow.Replace(Built, Built + "            onFailure: stop\n", StringComparison.Ordinal));

        // No then: the plan stands as the planning step ends, and its piece is placed in the session the stop is ending.
        var definition = parsed with { Amend = parsed.Amend! with { Then = null }, MaxOpenAgents = 1 };
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var built = new TaskCompletionSource<FlowStepResult>();
        var planned = new TaskCompletionSource<FlowStepResult>();
        var builds = 0;
        var runner = Planning(null)
            .OnAsync("build", (_, token) => Interlocked.Increment(ref builds) == 1 ? built.Task.WaitAsync(token) : Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success)))
            .OnAsync("planupdate", (_, token) => planned.Task.WaitAsync(token));
        using var counting = new SessionSteps(runner, Token);
        var crashing = new CrashingRecords(records, _ => false, lands: false, picksStep: (instance, _) => crash && instance == "rounds.items[1].build+2");
        const string NotRun = nameof(FlowInstanceState.NotRun);
        const string Ended = nameof(FlowNotRunCause.RunEnded);
        (string, string, string, int, string?)[] drawnAdded =
        [
            ("rounds.items[1].build", "rounds.items.build", NotRun, 1, Ended),
            ("rounds.items[1].rebuild", "rounds.items.rebuild", NotRun, 1, Ended),
            ("rounds.items[1].withdraw", "rounds.items.withdraw", NotRun, 1, Ended),
        ];

        using (records)
        {
            var coordinator = CoordinatorOf(definition, counting, crashing, harness, layout);

            // The pause asks the runner for nothing: nothing runs before it is answered.
            _ = await counting.EndedAsync(coordinator, 0);

            // The plan, its check, the round's check, the first item's make and its build - held at work - and the update's
            // planning step, held beside it; the second item's make waits for the run's one open agent.
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out var refused), refused);
            counting.WorkIs(6);
            var session = coordinator.RunAsync(counting.Token);
            await runner.StartedAsync("rounds.items[0].build").WaitAsync(counting.Token);
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.OfferAmendmentAsync("the two item is different").WaitAsync(counting.Token)).How);
            await runner.StartedAsync("planning.planupdate").WaitAsync(counting.Token);

            // The first build fails and stops the run: the second item's place is drawn NotRun as the item is, added.
            built.SetResult(FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "the one item did not build"));
            await coordinator.SettledAsync(counting);
            Assert.Equal(drawnAdded, PlaceOf(harness.OrchestrationStore.ReadFlow(layout)!, "rounds.items[1]"));

            // The planning step ends with a changed piece for the item that waits.
            planned.SetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: TwoDoneDifferently()));
            var end = await counting.Ended(session);
            Assert.True(FlowRunStatus.Failed == end.Status, end.Summary);
        }

        // The old drawing stands, and the new one is a new visit of the place - drawn after the stop left the item's make
        // NotRun, so blocked by it, as any step drawn behind a NotRun dependency is: where the process ended at its first
        // write, the old drawing alone is on the disk.
        (string, string, string, int, string?)[] drawnAgain =
        [
            drawnAdded[0],
            ("rounds.items[1].build+2", "rounds.items.rebuild", NotRun, 2, nameof(FlowNotRunCause.DependencyFailed)),
            drawnAdded[1],
            drawnAdded[2],
            ("rounds.items[1].withdraw+2", "rounds.items.withdraw", NotRun, 2, nameof(FlowNotRunCause.DependencyFailed)),
        ];
        Assert.Equal(crash ? drawnAdded : drawnAgain, PlaceOf(harness.OrchestrationStore.ReadFlow(layout)!, "rounds.items[1]"));

        var (_, _, resumedRecords) = Records("r1", temp.Path, definition);

        using (resumedRecords)
        {
            // The first build runs again, and its probe asks; answered, the first item's agent is closed, the second's
            // made, and the step the changed kind names runs, once, in the add step's name.
            var resumed = CoordinatorOf(definition, counting, resumedRecords, harness, layout, ResumeOf(harness, layout, definition));
            _ = await counting.EndedAsync(resumed, "rounds.items[0].build");
            Assert.True(resumed.TryAnswer(resumed.OpenQuestions.Single(asked => asked.Instance == "rounds.items[0].probe").Id, "go", null, out var refused), refused);
            _ = await counting.EndedAsync(resumed, "rounds.items[0].drop", "rounds.items[1].make", "rounds.items[1].build+2");
            Assert.Equal("changed|the two item is done differently|", AskedBy(resumed, "rounds.items[1].probe"));
        }

        Assert.Equal(
            [
                drawnAdded[0],
                ("rounds.items[1].build+2", "rounds.items.rebuild", nameof(FlowInstanceState.Done), 2, null),
                drawnAdded[1],
                drawnAdded[2],
                ("rounds.items[1].withdraw+2", "rounds.items.withdraw", nameof(FlowInstanceState.Skipped), 2, "not this work item's: it is 'changed', and 'rebuild' carries it"),
            ],
            PlaceOf(harness.OrchestrationStore.ReadFlow(layout)!, "rounds.items[1]"));

        // The old drawing's steps stand as the stop left them, NotRun: the help and the architecture say what is skipped of
        // an old drawing and what stands.
        Assert.Contains(
            "each step of the old drawing not yet ended skipped saying so and one ended - never run, or failed at its draw - standing as it ended;",
            Prose.Words(DssHarness.Core.Help.HelpTopics.Render("orchestrators")),
            StringComparison.Ordinal);
        Assert.Contains(
            "each step of it not yet ended skipped, saying its item's kind now, and one ended - NotRun as a stop left it, failed at its draw - standing as "
                + "it ended - and drawn again for the new kind, a new visit of it whole;",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A waiting work item's place drawn for its old kind whose carrier failed at its draw and stopped the run - the
    /// process ending before the place was drawn again for the kind a piece then gave the item, so the records hold that
    /// carrier failed under the add step's name - is left by the session that takes the run up before that failure is run
    /// again: the failure's new attempt is then no step of the item's, skipped saying so before its <c>when</c> is read,
    /// never admitted as the item's and left after, and the place drawn for the item's kind runs its carrier once. Each
    /// order is forced: the first build and the planning step are held by gates the test opens.
    /// </summary>
    [Fact]
    public async Task AWaitingItemsCarrierThatFailedAtItsDrawForItsOldKind_IsLeftBeforeItsFailureRunsAgain_AndSkippedAsNotTheItems()
    {
        using var temp = new TempDirectory();
        const string Built = "          - name: build\n            type: reason\n";
        Assert.Contains(Built, Flow, StringComparison.Ordinal);
        var parsed = Parse(Flow.Replace(Built, Built + "            onFailure: stop\n", StringComparison.Ordinal));

        // No then: the plan stands as the planning step ends, and its piece is placed in the session the stop is ending.
        var definition = parsed with { Amend = parsed.Amend! with { Then = null }, MaxOpenAgents = 1 };
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var built = new TaskCompletionSource<FlowStepResult>();
        var planned = new TaskCompletionSource<FlowStepResult>();
        var builds = 0;
        var runner = Planning(null)
            .OnAsync("build", (_, token) => Interlocked.Increment(ref builds) == 1 ? built.Task.WaitAsync(token) : Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success)))
            .OnAsync("planupdate", (_, token) => planned.Task.WaitAsync(token));
        using var counting = new SessionSteps(runner, Token);
        var crashing = new CrashingRecords(records, _ => false, lands: false, picksStep: (instance, _) => instance == "rounds.items[1].build+2");
        const string NotRun = nameof(FlowInstanceState.NotRun);
        const string Ended = nameof(FlowNotRunCause.RunEnded);
        const string NotTheItems = "not this work item's: it is 'changed', and 'rebuild' carries it";

        using (records)
        {
            var coordinator = CoordinatorOf(definition, counting, crashing, harness, layout);

            // The pause asks the runner for nothing: nothing runs before it is answered.
            _ = await counting.EndedAsync(coordinator, 0);

            // The plan, its check, the round's check, the first item's make and its build - held at work - and the update's
            // planning step, held beside it; the second item's make waits for the run's one open agent.
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out var refused), refused);
            counting.WorkIs(6);
            var session = coordinator.RunAsync(counting.Token);
            await runner.StartedAsync("rounds.items[0].build").WaitAsync(counting.Token);
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.OfferAmendmentAsync("the two item is different").WaitAsync(counting.Token)).How);
            await runner.StartedAsync("planning.planupdate").WaitAsync(counting.Token);

            // The first build fails and stops the run, its place for the second item drawn NotRun; the planning step's
            // changed piece for the item that waits is placed, and the process ends at the new drawing's first write.
            built.SetResult(FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "the one item did not build"));
            await coordinator.SettledAsync(counting);
            planned.SetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: TwoDoneDifferently()));
            var end = await counting.Ended(session);
            Assert.True(FlowRunStatus.Failed == end.Status, end.Summary);
            Assert.True(crashing.Ended, "the process never ended at the new drawing's first write");
        }

        // The records as a carrier failed at its draw leaves them: the second item's carrier, drawn for its old kind, failed
        // and stopped the run under the add step's name.
        var flow = harness.OrchestrationStore.ReadFlow(layout)!;
        var carrier = flow.Steps.Single(step => step.Instance == "rounds.items[1].build");
        var failed = carrier with
        {
            State = nameof(FlowInstanceState.Failed),
            NotRunCause = null,
            NotRunBecause = null,
            Exit = HarnessExit.ConfigInvalid,
            Error = "the when it is drawn by could not be read",
            Failure = FlowStepRecord.NameOf(FlowFailure.EndedRun),
        };
        harness.OrchestrationStore.WriteFlow(layout, flow with { Steps = [.. flow.Steps.Select(step => step.Instance == carrier.Instance ? failed : step)] });
        harness.OrchestrationStore.WriteStepRecord(Path.Combine(layout.InstanceDirectory(failed.Instance, failed.Agent), OrchestratorLayout.StepRecordFileName), failed);
        var (_, _, resumedRecords) = Records("r1", temp.Path, definition);

        using (resumedRecords)
        {
            // The first build runs again, and its probe asks; answered, the first item's agent is closed, the second's
            // made, and the step the changed kind names runs, once, in the add step's name - the old carrier never.
            var resumed = CoordinatorOf(definition, counting, resumedRecords, harness, layout, ResumeOf(harness, layout, definition));
            _ = await counting.EndedAsync(resumed, "rounds.items[0].build");
            Assert.True(resumed.TryAnswer(resumed.OpenQuestions.Single(asked => asked.Instance == "rounds.items[0].probe").Id, "go", null, out var refused), refused);
            _ = await counting.EndedAsync(resumed, "rounds.items[0].drop", "rounds.items[1].make", "rounds.items[1].build+2");
            Assert.Equal("changed|the two item is done differently|", AskedBy(resumed, "rounds.items[1].probe"));
        }

        var after = harness.OrchestrationStore.ReadFlow(layout)!;
        Assert.Equal(
            [
                ("rounds.items[1].build", "rounds.items.build", nameof(FlowInstanceState.Skipped), 1, NotTheItems),
                ("rounds.items[1].build+2", "rounds.items.rebuild", nameof(FlowInstanceState.Done), 2, null),
                ("rounds.items[1].rebuild", "rounds.items.rebuild", NotRun, 1, Ended),
                ("rounds.items[1].withdraw", "rounds.items.withdraw", NotRun, 1, Ended),
                ("rounds.items[1].withdraw+2", "rounds.items.withdraw", nameof(FlowInstanceState.Skipped), 2, NotTheItems),
            ],
            PlaceOf(after, "rounds.items[1]"));
        Assert.Equal(2, after.Steps.Single(step => step.Instance == "rounds.items[1].build").Attempt);
        Assert.Contains(
            "A work-item place drawn while its item was of another kind, none of it started, is drawn again for its kind before any failure is run "
                + "again, so a step of that drawing that failed is no step of the item's when it is admitted (`FlowCoordinator.LeaveAPlaceDrawnForAnotherKind`);",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The steps a stop drew NotRun in a work item that has begun - its carrier at work beside the step whose failure
    /// stops the run, the steps after that carrier never drawn - which the plan update in flight beside that stop then
    /// brings to rest for a changed piece, stay as the stop left them when the process ends after the visit made again in
    /// the item's place is recorded and before the item is at rest: the session that takes the run up finds the item still
    /// being brought to rest, brings it to rest, and never takes those steps back, for an instance being brought to rest
    /// draws nothing again - taking its steps back would only take their records out of the run's. And where the item
    /// declares an always step, drawn skipped as the item was being brought to rest, the session's start never opens it
    /// again with the always steps it draws anew, for the same reason: its visit stays the one, never a second drawn
    /// skipped beside it as the item comes to rest. Each order is forced: both builds and the planning step are held by
    /// gates, the first build failed by the test once the planning step has started, the stop's drawing settled before the
    /// planning step ends.
    /// </summary>
    /// <param name="withAnAlwaysStep">Whether the item declares an always step, which its <c>when</c> skips wherever it is drawn to run.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APlaceAStopDrewInAnItemBeingBroughtToRest_StaysAsTheStopLeftIt_AtTheResumeACrashLeftBeforeItWasAtRest(bool withAnAlwaysStep)
    {
        using var temp = new TempDirectory();
        const string Built = "          - name: build\n            type: reason\n";
        const string Dropped = "            of: make\n            dependsOn: [probe]";
        Assert.Contains(Built, Flow, StringComparison.Ordinal);
        Assert.EndsWith(Dropped, Flow, StringComparison.Ordinal);
        var stopping = Flow.Replace(Built, Built + "            onFailure: stop\n", StringComparison.Ordinal);
        var parsed = Parse(withAnAlwaysStep
            ? stopping + "\n          - name: tidy\n            type: orient\n            always: true\n            when: 'false'"
            : stopping);

        // No then: the plan stands as the planning step ends, and its piece is placed in the session the stop is ending.
        // Room for three reasoning agents: both builds and the planning step at work together.
        var definition = parsed with { Amend = parsed.Amend! with { Then = null }, MaxReasoningAgents = 3 };
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var built = new TaskCompletionSource<FlowStepResult>();
        var held = new TaskCompletionSource<FlowStepResult>();
        var planned = new TaskCompletionSource<FlowStepResult>();
        var builds = 0;
        var runner = Planning(null)
            .OnAsync("build", (run, token) => run.Instance switch
            {
                "rounds.items[0].build" when Interlocked.Increment(ref builds) == 1 => built.Task.WaitAsync(token),
                "rounds.items[1].build" => held.Task.WaitAsync(token),
                _ => Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success)),
            })
            .OnAsync("planupdate", (_, token) => planned.Task.WaitAsync(token));
        using var counting = new SessionSteps(runner, Token);
        var crashing = new CrashingRecords(records, _ => false, lands: false, picksStep: (instance, to) => instance == "rounds.items[1]" && to == nameof(FlowInstanceState.Stopped));
        (string, string, string?)[] leftByTheStop =
        [
            ("rounds.items[1].drop", nameof(FlowInstanceState.NotRun), nameof(FlowNotRunCause.DependencyFailed)),
            ("rounds.items[1].probe", nameof(FlowInstanceState.NotRun), nameof(FlowNotRunCause.RunEnded)),
        ];

        using (records)
        {
            var coordinator = CoordinatorOf(definition, counting, crashing, harness, layout);

            // The pause asks the runner for nothing: nothing runs before it is answered.
            _ = await counting.EndedAsync(coordinator, 0);

            // The plan, its check, the round's check, both items' makes and builds - both builds held at work - and the
            // update's planning step, held beside them.
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out var refused), refused);
            counting.WorkIs(8);
            var session = coordinator.RunAsync(counting.Token);
            await runner.StartedAsync("rounds.items[0].build").WaitAsync(counting.Token);
            await runner.StartedAsync("rounds.items[1].build").WaitAsync(counting.Token);
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.OfferAmendmentAsync("the two item is different").WaitAsync(counting.Token)).How);
            await runner.StartedAsync("planning.planupdate").WaitAsync(counting.Token);

            // The first build fails and stops the run: the second item's steps after its build, never drawn, are drawn
            // NotRun - its probe because the run ended before it, its drop behind that probe.
            built.SetResult(FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "the one item did not build"));
            await coordinator.SettledAsync(counting);
            Assert.Equal(leftByTheStop, LeftOf(harness.OrchestrationStore.ReadFlow(layout)!));

            // The planning step ends with a changed piece for the item that has begun, which is brought to rest: its build is
            // ended in order, the visit made again in its place is recorded, and the process ends at the write that would
            // have ended the item stopped for the update.
            planned.SetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: TwoDoneDifferently()));
            var end = await counting.Ended(session);
            Assert.True(FlowRunStatus.Failed == end.Status, end.Summary);
            Assert.True(crashing.Ended, "the process never ended at the item's rest");
        }

        var crashed = harness.OrchestrationStore.ReadFlow(layout)!;
        Assert.Equal(
            (nameof(FlowInstanceState.Running), nameof(FlowInstanceState.Running)),
            (crashed.Steps.Single(step => step.Instance == "rounds.items[1]").State, crashed.Steps.Single(step => step.Instance == "rounds.items[2]").State));

        // The item's always step, never drawn to run before the rest, is drawn skipped by it, before the write that crashed.
        (string, string, string?)[] tidied = withAnAlwaysStep ? [("rounds.items[1].tidy", nameof(FlowInstanceState.Skipped), "ended for update u1")] : [];
        Assert.Equal(tidied, TidiedIn(crashed));
        var (_, _, resumedRecords) = Records("r1", temp.Path, definition);

        using (resumedRecords)
        {
            // The first build runs again and its probe asks; the second item comes to rest, and the visit made again in its
            // place runs as the changed item - the agent the item's make made taken, never made again, and the step the
            // changed kind names run - and nothing the stop left in the instance at rest is taken back.
            var resumed = CoordinatorOf(definition, counting, resumedRecords, harness, layout, ResumeOf(harness, layout, definition));
            _ = await counting.EndedAsync(resumed, "rounds.items[0].build", "rounds.items[2].build");
        }

        var after = harness.OrchestrationStore.ReadFlow(layout)!;
        Assert.Equal(leftByTheStop, LeftOf(after));
        Assert.Equal(tidied, TidiedIn(after));
        Assert.Equal(
            (nameof(FlowInstanceState.Stopped), "u1", nameof(FlowInstanceState.Stopped), "u1"),
            (after.Steps.Single(step => step.Instance == "rounds.items[1].build").State, after.Steps.Single(step => step.Instance == "rounds.items[1].build").EndedFor,
                after.Steps.Single(step => step.Instance == "rounds.items[1]").State, after.Steps.Single(step => step.Instance == "rounds.items[1]").EndedFor));
        Assert.Contains(
            "save in an instance a plan update is bringing to rest, which draws nothing again, so what the stop left there stays as it is "
                + "(`FlowCoordinator.ScopeDraws`)",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);

        // The second item's steps after its carrier, as the run's records hold them.
        static IEnumerable<(string, string, string?)> LeftOf(FlowFile flow)
            => flow.Steps
                .Where(step => step.Instance is "rounds.items[1].probe" or "rounds.items[1].drop")
                .OrderBy(step => step.Instance, StringComparer.Ordinal)
                .Select(step => (step.Instance, step.State, step.NotRunCause));

        // Every visit of the second item's always step, as the run's records hold them.
        static IEnumerable<(string, string, string?)> TidiedIn(FlowFile flow)
            => flow.Steps
                .Where(step => step.Step == "rounds.items.tidy" && step.Instance.StartsWith("rounds.items[1].", StringComparison.Ordinal))
                .OrderBy(step => step.Instance, StringComparer.Ordinal)
                .Select(step => (step.Instance, step.State, step.SkippedBecause));
    }

    /// <summary>
    /// A failure that ended the run in a work item a plan update then brings to rest - the item's carrier failing to its own
    /// <c>stop</c> while the update's planning step is in flight, the update's piece naming that item - is given up for the
    /// update as the item is brought to rest, the change that writes it saying so: the session that takes the run up never
    /// gives it a new attempt in the instance at rest, beside the one visited again in its place and in the same agent, and
    /// runs that one alone as the run goes on - for a piece that changes the item and for one that withdraws it alike. The
    /// order is forced: the build and the planning step are held by gates, the build failed by the test once the planning
    /// step has started, the stop settled before the planning step ends.
    /// </summary>
    /// <param name="kind">The piece's kind.</param>
    [Theory]
    [InlineData("changed")]
    [InlineData("removed")]
    public async Task AFailureThatEndedTheRunInAnItemAnUpdateBringsToRest_IsGivenUpForTheUpdate_NeverRunAgainInTheInstanceAtRest(string kind)
    {
        using var temp = new TempDirectory();
        const string Built = "          - name: build\n            type: reason\n";
        Assert.Contains(Built, Flow, StringComparison.Ordinal);
        var parsed = Parse(Flow.Replace(Built, Built + "            onFailure: stop\n", StringComparison.Ordinal));

        // No then: the plan stands as the planning step ends, and its piece is placed in the session the stop is ending.
        var definition = parsed with { Amend = parsed.Amend! with { Then = null } };
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var differently = Item("one");
        differently["title"] = "The one item, done differently";
        var piece = kind == "changed" ? Piece("changed", differently.DeepClone(), "the one item is done differently") : Piece("removed", Item("one"), "the one item is withdrawn");
        var planned = kind == "changed" ? Concluded(new JsonArray(piece), differently) : Concluded(new JsonArray(piece));
        var built = new TaskCompletionSource<FlowStepResult>();
        var planning = new TaskCompletionSource<FlowStepResult>();
        var builds = 0;
        var runner = new FakeRunner()
            .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"))))
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = run.Read!["items"]!.ToNode()!.DeepClone(),
            }))
            .OnAsync("build", (run, token) => run.Instance == "rounds.items[0].build" && Interlocked.Increment(ref builds) == 1
                ? built.Task.WaitAsync(token)
                : Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success)))
            .OnAsync("planupdate", (_, token) => planning.Task.WaitAsync(token));
        using var counting = new SessionSteps(runner, Token);

        using (records)
        {
            var coordinator = CoordinatorOf(definition, counting, records, harness, layout);

            // The pause asks the runner for nothing: nothing runs before it is answered.
            _ = await counting.EndedAsync(coordinator, 0);

            // The plan, its check, the round's check, the item's make and its build, held at work, and the update's planning
            // step, held beside it.
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out var refused), refused);
            counting.WorkIs(6);
            var session = coordinator.RunAsync(counting.Token);
            await runner.StartedAsync("rounds.items[0].build").WaitAsync(counting.Token);
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.OfferAmendmentAsync("the one item is different").WaitAsync(counting.Token)).How);
            await runner.StartedAsync("planning.planupdate").WaitAsync(counting.Token);

            // The build fails and stops the run; then the planning step ends with the piece naming its item, which is brought
            // to rest and visited again in its place - its failure given up for the update, saying so.
            built.SetResult(FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "the one item did not build"));
            await coordinator.SettledAsync(counting);
            planning.SetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: planned));
            var end = await counting.Ended(session);
            Assert.True(FlowRunStatus.Failed == end.Status, end.Summary);
        }

        var atRest = harness.OrchestrationStore.ReadFlow(layout)!;
        var build = atRest.Steps.Single(step => step.Instance == "rounds.items[0].build");
        var item = atRest.Steps.Single(step => step.Instance == "rounds.items[0]");
        Assert.Equal(
            (nameof(FlowInstanceState.Failed), 1, (string?)null, nameof(FlowInstanceState.Stopped), "u1"),
            (build.State, build.Attempt, build.Failure, item.State, item.EndedFor));
        Assert.Equal(
            ["its failure is given up for update u1: the work item it is a step of is ended for that update, and nothing of it runs again"],
            FlowEventLog.Read(harness.FileSystem, layout.EventsFile).Events
                .Where(read => read.Instance == "rounds.items[0].build" && read.Detail?.StartsWith("its failure is given up", StringComparison.Ordinal) == true)
                .Select(read => read.Detail));
        var (_, _, resumedRecords) = Records("r1", temp.Path, definition);

        using (resumedRecords)
        {
            // Nothing of the instance at rest runs again: the visit made in its place runs its carrier, in the agent it took,
            // and its probe asks - the run goes on.
            var resumed = CoordinatorOf(definition, counting, resumedRecords, harness, layout, ResumeOf(harness, layout, definition));
            var end = await counting.EndedAsync(resumed, "rounds.items[1].build");
            Assert.True(FlowRunStatus.Paused == end.Status, end.Summary);
            Assert.Equal("rounds.items[1].probe", resumed.OpenQuestions.Single().Instance);
        }

        var after = harness.OrchestrationStore.ReadFlow(layout)!.Steps.Single(step => step.Instance == "rounds.items[0].build");
        Assert.Equal((nameof(FlowInstanceState.Failed), 1, (string?)null), (after.State, after.Attempt, after.Failure));
        Assert.Contains(
            "A failure of a step there that ended the run (`FlowFailure.EndedRun`) - its own `stop` while the update's planning step was in flight - is "
                + "given up the same, the change that writes it saying so: it stands where it left the run no more, so no session gives it a new attempt in "
                + "the instance at rest, beside the one visited again in its place and in the same agent's tree.",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// What a stop left NotRun along a chain - every step after a step whose failure stopped the run, each behind the one
    /// before it - is taken back by the session that takes the run up in one walk: each step looked at once, and once more
    /// as the one it waits on is taken back, so the walk's work grows as the chain does, never a scan of the run for each
    /// link. Counted by the steps the walk takes, at three lengths of the chain, never by a clock.
    /// </summary>
    [Fact]
    public async Task WhatAStopLeftNotRunAlongAChain_IsTakenBackInOneWalk_LinearInTheChain()
    {
        const int Size = 20;
        var counted = new Dictionary<int, long>();

        foreach (var length in new[] { Size, 2 * Size, 3 * Size })
        {
            using var temp = new TempDirectory();
            var chain = string.Concat(Enumerable.Range(1, length).Select(at =>
                $"  - name: s{at.ToString(System.Globalization.CultureInfo.InvariantCulture)}\n    type: orient\n    dependsOn: [{(at == 1 ? "a" : "s" + (at - 1).ToString(System.Globalization.CultureInfo.InvariantCulture))}]\n"));
            var definition = WorkflowFileParser.Parse(
                "workflows/flow/flow.yml",
                "name: flow\ninputs:\n  - name: request\nsteps:\n  - name: a\n    type: orient\n    onFailure: stop\n" + chain);
            var (harness, layout, records) = Records("r1", temp.Path, definition);

            // The first step fails each time it runs, and stops the run: the whole chain is left NotRun behind it.
            var runner = new FakeRunner().On("a", _ => FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "a broke"));
            using var counting = new SessionSteps(runner, Token);

            using (records)
            {
                _ = await counting.EndedAsync(CoordinatorOf(definition, counting, records, harness, layout), "a");
            }

            Assert.Equal(length, harness.OrchestrationStore.ReadFlow(layout)!.Steps.Count(step => step.State == nameof(FlowInstanceState.NotRun)));
            var (_, _, resumedRecords) = Records("r1", temp.Path, definition);

            using (resumedRecords)
            {
                // The session that takes the run up takes the chain back and draws it again behind the first step's new
                // attempt, which fails again and stops the run.
                var resumed = CoordinatorOf(definition, counting, resumedRecords, harness, layout, ResumeOf(harness, layout, definition));
                counted[length] = await DssHarness.Core.Work.CountedAsync(async () => _ = await counting.EndedAsync(resumed, "a"));
            }

            Assert.Equal(length, harness.OrchestrationStore.ReadFlow(layout)!.Steps.Count(step => step.State == nameof(FlowInstanceState.NotRun)));
        }

        _ = LinearWork.Grows(length => counted[length], Size, "the walk that takes back what a stop left along a chain");
    }

    /// <summary>
    /// A work item that waits - its make held back for the run's one open agent - its place drawn and its carrier held
    /// back from starting, by the run's one room for reasoning and then by the plan update's hold, and given a changed
    /// piece, has the place drawn again for its new kind before anything of it starts: the carrier its old kind drew is
    /// skipped, never started, saying why, the old drawing standing beside a new visit of the place, whose carrier - the
    /// step the changed kind names, in the add step's name - is the one that runs. The order is forced: the first build
    /// holds the room until the update is taken, and the update's visit is admitted first.
    /// </summary>
    [Fact]
    public async Task AWaitingItemsPlaceDrawnForItsOldKind_IsDrawnAgainForTheKindAPieceGaveIt_BeforeAnythingOfItStarts()
    {
        using var temp = new TempDirectory();
        var definition = Parse(FlowWithPlace(
            "          - name: build\n            type: reason\n            prompt: build.md\n            outputs: out.json\n"
            + "          - name: rebuild\n            type: reason\n            prompt: rebuild.md\n            outputs: out.json\n"
            + "          - name: withdraw\n            type: reason\n            prompt: withdraw.md\n            outputs: out.json\n")) with { MaxReasoningAgents = 1, MaxOpenAgents = 1 };
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var built = new TaskCompletionSource<FlowStepResult>();
        var builds = 0;
        var runner = Planning(TwoDoneDifferently)
            .OnAsync("build", (_, token) => Interlocked.Increment(ref builds) == 1 ? built.Task.WaitAsync(token) : Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success)));
        using var counting = new SessionSteps(runner, Token);
        const string Added = "not this work item's: it is 'added', and 'build' carries it";

        using (records)
        {
            var coordinator = CoordinatorOf(definition, counting, records, harness, layout);

            // The pause asks the runner for nothing: nothing runs before it is answered.
            _ = await counting.EndedAsync(coordinator, 0);

            // The plan, its check, the round's check, the first item's make and its build, which holds the one room while the
            // second item's build waits for it; then the update's planning step, its check again, and the new carrier.
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out var refused), refused);
            counting.WorkIs(8);
            var session = coordinator.RunAsync(counting.Token);
            await runner.StartedAsync("rounds.items[0].build").WaitAsync(counting.Token);
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.OfferAmendmentAsync("the two item is different").WaitAsync(counting.Token)).How);
            built.SetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            var end = await counting.Ended(session);
            Assert.True(FlowRunStatus.Paused == end.Status, end.Summary);
            Assert.Equal("changed|the two item is done differently|", AskedBy(coordinator, "rounds.items[1].probe"));
        }

        Assert.Equal(
            [
                ("rounds.items[1].build", "rounds.items.build", nameof(FlowInstanceState.Skipped), 1, "withdrawn before it started: its work item is 'changed' now, and its place is drawn again for it"),
                ("rounds.items[1].build+2", "rounds.items.rebuild", nameof(FlowInstanceState.Done), 2, null),
                ("rounds.items[1].rebuild", "rounds.items.rebuild", nameof(FlowInstanceState.Skipped), 1, Added),
                ("rounds.items[1].withdraw", "rounds.items.withdraw", nameof(FlowInstanceState.Skipped), 1, Added),
                ("rounds.items[1].withdraw+2", "rounds.items.withdraw", nameof(FlowInstanceState.Skipped), 2, "not this work item's: it is 'changed', and 'rebuild' carries it"),
            ],
            PlaceOf(harness.OrchestrationStore.ReadFlow(layout)!, "rounds.items[1]"));

        // The help and the architecture say it where they say how the place is drawn.
        Assert.Contains(
            "an instance is of the kind of the last piece it was given, and where an item that waits is given a piece of another kind, a place of it "
                + "drawn and not started is drawn again for that kind, each step of the old drawing not yet ended skipped saying so",
            Prose.Words(DssHarness.Core.Help.HelpTopics.Render("orchestrators")),
            StringComparison.Ordinal);
        Assert.Contains(
            "An instance's kind is that of the last piece it was given (`FlowCoordinator.CarryPiece`, which the placing of a piece and a resume reading the "
                + "instance's record back both set it through, the resume from the update's entry): an item that waits given a piece of another kind - one "
                + "an `added` piece names is `added` - has a place drawn for its old kind, none of it started, left - each step of it not yet ended skipped, "
                + "saying its item's kind now,",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A removed piece withdrawing a work item that waits, its place drawn and its carrier held back from starting, whose
    /// withdrawal a crash cuts off after its first write - one of its steps left, the instance itself not yet ended - is
    /// withdrawn whole by the session that takes the run up: the instance's own record says the piece only in the write
    /// that ends it, so that session finds the piece unplaced and the instance of its old kind, and places the piece
    /// again - never reading the instance as removed while it holds a place drawn for its old kind, which would be drawn
    /// again for that kind and run the step that takes back work nothing built. The order is forced: the first build
    /// holds the one room for reasoning until the update is taken.
    /// </summary>
    [Fact]
    public async Task AWithdrawalOfAWaitingItemACrashCutOff_IsMadeWholeByTheResume_AndNoStepTakesBackWorkNothingBuilt()
    {
        using var temp = new TempDirectory();
        var definition = Parse(FlowWithPlace(
            "          - name: build\n            type: reason\n            prompt: build.md\n            outputs: out.json\n"
            + "          - name: rebuild\n            type: reason\n            prompt: rebuild.md\n            outputs: out.json\n"
            + "          - name: withdraw\n            type: reason\n            prompt: withdraw.md\n            outputs: out.json\n")) with { MaxReasoningAgents = 1, MaxOpenAgents = 1 };
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var built = new TaskCompletionSource<FlowStepResult>();
        var builds = 0;
        var runner = Planning(() => Concluded(new JsonArray(Piece("removed", Item("two"), "the two item is withdrawn")), Item("one")))
            .OnAsync("build", (_, token) => Interlocked.Increment(ref builds) == 1 ? built.Task.WaitAsync(token) : Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success)));
        using var counting = new SessionSteps(runner, Token);
        var crashing = new CrashingRecords(records, _ => false, picksStep: (instance, to) => instance == "rounds.items[1].make" && to == nameof(FlowInstanceState.Skipped));
        const string Added = "not this work item's: it is 'added', and 'build' carries it";

        using (records)
        {
            var coordinator = CoordinatorOf(definition, counting, crashing, harness, layout);

            // The pause asks the runner for nothing: nothing runs before it is answered.
            _ = await counting.EndedAsync(coordinator, 0);

            // The plan, its check, the round's check, the first item's make and its build, which holds the one room while the
            // second item's carrier waits for it, its make for the one open agent; then the update's planning step and its
            // check, whose plan withdraws the second item: the process ends once its make is left.
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out var refused), refused);
            counting.WorkIs(7);
            var session = coordinator.RunAsync(counting.Token);
            await runner.StartedAsync("rounds.items[0].build").WaitAsync(counting.Token);
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.OfferAmendmentAsync("leave the two item out").WaitAsync(counting.Token)).How);
            built.SetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            _ = await counting.Ended(session);
            Assert.True(crashing.Ended, "the process never ended at the withdrawal's first write");
        }

        var (_, _, resumedRecords) = Records("r1", temp.Path, definition);

        using (resumedRecords)
        {
            // The withdrawal is made whole: nothing of the second item runs, and the first item's probe still asks.
            var resumed = CoordinatorOf(definition, counting, resumedRecords, harness, layout, ResumeOf(harness, layout, definition));
            var end = await counting.EndedAsync(resumed, 0);
            Assert.True(FlowRunStatus.Paused == end.Status, end.Summary);
            Assert.Equal("rounds.items[0].probe", resumed.OpenQuestions.Single().Instance);
        }

        var after = harness.OrchestrationStore.ReadFlow(layout)!;
        Assert.Equal(
            [
                ("rounds.items[1].build", "rounds.items.build", nameof(FlowInstanceState.Skipped), 1, "withdrawn before it started: withdrawn by update u1 before it began"),
                ("rounds.items[1].rebuild", "rounds.items.rebuild", nameof(FlowInstanceState.Skipped), 1, Added),
                ("rounds.items[1].withdraw", "rounds.items.withdraw", nameof(FlowInstanceState.Skipped), 1, Added),
            ],
            PlaceOf(after, "rounds.items[1]"));
        Assert.Equal(
            (nameof(FlowInstanceState.Skipped), "withdrawn by update u1 before it began"),
            (after.Steps.Single(step => step.Instance == "rounds.items[1]").State, after.Steps.Single(step => step.Instance == "rounds.items[1]").SkippedBecause));
        var piece = UpdatesOf(harness, layout).Updates.Single().ThePieces.Single();
        Assert.Equal(("removed", "rounds.items[1]", "withdrawn before it began"), (piece.Kind, piece.Placed, piece.Ended));
    }

    /// <summary>
    /// An added piece naming a work item that waits - a flow that does not check its pieces lets one - is placed against
    /// it as a changed piece is, given in the place of its own, and the item is of the kind the piece says, added: the
    /// add step carries it, whether the session that placed it goes on or one that takes the run up reads it back from
    /// the update's entry - never one kind while the session runs and another once it is read back. A place an older
    /// build drew and ran for the item's kind before it was given a piece of another stands as it ran: the session that
    /// takes the run up draws nothing of it again, and the run ends.
    /// </summary>
    /// <param name="path">How the run is taken up.</param>
    [Theory]
    [InlineData("uninterrupted")]
    [InlineData("a resume between")]
    [InlineData("an older build's records")]
    public async Task AnAddedPieceNamingAnItemThatWaits_IsCarriedAsAdded_HoweverTheRunIsTakenUp(string path)
    {
        using var temp = new TempDirectory();
        const string Scoped = "        scope: 'planning.plan.latest.scope'\n";
        Assert.Contains(Scoped, Flow, StringComparison.Ordinal);
        var definition = Parse(Flow.Replace(Scoped, string.Empty, StringComparison.Ordinal)) with { MaxOpenAgents = 1 };
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var another = Item("two");
        another["title"] = "Another two item";
        using var counting = new SessionSteps(Planning(() => Concluded(new JsonArray(Piece("added", another.DeepClone(), "another two is added")), Item("one"), another.DeepClone())), Token);
        string asked;

        using (records)
        {
            var coordinator = CoordinatorOf(definition, counting, records, harness, layout);

            // The pause asks the runner for nothing: nothing runs before it is answered.
            _ = await counting.EndedAsync(coordinator, 0);

            // The first item is at its probe with the run's one open agent, so the second waits; the update and its check
            // place the piece against it.
            _ = await GoAsync(coordinator, counting, "ask", 5);
            await AmendAsync(coordinator, counting, "add another two", 2);

            if (path == "a resume between")
            {
                asked = string.Empty;
            }
            else
            {
                // The first item's agent is closed, the second's made, and the step that carries it runs.
                _ = await GoAsync(coordinator, counting, "rounds.items[0].probe", 3);
                asked = AskedBy(coordinator, "rounds.items[1].probe");
            }
        }

        if (path == "a resume between")
        {
            var (_, _, resumedRecords) = Records("r1", temp.Path, definition);

            using (resumedRecords)
            {
                var resumed = CoordinatorOf(definition, counting, resumedRecords, harness, layout, ResumeOf(harness, layout, definition));
                _ = await GoAsync(resumed, counting, "rounds.items[0].probe", 3);
                asked = AskedBy(resumed, "rounds.items[1].probe");
            }
        }

        const string Added = "not this work item's: it is 'added', and 'build' carries it";
        (string, string, string, int, string?)[] place =
        [
            ("rounds.items[1].build", "rounds.items.build", nameof(FlowInstanceState.Done), 1, null),
            ("rounds.items[1].rebuild", "rounds.items.rebuild", nameof(FlowInstanceState.Skipped), 1, Added),
            ("rounds.items[1].withdraw", "rounds.items.withdraw", nameof(FlowInstanceState.Skipped), 1, Added),
        ];
        Assert.Equal("added|another two is added|", asked);
        Assert.Equal(place, PlaceOf(harness.OrchestrationStore.ReadFlow(layout)!, "rounds.items[1]"));
        var piece = UpdatesOf(harness, layout).Updates.Single().ThePieces.Single();
        Assert.Equal(("added", "rounds.items[1]", "rounds.items[1].build"), (piece.Kind, piece.Placed, piece.CarriedBy));

        if (path == "an older build's records")
        {
            // The records as an older build could leave them: the item given a changed piece once its place had run as added.
            var updates = UpdatesOf(harness, layout);
            harness.OrchestrationStore.WriteFlowUpdates(layout, updates with
            {
                Updates = [.. updates.Updates.Select(update => update with { Pieces = [.. update.ThePieces.Select(given => given with { Kind = FlowUpdatePieceKinds.Changed })] })],
            });
            var (_, _, resumedRecords) = Records("r1", temp.Path, definition);

            using (resumedRecords)
            {
                // Its probe answered, only the second item's agent is closed: nothing of the place is drawn again.
                var resumed = CoordinatorOf(definition, counting, resumedRecords, harness, layout, ResumeOf(harness, layout, definition));
                var end = await GoAsync(resumed, counting, "rounds.items[1].probe", 1);
                Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
            }

            Assert.Equal(place, PlaceOf(harness.OrchestrationStore.ReadFlow(layout)!, "rounds.items[1]"));
        }
    }

    /// <summary>
    /// An always step whose failure ended the run - its <c>when</c> cannot be read, and it stops the run - is decided once by
    /// each session that takes the run up, in that session's always phase: the start settles the failure, never reading the
    /// <c>when</c> there, and the always phase draws a new visit of it, whose <c>when</c> read there fails it again - one
    /// visit a session, each that a later session settled saying so, and none decided twice.
    /// </summary>
    [Fact]
    public async Task AnAlwaysStepWhoseFailureEndedTheRun_IsDecidedOnceBySessionThatTakesTheRunUp()
    {
        using var temp = new TempDirectory();
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            inputs:
              - name: request
            steps:
              - name: work
                type: reason
                prompt: work.md
                outputs: out.json
              - name: tidy
                type: reason
                always: true
                when: nowhere.ok
                onFailure: stop
                prompt: tidy.md
                outputs: out.json
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        using var counting = new SessionSteps(new FakeRunner(), Token);

        using (records)
        {
            var coordinator = CoordinatorOf(definition, counting, records, harness, layout);
            var end = await counting.EndedAsync(coordinator, "work");
            Assert.True(FlowRunStatus.Failed == end.Status, end.Summary);
        }

        for (var session = 2; session <= 3; session++)
        {
            var (_, _, resumedRecords) = Records("r1", temp.Path, definition);

            using (resumedRecords)
            {
                var resumed = CoordinatorOf(definition, counting, resumedRecords, harness, layout, ResumeOf(harness, layout, definition));
                var end = await counting.EndedAsync(resumed, 0);
                Assert.True(FlowRunStatus.Failed == end.Status, end.Summary);
            }
        }

        (string, int, string, string?, bool?)[] visits =
        [
            ("tidy", 1, nameof(FlowInstanceState.Failed), null, true),
            ("tidy+2", 1, nameof(FlowInstanceState.Failed), null, true),
            ("tidy+3", 1, nameof(FlowInstanceState.Failed), FlowStepRecord.NameOf(FlowFailure.EndedRun), null),
        ];
        Assert.Equal(visits, harness.OrchestrationStore.ReadFlow(layout)!.Steps.Where(step => step.Step == "tidy").Select(step => (step.Instance, step.Attempt, step.State, step.Failure, step.Retried)));
    }

    /// <summary>
    /// An always step whose <c>when</c> reads the output of a step whose failure stopped the run - the step's own policy, or
    /// a person's answer to its question - fails at its draw, its <c>when</c> reading nothing yet, and stops the run; the
    /// session that takes the run up runs the failed step again - its failure's new attempt, or the retry the answer asks -
    /// and decides the always step only in its always phase, over that step's new output, where it runs: the run goes on and
    /// ends done. Read at the session's start, before the failed step ran again, the <c>when</c> would read nothing still,
    /// fail the always step again and stop every session that takes the run up.
    /// </summary>
    /// <param name="policy">The failed step's onFailure: stop ends the run, pause asks, and the resume answers retry.</param>
    [Theory]
    [InlineData("stop")]
    [InlineData("pause")]
    public async Task AnAlwaysStepWhoseWhenReadsAStepWhoseFailureStoppedTheRun_IsDecidedInTheAlwaysPhase_AndTheRunGoesOn(string policy)
    {
        using var temp = new TempDirectory();
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", $"""
            name: flow
            inputs:
              - name: request
            steps:
              - name: work
                type: reason
                onFailure: {policy}
                prompt: work.md
                outputs: out.json
              - name: report
                type: reason
                always: true
                when: work.ok
                prompt: report.md
                outputs: out.json
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var works = 0;
        var runner = new FakeRunner().On("work", _ => Interlocked.Increment(ref works) == 1
            ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "the work broke before it wrote anything")
            : FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["ok"] = true }));
        using var counting = new SessionSteps(runner, Token);

        using (records)
        {
            // The work fails; the always phase draws report, whose when reads nothing of it, and its failure stops the run.
            var coordinator = CoordinatorOf(definition, counting, records, harness, layout);
            var end = await counting.EndedAsync(coordinator, "work");
            Assert.True(FlowRunStatus.Failed == end.Status, end.Summary);
            string[] asking = policy == "pause" ? ["work"] : [];
            Assert.Equal(asking, coordinator.OpenQuestions.Select(asked => asked.Instance));
        }

        var (_, _, resumedRecords) = Records("r1", temp.Path, definition);

        using (resumedRecords)
        {
            // The work runs again - its failure's new attempt, or the retry its question is answered with - and report is
            // decided in the always phase, over the work's new output: it runs, and the run is done.
            var resumed = CoordinatorOf(definition, counting, resumedRecords, harness, layout, ResumeOf(harness, layout, definition));

            if (policy == "pause")
            {
                Assert.True(resumed.TryAnswer(resumed.OpenQuestions.Single().Id, "retry", null, out var refused), refused);
            }

            var end = await counting.EndedAsync(resumed, "work", "report+2");
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        }

        (string, int, string, string?, bool?)[] steps =
        [
            ("work", 2, nameof(FlowInstanceState.Done), null, null),
            ("report", 1, nameof(FlowInstanceState.Failed), null, true),
            ("report+2", 1, nameof(FlowInstanceState.Done), null, null),
        ];
        Assert.Equal(steps, harness.OrchestrationStore.ReadFlow(layout)!.Steps.Select(step => (step.Instance, step.Attempt, step.State, step.Failure, step.Retried)));
        Assert.Contains(
            "always run even where the dependencies did not reach this step, once a session after the rest of it - one in a group's visit that has "
                + "ended once in that visit - its when read then, never at a session's start or at an answer, so one whose failure ended the run is decided "
                + "anew by the next session's run of it, and one whose failure asks is run once by a retry answered; one whose question is open - of its "
                + "failure, or of its ending at a handler's or the recovery's bound - is left to its answer, drawn again by no session beside it",
            Prose.Words(DssHarness.Core.Help.HelpTopics.Render("workflows")),
            StringComparison.Ordinal);
        Assert.Contains(
            "An always step's failure is not run again there: its `when` is read in the always phase and nowhere else, never over the run as it stood "
                + "before the session's work - one that reads a step whose failure stopped the run would fail again before that step ran again, and stop "
                + "every session that takes the run up - so its failure is settled, its visit standing as it ended, and the session's always phase draws it "
                + "anew as a new visit and reads its `when` there, as it draws every always step of a scope that draws its own once a session;",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// An always step whose failure asks - its <c>when</c> reading a step whose failure stopped the run, its own policy
    /// <c>pause</c> - is decided once, by the answer: a session that takes the run up before the question is answered runs
    /// the failed step again and never draws the always step again beside its open question, and a <c>retry</c> answered -
    /// at that session's start, before the failed step ran again, or after it - leaves the always step to the always
    /// phase, which reads its <c>when</c> over the step's new output and runs it once: never at the answer, where the
    /// <c>when</c> would read nothing yet, and never a second time beside a visit already drawn.
    /// </summary>
    /// <param name="answeredAtTheResume">Whether the answer is given before the session that takes the run up begins, or after it ends paused on the question.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnAlwaysStepWhoseFailureAsks_IsRunOnceByARetryAnswered_InTheAlwaysPhase(bool answeredAtTheResume)
    {
        using var temp = new TempDirectory();
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            inputs:
              - name: request
            steps:
              - name: work
                type: reason
                onFailure: stop
                prompt: work.md
                outputs: out.json
              - name: report
                type: reason
                always: true
                when: work.ok
                onFailure: pause
                prompt: report.md
                outputs: out.json
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var works = 0;
        var runner = new FakeRunner().On("work", _ => Interlocked.Increment(ref works) == 1
            ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "the work broke before it wrote anything")
            : FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["ok"] = true }));
        using var counting = new SessionSteps(runner, Token);

        using (records)
        {
            // The work fails and stops the run; the always phase draws report, whose when reads nothing of it: it fails, and
            // asks.
            var coordinator = CoordinatorOf(definition, counting, records, harness, layout);
            var end = await counting.EndedAsync(coordinator, "work");
            Assert.True(FlowRunStatus.Failed == end.Status, end.Summary);
            Assert.Equal(["report"], coordinator.OpenQuestions.Select(asked => asked.Instance));
        }

        var (_, _, resumedRecords) = Records("r1", temp.Path, definition);

        using (resumedRecords)
        {
            var resumed = CoordinatorOf(definition, counting, resumedRecords, harness, layout, ResumeOf(harness, layout, definition));
            var question = resumed.OpenQuestions.Single().Id;

            if (answeredAtTheResume)
            {
                // Answered before the work ran again: report is left to the always phase, which runs it once over the work's
                // new output.
                Assert.True(resumed.TryAnswer(question, "retry", null, out var refused), refused);
                var end = await counting.EndedAsync(resumed, "work", "report+2");
                Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
            }
            else
            {
                // Unanswered, the work runs again and report waits on its question - paused while it is open, never an ended
                // visit the session's start draws again beside it; answered then, the always phase runs it once.
                var paused = await counting.EndedAsync(resumed, "work");
                Assert.True(FlowRunStatus.Paused == paused.Status, paused.Summary);
                Assert.Equal([question], resumed.OpenQuestions.Select(asked => asked.Id));
                Assert.Equal(
                    [("report", nameof(FlowInstanceState.Paused))],
                    harness.OrchestrationStore.ReadFlow(layout)!.Steps.Where(step => step.Step == "report").Select(step => (step.Instance, step.State)));
                Assert.True(resumed.TryAnswer(question, "retry", null, out var refused), refused);
                var end = await counting.EndedAsync(resumed, "report+2");
                Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
            }

            Assert.Empty(resumed.OpenQuestions);
        }

        (string, int, string, string?, bool?)[] steps =
        [
            ("work", 2, nameof(FlowInstanceState.Done), null, null),
            ("report", 1, nameof(FlowInstanceState.Failed), null, true),
            ("report+2", 1, nameof(FlowInstanceState.Done), null, null),
        ];
        Assert.Equal(steps, harness.OrchestrationStore.ReadFlow(layout)!.Steps.Select(step => (step.Instance, step.Attempt, step.State, step.Failure, step.Retried)));
        Assert.Contains(
            "A `retry` answered to an always step's failure does the same (`FlowCoordinator.LeaveToTheAlwaysPhase`): the always phase runs it once, its "
                + "`when` read there and never at the answer. An always step whose question is open is left to its answer, whatever the question asks - "
                + "its failure's, where it stands paused, or its ending's, a handler or the recovery at its bound, where it stands as it ended "
                + "(`FlowCoordinator.StandsOnAQuestion`) - never drawn again beside it at a session's start, nor what its ending owes raised there, and a "
                + "group it is a member of stands open over it until the answer decides it;",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// An always step of a group's visit that has ended runs once in that visit: drawn in the always phase after the visit
    /// ended, and never again by a session that takes the run up - the start draws again the always steps of a scope that
    /// draws its own, and a visit that ended draws only what runs after its ending, once.
    /// </summary>
    [Fact]
    public async Task AnAlwaysStepOfAGroupsVisitThatEnded_RunsOnceInThatVisit_NeverAgainBySessionThatTakesTheRunUp()
    {
        using var temp = new TempDirectory();
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            inputs:
              - name: request
            steps:
              - name: block
                steps:
                  - name: inner
                    type: orient
                  - name: tidy
                    type: orient
                    always: true
              - name: work
                type: orient
                onFailure: stop
                dependsOn: [block]
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var works = 0;
        var runner = new FakeRunner().On("work", _ => Interlocked.Increment(ref works) == 1
            ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "the work broke")
            : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        using var counting = new SessionSteps(runner, Token);

        using (records)
        {
            // The block's visit ends, the work fails and stops the run, and the always phase runs the block's tidy step.
            var coordinator = CoordinatorOf(definition, counting, records, harness, layout);
            var end = await counting.EndedAsync(coordinator, "block.inner", "work", "block.tidy");
            Assert.True(FlowRunStatus.Failed == end.Status, end.Summary);
        }

        var (_, _, resumedRecords) = Records("r1", temp.Path, definition);

        using (resumedRecords)
        {
            // The work runs again; the tidy step of the visit that ended is not drawn again.
            var resumed = CoordinatorOf(definition, counting, resumedRecords, harness, layout, ResumeOf(harness, layout, definition));
            var end = await counting.EndedAsync(resumed, "work");
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        }

        Assert.Equal(
            [("block.tidy", 1, nameof(FlowInstanceState.Done))],
            harness.OrchestrationStore.ReadFlow(layout)!.Steps.Where(step => step.Step == "block.tidy").Select(step => (step.Instance, step.Visit, step.State)));
        Assert.Contains(
            "and one in a group's visit that has ended runs once in that visit, its failure that ended the run decided anew where that visit still draws it.",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// An always step whose ending asks - the recovery at its bound, the step failed as it ended - is left to its answer: a
    /// session that takes the run up and runs other work never draws it again beside its question, so it is decided once,
    /// by the answer, and asked once; and a session with nothing else to run is refused, writing nothing. Each session runs
    /// other work by a gate a person answers between the two.
    /// </summary>
    [Fact]
    public async Task AnAlwaysStepWhoseRecoveryIsAtItsBound_IsLeftToTheAnswer_NeverDrawnAgainBySessionThatTakesTheRunUp()
    {
        using var temp = new TempDirectory();
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            inputs:
              - name: request
            recover:
              onSuccess: failed-step
              onFailure: pause
              maxVisits: 1
              steps:
                - name: mend
                  type: orient
            steps:
              - name: gate1
                type: pause
                question: go on?
                options: [go]
              - name: next1
                type: orient
                dependsOn: [gate1]
              - name: gate2
                type: pause
                question: go on again?
                options: [go]
                dependsOn: [next1]
              - name: next2
                type: orient
                dependsOn: [gate2]
              - name: report
                type: orient
                always: true
                onFailure: recover
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner().On("report", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "the report broke"));
        using var counting = new SessionSteps(runner, Token);

        using (records)
        {
            // The first gate asks; the always phase runs report, which fails, and the recovery's one visit takes it.
            var coordinator = CoordinatorOf(definition, counting, records, harness, layout);
            var end = await counting.EndedAsync(coordinator, "report", "recover.mend");
            Assert.True(FlowRunStatus.Paused == end.Status, end.Summary);
        }

        var (_, _, second) = Records("r1", temp.Path, definition);

        using (second)
        {
            // The gate answered, the work after it runs, and the always phase draws report again: it fails, the recovery is
            // at its bound, and the run asks.
            var resumed = CoordinatorOf(definition, counting, second, harness, layout, ResumeOf(harness, layout, definition));
            Assert.True(resumed.TryAnswer(resumed.OpenQuestions.Single(asked => asked.Instance == "gate1").Id, "go", null, out var refused), refused);
            var end = await counting.EndedAsync(resumed, "next1", "report+2");
            Assert.True(FlowRunStatus.Paused == end.Status, end.Summary);
            Assert.Equal([("pause", "gate2"), ("recoveryBound", "report+2")], resumed.OpenQuestions.Select(asked => (asked.Kind, asked.Instance)));
        }

        var (_, _, third) = Records("r1", temp.Path, definition);

        using (third)
        {
            // The second gate answered, the work after it runs - and report, failed on its question, is left to its answer:
            // never drawn again beside it, so the recovery's bound is asked once.
            var resumed = CoordinatorOf(definition, counting, third, harness, layout, ResumeOf(harness, layout, definition));
            Assert.True(resumed.TryAnswer(resumed.OpenQuestions.Single(asked => asked.Instance == "gate2").Id, "go", null, out var refused), refused);
            var end = await counting.EndedAsync(resumed, "next2");
            Assert.True(FlowRunStatus.Paused == end.Status, end.Summary);
            Assert.Equal([("recoveryBound", "report+2")], resumed.OpenQuestions.Select(asked => (asked.Kind, asked.Instance)));
        }

        var (_, _, fourth) = Records("r1", temp.Path, definition);

        using (fourth)
        {
            // Nothing else is left to run: the resume is refused beside the question.
            var resumed = CoordinatorOf(definition, counting, fourth, harness, layout, ResumeOf(harness, layout, definition));
            counting.WorkIs(0);
            var refused = await Assert.ThrowsAsync<HarnessException>(() => counting.Ended(resumed.RunAsync(counting.Token)));
            Assert.Equal(
                (HarnessExit.Refused, "nothing of this run can run until the question of step 'report+2' is answered; answer-orchestrator answers it"),
                (refused.ExitCode, refused.Message));
        }

        var steps = harness.OrchestrationStore.ReadFlow(layout)!.Steps;
        Assert.Equal(
            [("report", nameof(FlowInstanceState.Failed), false), ("report+2", nameof(FlowInstanceState.Failed), true)],
            steps.Where(step => step.Step == "report").Select(step => (step.Instance, step.State, step.Question is not null)));
        Assert.Equal(
            [("recover", nameof(FlowInstanceState.Done))],
            steps.Where(step => step.Step == FlowScope.Recovery).Select(step => (step.Instance, step.State)));
    }

    /// <summary>
    /// A member of an always group whose ending asks - its handler at its bound, the member failed as it ended - is left to
    /// its answer: a session that takes the run up and runs other work never draws it again beside its question, nor raises
    /// again what its ending owes, so the question is asked once; its group's visit stands open over it, never ended done
    /// over a member whose ending is undecided; a session with nothing else to run is refused; and the answer decides it -
    /// <c>fail</c> leaves the member's failure to its group, whose visit ends failed by it. The visit spans the sessions by
    /// a member whose failure stopped the run, which the next session decides anew in its always phase, where the member
    /// drawn again meets its handler's bound in that same visit.
    /// </summary>
    [Fact]
    public async Task AnAlwaysGroupsMemberWhoseHandlerIsAtItsBound_IsLeftToTheAnswer_AndItsGroupStandsOpenUntilTheAnswerEndsIt()
    {
        using var temp = new TempDirectory();
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            inputs:
              - name: request
            steps:
              - name: gate1
                type: pause
                question: go on?
                options: [go]
              - name: next1
                type: orient
                dependsOn: [gate1]
              - name: gate2
                type: pause
                question: go on again?
                options: [go]
                dependsOn: [next1]
              - name: next2
                type: orient
                dependsOn: [gate2]
              - name: tidy
                always: true
                steps:
                  - name: note
                    type: orient
                  - name: fix
                    type: orient
                    on: {step: note, outcome: failure}
                    maxVisits: 1
                  - name: flaky
                    type: orient
                    onFailure: stop
                    dependsOn: [note]
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var notes = 0;
        var flakes = 0;
        var runner = new FakeRunner()
            .On("note", _ => Interlocked.Increment(ref notes) <= 2
                ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "the note broke")
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("flaky", _ => Interlocked.Increment(ref flakes) == 1
                ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "it flaked")
                : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        using var counting = new SessionSteps(runner, Token);

        using (records)
        {
            // The first gate asks; the always phase opens tidy: note fails and fix answers it, and flaky fails and stops the
            // run, which leaves tidy's visit open over it.
            var coordinator = CoordinatorOf(definition, counting, records, harness, layout);
            var end = await counting.EndedAsync(coordinator, "tidy.note", "tidy.fix", "tidy.flaky");
            Assert.True(FlowRunStatus.Failed == end.Status, end.Summary);
        }

        var (_, _, second) = Records("r1", temp.Path, definition);

        using (second)
        {
            // The gate answered, the work after it runs, and the always phase decides flaky anew and draws note again in the
            // same visit: note fails again, fix is at its bound, and the run asks - flaky waiting on the answer.
            var resumed = CoordinatorOf(definition, counting, second, harness, layout, ResumeOf(harness, layout, definition));
            Assert.True(resumed.TryAnswer(resumed.OpenQuestions.Single(asked => asked.Instance == "gate1").Id, "go", null, out var refused), refused);
            var end = await counting.EndedAsync(resumed, "next1", "tidy.note+2");
            Assert.True(FlowRunStatus.Paused == end.Status, end.Summary);
            Assert.Equal([("pause", "gate2"), ("visitBound", "tidy.note+2")], resumed.OpenQuestions.Select(asked => (asked.Kind, asked.Instance)));
        }

        var (_, _, third) = Records("r1", temp.Path, definition);

        using (third)
        {
            // The second gate answered, the work after it runs - and note, failed on its question, is left to its answer:
            // never drawn again beside it, nor fix raised for it again, so the bound is asked once, and tidy stands open.
            var resumed = CoordinatorOf(definition, counting, third, harness, layout, ResumeOf(harness, layout, definition));
            Assert.True(resumed.TryAnswer(resumed.OpenQuestions.Single(asked => asked.Instance == "gate2").Id, "go", null, out var refused), refused);
            var end = await counting.EndedAsync(resumed, "next2");
            Assert.True(FlowRunStatus.Paused == end.Status, end.Summary);
            Assert.Equal([("visitBound", "tidy.note+2")], resumed.OpenQuestions.Select(asked => (asked.Kind, asked.Instance)));
        }

        var standing = harness.OrchestrationStore.ReadFlow(layout)!.Steps;
        Assert.Equal([("tidy", nameof(FlowInstanceState.Running))], standing.Where(step => step.Step == "tidy").Select(step => (step.Instance, step.State)));
        Assert.Equal(
            [("tidy.note", nameof(FlowInstanceState.Failed), false), ("tidy.note+2", nameof(FlowInstanceState.Failed), true)],
            standing.Where(step => step.Step == "tidy.note").Select(step => (step.Instance, step.State, step.Question is not null)));

        var (_, _, fourth) = Records("r1", temp.Path, definition);

        using (fourth)
        {
            // Nothing else is left to run: the resume is refused beside the question.
            var resumed = CoordinatorOf(definition, counting, fourth, harness, layout, ResumeOf(harness, layout, definition));
            counting.WorkIs(0);
            var refused = await Assert.ThrowsAsync<HarnessException>(() => counting.Ended(resumed.RunAsync(counting.Token)));
            Assert.Equal(
                (HarnessExit.Refused, "nothing of this run can run until the question of step 'tidy.note+2' is answered; answer-orchestrator answers it"),
                (refused.ExitCode, refused.Message));
        }

        var (_, _, fifth) = Records("r1", temp.Path, definition);

        using (fifth)
        {
            // Answered fail, note's failure stands and its group takes it: the always phase runs tidy's members once in the
            // visit, as it does each session, and the visit ends failed by the answer, which stops the run.
            var resumed = CoordinatorOf(definition, counting, fifth, harness, layout, ResumeOf(harness, layout, definition));
            Assert.True(resumed.TryAnswer(resumed.OpenQuestions.Single().Id, "fail", null, out var refused), refused);
            var end = await counting.EndedAsync(resumed, "tidy.note+3", "tidy.flaky+2");
            Assert.True(FlowRunStatus.Failed == end.Status, end.Summary);
            Assert.Empty(resumed.OpenQuestions);
        }

        var ended = harness.OrchestrationStore.ReadFlow(layout)!.Steps;
        Assert.Equal([("tidy", nameof(FlowInstanceState.Failed))], ended.Where(step => step.Step == "tidy").Select(step => (step.Instance, step.State)));
        Assert.Equal(
            [(nameof(FlowInstanceState.Failed), FlowStepRecord.NameOf(FlowFailure.TakenByGroup), "visitBound")],
            ended.Where(step => step.Instance == "tidy.note+2").Select(step => (step.State, step.Failure, step.EndedByQuestion)));
    }

    /// <summary>
    /// A failure whose question a crash wrote before the step's own record - the record behind it still says the failure
    /// owed - is the question's to decide: the session that takes the run up completes the record from the question, the
    /// step paused on it and its failure no longer owed, so it never decides the failure again beside the question nor asks
    /// it twice; and the answer, once given, decides it once.
    /// </summary>
    [Fact]
    public async Task AFailureWhoseQuestionACrashWroteBeforeItsRecord_IsAskedOnce_AndTheAnswerDecidesIt()
    {
        using var temp = new TempDirectory();
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            inputs:
              - name: request
            steps:
              - name: work
                type: orient
                onFailure: pause
            """);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var works = 0;
        var runner = new FakeRunner().On("work", _ => Interlocked.Increment(ref works) == 1
            ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "the work broke")
            : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        using var counting = new SessionSteps(runner, Token);

        using (records)
        {
            // The work fails, its policy asks, and the process ends at the question's write, before the step's record says
            // it waits on it.
            var crashing = new CrashingRecords(records, _ => false, picksQuestions: questions => questions.Any(question => question.Kind == "failure"));
            var coordinator = CoordinatorOf(definition, counting, crashing, harness, layout);
            _ = await counting.EndedAsync(coordinator, "work");
            Assert.True(crashing.Ended);
            Assert.Equal(
                [("work", nameof(FlowInstanceState.Failed), FlowStepRecord.NameOf(FlowFailure.Owed))],
                harness.OrchestrationStore.ReadFlow(layout)!.Steps.Select(step => (step.Instance, step.State, step.Failure)));
        }

        var (_, _, second) = Records("r1", temp.Path, definition);

        using (second)
        {
            // The session that takes the run up asks nothing again: the step waits on the one question, paused.
            var resumed = CoordinatorOf(definition, counting, second, harness, layout, ResumeOf(harness, layout, definition));
            var end = await counting.EndedAsync(resumed, 0);
            Assert.True(FlowRunStatus.Paused == end.Status, end.Summary);
            Assert.Equal([("failure", "work")], resumed.OpenQuestions.Select(asked => (asked.Kind, asked.Instance)));
        }

        Assert.Equal(
            [("work", 1, nameof(FlowInstanceState.Paused), (string?)null)],
            harness.OrchestrationStore.ReadFlow(layout)!.Steps.Select(step => (step.Instance, step.Attempt, step.State, step.Failure)));

        var (_, _, third) = Records("r1", temp.Path, definition);

        using (third)
        {
            // Answered retry, the work runs once more, and the run is done.
            var resumed = CoordinatorOf(definition, counting, third, harness, layout, ResumeOf(harness, layout, definition));
            Assert.True(resumed.TryAnswer(resumed.OpenQuestions.Single().Id, "retry", null, out var refused), refused);
            var end = await counting.EndedAsync(resumed, "work");
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        }

        Assert.Equal(
            [("failure", "answered")],
            harness.OrchestrationStore.ReadFlowQuestions(layout)!.Questions.Select(question => (question.Kind, question.State)));
        Assert.Equal(
            [("work", 2, nameof(FlowInstanceState.Done), (string?)null)],
            harness.OrchestrationStore.ReadFlow(layout)!.Steps.Select(step => (step.Instance, step.Attempt, step.State, step.Failure)));
    }

    /// <summary>
    /// A run an older build recorded with alternatives of a place failed that are not the item's - that build drew every
    /// alternative of a place, the add step's own record first and the carrier after it under the add step's name, as
    /// <c>build</c> and <c>build+2</c>, and failed each whose <c>when</c> it could not read to its own policy - never runs
    /// them at the session that takes the run up: each failure, which ended the run, is admitted again as a step that is
    /// not the item's, skipped saying so before any <c>when</c> is read - the add step's own record, which its scope holds
    /// under that name no more, among them - while the item's own carrier, the one its scope holds under the add step's
    /// name, runs again.
    /// </summary>
    [Fact]
    public async Task AnOlderBuildsRecordOfAnAlternativeNotTheItemsFailed_IsSkippedByTheResume_NeverRun()
    {
        using var temp = new TempDirectory();
        const string Rebuilt = "            prompt: rebuild.md\n";
        const string Withdrawn = "            prompt: withdraw.md\n";
        Assert.Contains(Rebuilt, Flow, StringComparison.Ordinal);
        Assert.Contains(Withdrawn, Flow, StringComparison.Ordinal);
        var definition = Parse(Flow
            .Replace(Rebuilt, "            onFailure: stop\n" + Rebuilt, StringComparison.Ordinal)
            .Replace(Withdrawn, "            onFailure: stop\n" + Withdrawn, StringComparison.Ordinal));
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var rebuilds = 0;
        var runner = DoingTheOneItemAgain().On("rebuild", _ => Interlocked.Increment(ref rebuilds) == 1
            ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "the one item did not build again")
            : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        using var counting = new SessionSteps(runner, Token);
        const string NotTheItems = "not this work item's: it is 'changed', and 'rebuild' carries it";

        using (records)
        {
            var coordinator = CoordinatorOf(definition, counting, records, harness, layout);

            // The pause asks the runner for nothing: nothing runs before it is answered.
            _ = await counting.EndedAsync(coordinator, 0);

            // The first item ends, and the second waits at its probe, so the round goes on.
            _ = await GoAsync(coordinator, counting, "ask", 7);
            _ = await GoAsync(coordinator, counting, "rounds.items[0].probe", 1);

            // The update, its check, the make of the visit again and the step that carries it, whose failure stops the run.
            await AmendAsync(coordinator, counting, "do the one item differently", 4);
        }

        var flow = harness.OrchestrationStore.ReadFlow(layout)!;
        Assert.Equal(
            [
                ("rounds.items[2].build", "rounds.items.rebuild", nameof(FlowInstanceState.Failed), 1, null),
                ("rounds.items[2].withdraw", "rounds.items.withdraw", nameof(FlowInstanceState.Skipped), 1, NotTheItems),
            ],
            PlaceOf(flow, "rounds.items[2]"));

        // The records as an older build left a place whose when it could not read: the add step's own record first, failed
        // at its draw; the carrier drawn after it under the add step's name, its second visit, failed; and the other
        // alternative failed beside them - each to its own policy, which stopped the run - and no record saying what that
        // build never wrote.
        var carrier = flow.Steps.Single(step => step.Instance == "rounds.items[2].build");
        var withdraw = flow.Steps.Single(step => step.Instance == "rounds.items[2].withdraw");
        FlowStepRecord FailedAtItsDraw(FlowStepRecord drawn) => drawn with
        {
            State = nameof(FlowInstanceState.Failed),
            SkippedBecause = null,
            Exit = HarnessExit.ConfigInvalid,
            Error = "the when it is drawn by could not be read",
            Failure = FlowStepRecord.NameOf(FlowFailure.EndedRun),
        };
        var addsOwn = FailedAtItsDraw(withdraw) with { Instance = "rounds.items[2].build", Step = "rounds.items.build" };
        var carried = carrier with { Instance = "rounds.items[2].build+2", Visit = 2 };
        var withdrawn = FailedAtItsDraw(withdraw);
        IEnumerable<FlowStepRecord> AsThatBuildWroteIt(FlowStepRecord step)
            => step.Instance == carrier.Instance ? [addsOwn, carried] : step.Instance == withdraw.Instance ? [withdrawn] : [step];
        harness.OrchestrationStore.WriteFlow(layout, flow with { Steps = [.. flow.Steps.SelectMany(AsThatBuildWroteIt)] });

        foreach (var record in new[] { addsOwn, carried, withdrawn })
        {
            var directory = layout.InstanceDirectory(record.Instance, record.Agent);
            _ = Directory.CreateDirectory(directory);
            harness.OrchestrationStore.WriteStepRecord(Path.Combine(directory, OrchestratorLayout.StepRecordFileName), record);
        }

        // That build is release 0.7.2: it wrote which instance the item visited again in its place, and never whose work item
        // an item carries on - each record that says it, the item's own and the index's.
        (string, string?, string?)[] carrying = [("rounds.items[0]", "rounds.items[0]", null), ("rounds.items[2]", "rounds.items[0]", null)];
        Assert.Equal(
            carrying,
            harness.OrchestrationStore.ReadFlow(layout)!.Steps.Where(step => step.CarriesOn is not null || step.InPlaceOf is not null).Select(step => (step.Instance, step.CarriesOn, step.InPlaceOf)));
        Assert.Equal(2 * carrying.Length, EarlierRelease.StepsOf072(layout));
        var (_, _, resumedRecords) = Records("r1", temp.Path, definition);

        using (resumedRecords)
        {
            // The carrier runs again, and its probe asks: the add step's own record and the alternative that is not the item's
            // are skipped, never asked.
            var resumed = CoordinatorOf(definition, counting, resumedRecords, harness, layout, ResumeOf(harness, layout, definition));
            _ = await counting.EndedAsync(resumed, "rounds.items[2].build+2");
        }

        var after = harness.OrchestrationStore.ReadFlow(layout)!;
        Assert.Equal(
            [
                ("rounds.items[2].build", "rounds.items.build", nameof(FlowInstanceState.Skipped), 1, NotTheItems),
                ("rounds.items[2].build+2", "rounds.items.rebuild", nameof(FlowInstanceState.Done), 2, null),
                ("rounds.items[2].withdraw", "rounds.items.withdraw", nameof(FlowInstanceState.Skipped), 1, NotTheItems),
            ],
            PlaceOf(after, "rounds.items[2]"));
        Assert.Equal(
            [2, 2, 2],
            after.Steps.Where(step => step.Instance is "rounds.items[2].build" or "rounds.items[2].build+2" or "rounds.items[2].withdraw").Select(step => step.Attempt));
        Assert.Contains(
            "and a step of a work-item place that is not the item's - an older build failed every alternative of a place whose `when` it could not read - is "
                + "skipped before any `when` is read (`FlowCoordinator.AdmitByItsWhen`), the item's own - the one its scope holds under the add step's name - "
                + "admitted whichever alternative it is.",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A carrier an older build drew for its item's kind and ran - its place drawn while the item waited, the item then
    /// given a piece of another kind, which that build drew nothing again for - whose failure stopped the run, is the item's
    /// step still at the session that takes the run up: read as that build drew it, its drawing stands, for what ran is
    /// history, and its failure's new attempt is admitted as the item's and runs - never skipped as not the item's with
    /// nothing else carrying the item, and the run ending with its work undone. Records shaped as release 0.7.2 wrote them:
    /// the update's entry holding the piece's kind it gave, and nothing that release never wrote. Where that release also
    /// failed another alternative of the place - one whose <c>when</c> it could not read - its new attempt is skipped as
    /// not the item's, saying that the item's step carries it, never the carrier of the kind the piece gave it.
    /// </summary>
    /// <param name="siblingFailed">Whether that release failed another alternative of the place beside the carrier.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACarrierAnOlderBuildRanForItsItemsOldKind_IsTheItemsStepStill_AndRunsAgainWhereItsFailureStoppedTheRun(bool siblingFailed)
    {
        using var temp = new TempDirectory();
        const string Scoped = "        scope: 'planning.plan.latest.scope'\n";
        const string Built = "          - name: build\n            type: reason\n";
        Assert.Contains(Scoped, Flow, StringComparison.Ordinal);
        Assert.Contains(Built, Flow, StringComparison.Ordinal);

        // The carrier's own failure stops the run - never handed to its groups, whose failure the round would run again
        // whole as a new visit.
        var definition = Parse(Flow.Replace(Scoped, string.Empty, StringComparison.Ordinal).Replace(Built, Built + "            onFailure: stop\n", StringComparison.Ordinal)) with { MaxOpenAgents = 1 };
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var another = Item("two");
        another["title"] = "Another two item";
        var builds = 0;
        var runner = Planning(() => Concluded(new JsonArray(Piece("added", another.DeepClone(), "another two is added")), Item("one"), another.DeepClone()))
            .On("build", run => run.Instance == "rounds.items[1].build" && Interlocked.Increment(ref builds) == 1
                ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "the two item did not build")
                : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        using var counting = new SessionSteps(runner, Token);
        const string Added = "not this work item's: it is 'added', and 'build' carries it";
        (string, string, string, int, string?)[] place =
        [
            ("rounds.items[1].build", "rounds.items.build", nameof(FlowInstanceState.Failed), 1, null),
            ("rounds.items[1].rebuild", "rounds.items.rebuild", nameof(FlowInstanceState.Skipped), 1, Added),
            ("rounds.items[1].withdraw", "rounds.items.withdraw", nameof(FlowInstanceState.Skipped), 1, Added),
        ];

        using (records)
        {
            var coordinator = CoordinatorOf(definition, counting, records, harness, layout);

            // The pause asks the runner for nothing: nothing runs before it is answered.
            _ = await counting.EndedAsync(coordinator, 0);

            // The first item is at its probe with the run's one open agent, so the second waits; the update and its check
            // place the piece against it; then the first item's agent is closed, the second's made, and its carrier fails.
            _ = await GoAsync(coordinator, counting, "ask", 5);
            await AmendAsync(coordinator, counting, "add another two", 2);
            var end = await GoAsync(coordinator, counting, "rounds.items[0].probe", 3);
            Assert.True(FlowRunStatus.Failed == end.Status, end.Summary);
        }

        Assert.Equal(place, PlaceOf(harness.OrchestrationStore.ReadFlow(layout)!, "rounds.items[1]"));

        // The records as release 0.7.2 left them: it gave the item that waited the piece as a changed one, its place drawn
        // and run as it was - the other alternative failed beside its carrier, where it failed it - and wrote none of what
        // it never wrote: whose work item the item carries on, in the item's own record and the index.
        var updates = UpdatesOf(harness, layout);
        harness.OrchestrationStore.WriteFlowUpdates(layout, updates with
        {
            Updates = [.. updates.Updates.Select(update => update with { Pieces = [.. update.ThePieces.Select(given => given with { Kind = FlowUpdatePieceKinds.Changed })] })],
        });

        if (siblingFailed)
        {
            var flow = harness.OrchestrationStore.ReadFlow(layout)!;
            var withdraw = flow.Steps.Single(step => step.Instance == "rounds.items[1].withdraw");
            var failed = withdraw with
            {
                State = nameof(FlowInstanceState.Failed),
                SkippedBecause = null,
                Exit = HarnessExit.ConfigInvalid,
                Error = "the when it is drawn by could not be read",
                Failure = FlowStepRecord.NameOf(FlowFailure.EndedRun),
            };
            harness.OrchestrationStore.WriteFlow(layout, flow with { Steps = [.. flow.Steps.Select(step => step.Instance == withdraw.Instance ? failed : step)] });
            var directory = layout.InstanceDirectory(failed.Instance, failed.Agent);
            _ = Directory.CreateDirectory(directory);
            harness.OrchestrationStore.WriteStepRecord(Path.Combine(directory, OrchestratorLayout.StepRecordFileName), failed);
        }

        Assert.Equal(2, EarlierRelease.StepsOf072(layout));
        var (_, _, resumedRecords) = Records("r1", temp.Path, definition);

        using (resumedRecords)
        {
            // The carrier that release ran is the item's step: its failure's new attempt runs, and its probe asks of the
            // piece; the other alternative's is skipped, never asked.
            var resumed = CoordinatorOf(definition, counting, resumedRecords, harness, layout, ResumeOf(harness, layout, definition));
            _ = await counting.EndedAsync(resumed, "rounds.items[1].build");
            Assert.Equal("changed|another two is added|", AskedBy(resumed, "rounds.items[1].probe"));
        }

        var after = harness.OrchestrationStore.ReadFlow(layout)!;
        var withdrawn = siblingFailed ? place[2] with { Item5 = "not this work item's: it is 'changed', and 'build' carries it" } : place[2];
        Assert.Equal([place[0] with { Item3 = nameof(FlowInstanceState.Done) }, place[1], withdrawn], PlaceOf(after, "rounds.items[1]"));
        int[] attempts = siblingFailed ? [2, 2] : [2, 1];
        Assert.Equal(
            attempts,
            after.Steps.Where(step => step.Instance is "rounds.items[1].build" or "rounds.items[1].withdraw").Select(step => step.Attempt));
        Assert.Contains(
            "The item's step is the one its scope holds under the add step's name (`WorkItemSteps.ItemsStep`), whichever alternative that is: a place an "
                + "older build drew for the item's old kind and ran stands as that build drew it, and its step there that failed is the item's still, run "
                + "again as the item's and never skipped as not the item's with nothing else carrying the item.",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A waiting work item given a changed piece and then withdrawn before it began is skipped as its place holds its
    /// steps: the alternative its kind now names under the add step's name and the other beside it under its own, and no
    /// record of the add step's own.
    /// </summary>
    [Fact]
    public async Task AWaitingItemDoneAgainThenWithdrawn_IsSkippedAsItsPlaceHoldsItsSteps()
    {
        using var temp = new TempDirectory();
        var definition = OneAgentAtATime();
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var differently = Item("two");
        differently["title"] = "The two item, done differently";
        var updates = 0;
        var runner = new FakeRunner()
            .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"), Item("two"))))
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = run.Read!["items"]!.ToNode()!.DeepClone(),
            }))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Interlocked.Increment(ref updates) == 1
                ? Concluded(new JsonArray(Piece("changed", differently.DeepClone(), "the two item is done differently")), Item("one"), differently.DeepClone())
                : Concluded(new JsonArray(Piece("removed", differently.DeepClone(), "the two item is left out")), Item("one"))));
        using var counting = new SessionSteps(runner, Token);

        using (records)
        {
            var coordinator = CoordinatorOf(definition, counting, records, harness, layout);

            // The pause asks the runner for nothing: nothing runs before it is answered.
            _ = await counting.EndedAsync(coordinator, 0);

            // The first item is at its probe with the run's one open agent, so the second waits; each update asks for
            // itself and its check alone, and the first item's drop ends the run.
            _ = await GoAsync(coordinator, counting, "ask", 5);
            await AmendAsync(coordinator, counting, "the two item is different", 2);
            await AmendAsync(coordinator, counting, "leave the two item out", 2);
            var end = await GoAsync(coordinator, counting, "rounds.items[0].probe", 1);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        }

        var flow = harness.OrchestrationStore.ReadFlow(layout)!;
        const string Withdrawn = "withdrawn by update u2 before it began";
        Assert.Equal((nameof(FlowInstanceState.Skipped), Withdrawn), flow.Steps.Where(step => step.Instance == "rounds.items[1]").Select(step => (step.State, step.SkippedBecause)).Single());
        Assert.Equal(
            [
                ("rounds.items[1].build", "rounds.items.withdraw", nameof(FlowInstanceState.Skipped), 1, Withdrawn),
                ("rounds.items[1].rebuild", "rounds.items.rebuild", nameof(FlowInstanceState.Skipped), 1, Withdrawn),
            ],
            PlaceOf(flow, "rounds.items[1]"));
    }

    /// <summary>
    /// A work item done again that an update brings to rest before its place is drawn - the failure of its agent's make
    /// asked of a person - skips that place as it holds its steps: the one that carries it under the add step's name and
    /// the other alternative beside it under its own, and no record of the add step's own; the visit made again in its
    /// place carries the work on.
    /// </summary>
    [Fact]
    public async Task AChangedItemBroughtToRestBeforeItsPlaceIsDrawn_SkipsThePlaceAsItHoldsItsSteps()
    {
        using var temp = new TempDirectory();
        var text = Flow.Replace("            agent: builder\n          - name: build\n", "            agent: builder\n            onFailure: pause\n          - name: build\n", StringComparison.Ordinal);
        Assert.NotEqual(Flow, text);
        var definition = Parse(text);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var first = Item("one");
        first["title"] = "The one item, done differently";
        var second = Item("one");
        second["title"] = "The one item, done differently again";
        var updates = 0;
        var runner = new FakeRunner()
            .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"), Item("two"))))
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = run.Read!["items"]!.ToNode()!.DeepClone(),
            }))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Interlocked.Increment(ref updates) == 1
                ? Concluded(new JsonArray(Piece("changed", first.DeepClone(), "the one item is done differently")), first.DeepClone(), Item("two"))
                : Concluded(new JsonArray(Piece("changed", second.DeepClone(), "the one item is done differently again")), second.DeepClone(), Item("two"))))
            .On("make", run => run.Instance == "rounds.items[2].make"
                ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "no agent could be made")
                : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        using var counting = new SessionSteps(runner, Token);

        using (records)
        {
            var coordinator = CoordinatorOf(definition, counting, records, harness, layout);

            // The pause asks the runner for nothing: nothing runs before it is answered.
            _ = await counting.EndedAsync(coordinator, 0);

            // The first item ends, and the second waits at its probe, so the round goes on.
            _ = await GoAsync(coordinator, counting, "ask", 7);
            _ = await GoAsync(coordinator, counting, "rounds.items[0].probe", 1);

            // The first update visits the one item again: the update, its check, and the make, whose failure is asked.
            await AmendAsync(coordinator, counting, "do the one item differently", 3);
            Assert.Contains(coordinator.OpenQuestions, asked => asked.Instance == "rounds.items[2].make");

            // The second brings that visit to rest, its question withdrawn: the update, its check, and the visit made again
            // in its place - its make and the step that carries it.
            await AmendAsync(coordinator, counting, "do it differently again", 4);
            Assert.DoesNotContain(coordinator.OpenQuestions, asked => asked.Instance == "rounds.items[2].make");
        }

        var flow = harness.OrchestrationStore.ReadFlow(layout)!;
        Assert.Equal(
            [
                ("rounds.items[2].build", "rounds.items.rebuild", nameof(FlowInstanceState.Skipped), 1, "ended for update u2"),
                ("rounds.items[2].withdraw", "rounds.items.withdraw", nameof(FlowInstanceState.Skipped), 1, "ended for update u2"),
            ],
            PlaceOf(flow, "rounds.items[2]"));
        Assert.Equal(
            [
                ("rounds.items[3].build", "rounds.items.rebuild", nameof(FlowInstanceState.Done), 1, null),
                ("rounds.items[3].withdraw", "rounds.items.withdraw", nameof(FlowInstanceState.Skipped), 1, "not this work item's: it is 'changed', and 'rebuild' carries it"),
            ],
            PlaceOf(flow, "rounds.items[3]"));
    }

    /// <summary>The steps of the work-item place as <see cref="Flow"/> declares them, which a test replaces to give the place another shape.</summary>
    private const string PlaceSteps =
        "          - name: build\n            type: reason\n            agent: builder\n            in: make\n            dependsOn: [make]\n            prompt: build.md\n            outputs: out.json\n"
        + "          - name: rebuild\n            type: reason\n            agent: builder\n            in: make\n            prompt: rebuild.md\n            outputs: out.json\n"
        + "          - name: withdraw\n            type: reason\n            agent: builder\n            in: make\n            prompt: withdraw.md\n            outputs: out.json\n";

    /// <summary><see cref="Flow"/> with the steps of its work-item place replaced by <paramref name="steps"/>.</summary>
    private static string FlowWithPlace(string steps)
    {
        Assert.Contains(PlaceSteps, Flow, StringComparison.Ordinal);
        return Flow.Replace(PlaceSteps, steps, StringComparison.Ordinal);
    }

    /// <summary>The runner of <see cref="Flow"/> whose planner concludes "one" and "two", and whose every update does "one" again.</summary>
    private static FakeRunner DoingTheOneItemAgain()
    {
        var again = Item("one");
        again["title"] = "The one item, done differently";

        return new FakeRunner()
            .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"), Item("two"))))
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = run.Read!["items"]!.ToNode()!.DeepClone(),
            }))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output:
                Concluded(new JsonArray(Piece("changed", again.DeepClone(), "the one item is done differently")), again.DeepClone(), Item("two"))));
    }

    /// <summary>
    /// A group that carries a work item in the add step's place runs again, when its failure is retried - by the answer
    /// to its question, or by the session that takes up the run its failure stopped - as a new visit of the place, under
    /// the add step's name: its steps run once more, the alternative beside it skipped again with it - a new visit of the whole place.
    /// </summary>
    /// <param name="policy">The carrier's onFailure: pause asks, and stop ends the run.</param>
    [Theory]
    [InlineData("pause")]
    [InlineData("stop")]
    public async Task AGroupThatCarriesAWorkItem_RunsAgainAsANewVisitOfThePlace_WhenItsFailureIsRetried(string policy)
    {
        using var temp = new TempDirectory();
        var definition = Parse(FlowWithPlace(
            "          - name: build\n            dependsOn: [make]\n            steps:\n              - name: work\n                type: orient\n"
            + $"          - name: rebuild\n            onFailure: {policy}\n            steps:\n              - name: rework\n                type: orient\n"
            + "          - name: withdraw\n            steps:\n              - name: unwork\n                type: orient\n"));
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var reworked = 0;
        var runner = DoingTheOneItemAgain()
            .On("rework", _ => Interlocked.Increment(ref reworked) == 1
                ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "the rework broke")
                : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        using var counting = new SessionSteps(runner, Token);

        using (records)
        {
            var coordinator = CoordinatorOf(definition, counting, records, harness, layout);

            // The pause asks the runner for nothing: nothing runs before it is answered.
            _ = await counting.EndedAsync(coordinator, 0);

            // The first item ends, and the second waits at its probe, so the round goes on.
            _ = await GoAsync(coordinator, counting, "ask", 7);
            _ = await GoAsync(coordinator, counting, "rounds.items[0].probe", 1);

            // The update, its check, the make of the visit again, and the rework that fails in the group carrying the item.
            await AmendAsync(coordinator, counting, "do the one item differently", 4);

            if (policy == "pause")
            {
                // The failure is asked, saying what waits on its answer - what depends on the add step, whose name the
                // group carries - and retried: the group's rework runs once more, in the new visit of the place.
                var failed = coordinator.OpenQuestions.Single(asked => asked.Instance == "rounds.items[2].build");
                Assert.Equal("'rounds.items[2].probe' waits on this", failed.Means);
                Assert.True(coordinator.TryAnswer(failed.Id, "retry", null, out var refused), refused);
                _ = await counting.EndedAsync(coordinator, "rounds.items[2].build+2.rework");
            }
        }

        if (policy == "stop")
        {
            // The failure ended the run; the session that takes it up, the second item's probe still asking, is not refused
            // for that question: it runs the group again as a retry opens it, drawn by the schedule, and ends on the question.
            var (_, _, resumedRecords) = Records("r1", temp.Path, definition);

            using (resumedRecords)
            {
                var resumed = CoordinatorOf(definition, counting, resumedRecords, harness, layout, ResumeOf(harness, layout, definition));
                _ = await counting.EndedAsync(resumed, "rounds.items[2].build+2.rework");
                Assert.Contains(resumed.OpenQuestions, asked => asked.Instance == "rounds.items[1].probe");
            }

            Assert.Contains(
                "an open question is refused only where nothing can run until a question is answered - no step that starts (once the schedule has made its "
                    + "round of decisions over what the start freed, as every pass makes it before it draws - drawn it, ended the groups it ended, settled "
                    + "what it settled: `FlowCoordinator.DecideWhatFollows` - a group a failure's stop ended and the start opens again as a retry opens it "
                    + "among it, and a step that group's ending frees where its members all end as they are drawn: "
                    + "`FlowCoordinator.NothingGoesOnBesideAQuestion`), no redirect",
                Prose.Document("docs", "architecture.md"),
                StringComparison.Ordinal);
        }

        Assert.Equal(
            [
                ("rounds.items[2].build", "rounds.items.rebuild", nameof(FlowInstanceState.Failed), 1, null),
                ("rounds.items[2].build+2", "rounds.items.rebuild", nameof(FlowInstanceState.Done), 2, null),
                ("rounds.items[2].withdraw", "rounds.items.withdraw", nameof(FlowInstanceState.Skipped), 1, "not this work item's: it is 'changed', and 'rebuild' carries it"),
                ("rounds.items[2].withdraw+2", "rounds.items.withdraw", nameof(FlowInstanceState.Skipped), 2, "not this work item's: it is 'changed', and 'rebuild' carries it"),
            ],
            PlaceOf(harness.OrchestrationStore.ReadFlow(layout)!, "rounds.items[2]"));

        // The help and the architecture say it where they say how the place is drawn.
        Assert.Contains(
            "the step that carries the item answers to the add step's name throughout - it raises the add step's handlers, and a retry of it, a rerun the "
                + "recovery or a fixed issue sends it, and a changed answer to it visit the place again under that name,",
            Prose.Words(DssHarness.Core.Help.HelpTopics.Render("orchestrators")),
            StringComparison.Ordinal);
        Assert.Contains(
            "The carrier is drawn as any step the schedule frees (`FlowCoordinator.DrawToRun`: a group opened, a create-agent step that finds its place's "
                + "agent live done with it), and wherever the run looks a step up by name it is found by the name its scope holds it under "
                + "(`FlowInstance.HeldAs`): its ending raises, owes and leaves the add step's handlers (`FlowCoordinator.HandlersOf`); a retry of it, "
                + "the recovery's rerun of it and a reporter's rerun once its issue is fixed each draw the place again under that name - a new visit of "
                + "the whole place, the alternative beside it skipped again with it (`FlowCoordinator.PlaceToDraw`) - and a changed answer to it visits it "
                + "again there.",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A handler of the add step answers the step that carries a work item in its place, as it answers the add step
    /// itself: raised by its ending; skipped with it where its <c>when</c> reads false; and, where a stop left the place
    /// never run, left with it and drawn again with it by the session that takes the run up, raised once by its ending
    /// there. What depends on the place waits for it, and each instance comes to its end.
    /// </summary>
    /// <param name="path">How the place of the work item done again is reached.</param>
    /// <param name="state">How its handler ends.</param>
    /// <param name="raisedBy">What raised it; null where nothing did.</param>
    [Theory]
    [InlineData("the place runs", "Done", "rounds.items[2].build")]
    [InlineData("its when read false", "Skipped", null)]
    [InlineData("a stop and its resume", "Done", "rounds.items[2].build")]
    public async Task AHandlerOfTheAddStep_AnswersTheStepThatCarriesAWorkItemInItsPlace(string path, string state, string? raisedBy)
    {
        using var temp = new TempDirectory();
        var place = PlaceSteps + "          - name: tell\n            type: orient\n            on: {step: build, outcome: success}\n";
        var definition = Parse(path switch
        {
            "its when read false" => FlowWithPlace(place.Replace("            dependsOn: [make]\n", "            dependsOn: [make]\n            when: piece.kind == 'added'\n", StringComparison.Ordinal)),
            "a stop and its resume" => FlowWithPlace(place).Replace("            agent: builder\n          - name: build\n", "            agent: builder\n            onFailure: stop\n          - name: build\n", StringComparison.Ordinal),
            _ => FlowWithPlace(place),
        });
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var making = 0;
        var runner = DoingTheOneItemAgain()
            .On("make", run => run.Instance == "rounds.items[2].make" && path == "a stop and its resume" && Interlocked.Increment(ref making) == 1
                ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "no agent could be made")
                : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        using var counting = new SessionSteps(runner, Token);

        using (records)
        {
            var coordinator = CoordinatorOf(definition, counting, records, harness, layout);

            // The pause asks the runner for nothing: nothing runs before it is answered.
            _ = await counting.EndedAsync(coordinator, 0);

            // Each item's build raises its handler; the first item ends, and the second waits at its probe.
            _ = await GoAsync(coordinator, counting, "ask", 9);
            _ = await GoAsync(coordinator, counting, "rounds.items[0].probe", 1);

            // The update, its check, the make of the visit again, and - where the place runs - the rebuild in the build's
            // place and the handler it raises.
            await AmendAsync(coordinator, counting, "do the one item differently", path == "the place runs" ? 5 : 3);

            if (path != "a stop and its resume")
            {
                _ = await GoAsync(coordinator, counting, "rounds.items[1].probe", 1);
                var end = await GoAsync(coordinator, counting, "rounds.items[2].probe", 1);
                Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
            }
        }

        if (path == "a stop and its resume")
        {
            var (_, _, resumedRecords) = Records("r1", temp.Path, definition);

            using (resumedRecords)
            {
                // The make runs again, and the place the stop left is drawn again with its handler: the rebuild in the
                // build's place, and the handler it raises.
                var resumed = CoordinatorOf(definition, counting, resumedRecords, harness, layout, ResumeOf(harness, layout, definition));
                _ = await counting.EndedAsync(resumed, "rounds.items[2].make", "rounds.items[2].build", "rounds.items[2].tell");
                _ = await GoAsync(resumed, counting, "rounds.items[1].probe", 1);
                var end = await GoAsync(resumed, counting, "rounds.items[2].probe", 1);
                Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
            }
        }

        Assert.Equal(
            [
                ("rounds.items[0].tell", nameof(FlowInstanceState.Done), "rounds.items[0].build"),
                ("rounds.items[1].tell", nameof(FlowInstanceState.Done), "rounds.items[1].build"),
                ("rounds.items[2].tell", state, raisedBy),
            ],
            harness.OrchestrationStore.ReadFlow(layout)!.Steps
                .Where(step => step.Step == "rounds.items.tell")
                .OrderBy(step => step.Instance, StringComparer.Ordinal)
                .Select(step => (step.Instance, step.State, step.RaisedBy)));
    }

    /// <summary>
    /// A create-agent step that carries a work item in the add step's place, in an instance visited again with its agent,
    /// takes the agent its place made in the instance it visits again - whichever alternative made it: the add step, or
    /// one that carried the item there in its place - and makes none, as a create-agent step of its own name does.
    /// </summary>
    [Fact]
    public async Task ACreateAgentStepThatCarriesAWorkItem_TakesTheAgentItsPlaceMadeInTheInstanceItVisitsAgain()
    {
        using var temp = new TempDirectory();
        var definition = Parse(FlowWithPlace(
            "          - name: build\n            type: create-agent\n            agent: builder\n            dependsOn: [make]\n"
            + "          - name: rebuild\n            type: create-agent\n            agent: builder\n"
            + "          - name: withdraw\n            type: create-agent\n            agent: builder\n")) with
        {
            // Every item's two agents, and those of the visits again, open at once.
            MaxOpenAgents = 9,
        };
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        using var counting = new SessionSteps(DoingTheOneItemAgain(), Token);

        using (records)
        {
            var coordinator = CoordinatorOf(definition, counting, records, harness, layout);

            // The pause asks the runner for nothing: nothing runs before it is answered.
            _ = await counting.EndedAsync(coordinator, 0);

            // Each item makes its two agents and waits at its probe.
            _ = await GoAsync(coordinator, counting, "ask", 7);

            // The update and its check: the first item, at its probe, is visited again with its agents, and makes none -
            // and so is that visit again, at its probe, for the update after, the agent its rebuild took in the build's place.
            await AmendAsync(coordinator, counting, "do the one item differently", 2);
            await AmendAsync(coordinator, counting, "do the one item differently again", 2);
        }

        var steps = harness.OrchestrationStore.ReadFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
        Assert.Equal(
            [("rounds.items[0]", "rounds.items.rebuild"), ("rounds.items[2]", "rounds.items.rebuild")],
            new[] { "rounds.items[2]", "rounds.items[3]" }.Select(item => (steps[item].AgainOf, steps[$"{item}.build"].Step)));
        Assert.NotNull(steps["rounds.items[0].build"].Made);
        Assert.Equal(
            [steps["rounds.items[0].build"].Made, steps["rounds.items[0].build"].Made],
            new[] { "rounds.items[2]", "rounds.items[3]" }.Select(item => steps[$"{item}.build"].Made));
    }

    /// <summary>
    /// A work item done again, given to an instance that waits for an agent while the rounds loop decides at a pause
    /// beside it, is left with every instance of its round once the loop ends there before any began: its place drawn as
    /// a place the run runs is - the step that carries it under the add step's name and the other alternative beside it -
    /// never run, the loop having decided, and no record of the add step's own.
    /// </summary>
    [Fact]
    public async Task AChangedItemsPlaceALoopEndsBeforeItsRoundBegan_IsDrawnAsOneItRuns_WithNoRecordOfTheAddStepsOwn()
    {
        using var temp = new TempDirectory();
        const string Round = "  - name: rounds\n    dependsOn: [planning]\n    steps:\n      - name: item-check\n        type: validate-plan\n        items: 'planning.plan.latest.items'\n";
        Assert.Contains(Round, Flow, StringComparison.Ordinal);

        // An agent the run holds from the start fills its one open place, so no item's make starts; the round decides at
        // a pause beside its items.
        var definition = Parse(Flow.Replace(
            Round,
            "  - name: keeper\n    type: create-agent\n    agent: keeper\n    dependsOn: [ask]\n"
                + "  - name: rounds\n    dependsOn: [planning, keeper]\n    repeat:\n      until: \"decide.answer == 'stop'\"\n      maxIterations: 2\n      decideAfter: decide\n    steps:\n      - name: item-check\n        type: validate-plan\n        items: 'planning.plan.latest.items'\n"
                + "      - name: decide\n        type: pause\n        question: go on?\n        options: [stop, more]\n        dependsOn: [item-check]\n",
            StringComparison.Ordinal)) with
        {
            MaxOpenAgents = 1,
        };
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        using var counting = new SessionSteps(DoingTheOneItemAgain(), Token);

        using (records)
        {
            var coordinator = CoordinatorOf(definition, counting, records, harness, layout);

            // The pause asks the runner for nothing: nothing runs before it is answered.
            _ = await counting.EndedAsync(coordinator, 0);

            // The keeper's agent, the plan, its check and the round's: the round asks whether to go on, and its items wait.
            _ = await GoAsync(coordinator, counting, "ask", 4);

            // The update and its check: the item done again is given to the instance that waits, in the place of its own.
            await AmendAsync(coordinator, counting, "do the one item differently", 2);

            // The loop ends at its decision: nothing of the round had begun, and nothing of it runs.
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single(asked => asked.Instance.EndsWith(".decide", StringComparison.Ordinal)).Id, "stop", null, out var refused), refused);
            _ = await counting.EndedAsync(coordinator, 0);
        }

        var flow = harness.OrchestrationStore.ReadFlow(layout)!;
        var round = flow.Steps.Single(step => step.Step == "rounds.items" && step.Group && step.Instance.EndsWith(".items", StringComparison.Ordinal)).Instance;
        Assert.Equal(
            [
                ($"{round}[0].build", "rounds.items.rebuild", nameof(FlowInstanceState.NotRun), 1, nameof(FlowNotRunCause.LoopDecided)),
                ($"{round}[0].withdraw", "rounds.items.withdraw", nameof(FlowInstanceState.NotRun), 1, nameof(FlowNotRunCause.LoopDecided)),
            ],
            PlaceOf(flow, $"{round}[0]"));
    }

    /// <summary>The triage's answer that fixes the issue <paramref name="title"/>, in the parser's file.</summary>
    private static FlowStepResult Fixing(string title)
        => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
        {
            ["course"] = "fix",
            ["title"] = title,
            ["description"] = "what it is",
            ["why"] = "not related to the work",
            ["proof"] = new JsonObject { ["kind"] = "read", ["at"] = "abc123", ["file"] = "src/Parser.cs", ["lines"] = "10-14", ["quote"] = "the broken thing" },
            ["where"] = new JsonArray("src/Parser.cs"),
        });

    /// <summary>
    /// A step that carries a work item in the add step's place, stopped by a pre-existing issue it reported, runs again
    /// once the recovery has fixed it: the run is sent back to the place, the carrier a new visit of it under the add
    /// step's name, the alternative beside it skipped again with it.
    /// </summary>
    [Fact]
    public async Task AStepThatCarriesAWorkItem_StoppedByAnIssueItReported_RunsAgainAsANewVisitOfThePlaceOnceItIsFixed()
    {
        using var temp = new TempDirectory();
        const string Named = "name: flow\ninputs:\n";
        const string Rebuilt = "            prompt: rebuild.md\n            outputs: out.json\n";
        Assert.Contains(Named, Flow, StringComparison.Ordinal);
        var definition = Parse(FlowWithPlace(PlaceSteps.Replace(Rebuilt, Rebuilt + "            onPreExisting: triage\n", StringComparison.Ordinal))
            .Replace(Named, "name: flow\nrecover:\n  onSuccess: failed-step\n  onFailure: pause\n  steps:\n    - name: mend\n      type: orient\ninputs:\n", StringComparison.Ordinal)
            + "\n  - name: triage\n    type: reason\n    prompt: triage.md\n    outputs: pre-existing.json\n    raised: preExisting\n    onAddress: recover\n");
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var rebuilt = 0;
        var runner = DoingTheOneItemAgain()
            .On("rebuild", _ => Interlocked.Increment(ref rebuilt) == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [new FlowPreExistingReport("a hole in the parser", "what it is", "src/Parser.cs", "read the file and saw it", true)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("triage", run => Fixing(run.Issue!.Title));
        using var counting = new SessionSteps(runner, Token);

        using (records)
        {
            var coordinator = CoordinatorOf(definition, counting, records, harness, layout);

            // The pause asks the runner for nothing: nothing runs before it is answered.
            _ = await counting.EndedAsync(coordinator, 0);

            // The first item ends, and the second waits at its probe, so the round goes on.
            _ = await GoAsync(coordinator, counting, "ask", 7);
            _ = await GoAsync(coordinator, counting, "rounds.items[0].probe", 1);

            // The update, its check, the make of the visit again, the rebuild that reports the issue, its triage, the
            // recovery's mend, and the rebuild once more.
            await AmendAsync(coordinator, counting, "do the one item differently", 7);
        }

        Assert.Equal(
            [
                ("rounds.items[2].build", "rounds.items.rebuild", nameof(FlowInstanceState.Done), 1, null),
                ("rounds.items[2].build+2", "rounds.items.rebuild", nameof(FlowInstanceState.Done), 2, null),
                ("rounds.items[2].withdraw", "rounds.items.withdraw", nameof(FlowInstanceState.Skipped), 1, "not this work item's: it is 'changed', and 'rebuild' carries it"),
                ("rounds.items[2].withdraw+2", "rounds.items.withdraw", nameof(FlowInstanceState.Skipped), 2, "not this work item's: it is 'changed', and 'rebuild' carries it"),
            ],
            PlaceOf(harness.OrchestrationStore.ReadFlow(layout)!, "rounds.items[2]"));
    }

    /// <summary>
    /// The recovery that puts right the failure of a step carrying a work item sends the run back to the place: the
    /// carrier runs again as a new visit of it, under the add step's name, the alternative beside it skipped again with it.
    /// </summary>
    [Fact]
    public async Task TheRecoveryOfAStepThatCarriesAWorkItem_RunsItAgainAsANewVisitOfThePlace()
    {
        using var temp = new TempDirectory();
        const string Named = "name: flow\ninputs:\n";
        const string Rebuilt = "            prompt: rebuild.md\n            outputs: out.json\n";
        Assert.Contains(Named, Flow, StringComparison.Ordinal);
        var definition = Parse(FlowWithPlace(PlaceSteps.Replace(Rebuilt, Rebuilt + "            onFailure: recover\n", StringComparison.Ordinal))
            .Replace(Named, "name: flow\nrecover:\n  onSuccess: failed-step\n  onFailure: pause\n  maxVisits: 1\n  steps:\n    - name: mend\n      type: orient\ninputs:\n", StringComparison.Ordinal));
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var rebuilt = 0;
        var runner = DoingTheOneItemAgain()
            .On("rebuild", _ => Interlocked.Increment(ref rebuilt) == 1
                ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "the rebuild broke")
                : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        using var counting = new SessionSteps(runner, Token);

        using (records)
        {
            var coordinator = CoordinatorOf(definition, counting, records, harness, layout);

            // The pause asks the runner for nothing: nothing runs before it is answered.
            _ = await counting.EndedAsync(coordinator, 0);

            // The first item ends, and the second waits at its probe, so the round goes on.
            _ = await GoAsync(coordinator, counting, "ask", 7);
            _ = await GoAsync(coordinator, counting, "rounds.items[0].probe", 1);

            // The update, its check, the make of the visit again, the rebuild that fails, the recovery's mend, and the
            // rebuild once more.
            await AmendAsync(coordinator, counting, "do the one item differently", 6);
        }

        Assert.Equal(
            [
                ("rounds.items[2].build", "rounds.items.rebuild", nameof(FlowInstanceState.Failed), 1, null),
                ("rounds.items[2].build+2", "rounds.items.rebuild", nameof(FlowInstanceState.Done), 2, null),
                ("rounds.items[2].withdraw", "rounds.items.withdraw", nameof(FlowInstanceState.Skipped), 1, "not this work item's: it is 'changed', and 'rebuild' carries it"),
                ("rounds.items[2].withdraw+2", "rounds.items.withdraw", nameof(FlowInstanceState.Skipped), 2, "not this work item's: it is 'changed', and 'rebuild' carries it"),
            ],
            PlaceOf(harness.OrchestrationStore.ReadFlow(layout)!, "rounds.items[2]"));
    }

    /// <summary>
    /// A changed answer to a pause step that carries a work item in the add step's place visits that place again, done
    /// at once with the new answer, under the add step's name, as a pause step of its own name is visited again.
    /// </summary>
    [Fact]
    public async Task AChangedAnswerToAPauseThatCarriesAWorkItem_VisitsThePlaceAgain()
    {
        using var temp = new TempDirectory();
        var definition = Parse(FlowWithPlace(
            "          - name: build\n            type: pause\n            question: build it?\n            options: [go, stay]\n            dependsOn: [make]\n"
            + "          - name: rebuild\n            type: pause\n            question: build it again?\n            options: [go, stay]\n"
            + "          - name: withdraw\n            type: pause\n            question: take it back?\n            options: [go, stay]\n"));
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var again = Item("one");
        again["title"] = "The one item, done differently";
        var updates = 0;
        var runner = DoingTheOneItemAgain()
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Interlocked.Increment(ref updates) == 1
                ? Concluded(new JsonArray(Piece("changed", again.DeepClone(), "the one item is done differently")), again.DeepClone(), Item("two"))
                : Concluded(again.DeepClone(), Item("two"))));
        using var counting = new SessionSteps(runner, Token);

        using (records)
        {
            var coordinator = CoordinatorOf(definition, counting, records, harness, layout);

            // The pause asks the runner for nothing: nothing runs before it is answered.
            _ = await counting.EndedAsync(coordinator, 0);

            // Each item is made and asked at its place; the first is answered and ends, and the second waits.
            _ = await GoAsync(coordinator, counting, "ask", 5);
            _ = await GoAsync(coordinator, counting, "rounds.items[0].build", 0);
            _ = await GoAsync(coordinator, counting, "rounds.items[0].probe", 1);

            // The update, its check and the make of the visit again; its place asks in the build's name, and is answered.
            await AmendAsync(coordinator, counting, "do the one item differently", 3);
            _ = await GoAsync(coordinator, counting, "rounds.items[2].build", 0);

            // The answer is changed: the update it is, planned and checked, and the place visited again with it.
            Assert.True(coordinator.TryChangeAnswer("stay", null, out var notTaken, "answer-orchestrator"), notTaken ?? "changed");
            _ = await counting.EndedAsync(coordinator, 2);
        }

        Assert.Equal(
            [
                ("rounds.items[2].build", "rounds.items.rebuild", nameof(FlowInstanceState.Done), 1, null),
                ("rounds.items[2].build+2", "rounds.items.rebuild", nameof(FlowInstanceState.Done), 2, null),
                ("rounds.items[2].withdraw", "rounds.items.withdraw", nameof(FlowInstanceState.Skipped), 1, "not this work item's: it is 'changed', and 'rebuild' carries it"),
            ],
            PlaceOf(harness.OrchestrationStore.ReadFlow(layout)!, "rounds.items[2]"));
        Assert.Equal("stay", harness.OrchestrationStore.ReadFlow(layout)!.Steps.Single(step => step.Instance == "rounds.items[2].build+2").Output?["answer"]?.GetValue<string>());
    }

    /// <summary>
    /// A step that carries a work item, its failure retried, reads its place's <c>when</c> again - the add step's, by which
    /// the place was drawn - never one of its own: a <c>when</c> that read true as the place was drawn, and reads false at
    /// the retry for a changed answer to the gate it reads, skips the carrier there, where a retry that read no <c>when</c>
    /// would have run it again.
    /// </summary>
    [Fact]
    public async Task AStepThatCarriesAWorkItem_RetriedOnceItsPlacesWhenReadsFalse_IsSkippedByThatWhen()
    {
        using var temp = new TempDirectory();
        var definition = Parse(FlowWithPlace(
            "          - name: gate\n            type: pause\n            question: go on with it?\n            options: [go, stay]\n            when: piece.kind == 'changed'\n"
            + "          - name: build\n            type: reason\n            agent: builder\n            in: make\n            dependsOn: [make, gate]\n"
            + "            when: piece.kind == 'added' || gate.answer == 'go'\n            prompt: build.md\n            outputs: out.json\n"
            + "          - name: rebuild\n            type: reason\n            agent: builder\n            in: make\n            onFailure: pause\n            prompt: rebuild.md\n            outputs: out.json\n"
            + "          - name: withdraw\n            type: reason\n            agent: builder\n            in: make\n            prompt: withdraw.md\n            outputs: out.json\n"));
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var again = Item("one");
        again["title"] = "The one item, done differently";
        var updates = 0;
        var rebuilt = 0;
        var runner = DoingTheOneItemAgain()
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Interlocked.Increment(ref updates) == 1
                ? Concluded(new JsonArray(Piece("changed", again.DeepClone(), "the one item is done differently")), again.DeepClone(), Item("two"))
                : Concluded(again.DeepClone(), Item("two"))))
            .On("rebuild", _ => Interlocked.Increment(ref rebuilt) == 1
                ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "the rebuild broke")
                : FlowStepResult.Ended(passed: true, HarnessExit.Success));
        using var counting = new SessionSteps(runner, Token);

        using (records)
        {
            var coordinator = CoordinatorOf(definition, counting, records, harness, layout);

            // The pause asks the runner for nothing: nothing runs before it is answered.
            _ = await counting.EndedAsync(coordinator, 0);

            // The first item ends, and the second waits at its probe, so the round goes on; neither item's gate asks.
            _ = await GoAsync(coordinator, counting, "ask", 7);
            _ = await GoAsync(coordinator, counting, "rounds.items[0].probe", 1);

            // The update, its check and the make of the visit again; its gate asks, and its go draws the place: the rebuild
            // that carries it fails, and its failure is asked.
            await AmendAsync(coordinator, counting, "do the one item differently", 3);
            _ = await GoAsync(coordinator, counting, "rounds.items[2].gate", 1);

            // The gate's answer is changed: the update it is, planned and checked, and the gate visited again with it.
            Assert.True(coordinator.TryChangeAnswer("stay", null, out var notTaken, "answer-orchestrator"), notTaken ?? "changed");
            _ = await counting.EndedAsync(coordinator, 2);

            // The failure is retried: the place's when reads false now, and the rebuild is skipped by it, never run again.
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single(asked => asked.Instance == "rounds.items[2].build").Id, "retry", null, out var refused), refused);
            _ = await counting.EndedAsync(coordinator, 0);
        }

        Assert.Equal(
            [
                ("rounds.items[2].build", "rounds.items.rebuild", nameof(FlowInstanceState.Skipped), 1, "its when read false"),
                ("rounds.items[2].withdraw", "rounds.items.withdraw", nameof(FlowInstanceState.Skipped), 1, "not this work item's: it is 'changed', and 'rebuild' carries it"),
            ],
            PlaceOf(harness.OrchestrationStore.ReadFlow(layout)!, "rounds.items[2]"));

        // The help and the architecture say it where they say how the carrier answers to the add step's name.
        Assert.Contains(
            "and a changed answer to it visit the place again under that name, and a retry of it reads the add step's when again, never one of its own;",
            Prose.Words(DssHarness.Core.Help.HelpTopics.Render("orchestrators")),
            StringComparison.Ordinal);
        Assert.Contains(
            "A retry of it reads the place's `when` again, the add step's, as the place was drawn by it (`FlowCoordinator.WiredBy`), never one of its own.",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The steps of <see cref="PlaceSteps"/> with <paramref name="rebuild"/> said of the rebuild, and <c>remake</c>, raised
    /// where a changed item's carrier first ends done, which sends the run back to the item's make: a redirect of the
    /// item's own scope, which resets the carrier - with a <c>slow</c> step that waits on the place where
    /// <paramref name="slow"/> says so, which a test holds to hold that redirect back.
    /// </summary>
    /// <param name="rebuild">What the rebuild says beyond its declaration, a line of its own each.</param>
    /// <param name="slow">Whether a <c>slow</c> step waits on the place.</param>
    private static string SentBackToTheMake(string rebuild, bool slow)
    {
        const string Rebuilt = "            prompt: rebuild.md\n            outputs: out.json\n";
        Assert.Contains(Rebuilt, PlaceSteps, StringComparison.Ordinal);
        return PlaceSteps.Replace(Rebuilt, Rebuilt + rebuild, StringComparison.Ordinal)
            + (slow ? "          - name: slow\n            type: orient\n            dependsOn: [build]\n" : string.Empty)
            + "          - name: remake\n            type: orient\n            on: {step: build, outcome: success}\n"
            + "            when: piece.kind == 'changed' && source.n == 1\n            then: make\n";
    }

    /// <summary>
    /// A step that carries a work item, stopped by an issue it reported, whose fix ends while a redirect the run owes is to
    /// reset it, is sent back by the fix all the same, the rerun naming it - and the rerun resets nothing, for that redirect
    /// has left it by the rerun's turn: it runs again once, by that redirect, as a new visit of the place, and the rerun
    /// says why it sent nothing back. So across a crash once that redirect is made: the session that takes the run up reads
    /// the rerun back with the step it sends back, and resets nothing for it - never the visit the redirect drew, which
    /// would leave it before it began. A rerun an older build's record holds names no step, and is made as it was decided.
    /// </summary>
    /// <param name="crash">
    /// Where the process ends: null where it never does; else at the write that makes the redirect, its records read back
    /// as this build wrote them or as an older build's would hold them.
    /// </param>
    [Theory]
    [InlineData(null)]
    [InlineData("this build's records")]
    [InlineData("an older build's records")]
    public async Task AStepThatCarriesAWorkItem_WhoseFixEndsWhileARedirectTheRunOwesResetsIt_RunsAgainOnceByThatRedirect(string? crash)
    {
        using var temp = new TempDirectory();
        const string Named = "name: flow\ninputs:\n";
        Assert.Contains(Named, Flow, StringComparison.Ordinal);
        var definition = Parse(FlowWithPlace(SentBackToTheMake("            onPreExisting: triage\n", slow: true))
            .Replace(Named, "name: flow\nrecover:\n  onSuccess: failed-step\n  onFailure: pause\n  steps:\n    - name: mend\n      type: orient\ninputs:\n", StringComparison.Ordinal)
            + "\n  - name: triage\n    type: reason\n    prompt: triage.md\n    outputs: pre-existing.json\n    raised: preExisting\n    onAddress: recover\n");
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var slowStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var slowEnds = new TaskCompletionSource<FlowStepResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var remakeStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var mendStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        // Made without asynchronous continuations: remake's end and the mend's are each posted before its completion
        // returns, so the session has read it once it has read what is posted after (FlowSettling.SettledAsync).
        var remakeEnds = new TaskCompletionSource<FlowStepResult>();
        var mendEnds = new TaskCompletionSource<FlowStepResult>();
        var runner = DoingTheOneItemAgain()
            .On("rebuild", run => run.Visit == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["n"] = run.Visit }, preExisting: [new FlowPreExistingReport("a hole in the parser", "what it is", "src/Parser.cs", "read the file and saw it", true)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["n"] = run.Visit }))
            .On("triage", run => Fixing(run.Issue!.Title))
            .OnAsync("slow", (run, _) =>
            {
                if (run.Instance != "rounds.items[2].slow")
                {
                    return Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
                }

                slowStarted.TrySetResult();
                return slowEnds.Task;
            })
            .OnAsync("remake", (_, _) =>
            {
                remakeStarted.TrySetResult();
                return remakeEnds.Task;
            })
            .OnAsync("mend", (_, _) =>
            {
                mendStarted.TrySetResult();
                return mendEnds.Task;
            });
        using var counting = new SessionSteps(runner, Token);

        // Where the process ends, it ends at the write that makes remake's redirect: the fix's rerun is all the run owes.
        var crashing = crash is null ? null : new CrashingRecords(records, _ => false, picksRun: run => run.Redirects is [{ Target: "build" }]);
        IFlowRecords written = crashing is null ? records : crashing;

        using (records)
        {
            var coordinator = CoordinatorOf(definition, counting, written, harness, layout);

            // The pause asks the runner for nothing: nothing runs before it is answered.
            _ = await counting.EndedAsync(coordinator, 0);

            // Each item is made and built, and its slow step runs; the first ends, and the second waits at its probe.
            _ = await GoAsync(coordinator, counting, "ask", 9);
            _ = await GoAsync(coordinator, counting, "rounds.items[0].probe", 1);

            // The update, its check and the make of the visit again, and the rebuild that carries it, which reports the
            // issue; then the slow step after it, remake, the issue's triage and the recovery's mend; then, once remake's
            // redirect is made, the rebuild again and the slow step after it.
            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("do the one item differently", "amend-orchestrator-request", out var problem), problem ?? "taken");
            counting.WorkIs(10);
            var session = coordinator.RunAsync(counting.Token);

            // remake ends while the slow step is held: its redirect back to the make is decided, and waits for the slow step.
            await slowStarted.Task.WaitAsync(Token);
            await remakeStarted.Task.WaitAsync(Token);
            remakeEnds.SetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            await coordinator.SettledAsync(counting);

            // The mend ends with that redirect owed: the fix sends the rebuild back all the same, its rerun queued behind it.
            await mendStarted.Task.WaitAsync(Token);
            mendEnds.SetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            await coordinator.SettledAsync(counting);

            // The slow step ends: remake's redirect goes, and the rerun's turn finds the rebuild it sends back left by it.
            slowEnds.SetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            _ = await counting.Ended(session);
            Assert.True(crashing is null || crashing.Ended);
        }

        if (crash is not null)
        {
            // On disk: the fix's rerun alone owed, naming the rebuild it sends back, which remake's redirect has left.
            var flow = harness.OrchestrationStore.ReadFlow(layout)!;
            var owed = Assert.Single(flow.Redirects!);
            Assert.Equal(("build", "rounds.items[2].build"), (owed.Target, owed.SentBack));

            if (crash == "an older build's records")
            {
                // The records as an older build left them: the rerun names no step it sends back.
                harness.OrchestrationStore.WriteFlow(layout, flow with { Redirects = [owed with { SentBack = null }] });
            }

            var (_, _, again) = Records("r1", temp.Path, definition);

            using (again)
            {
                // The place is drawn again by remake's redirect: the rebuild runs again, the slow step after it - the rerun
                // read back resetting nothing; named by none, it is made as it was decided, and the place is drawn by it.
                var resumed = CoordinatorOf(definition, counting, again, harness, layout, ResumeOf(harness, layout, definition));

                if (crash == "this build's records")
                {
                    _ = await counting.EndedAsync(resumed, "rounds.items[2].build+2", "rounds.items[2].slow+2");
                }
                else
                {
                    _ = await counting.EndedAsync(resumed, 2);
                }
            }
        }

        var details = FlowEventLog.Read(harness.FileSystem, layout.EventsFile).Events.Select(read => read.Detail).ToList();

        if (crash == "an older build's records")
        {
            Assert.Single(details, detail => detail?.StartsWith("the run was sent to 'build', resetting ", StringComparison.Ordinal) == true);
            Assert.DoesNotContain(details, detail => detail?.StartsWith("the run was not sent back to ", StringComparison.Ordinal) == true);
        }
        else
        {
            // The rerun resets nothing, and says why - once.
            Assert.Equal(
                ["the run was not sent back to 'rounds.items[2].build': 'rounds.items[2].remake' left it already, and it runs again by that redirect"],
                details.Where(detail => detail?.StartsWith("the run was not sent back to ", StringComparison.Ordinal) == true));
            Assert.DoesNotContain(details, detail => detail?.StartsWith("the run was sent to 'build'", StringComparison.Ordinal) == true);
            Assert.Equal(
                [
                    ("rounds.items[2].build", "rounds.items.rebuild", nameof(FlowInstanceState.Done), 1, null),
                    ("rounds.items[2].build+2", "rounds.items.rebuild", nameof(FlowInstanceState.Done), 2, null),
                    ("rounds.items[2].withdraw", "rounds.items.withdraw", nameof(FlowInstanceState.Skipped), 1, "not this work item's: it is 'changed', and 'rebuild' carries it"),
                    ("rounds.items[2].withdraw+2", "rounds.items.withdraw", nameof(FlowInstanceState.Skipped), 2, "not this work item's: it is 'changed', and 'rebuild' carries it"),
                ],
                PlaceOf(harness.OrchestrationStore.ReadFlow(layout)!, "rounds.items[2]"));
        }
    }

    /// <summary>
    /// A question of a step that carries a work item says what waits on its answer: the steps that depend on the add step,
    /// whose name it carries, that have not ended in this visit - each by the id of the visit it is to have, never by the
    /// visit a redirect left behind.
    /// </summary>
    [Fact]
    public async Task AQuestionOfAStepThatCarriesAWorkItem_NamesWhatWaitsOnItInThisVisit()
    {
        using var temp = new TempDirectory();
        var definition = Parse(FlowWithPlace(SentBackToTheMake("            onFailure: pause\n", slow: false)));
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = DoingTheOneItemAgain()
            .On("rebuild", run => run.Visit == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["n"] = run.Visit })
                : FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "the rebuild broke"));
        using var counting = new SessionSteps(runner, Token);

        using (records)
        {
            var coordinator = CoordinatorOf(definition, counting, records, harness, layout);

            // The pause asks the runner for nothing: nothing runs before it is answered.
            _ = await counting.EndedAsync(coordinator, 0);

            // The first item ends, and the second waits at its probe, so the round goes on.
            _ = await GoAsync(coordinator, counting, "ask", 7);
            _ = await GoAsync(coordinator, counting, "rounds.items[0].probe", 1);

            // The update, its check and the make of the visit again, then the rebuild that carries it, which ends done; its
            // probe asks, and remake sends the run back to the make, whose agent is live - each the one step free in its
            // turn - and the rebuild runs again, and fails.
            await AmendAsync(coordinator, counting, "do the one item differently", 6);

            // Its failure says what waits on the answer: the probe, by the visit it is to have.
            Assert.Equal(
                "'rounds.items[2].probe+2' waits on this",
                coordinator.OpenQuestions.Single(asked => asked.Instance == "rounds.items[2].build+2").Means);
        }

        // The architecture says it where it says what the advisor is told of a question.
        Assert.Contains(
            "`{question.problem}` with what was tried and what waits on the answer (`FlowCoordinator.WaitingOn`: each step of the asking step's scope that "
                + "depends on it, by the name its scope holds it under, and has not ended in this visit - by its id, or the id its next visit takes where it "
                + "is not drawn yet)",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// Every update keeps its place in the order taken, however late its entry is written again: the first update's
    /// piece is said done after the update queued behind it was taken and done, and <c>updates.json</c> still lists
    /// the first before the second.
    /// </summary>
    [Fact]
    public async Task EachUpdate_KeepsItsPlaceInTheOrderTaken_HoweverLateItsEntryIsWrittenAgain()
    {
        using var temp = new TempDirectory();
        var definition = Parse();
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var plannings = 0;
        var runner = new FakeRunner()
            .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"))))
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Interlocked.Increment(ref plannings) == 1
                ? Concluded(new JsonArray(Piece("added", Item("two"), "the parser is a second work item")), Item("one"), Item("two"))
                : Concluded(Item("one"), Item("two"))));

        using (records)
        {
            var coordinator = CoordinatorOf(definition, runner, records, harness, layout);

            _ = await coordinator.RunAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            _ = await coordinator.RunAsync(Token);

            // Two amendments: the first adds an item, the second - queued behind it - changes no work item.
            Assert.Equal(FlowHandedOver.Taken, coordinator.AmendmentHandedOver("build the parser too", "amend-orchestrator-request", out _));
            Assert.Equal(FlowHandedOver.Taken, coordinator.AmendmentHandedOver("and keep the names short", "amend-orchestrator-request", out _));
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            _ = await coordinator.RunAsync(Token).WaitAsync(Bound, Token);
            Assert.Equal([FlowUpdateStates.Done, FlowUpdateStates.Done], UpdatesOf(harness, layout).Updates.Select(update => update.State));

            // The added item ends after both updates are done: the first update's entry is written last.
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single(asked => asked.Instance == "rounds.items[1].probe").Id, "go", null, out _));
            var end = await coordinator.RunAsync(Token).WaitAsync(Bound, Token);

            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
            Assert.Equal(
                [("u1", "the parser is a second work item", "done"), ("u2", null, null)],
                UpdatesOf(harness, layout).Updates.Select(update => (update.Id, update.ThePieces.SingleOrDefault()?.Changed, update.ThePieces.SingleOrDefault()?.Ended)));
        }
    }

    /// <summary>
    /// A piece whose work item's name is of the wrong type is no piece the engine takes: the update is given up - failed,
    /// its why saying which piece and what is wrong with it - and the run goes on as it was, never ended by the engine
    /// failing to read it.
    /// </summary>
    [Fact]
    public async Task APieceWhoseNameIsNoText_GivesTheUpdateUpWithWhy()
    {
        using var temp = new TempDirectory();
        var definition = Parse();
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner()
            .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"))))
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = run.Read!["items"]!.ToNode()!.DeepClone(),
            }))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(
                new JsonArray(Piece("added", new JsonObject { ["name"] = 5 }, "a work item named by a number")),
                Item("one"))));

        using (records)
        {
            var coordinator = CoordinatorOf(definition, runner, records, harness, layout);

            _ = await coordinator.RunAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            _ = await coordinator.RunAsync(Token);

            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("number the work", "amend-orchestrator-request", out var problem), problem ?? "taken");
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            var end = await coordinator.RunAsync(Token).WaitAsync(Bound, Token);

            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
            var update = UpdatesOf(harness, layout).Updates.Single();
            Assert.Equal(
                (FlowUpdateStates.Failed, "its scope 'planning.plan.latest.scope' holds piece 1, which holds a work item with no name, and a work item is known by its name: the request is recorded and no plan holds it"),
                (update.State, update.Why));
            Assert.Empty(update.ThePieces);
        }
    }

    /// <summary>
    /// Every piece's end is said whatever ended its work - an instance that failed as well as one done - and a removed
    /// piece no instance carried says that no instance carried it and nothing was built, never a blank place it was
    /// owed to: the update's entry and the run's report alike.
    /// </summary>
    [Fact]
    public async Task EveryPiecesEnd_IsSaid_WhateverEndedItsWork()
    {
        using var temp = new TempDirectory();
        var definition = Parse();
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner()
            .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"))))
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }))
            .On("build", run => run.Instance == "rounds.items[1].build"
                ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "the parser did not build")
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(
                new JsonArray(Piece("added", Item("two"), "the parser is a second work item"), Piece("removed", Item("gone"), "the old registry is not built")),
                Item("one"),
                Item("two"))));

        using (records)
        {
            var coordinator = CoordinatorOf(definition, runner, records, harness, layout);

            _ = await coordinator.RunAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            _ = await coordinator.RunAsync(Token);

            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("build the parser, drop the registry", "amend-orchestrator-request", out var problem), problem ?? "taken");
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            var end = await coordinator.RunAsync(Token).WaitAsync(Bound, Token);

            Assert.True(FlowRunStatus.Failed == end.Status, end.Summary);

            var pieces = UpdatesOf(harness, layout).Updates.Single().ThePieces;
            Assert.Equal(
                [
                    ("added", "two", "rounds.items[1]", "failed (20: the parser did not build)"),
                    ("removed", "gone", null, "nothing was built and nothing is undone"),
                ],
                pieces.Select(piece => (piece.Kind, piece.ItemName()!, piece.Placed, piece.Ended)));

            _ = FlowReports.Write(harness.FileSystem, new FlowRunReportSource(layout, harness.OrchestrationStore.ReadFlow(layout)!, harness.OrchestrationStore.ReadFlowQuestions(layout), UpdatesOf(harness, layout)), end.Summary, 0, DateTimeOffset.UtcNow);
            Assert.Equal(
                [
                    "  - added 'two': carried out by 'rounds.items[1].build', failed (20: the parser did not build)",
                    "  - removed 'gone': carried by no instance, nothing was built and nothing is undone",
                ],
                File.ReadAllLines(layout.ReportFile).Where(line => line.StartsWith("  - added", StringComparison.Ordinal) || line.StartsWith("  - removed", StringComparison.Ordinal)));
        }
    }

    /// <summary>
    /// The flow of <see cref="Flow"/> whose round is a loop of two iterations, each item built and its agent dropped with
    /// no question asked of it.
    /// </summary>
    private static readonly string TwoRoundsFlow = Flow
        .Replace(
            "  - name: rounds\n    dependsOn: [planning]\n    steps:\n",
            "  - name: rounds\n    dependsOn: [planning]\n    repeat:\n      until: 'iteration == 2'\n      maxIterations: 2\n    steps:\n",
            StringComparison.Ordinal)
        .Replace(
            "          - name: probe\n            type: pause\n            question: '{piece.kind}|{piece.changed}|{piece.before}'\n            options: [go, stop]\n            dependsOn: [build]\n",
            string.Empty,
            StringComparison.Ordinal)
        .Replace("            dependsOn: [probe]", "            dependsOn: [build]", StringComparison.Ordinal);

    /// <summary>
    /// The check that opens a round is handed the names every instance of the work-item group carries, over every round -
    /// none as the first round opens, the first round's items as the second does - beside the names the plan had: an update
    /// finds a work item by its name, so the check refuses a round's own item under one an earlier round carries.
    /// A loop's later round builds every item it opens with, so neither round is one that carries the owed work alone.
    /// </summary>
    [Fact]
    public async Task TheCheckThatOpensARound_IsHandedTheNamesTheEarlierRoundsItemsCarry()
    {
        using var temp = new TempDirectory();
        var definition = Parse(TwoRoundsFlow);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var handed = new List<(IReadOnlyList<string> Carried, IReadOnlyList<string> Known, bool OwedAlone)>();

        static IReadOnlyList<string> NamesOf(FlowStepRun run, string key)
            => [.. run.Read![key].ToNode()!.AsArray().Select(name => name!.GetValue<string>())];

        var runner = new FakeRunner()
            .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"), Item("two"))))
            .On("item-check", run =>
            {
                lock (handed)
                {
                    handed.Add((NamesOf(run, "carried"), NamesOf(run, "known"), run.Read!["owedAlone"].ToNode()!.GetValue<bool>()));
                }

                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
                {
                    ["ok"] = true,
                    ["problems"] = new JsonArray(),
                    ["items"] = UnionOf(run),
                });
            });

        using (records)
        {
            var coordinator = CoordinatorOf(definition, runner, records, harness, layout);

            _ = await coordinator.RunAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            var end = await coordinator.RunAsync(Token).WaitAsync(Bound, Token);

            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        }

        Assert.Equal(
            ["carried [] known [] owedAlone False", "carried [one, two] known [one, two] owedAlone False"],
            handed.Select(visit => $"carried [{string.Join(", ", visit.Carried)}] known [{string.Join(", ", visit.Known)}] owedAlone {visit.OwedAlone}"));
    }

    /// <summary>
    /// The flow of <see cref="Flow"/> whose work items are each tested once their builder has answered, on their own units
    /// alone - the item's and those its builder's newest answer adds - kept under the item's name in the run's record of
    /// affected tests, with the reason it runs none where it names none.
    /// </summary>
    private static readonly string TestedFlow = Flow
        .Replace("dependsOn: [build]", "dependsOn: [verify]", StringComparison.Ordinal)
        .Replace("          - name: probe", """
                  - name: verify
                    type: test
                    dependsOn: [build]
                    filter: 'union(item.tests, build.latest.tests)'
                    affected: '{item.name}'
                    noTests: '{item.noTests}'
                  - name: probe
        """, StringComparison.Ordinal);

    /// <summary>A work item of the plan, tested on <paramref name="units"/>.</summary>
    private static JsonObject Tested(string name, params string[] units)
    {
        var item = Item(name);
        item["tests"] = new JsonArray([.. units.Select(unit => (JsonNode?)unit)]);
        item["noTests"] = "";
        return item;
    }

    /// <summary>The run's record of affected tests as it stands on disk, each key's units on a line of its own, by key.</summary>
    private static IReadOnlyList<string> AffectedOf(HarnessFactory harness, OrchestratorLayout layout)
        => [.. harness.OrchestrationStore.ReadAffectedTests(layout)!.Entries.Select(entry => $"{entry.Key}: {string.Join(", ", entry.Units)} (by {entry.By})").Order(StringComparer.Ordinal)];

    /// <summary>
    /// A work item's test step keeps the units it runs under the item's name in the run's record of affected tests, with
    /// the item's instance, written before its runner is asked: the record is on disk as the step starts. A redo of the item - a changed piece
    /// visited again - joins the new visit's units to the entry, and so does an undo - a removed piece - for an undo is still
    /// the item's change, and what it runs the gate runs: nothing kept is ever forgotten by a later visit, while another
    /// item's entry stands; and the units kept come back whole at a resume, so a write after it loses none.
    /// </summary>
    [Fact]
    public async Task AnItemsUnits_AreKeptBeforeItsTestRuns_JoinedByItsRedoAndItsUndo_AndKeptAcrossAResume()
    {
        using var temp = new TempDirectory();
        var definition = Parse(TestedFlow);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var seen = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        var again = Tested("one", "AgainTests");
        again["title"] = "The one item, done differently";
        var updates = 0;
        var runner = new FakeRunner()
            .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Tested("one", "OneTests"), Tested("two", "TwoTests"))))
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = run.Read!["items"]!.ToNode()!.DeepClone(),
            }))
            .On("build", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["tests"] = new JsonArray("BuiltTests") }))
            .On("rebuild", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["tests"] = new JsonArray() }))
            .On("withdraw", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["tests"] = new JsonArray() }))
            .On("verify", run =>
            {
                seen[run.Instance] = AffectedOf(harness, layout);
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            })
            .On("planupdate", _ => Interlocked.Increment(ref updates) == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(new JsonArray(Piece("changed", again.DeepClone(), "the one item is done differently")), again.DeepClone(), Tested("two", "TwoTests")))
                : FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(new JsonArray(Piece("removed", again.DeepClone(), "the one item is taken back")), Tested("two", "TwoTests"))));

        using (records)
        {
            var coordinator = CoordinatorOf(definition, runner, records, harness, layout);

            // To both items' probes: each item's test step ran on its own units, each kept before its runner was asked.
            _ = await coordinator.RunAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            _ = await coordinator.RunAsync(Token);

            Assert.Equal(["rounds.items[0].probe", "rounds.items[1].probe"], coordinator.OpenQuestions.Select(question => question.Instance).Order(StringComparer.Ordinal));
            Assert.Equal(["OneTests", "BuiltTests"], runner.Asked("rounds.items[0].verify").Step.Filter!.Written);
            Assert.Contains("one: OneTests, BuiltTests (by rounds.items[0].verify)", seen["rounds.items[0].verify"]);
            Assert.Contains("two: TwoTests, BuiltTests (by rounds.items[1].verify)", seen["rounds.items[1].verify"]);
            Assert.Equal(["one: OneTests, BuiltTests (by rounds.items[0].verify)", "two: TwoTests, BuiltTests (by rounds.items[1].verify)"], AffectedOf(harness, layout));

            // Each entry holds the instance of the work item whose step kept it, as an entry of the item's choice does:
            // what reads the record finds whose units they are by the record alone.
            Assert.Equal(
                ["one: rounds.items[0], not its choice", "two: rounds.items[1], not its choice"],
                harness.OrchestrationStore.ReadAffectedTests(layout)!.Entries
                    .Select(entry => $"{entry.Key}: {entry.Item}, {(entry.Chosen ? "its choice" : "not its choice")}")
                    .Order(StringComparer.Ordinal));
        }

        var (_, _, resumedRecords) = Records("r1", temp.Path, definition);

        using (resumedRecords)
        {
            var resumed = CoordinatorOf(definition, runner, resumedRecords, harness, layout, ResumeOf(harness, layout, definition));

            // A redo of the first item, in a session that took the run up: the new visit's units join the entry under its
            // name, and the second item's, which only the resume could have kept, stands beside it.
            Assert.True(FlowHandedOver.Taken == resumed.AmendmentHandedOver("the one item is different", "amend-orchestrator-request", out var problem), problem ?? "taken");
            Assert.True(resumed.TryAnswer(resumed.OpenQuestions.Single(question => question.Instance == "rounds.items[0].probe").Id, "go", null, out _));
            _ = await resumed.RunAsync(Token).WaitAsync(Bound, Token);

            var redo = Assert.Single(seen.Keys, instance => instance is not "rounds.items[0].verify" and not "rounds.items[1].verify");
            Assert.Equal(["AgainTests"], runner.Asked(redo).Step.Filter!.Written);
            Assert.Equal([$"one: OneTests, BuiltTests, AgainTests (by {redo})", "two: TwoTests, BuiltTests (by rounds.items[1].verify)"], AffectedOf(harness, layout));

            // An undo of it is still its change: the units it runs join the entry, which stays for the gate.
            Assert.True(FlowHandedOver.Taken == resumed.AmendmentHandedOver("leave the one item out", "amend-orchestrator-request", out problem), problem ?? "taken");
            Assert.True(resumed.TryAnswer(resumed.OpenQuestions.Single(question => question.Instance == redo.Replace(".verify", ".probe", StringComparison.Ordinal)).Id, "go", null, out _));
            _ = await resumed.RunAsync(Token).WaitAsync(Bound, Token);

            var undo = Assert.Single(seen.Keys, instance => instance is not "rounds.items[0].verify" and not "rounds.items[1].verify" && instance != redo);
            Assert.Equal(["AgainTests"], runner.Asked(undo).Step.Filter!.Written);
            Assert.Equal([$"one: OneTests, BuiltTests, AgainTests (by {undo})", "two: TwoTests, BuiltTests (by rounds.items[1].verify)"], AffectedOf(harness, layout));
        }
    }

    /// <summary>
    /// A work item done again whose place its <c>when</c> skips takes the item's units out of the run's record of affected
    /// tests, as a test step its <c>when</c> skips anywhere does: the place's steps are test steps that keep the item's units
    /// under its name, and a visit of the place that never runs keeps none.
    /// </summary>
    [Fact]
    public async Task AChangedItemsPlaceItsWhenSkips_TakesTheItemsUnitsOutOfTheRunsAffectedTests()
    {
        using var temp = new TempDirectory();
        const string Tests = "            filter: 'item.tests'\n            affected: '{item.name}'\n            noTests: '{item.noTests}'\n";
        var definition = Parse(FlowWithPlace(
            "          - name: build\n            type: test\n            dependsOn: [make]\n            when: piece.kind == 'added'\n" + Tests
            + "          - name: rebuild\n            type: test\n" + Tests
            + "          - name: withdraw\n            type: test\n" + Tests));
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var again = Tested("one", "AgainTests");
        again["title"] = "The one item, done differently";
        var runner = new FakeRunner()
            .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Tested("one", "OneTests"), Tested("two", "TwoTests"))))
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = run.Read!["items"]!.ToNode()!.DeepClone(),
            }))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output:
                Concluded(new JsonArray(Piece("changed", again.DeepClone(), "the one item is done differently")), again.DeepClone(), Tested("two", "TwoTests"))));
        using var counting = new SessionSteps(runner, Token);

        using (records)
        {
            var coordinator = CoordinatorOf(definition, counting, records, harness, layout);

            // The pause asks the runner for nothing: nothing runs before it is answered.
            _ = await counting.EndedAsync(coordinator, 0);

            // Each item is made and tested on its own units, kept under its name; the first ends, and the second waits.
            _ = await GoAsync(coordinator, counting, "ask", 7);
            Assert.Equal(["one: OneTests (by rounds.items[0].build)", "two: TwoTests (by rounds.items[1].build)"], AffectedOf(harness, layout));
            _ = await GoAsync(coordinator, counting, "rounds.items[0].probe", 1);

            // The update, its check, and the make of the visit again: its place is skipped by its when.
            await AmendAsync(coordinator, counting, "do the one item differently", 3);
        }

        Assert.Equal(
            [
                ("rounds.items[2].build", "rounds.items.rebuild", nameof(FlowInstanceState.Skipped), 1, "its when read false"),
                ("rounds.items[2].withdraw", "rounds.items.withdraw", nameof(FlowInstanceState.Skipped), 1, "its when read false"),
            ],
            PlaceOf(harness.OrchestrationStore.ReadFlow(layout)!, "rounds.items[2]"));
        Assert.Equal(["two: TwoTests (by rounds.items[1].build)"], AffectedOf(harness, layout));

        // The architecture says it where it says what keeps and removes the units.
        Assert.Contains(
            "removed for a step its `when` skips, wherever that `when` is read (`FlowCoordinator.SkippedByItsWhen`: "
                + "as the step is drawn, as a retry or the session that goes on after a failure that ended the run admits it again "
                + "(`FlowCoordinator.AdmitByItsWhen`), and as a work-item place its add step's `when` skips is drawn)",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A work item an update places in a round whose items use a workflow has the use's inputs filled from the piece's
    /// item, once the item's own record is made: a with value that reads nothing of it fails the round, said with the
    /// input and the item - as one of the round's own items would - and the run ends failed over records a resume can
    /// place, never ended by the engine itself.
    /// </summary>
    [Fact]
    public async Task AnItemAnUpdatePlaces_WhoseWithReadsNothing_FailsTheRound_SayingWhy()
    {
        using var temp = new TempDirectory();
        var item = """
            name: item
            inputs:
              - name: owned
                kind: value
                required: true
            steps:
              - name: make
                type: create-agent
                agent: builder
              - name: build
                type: reason
                agent: builder
                in: make
                dependsOn: [make]
                prompt: build.md
                outputs: out.json
              - name: rebuild
                type: reason
                agent: builder
                in: make
                prompt: rebuild.md
                outputs: out.json
              - name: withdraw
                type: reason
                agent: builder
                in: make
                prompt: withdraw.md
                outputs: out.json
              - name: probe
                type: pause
                question: 'the probe'
                options: [go, stop]
                dependsOn: [build]
              - name: drop
                type: delete-agent
                of: make
                dependsOn: [probe]
            """;
        // The round's items are the item workflow, used as a step: the flow up to the items' own steps, which it holds.
        var lines = Flow.ReplaceLineEndings("\n");
        var flow = lines[..lines.IndexOf("        forEach: 'item-check.items'\n", StringComparison.Ordinal)]
            + "        forEach: 'item-check.items'\n        use: ./item/item.yml\n        with:\n          owned: 'item.ownedPaths[0]'\n";
        var definition = WorkflowResolver.Resolve(WorkflowFileParser.Parse("workflows/flow/flow.yml", flow), "flow", path => path == "flow/item/item.yml" ? item : null).Definition
            with
            {
                Amend = new FlowAmend("request", 5, null, "planning.planupdate", "check", "planning.plan.latest.scope", "rounds.items.build", "rounds.items.rebuild", "rounds.items.withdraw", null),
            };
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var owning = new JsonObject { ["name"] = "two", ["title"] = "The two item" };
        var runner = new FakeRunner()
            .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"))))
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(
                new JsonArray(Piece("added", owning, "a second work item that owns no path")),
                Item("one"),
                owning.DeepClone())));

        using (records)
        {
            var coordinator = CoordinatorOf(definition, runner, records, harness, layout);

            _ = await coordinator.RunAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            _ = await coordinator.RunAsync(Token);
            Assert.Equal("the probe", coordinator.OpenQuestions.Single().Problem);

            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("build a second item too", "amend-orchestrator-request", out var problem), problem ?? "taken");
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            var end = await coordinator.RunAsync(Token).WaitAsync(Bound, Token);

            Assert.True(FlowRunStatus.Failed == end.Status, end.Summary);

            var round = coordinator.Instances["rounds.items"];
            Assert.Equal(FlowInstanceState.Failed, round.State);
            Assert.StartsWith("expression 'with.owned' of 'rounds.items[1]': ", round.Error, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The flow of the tests whose checks are the real ones: a planning loop whose check reads the plan's latest items and
    /// scope, and rounds whose check opens each with the round before's audit's items - or the plan's, in the first - each
    /// item built by the step the amend block's whenAddScope names.
    /// </summary>
    private const string AuditedRounds = """
        name: flow
        inputs:
          - name: request
        steps:
          - name: planning
            repeat:
              until: 'check.ok'
              maxIterations: 2
            steps:
              - name: plan
                type: reason
                agent: planner
                resume: plan
                prompt: plan.md
                outputs: plan.json
              - name: check
                type: validate-plan
                items: 'plan.latest.items'
                scope: 'plan.latest.scope'
                dependsOn: [plan]
              - name: plan-update
                type: reason
                agent: planner
                resume: plan
                prompt: plan-update.md
                outputs: plan.json
          - name: rounds
            dependsOn: [planning]
            repeat:
              until: 'audit.clean'
              maxIterations: 2
            steps:
              - name: item-check
                type: validate-plan
                items: 'previous.audit.items ?? planning.plan.latest.items'
              - name: items
                dependsOn: [item-check]
                forEach: 'item-check.items'
                steps:
                  - name: build
                    type: reason
                    agent: builder
                    prompt: build.md
                    outputs: out.json
                  - name: rebuild
                    type: reason
                    agent: builder
                    prompt: rebuild.md
                    outputs: out.json
                  - name: undo
                    type: reason
                    agent: builder
                    prompt: undo.md
                    outputs: out.json
              - name: audit
                type: reason
                prompt: audit.md
                outputs: audit.json
                dependsOn: [items]
        """;

    /// <summary>A work item of the plan whole, shaped as the real plan check reads one: it owns <paramref name="owned"/> and reuses the repository's one file.</summary>
    private static JsonObject WholeItem(string name, string owned)
        => new()
        {
            ["name"] = name,
            ["title"] = $"The {name} item",
            ["instructions"] = $"Write the {name} item's code.",
            ["done"] = $"the {name} item ships",
            ["ownedPaths"] = new JsonArray(owned),
            ["forbiddenPaths"] = new JsonArray(),
            ["reuses"] = new JsonArray(new JsonObject { ["path"] = "file.txt", ["what"] = "the content" }),
            ["creates"] = new JsonArray(),
            ["replaces"] = new JsonArray(),
            ["tests"] = new JsonArray("OneTests"),
            ["noTests"] = "",
            ["classes"] = new JsonArray(),
            ["noClass"] = $"the {name} item decides nothing: it adds a file",
        };

    /// <summary>
    /// A plan update the check that opens a later round raises is checked against that round's own list - the items the
    /// check was opening it with, which the round before's audit wrote and no instance of the work-item group carries
    /// yet: a piece that changes one of them names a work item the plan had, the items it places are checked with the
    /// rest of that list, and the planner is shown each item of it among the run's work, not begun. Over the real plan
    /// checks, so a check that knew only the round the run had reached refused the piece as naming no work item the plan
    /// had, and sent the planning round again on a plan that was right (live, 2026-11-26).
    /// </summary>
    [Fact]
    public async Task AnUpdateTheCheckOfALaterRoundRaises_IsCheckedAgainstThatRoundsOwnList()
    {
        var harness = new HarnessFactory();
        using var repository = new TempDirectory();
        repository.WriteFile("file.txt", "content\n");
        await harness.InitializeHarnessAsync(repository.Path, Token);
        await harness.CommitAllAsync(repository.Path, "initial", Token);

        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", AuditedRounds) with
        {
            Amend = new FlowAmend("request", 5, null, "planning.plan-update", "check", "planning.plan.latest.scope", "rounds.items.build", "rounds.items.rebuild", "rounds.items.undo", null),
        };
        var layout = OrchestratorLayout.Of(new HarnessLayout(repository.Path, repository.Path), "r1");
        var check = new PlanCheckRunner(harness.ContextLoader, harness.Platform, new PlanValidator(harness.FileSystem, harness.PathBudget, harness.Platform));
        var checks = new List<string>();
        var audits = 0;
        string? work = null;

        // Each check is the real one, run where the run's repository is; each says what it found.
        async Task<FlowStepResult> Checked(FlowStepRun run, CancellationToken cancellationToken)
        {
            var result = await check.RunAsync(run with { Place = new FlowRunPlace(repository.Path, "r1", null, definition) }, cancellationToken);
            var output = result.Output!;

            lock (checks)
            {
                checks.Add($"{run.Instance} {(bool)output["ok"]!} [{string.Join("; ", output["problems"]!.AsArray().Select(problem => problem!.GetValue<string>()))}] {string.Join(",", output["items"]!.AsArray().Select(FlowWorkItems.NameOf))}");
            }

            return result;
        }

        // The round before's audit gives the second round two items that own one file, and then finds nothing more; the
        // update moves one of them to paths of its own, changing it under the name the audit gave it.
        var moved = WholeItem("four", "src/four/**");
        var runner = new FakeRunner()
            .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(WholeItem("one", "src/one/**"))))
            .OnAsync("check", Checked)
            .OnAsync("item-check", Checked)
            .On("audit", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Interlocked.Increment(ref audits) == 1
                ? new JsonObject { ["clean"] = false, ["items"] = new JsonArray(WholeItem("three", "src/shared/**"), WholeItem("four", "src/shared/**")) }
                : new JsonObject { ["clean"] = true, ["items"] = new JsonArray() }))
            .On("plan-update", run =>
            {
                work = FlowTemplate.Joined(run.Prompts!["prompt"]);
                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(
                    new JsonArray(Piece("changed", moved.DeepClone(), "the round's items 'three' and 'four' shared a file: 'four' moves to paths of its own")),
                    WholeItem("one", "src/one/**"),
                    moved.DeepClone()));
            });

        using var records = new FlowRunRecords(harness.FileSystem, harness.OrchestrationStore, layout, FlowRunContext.Of("r1", definition));
        var coordinator = TestAdvice.Coordinator(
            definition,
            runner,
            new RunnerFacts(),
            new ManualClock(),
            inputs: new Dictionary<string, string> { ["request"] = "build the tool" },
            records: records,
            updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout),
            workflowFile: (_, named) => named == "plan-update.md" ? "work: {update.work}" : "Do the work.");

        // Nothing in the run asks a person: each session goes on until the run is done or one is asked.
        var end = await coordinator.RunAsync(Token).WaitAsync(Bound, Token);

        for (var sessions = 1; end.Status != FlowRunStatus.Done && coordinator.OpenQuestions.Count == 0 && sessions < 5; sessions++)
        {
            end = await coordinator.RunAsync(Token).WaitAsync(Bound, Token);
        }

        Assert.True(FlowRunStatus.Done == end.Status, $"{end.Summary} | asked: {string.Join("; ", coordinator.OpenQuestions.Select(asked => $"{asked.Kind}: {asked.Problem}"))} | checks: {string.Join(" / ", checks)}");

        // The second round's check refused its own two items and raised the update; the update's check took the piece
        // that changes one of them, against the round's own list; the round, opened again, built the settled list - and
        // the planning never went round again.
        Assert.Equal(
            [
                "planning#1.check True [] one",
                "rounds#1.item-check True [] one",
                "rounds#2.item-check False [work items 'three' and 'four' both own what 'src/shared/**' and 'src/shared/**' match: no file is written by two items, so give it to one] three,four",
                "planning#1.check+2 True [] one,four",
                "rounds#2.item-check+2 True [] three,four",
            ],
            checks);
        Assert.DoesNotContain(harness.OrchestrationStore.ReadFlow(layout)!.Steps, step => step.Instance.StartsWith("planning#2", StringComparison.Ordinal));

        // The planner was shown the round the check opens among the work of the run, each of its items not begun.
        Assert.Equal("work: 'one' of rounds#1.items: ended; 'three' of the round 'rounds#2.item-check' opens: not begun; 'four' of the round 'rounds#2.item-check' opens: not begun", work);

        // The second round built the audit's item, and the one the update changed by the step its piece's kind names, in
        // the add step's place and under its name.
        var built = harness.OrchestrationStore.ReadFlow(layout)!.Steps
            .Where(step => step.Instance.StartsWith("rounds#2.items[", StringComparison.Ordinal) && step.Instance.EndsWith(".build", StringComparison.Ordinal) && step.State == nameof(FlowInstanceState.Done))
            .Select(step => $"{step.Step} {FlowWorkItems.NameOf(step.Item)} {(step.Item as JsonObject)!["ownedPaths"]![0]}")
            .Order(StringComparer.Ordinal);
        Assert.Equal(["rounds.items.build three src/shared/**", "rounds.items.rebuild four src/four/**"], built);
    }

    /// <summary>
    /// A planning loop counts its own bound from the iteration a plan update is planned in: the update a round's check
    /// raised after the plan spent every iteration its loop allows is held to that bound from where its planning
    /// begins - the iteration it reopens and the one after it - never refused by the iterations the plan spent before it;
    /// at the bound of its own count the loop asks, saying what it counted since the update, and a person's more is one
    /// more of that count. The count is the loop's own record's, so a session that takes the run up counts it alike.
    /// </summary>
    [Fact]
    public async Task APlanningLoopAPlanUpdateReopens_CountsItsBoundFromTheIterationTheUpdateIsPlannedIn()
    {
        using var temp = new TempDirectory();
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", AuditedRounds) with
        {
            Amend = new FlowAmend("request", 5, null, "planning.plan-update", "check", "planning.plan.latest.scope", "rounds.items.build", "rounds.items.rebuild", "rounds.items.undo", null),
        };
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        // The plan passes its check at the loop's second iteration, its bound; the check of the update the round's check
        // raises refuses the updated plan, and so does the iteration after - the last of the update's own count - and
        // the one a person's more gives passes.
        FlowStepResult Checked(FlowStepRun run, bool ok)
            => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = ok,
                ["problems"] = ok ? new JsonArray() : new JsonArray($"'{run.Instance}' found what does not pass"),
                ["items"] = UnionOf(run),
            });

        var runner = new FakeRunner()
            .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"))))
            .On("plan-update", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"))))
            .On("check", run => Checked(run, run.Instance is "planning#2.check" or "planning#4.check"))
            .On("item-check", run => Checked(run, run.Instance != "rounds#1.item-check"))
            .On("audit", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["clean"] = true, ["items"] = new JsonArray() }));

        FlowQuestion asked;

        using (records)
        {
            var coordinator = CoordinatorOf(definition, runner, records, harness, layout);
            var paused = await coordinator.RunAsync(Token).WaitAsync(Bound, Token);

            Assert.True(FlowRunStatus.Paused == paused.Status, paused.Summary);
            asked = coordinator.OpenQuestions.Single();
        }

        // The update reopened the loop's second iteration and drew a third: two of its own count, the bound the loop
        // says - and only then was a person asked.
        Assert.Equal(("loopBound", "planning"), (asked.Kind, asked.Instance));
        Assert.Equal("'planning' has run 2 iterations since plan update u1 was planned in it and its until still reads false; at most 2 are allowed (maxIterations)", asked.Problem);
        Assert.Equal(
            ["planning#1.check", "planning#2.check", "planning#2.check+2", "planning#3.check"],
            runner.Started.Where(started => started.EndsWith(".check", StringComparison.Ordinal) || started.Contains(".check+", StringComparison.Ordinal)).Where(started => started.StartsWith("planning", StringComparison.Ordinal)));
        Assert.Equal(new FlowLoopCount("u1", 1, 0), harness.OrchestrationStore.ReadFlow(layout)!.Steps.Single(step => step.Instance == "planning").Counted);

        // A session that takes the run up counts the loop as the one before did: the person's more is one more of the
        // update's count, and the plan it draws passes.
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var resumed = CoordinatorOf(definition, runner, again, harness, layout, ResumeOf(harness, layout, definition));

            Assert.True(resumed.TryAnswer(asked.Id, "more", null, out var refused), refused);
            var end = await resumed.RunAsync(Token).WaitAsync(Bound, Token);

            Assert.True(FlowRunStatus.Done == end.Status, $"{end.Summary} | asked: {string.Join("; ", resumed.OpenQuestions.Select(open => open.Problem))}");
        }

        Assert.Contains("planning#4.check", runner.Started);
        Assert.DoesNotContain(runner.Started, started => started.StartsWith("planning#5", StringComparison.Ordinal));
        Assert.Equal(FlowUpdateStates.Done, UpdatesOf(harness, layout).Updates.Single().State);
    }
}
