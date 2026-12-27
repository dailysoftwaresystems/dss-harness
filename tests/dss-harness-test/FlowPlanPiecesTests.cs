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
    private sealed class FakeRunner : IFlowStepRunner, IHoldsStepStarts, IKeepsStarts
    {
        private readonly Dictionary<string, Func<FlowStepRun, FlowStepResult>> _scripts = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Func<FlowStepRun, Task<FlowStepResult>>> _slow = new(StringComparer.Ordinal);
        private readonly Dictionary<string, StepStarts.Gate<FlowStepResult>> _gates = new(StringComparer.Ordinal);
        private readonly StepStarts _starts = new();

        /// <summary>Every instance asked, in the order the coordinator started it.</summary>
        public List<string> Started { get; } = [];

        /// <inheritdoc/>
        System.Collections.IList IKeepsStarts.Started => Started;

        private readonly Dictionary<string, FlowStepRun> _asked = new(StringComparer.Ordinal);

        /// <summary>What <paramref name="instance"/> was last asked with: the step as it ran.</summary>
        public FlowStepRun Asked(string instance) => _asked[instance];

        /// <summary>Waits until the coordinator has asked for <paramref name="instance"/> once, failing as soon as the session it waits in ended without it (<see cref="StepStarts"/>).</summary>
        public RunWait<string> StartedAsync(string instance)
            => _starts.WaitAsync(instance);

        /// <inheritdoc/>
        public StepStarts Starts => _starts;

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
        public StepStarts.Gate<FlowStepResult> Hold(string step)
        {
            var gate = new StepStarts.Gate<FlowStepResult>(_starts);
            _gates[step] = gate;
            return gate;
        }

        /// <summary>Holds the first run of <paramref name="step"/> open until the test completes it, deaf to every cancellation - a runner that outlives its stop; the runs after it answer at once.</summary>
        public StepStarts.Gate<FlowStepResult> HoldPastItsStop(string step)
        {
            var gate = new StepStarts.Gate<FlowStepResult>(_starts);
            var runs = 0;
            _slow[step] = _ => Interlocked.Increment(ref runs) == 1 ? gate.Hand() : Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            return gate;
        }

        /// <inheritdoc/>
        public async Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
        {
            Started.Add(run.Spelling);
            _asked[run.Spelling] = run;
            var script = _scripts.GetValueOrDefault(run.Step.Name);
            var withToken = _withToken.GetValueOrDefault(run.Step.Name);
            var slow = _slow.GetValueOrDefault(run.Step.Name);
            var gate = _gates.GetValueOrDefault(run.Step.Name);

            _starts.Made(run.Spelling);

            if (script is not null)
            {
                return script(run);
            }

            if (withToken is not null)
            {
                return await withToken(run, cancellationToken).ConfigureAwait(false);
            }

            if (slow is not null)
            {
                return await slow(run).ConfigureAwait(false);
            }

            if (gate is not null)
            {
                return await gate.Hand(cancellationToken).ConfigureAwait(false);
            }

            return FlowStepResult.Ended(passed: true, HarnessExit.Success);
        }

        /// <summary>How a handoff turn's answer is read: its record holding the agent's account, unless a test changes it.</summary>
        public Func<FlowStepRun, Task<string?>> Handoff { get; set; } = _ => Task.FromResult<string?>("what I did, what is left, what I was in the middle of");

        /// <inheritdoc/>
        public Task<string?> HandoffAsync(FlowStepRun run, CancellationToken cancellationToken)
            => Handoff(run);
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
        => harness.OrchestrationStore.ReadSpeltUpdates(layout)!;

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
            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            _ = await coordinator.EndsAsync(Token);
            var firstProbe = coordinator.OpenQuestions.Single().Id;
            Assert.Equal("added||", coordinator.OpenQuestions.Single().Problem);

            // The amendment, between two sessions: the update is planned whole - the planner concludes a second work
            // item, the check it sends the run back to runs again, and once that scope rests the plan stands.
            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("build the parser too", "amend-orchestrator-request", out var problem), problem ?? "taken");
            Assert.True(coordinator.TryAnswer(firstProbe, "go", null, out _));

            _ = await coordinator.EndsAsync(Token);

            // The new item's probe asks with the piece it carries, and answering it ends the run.
            Assert.Equal("added|the parser is a second work item|", coordinator.OpenQuestions.Single().Problem);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            var end = await coordinator.EndsAsync(Token);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);

            var update = UpdatesOf(harness, layout).Updates.Single();
            Assert.Equal(FlowUpdateStates.Done, update.State);
            var piece = update.ThePieces.Single();
            Assert.Equal(("added", "two", "rounds.items[1]", "rounds.items[1].build"), (piece.Kind, piece.ItemName(), piece.Placed, piece.CarriedBy));

            var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);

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
            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            _ = await coordinator.EndsAsync(Token);
            var firstProbe = coordinator.OpenQuestions.Single().Id;

            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("the two item is different", "amend-orchestrator-request", out var problem), problem ?? "taken");
            Assert.True(coordinator.TryAnswer(firstProbe, "go", null, out _));
            _ = await coordinator.EndsAsync(Token);

            var update = UpdatesOf(harness, layout).Updates.Single();
            Assert.Equal(FlowUpdateStates.Done, update.State);
            var piece = update.ThePieces.Single();
            Assert.Equal(("changed", "two", "rounds.items[1]", "rounds.items[1].build"), (piece.Kind, piece.ItemName(), piece.Placed, piece.CarriedBy));

            // The waiting instance was given the piece's item in the place of its own, and its build is the step the
            // whenChangeScope key names, under the add step's name; the alternative that does not carry it is Skipped
            // in its instance, saying why.
            var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
            Assert.Equal("rounds.items.rebuild", steps["rounds.items[1].build"].Step);
            Assert.Equal((nameof(FlowInstanceState.Skipped), "not this work item's: it is 'changed', and 'rebuild' carries it"), (steps["rounds.items[1].withdraw"].State, steps["rounds.items[1].withdraw"].SkippedBecause));
            Assert.DoesNotContain("rounds.items[1].rebuild", steps.Keys, StringComparer.Ordinal);

            // The changed item's probe reads the piece, and answering it ends the run.
            Assert.Equal("changed|the two item is done differently|", coordinator.OpenQuestions.Single().Problem);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            var end = await coordinator.EndsAsync(Token);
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
                _ = await coordinator.EndsAsync(Token);
                Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
                _ = await coordinator.EndsAsync(Token);
                var firstProbe = coordinator.OpenQuestions.Single().Id;
                Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("leave the second item out", "amend-orchestrator-request", out var problem), problem ?? "taken");
                Assert.True(coordinator.TryAnswer(firstProbe, "go", null, out _));
                _ = await coordinator.EndsAsync(Token);
                Assert.True(crashing.Ended, $"the process never ended at write {point}: {string.Join(",", points)}");
            }

            points.Add(crashedAt!);

            try
            {
                var (_, _, again) = Records("r1", temp.Path, definition);

                using (again)
                {
                    var resumed = CoordinatorOf(definition, runner, again, harness, layout, ResumeOf(harness, layout, definition));
                    var end = await resumed.EndsAsync(Token);

                    if (kind == "changed")
                    {
                        Assert.Equal("changed|the two item is done differently|", resumed.OpenQuestions.Single().Problem);
                        Assert.True(resumed.TryAnswer(resumed.OpenQuestions.Single().Id, "go", null, out _));
                        end = await resumed.EndsAsync(Token);
                    }

                    Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
                }

                var update = UpdatesOf(harness, layout).Updates.Single();
                Assert.Equal(FlowUpdateStates.Done, update.State);
                var piece = update.ThePieces.Single();
                Assert.Equal(kind == "removed" ? ("removed", "rounds.items[1]", "withdrawn before it began") : ("changed", "rounds.items[1]", "done"), (piece.Kind, piece.Placed, piece.Ended));
                var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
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
    /// A process that ends at any write of a round's failure over the piece of an update leaves nothing that failure took to run: a handler
    /// raised in another item before it, which the hold of the update still held, never starts, and the round ends failed with why, wherever
    /// the process ended once the update's plan stood. Red where the round's own record says it failed before the records say what that took:
    /// the session that takes the run up reads the handler as raised since, and runs it.
    /// </summary>
    /// <param name="refused">Whether a cap on the run's instances refuses the piece's item, rather than an input of the workflow the items use reading nothing of it.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AProcessThatEndsAtAnyWriteOfARoundsFailureOverAPiece_LeavesNothingItTookToRun(bool refused)
    {
        const string Built = """
            - name: build
              type: orient
            - name: rebuild
              type: orient
            - name: withdraw
              type: orient
            - name: verify
              type: orient
            - name: heal
              type: orient
              on: {step: verify, outcome: failure}
            """;
        var lines = Flow.ReplaceLineEndings("\n");
        var opened = lines[..lines.IndexOf("        forEach: 'item-check.items'\n", StringComparison.Ordinal)] + "        onFailure: continue\n        forEach: 'item-check.items'\n";
        var built = Built.ReplaceLineEndings("\n");
        var text = refused
            ? $"{opened}        steps:\n          {built.Replace("\n", "\n          ", StringComparison.Ordinal)}\n"
            : $"{opened}        use: ./item/item.yml\n        with:\n          owned: 'item.ownedPaths[0]'\n";
        var item = $"name: item\ninputs:\n  - name: owned\n    kind: value\n    required: true\nsteps:\n  {built.Replace("\n", "\n  ", StringComparison.Ordinal)}\n";

        // As the plan stands the run holds fifteen instances, and one more work item brings six.
        var definition = WorkflowResolver.Resolve(WorkflowFileParser.Parse("workflows/flow/flow.yml", text), "flow", path => path == "flow/item/item.yml" ? item : null).Definition with
        {
            Amend = Parse().Amend,
            MaxInstances = refused ? 18 : 1000,
        };
        var why = refused ? "one more work item of 'rounds.items' would bring this run to " : "expression 'with.owned' of 'rounds.items[1]': ";
        var owning = new JsonObject { ["name"] = "two", ["title"] = "The two item" };
        var points = new List<string>();
        var failed = new List<string>();

        for (var point = 0; points.LastOrDefault() != "done"; point++)
        {
            using var temp = new TempDirectory();
            var (harness, layout, records) = Records("r1", temp.Path, definition);
            HandlerRaised raised = null!;
            var runner = new FakeRunner();
            _ = runner
                .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"))))
                .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
                {
                    ["ok"] = true,
                    ["problems"] = new JsonArray(),
                    ["items"] = UnionOf(run),
                }))
                .OnAsync("verify", async (_, over) =>
                {
                    await runner.StartedAsync("planning.planupdate").WaitAsync(over);
                    return FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it broke");
                })
                .OnAsync("planupdate", async (_, over) =>
                {
                    await raised.Seen.WaitAsync(over);
                    return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(new JsonArray(Piece("added", owning.DeepClone(), "a second work item")), Item("one"), owning.DeepClone()));
                });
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

            FlowCoordinator Made(IFlowRecords over, FlowResumeState? resume = null)
                => TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), inputs: resume is null ? new Dictionary<string, string> { ["request"] = "build the tool" } : null, records: raised = new HandlerRaised(runner.Starts, over, "rounds.items[0].heal"), updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout), resume: resume);

            using (records)
            {
                var coordinator = Made(crashing);
                _ = await coordinator.EndsAsync(Token);
                Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
                var session = coordinator.RunAsync(Token);
                await runner.StartedAsync("rounds.items[0].verify");
                Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("build a second item too")));
                _ = await coordinator.Ends(session);
                Assert.True(crashing.Ended, $"the process never ended at write {point}: {string.Join(",", points)}");
            }

            points.Add(crashedAt!);

            try
            {
                var (_, _, again) = Records("r1", temp.Path, definition);

                using (again)
                {
                    var resumed = Made(again, ResumeOf(harness, layout, definition));
                    var end = await resumed.EndsAsync(Token);
                    Assert.True(FlowRunStatus.Done == end.Status, end.Summary);

                    var round = resumed.Instances["rounds.items"];
                    Assert.Equal(FlowInstanceState.Failed, round.State);
                    Assert.StartsWith(why, round.Error, StringComparison.Ordinal);
                    var heal = resumed.Instances["rounds.items[0].heal"];
                    Assert.Equal((FlowInstanceState.NotRun, (FlowNotRunCause?)FlowNotRunCause.GroupFailed), (heal.State, heal.NotRunCause));
                }

                Assert.DoesNotContain("rounds.items[0].heal", runner.Started);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                failed.Add($"write {point} ({crashedAt}): {ex.Message}");
            }
        }

        Assert.True(failed.Count == 0, string.Join(Environment.NewLine, failed) + " | " + string.Join(",", points));
        Assert.Contains("state", points);
    }

    /// <summary>The run's records, which tell once a change of the run holds <paramref name="handler"/>.</summary>
    /// <param name="starts">The starts of the run's runner.</param>
    /// <param name="inner">The run's records.</param>
    /// <param name="handler">The handler.</param>
    private sealed class HandlerRaised(StepStarts starts, IFlowRecords inner, string handler) : RecordsOver(inner)
    {
        private readonly TaskCompletionSource _seen = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>That a change held it.</summary>
        public RunWait<bool> Seen => starts.Until(_seen.Task, $"no change of the run held '{handler}'");

        /// <inheritdoc/>
        public override void Write(FlowChangeKind kind, FlowSnapshot snapshot, string? instance = null, string? from = null, string? to = null, int? attempt = null, string? detail = null)
        {
            base.Write(kind, snapshot, instance, from, to, attempt, detail);

            if (snapshot.Said().Steps.Any(step => step.Instance == handler))
            {
                _ = _seen.TrySetResult();
            }
        }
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

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            _ = await coordinator.EndsAsync(Token);
            var firstProbe = coordinator.OpenQuestions.Single().Id;

            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("leave the second item out", "amend-orchestrator-request", out var problem), problem ?? "taken");
            Assert.True(coordinator.TryAnswer(firstProbe, "go", null, out _));

            var end = await coordinator.EndsAsync(Token);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);

            var update = UpdatesOf(harness, layout).Updates.Single();
            var piece = update.ThePieces.Single();
            Assert.Equal(("removed", "rounds.items[1]", "withdrawn before it began"), (piece.Kind, piece.Placed, piece.Ended));

            var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
            Assert.Equal(nameof(FlowInstanceState.Skipped), steps["rounds.items[1]"].State);
            Assert.Equal("withdrawn by update u1 before it began", steps["rounds.items[1]"].SkippedBecause);
        }
    }

    /// <summary>
    /// A waiting instance withdrawn as a failure ends the run is over, though that failure left its steps NotRun first: the session
    /// that takes the run up draws nothing in it, its group ends, and so does the run. Red where those steps are waited for: no
    /// session ever does them, and each ends failed over a group that never ends.
    /// </summary>
    [Fact]
    public async Task AWaitingInstanceWithdrawnAsAFailureEndsTheRun_IsOver_AndItsGroupEndsInTheNextSession()
    {
        using var temp = new TempDirectory();
        const string Built = "          - name: build\n            type: reason\n";
        Assert.Contains(Built, Flow, StringComparison.Ordinal);
        var parsed = Parse(Flow.Replace(Built, Built + "            onFailure: stop\n", StringComparison.Ordinal));

        // No then: the plan stands as the planning step ends, in the session the failure is ending.
        // Two agents open at a time, so the third item waits; both builds and the planning step at work together.
        var definition = parsed with { Amend = parsed.Amend! with { Then = null }, MaxReasoningAgents = 3, MaxOpenAgents = 2 };
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var builds = 0;
        var runner = Planning(null).On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"), Item("two"), Item("three"))));
        var built = new StepStarts.Gate<FlowStepResult>(runner.Starts, inline: true);
        var held = new StepStarts.Gate<FlowStepResult>(runner.Starts, inline: true);
        var planned = new StepStarts.Gate<FlowStepResult>(runner.Starts, inline: true);
        _ = runner
            .OnAsync("build", (run, token) => Interlocked.Increment(ref builds) > 2 ? Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success))
                : run.Spelling == "rounds.items[0].build" ? built.Hand(token) : held.Hand(token))
            .OnAsync("planupdate", (_, token) => planned.Hand(token));
        using var counting = new SessionSteps(runner, Token);

        using (records)
        {
            var coordinator = CoordinatorOf(definition, counting, records, harness, layout);
            _ = await counting.EndedAsync(coordinator, 0);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out var refused), refused);
            counting.WorkIs(8);
            var session = coordinator.RunAsync(counting.Token);
            await runner.StartedAsync("rounds.items[0].build").WaitAsync(counting.Token);
            await runner.StartedAsync("rounds.items[1].build").WaitAsync(counting.Token);
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.Weighed(coordinator.OfferAmendmentAsync("leave the third item out")).WaitAsync(counting.Token)).How);
            await runner.StartedAsync("planning.planupdate").WaitAsync(counting.Token);

            // The failure leaves the waiting item's steps NotRun, and the update withdraws it after.
            built.SetResult(FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "the one item did not build"));
            await coordinator.SettledAsync(counting);
            held.SetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            planned.SetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(new JsonArray(Piece("removed", Item("three"), "the third item is withdrawn")), Item("one"), Item("two"))));
            var end = await counting.Ended(session);
            Assert.True(FlowRunStatus.Failed == end.Status, end.Summary);
            Assert.Equal(
                (FlowInstanceState.Skipped, FlowNotRunCause.RunEnded),
                (coordinator.Instances["rounds.items[2]"].State, coordinator.Instances["rounds.items[2].make"].NotRunCause));
        }

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var resumed = CoordinatorOf(definition, runner, again, harness, layout, ResumeOf(harness, layout, definition));
            var end = await resumed.EndsAsync(Token);

            while (end.Status == FlowRunStatus.Paused)
            {
                foreach (var question in resumed.OpenQuestions.ToList())
                {
                    Assert.True(resumed.TryAnswer(question.Id, "go", null, out var refused), refused);
                }

                end = await resumed.EndsAsync(Token);
            }

            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
            Assert.Equal(
                (FlowInstanceState.Done, FlowInstanceState.Skipped, FlowInstanceState.NotRun),
                (resumed.Instances["rounds.items"].State, resumed.Instances["rounds.items[2]"].State, resumed.Instances["rounds.items[2].make"].State));
        }
    }

    /// <summary>
    /// A work item that ends without beginning leaves the items the holds of a fix are kept against, as one that began
    /// does: 1 and 6 waiting instances withdrawn by an update leave none of them kept once the run ends, so a hold put after
    /// is never asked of an item that can no longer wait. Red where an item ended Skipped is kept among them (the index
    /// then holds each withdrawn item for the rest of the run).
    /// </summary>
    /// <param name="withdrawn">How many waiting instances the update withdraws.</param>
    [Theory]
    [InlineData(1)]
    [InlineData(6)]
    public async Task AWorkItemWithdrawnBeforeItBegan_LeavesTheItemsTheHoldsOfAFixAreKeptAgainst(int withdrawn)
    {
        using var temp = new TempDirectory();
        var definition = OneAgentAtATime();
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var others = Enumerable.Range(0, withdrawn).Select(at => Item($"two{at.ToString(System.Globalization.CultureInfo.InvariantCulture)}")).ToList();
        var runner = new FakeRunner()
            .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(new JsonNode?[] { Item("one") }.Concat(others).ToArray())))
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = run.Read!["items"]!.ToNode()!.DeepClone(),
            }))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(
                new JsonArray(others.Select(other => (JsonNode?)Piece("removed", other.DeepClone(), "the item is withdrawn")).ToArray()),
                Item("one"))));

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            _ = await coordinator.EndsAsync(Token);
            var firstProbe = coordinator.OpenQuestions.Single().Id;

            // Before the update every waiting item is among those kept: the one under way began and left them.
            Assert.Equal(withdrawn, coordinator.ItemsKeptForFixes);
            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("leave the other items out", "amend-orchestrator-request", out var problem), problem ?? "taken");
            Assert.True(coordinator.TryAnswer(firstProbe, "go", null, out _));

            var end = await coordinator.EndsAsync(Token);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);

            var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
            Assert.Equal(
                Enumerable.Repeat((nameof(FlowInstanceState.Skipped), (string?)"withdrawn by update u1 before it began"), withdrawn),
                Enumerable.Range(1, withdrawn).Select(at => (steps[$"rounds.items[{at.ToString(System.Globalization.CultureInfo.InvariantCulture)}]"].State, steps[$"rounds.items[{at.ToString(System.Globalization.CultureInfo.InvariantCulture)}]"].SkippedBecause)));
            Assert.Equal(0, coordinator.ItemsKeptForFixes);
        }
    }

    /// <summary>
    /// A work item whose instance a pause left where it stood has not ended - it goes on at the resume - so it stays among
    /// the items the holds of a fix are kept against, as it waited before the pause: three items waiting for the run's one
    /// open agent while the first is built, the session paused with every step it runs stopped, each item's instance stands
    /// open, as a group stands over whatever stopped its members, and all three are kept still. Red where a pause lets go of
    /// an item it left (the index then lets each go, and a hold put as the run goes on never meets it); that a group
    /// stopped where it stood has not ended either is the one rule's own row
    /// (<see cref="FlowCoordinatorTests.AWorkItemsInstance_HasEndedOnceItIsNoLongerLeft_NeverWhereAPauseOrAStopLeftItToRunAgain"/>).
    /// </summary>
    [Fact]
    public async Task AWaitingWorkItemAPauseStopped_StaysAmongTheItemsTheHoldsOfAFixAreKeptAgainst()
    {
        using var temp = new TempDirectory();
        var definition = OneAgentAtATime();
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner()
            .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"), Item("two"), Item("three"), Item("four"))))
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = run.Read!["items"]!.ToNode()!.DeepClone(),
            }));
        _ = runner.Hold("build");

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new JumpingClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records);

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("rounds.items[0].build");
            coordinator.RequestPause("interrupt", all: true);
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);

            var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
            Assert.Equal(
                [(nameof(FlowInstanceState.Running), (string?)null), (nameof(FlowInstanceState.Running), null), (nameof(FlowInstanceState.Running), null)],
                new[] { "rounds.items[1]", "rounds.items[2]", "rounds.items[3]" }.Select(item => (steps[item].State, steps[item].EndedFor)));

            // The first item began and left them; the three behind it, stopped to run again, are kept still.
            Assert.Equal(3, coordinator.ItemsKeptForFixes);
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
            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            _ = await coordinator.EndsAsync(Token);
            var firstProbe = coordinator.OpenQuestions.Single().Id;

            // The amendment, between two sessions: the update is planned whole, and its changed piece finds the
            // instance begun - the instance is brought to rest, nothing more started in it, and visited again in its
            // place, with its agent, of the piece's kind.
            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("the one item is different", "amend-orchestrator-request", out var problem), problem ?? "taken");
            Assert.True(coordinator.TryAnswer(firstProbe, "go", null, out _));
            _ = await coordinator.EndsAsync(Token);

            // The visited-again instance's probe reads the piece and the engine's account of the work it starts from.
            var asked = coordinator.OpenQuestions.Single();
            Assert.Equal(VisitedAgainProbe, asked.Problem);

            Assert.True(coordinator.TryAnswer(asked.Id, "go", null, out _));
            var end = await coordinator.EndsAsync(Token);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);

            var update = UpdatesOf(harness, layout).Updates.Single();
            var piece = update.ThePieces.Single();
            Assert.Equal(("changed", "rounds.items[0]", "rounds.items[1].build"), (piece.Kind, piece.Placed, piece.CarriedBy));

            var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);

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
    /// One more work item of the round is asked of the cap on the run's instances whole, whether a piece adds it or changes one
    /// that has begun, which is visited again: past the cap none is made, the piece's entry says its work was never carried
    /// out and why, and the round fails with the same refusal.
    /// </summary>
    /// <param name="kind">What the piece does.</param>
    /// <param name="placed">The instance the piece's entry names: the one it brought to rest, or none.</param>
    [Theory]
    [InlineData("added", null)]
    [InlineData("changed", "rounds.items[0]")]
    public async Task OneMoreWorkItemPastTheInstanceCap_IsNotMade_AndItsPieceAndItsRoundSayWhy(string kind, string? placed)
    {
        using var temp = new TempDirectory();
        var definition = Parse() with { MaxInstances = 18 };
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var piece = Item(kind == "added" ? "two" : "one");
        piece["title"] = "The piece's item";

        var runner = new FakeRunner()
            .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"))))
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: kind == "added"
                ? Concluded(new JsonArray(Piece(kind, piece.DeepClone(), "the parser is a second work item")), Item("one"), piece)
                : Concluded(new JsonArray(Piece(kind, piece.DeepClone(), "the one item is done differently")), piece)));

        using (records)
        {
            var coordinator = CoordinatorOf(definition, runner, records, harness, layout);

            // To the first item's probe: the run holds at least thirteen instances, and one more work item brings seven.
            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            _ = await coordinator.EndsAsync(Token);
            var probe = coordinator.OpenQuestions.Single().Id;

            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("another plan", "amend-orchestrator-request", out var problem), problem ?? "taken");
            Assert.True(coordinator.TryAnswer(probe, "go", null, out _));
            _ = await coordinator.EndsAsync(Token);

            var round = coordinator.Instances["rounds.items"];
            Assert.Equal((FlowInstanceState.Failed, HarnessExit.Refused), (round.State, round.Exit));
            Assert.Matches(
                @"^one more work item of 'rounds\.items' would bring this run to [0-9]+ step instances, and at most 18 are allowed \(maxInstances\)\. A step instance is one run of a step: one for each work item, each iteration and each visit\. Raise maxInstances, or lower a loop's bounds$",
                round.Error);
            Assert.DoesNotContain("rounds.items[1]", coordinator.Instances.Keys, StringComparer.Ordinal);

            var entry = UpdatesOf(harness, layout).Updates.Single().ThePieces.Single();
            Assert.Equal((kind, placed, null, $"never carried out: {round.Error}"), (entry.Kind, entry.Placed, entry.Again, entry.Ended));
        }
    }

    /// <summary>
    /// A round a cap refused one more work item of fails by itself - no item of it failed - while another item is still at
    /// work: the session ends there, and the one that takes the run up from its records ends the round failed with the
    /// refusal once that item has ended, as the session that refused it would have - never done, which would carry the run
    /// on past a piece never carried out. The round's own record says it (<see cref="FlowStepRecord.Failing"/>): no item's
    /// record holds the failure, and the piece is never placed again. Red where the refusal is kept in memory alone.
    /// </summary>
    /// <param name="kind">What the piece does.</param>
    /// <param name="placed">The instance the piece's entry names: the one it brought to rest, or none.</param>
    [Theory]
    [InlineData("added", null)]
    [InlineData("changed", "rounds.items[0]")]
    public async Task ARoundACapRefusedAWorkItemOf_EndsFailedWithTheRefusal_InTheSessionThatTakesTheRunUp(string kind, string? placed)
    {
        using var temp = new TempDirectory();

        // Two items at their probes, the update planned and checked: twenty-one instances, and one more work item brings
        // seven; the drops the failing round leaves never run leave the run within the cap.
        var definition = Parse() with { MaxInstances = 25 };
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var piece = Item(kind == "added" ? "three" : "one");
        piece["title"] = "The piece's item";

        var runner = new FakeRunner()
            .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"), Item("two"))))
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = UnionOf(run),
            }))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: kind == "added"
                ? Concluded(new JsonArray(Piece(kind, piece.DeepClone(), "the registry is a third work item")), Item("one"), Item("two"), piece)
                : Concluded(new JsonArray(Piece(kind, piece.DeepClone(), "the one item is done differently")), piece, Item("two"))));

        string error;

        using (records)
        {
            var coordinator = CoordinatorOf(definition, runner, records, harness, layout);

            // To both items' probes; the update is planned while they wait, and its piece is refused at the cap.
            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            _ = await coordinator.EndsAsync(Token);
            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("another plan", "amend-orchestrator-request", out var problem), problem ?? "taken");
            _ = await coordinator.EndsAsync(Token);

            var round = coordinator.Instances["rounds.items"];
            Assert.Equal((FlowInstanceState.Running, HarnessExit.Refused), (round.State, round.Failing?.Exit));
            error = round.Failing!.Value.Error!;
            Assert.Matches(
                @"^one more work item of 'rounds\.items' would bring this run to [0-9]+ step instances, and at most 25 are allowed \(maxInstances\)\. A step instance is one run of a step: one for each work item, each iteration and each visit\. Raise maxInstances, or lower a loop's bounds$",
                error);
            Assert.Equal(FlowInstanceState.Paused, coordinator.Instances["rounds.items[1].probe"].State);
        }

        // The round's own record says what failed it; no item's does.
        var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
        Assert.Equal(new FlowGroupFailing(HarnessExit.Refused, error), steps["rounds.items"].Failing);
        Assert.DoesNotContain(steps.Values, step => step.Failure == FlowStepRecord.NameOf(FlowFailure.TakenByGroup));

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            // What is at work waits on its probes' questions - the first item's too, where the piece brought it to rest none -
            // and nothing else of the run can go on: the session that takes the run up is begun by the answers, for one begun
            // beside the questions alone is refused.
            var resumed = CoordinatorOf(definition, runner, again, harness, layout, ResumeOf(harness, layout, definition));
            Assert.Equal(
                placed is null ? new[] { "rounds.items[0].probe", "rounds.items[1].probe" } : ["rounds.items[1].probe"],
                resumed.OpenQuestions.Select(asked => asked.AskedBy(resumed)).Order(StringComparer.Ordinal));

            foreach (var probe in resumed.OpenQuestions.ToList())
            {
                Assert.True(resumed.TryAnswer(probe.Id, "go", null, out var refused), refused);
            }

            var end = await resumed.EndsAsync(Token);
            Assert.True(FlowRunStatus.Failed == end.Status, end.Summary);

            var round = resumed.Instances["rounds.items"];
            Assert.Equal((FlowInstanceState.Failed, HarnessExit.Refused, error), (round.State, round.Exit, round.Error));

            // The item at work ran to its end; what the failing round left undrawn stays never run.
            Assert.Equal(
                (FlowInstanceState.Done, FlowInstanceState.NotRun, FlowNotRunCause.GroupFailed),
                (resumed.Instances["rounds.items[1].probe"].State, resumed.Instances["rounds.items[1].drop"].State, resumed.Instances["rounds.items[1].drop"].NotRunCause));
            Assert.DoesNotContain("rounds.items[2]", resumed.Instances.Keys, StringComparer.Ordinal);
        }

        var entry = UpdatesOf(harness, layout).Updates.Single().ThePieces.Single();
        Assert.Equal((kind, placed, $"never carried out: {error}"), (entry.Kind, entry.Placed, entry.Ended));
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
            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("planning.plan");

            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("add the registry too")));

            // The first plan ends with two items, and the update is planned whole: its piece - a third item, which
            // the plan's own list does not read - is owed to the round that has not opened.
            plan.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"), Item("two"))));
            await coordinator.Ends(session);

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
                end = await coordinator.EndsAsync(Token);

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

            var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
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

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            _ = await coordinator.EndsAsync(Token);
            var firstProbe = coordinator.OpenQuestions.Single().Id;

            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("the one item is different", "amend-orchestrator-request", out var problem), problem ?? "taken");
            Assert.True(coordinator.TryAnswer(firstProbe, "go", "keep <List<T>> & the 'café'", out var refused), refused);
            _ = await coordinator.EndsAsync(Token);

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
    private static FlowCoordinator CoordinatorOf(WorkflowDefinition definition, IFlowStepRunner runner, IFlowRecords records, HarnessFactory harness, OrchestratorLayout layout, FlowResumeState? resume = null, TimeProvider? clock = null, Func<Func<Task<FlowAdvice>>, Task<FlowAdvice>>? startAsking = null, Action<FlowSnapshot>? taken = null)
        => TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock ?? new JumpingClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, resume: resume, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout), startAsking: startAsking, taken: taken);

    /// <summary>
    /// Opens <paramref name="hand"/> once <paramref name="run"/> itself has taken the end of each of <paramref name="steps"/>, asked as it
    /// takes each change: a step whose runner has answered has not ended in the run yet, and what is let go on that answer may end before it.
    /// </summary>
    private static void OpensOnceEnded(StepStarts.Gate hand, FlowCoordinator? run, IEnumerable<string> steps)
        => _ = DssHarness.Core.Work.Uncounted(() => run is not null && !hand.IsOpen && steps.All(step => run.Instances.GetValueOrDefault(step)?.State == FlowInstanceState.Done) && hand.TrySetResult());

    /// <summary>The run as its records stand on disk, for a coordinator that takes it up.</summary>
    private static FlowResumeState ResumeOf(HarnessFactory harness, OrchestratorLayout layout, WorkflowDefinition definition)
        => new FlowResume(harness.OrchestrationStore, layout, harness.FileSystem).Load(definition, harness.OrchestrationStore.ReadDefinition(layout)!);

    /// <summary>Waits, within the test's bound, until the run's records on disk hold what <paramref name="holds"/> looks for.</summary>
    private static async Task<FlowFile> UntilAsync(HarnessFactory harness, OrchestratorLayout layout, Func<FlowFile, bool> holds)
    {
        using var bound = CancellationTokenSource.CreateLinkedTokenSource(Token);
        bound.CancelAfter(Bound);

        while (true)
        {
            if (harness.OrchestrationStore.ReadSpeltFlow(layout) is { } flow && holds(flow))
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

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            // The amendment reaches the session while the item's build is in flight: the build is ended in order, and
            // the instance is visited again, whose probe the session ends paused on.
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("rounds.items[0].build");
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.Weighed(coordinator.OfferAmendmentAsync("the one item is different"))).How);
            _ = await coordinator.Ends(session);

            var asked = coordinator.OpenQuestions.Single();
            Assert.Equal("rounds.items[1].probe", asked.AskedBy(coordinator));

            // Anything that ran the ended build again would find it answering at once now.
            build.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            Assert.True(coordinator.TryAnswer(asked.Id, "go", null, out _));
            var end = await coordinator.EndsAsync(Token);

            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
            Assert.Equal(["rounds.items[0].build"], runner.Started.Where(started => started.StartsWith("rounds.items[0].", StringComparison.Ordinal) && started != "rounds.items[0].make"));

            var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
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
            var facts = FlowStatus.Facts(harness.OrchestrationStore.ReadFlow(layout)!.PlacedIn(definition), harness.OrchestrationStore.ReadFlowQuestions(layout), harness.OrchestrationStore.ReadFlowUpdates(layout), new FlowEngineState(FlowEngineState.None, null, []), DateTimeOffset.UtcNow);
            Assert.Equal(StaysEndedLeft, facts.First(fact => fact.StartsWith("left", StringComparison.Ordinal)));
            var done = steps.Values.Count(step => step.State == nameof(FlowInstanceState.Done));
            Assert.Equal(22, steps.Count);
            Assert.Equal($"done      {done} step instances done, {20 - done} skipped, 2 ended for a plan update; 0.00 USD, 0 tokens spent", facts.First(fact => fact.StartsWith("done", StringComparison.Ordinal)));
        }
    }

    /// <summary>
    /// A told piece that names work a plan update ended says so: nothing goes on under that id, so no later step is promised
    /// to read it - for the work item's own instance, for the step in it that was stopped and for one in it that had ended
    /// done before it alike. One is in the instance visited again in its place, whose steps read what is told of their work as
    /// any step does: of a step of it that had ended meanwhile, and of that instance, left while its question waits. Red where
    /// work over for an update is said to be one a step may start or go on in.
    /// </summary>
    [Fact]
    public async Task AToldPieceNamingWorkAnUpdateEnded_IsRecordedWithNoLaterReaderPromised_AndOneNamingWorkVisitedAgainWithOne()
    {
        using var temp = new TempDirectory();
        var definition = Parse();
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var planned = 0;
        var runner = ChangingOne().On("planupdate", _ =>
        {
            var again = Item("one");
            again["title"] = "The one item, done differently";
            return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: ++planned == 1
                ? Concluded(new JsonArray(Piece("changed", again.DeepClone(), "the one item is done differently")), again)
                : Concluded(
                    new JsonArray([.. new[] { "rounds.items[0]", "rounds.items[0].build", "rounds.items[0].make", "rounds.items[1].build", "rounds.items[1]" }
                        .Select(work => (JsonNode?)new JsonObject { ["kind"] = "told", ["for"] = work, ["changed"] = "what it stands on changed", ["keep"] = "what stays", ["undo"] = "what is taken back", ["instead"] = "what is done instead" })]),
                    again));
        });
        _ = runner.Hold("build");

        using (records)
        {
            var coordinator = CoordinatorOf(definition, runner, records, harness, layout);

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            // The first update ends the item's build in order and visits the item again, which asks at its probe.
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("rounds.items[0].build");
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.Weighed(coordinator.OfferAmendmentAsync("the one item is different"))).How);
            _ = await coordinator.Ends(session);
            var asked = coordinator.OpenQuestions.Single();
            Assert.Equal("rounds.items[1].probe", asked.AskedBy(coordinator));

            // The second names what the first ended, and what stands in its place.
            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("tell the work what changed", "amend-orchestrator-request", out var problem), problem ?? "taken");
            _ = await coordinator.EndsAsync(Token);

            Assert.Equal(
                [
                    ("rounds.items[0]", "'rounds.items[0]' ended for update u1: nothing goes on under that id, so no later step reads it"),
                    ("rounds.items[0].build", "'rounds.items[0].build' ended for update u1: nothing goes on under that id, so no later step reads it"),
                    ("rounds.items[0].make", "'rounds.items[0].make' is work that is over for update u1: nothing goes on there, so no later step reads it"),
                    ("rounds.items[1].build", "'rounds.items[1].build' had ended meanwhile: a step that goes on there later, if one does, reads it in its prompt"),
                    ("rounds.items[1]", "no reason step is at work in 'rounds.items[1]' now: one that starts or goes on there later reads it in its prompt"),
                ],
                UpdatesOf(harness, layout).Updates.Single(update => update.Id == "u2").NotDelivered!.Select(one => (one.For, one.Why)));
        }
    }

    /// <summary>What the status of the run <see cref="AnInstanceEndedForAnUpdate_StaysEnded_AtEverySessionAfter"/> drives says is left: nothing, the visits the update ended among what ended.</summary>
    private const string StaysEndedLeft = "left      at least 0 step instances, at most 0 step instances (nothing more can come)";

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
    private sealed class HeldClock : ManualClock, IHoldsTimers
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

        /// <inheritdoc/>
        public bool Holds(TimeSpan bound, DateTimeOffset at)
        {
            lock (_gate)
            {
                return _held.Any(held => held.Due == bound);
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
    /// (<see cref="AStepThatFailsInAnInstanceBroughtToRest_IsNeverRetried_AndTheInstanceComesToRest"/>). The attempt that
    /// waited had ended, so its entry stands as it ended, and the step says its words after the update's.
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
            .On("lint", run => run.Spelling == "rounds.items[0].lint"
                ? FlowStepResult.Ended(passed: false, DssHarness.Core.Execution.LegExit.InputsMoved, error: "the inputs moved")
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(
                new JsonArray(Piece("changed", again.DeepClone(), "the one item is done differently")),
                again)));

        using (records)
        {
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), clock, inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            // The lint waits on its retry before the amendment is handed over.
            var session = coordinator.RunAsync(Token);
            await clock.AskedAsync(TimeSpan.FromSeconds(10)).WaitAsync(Bound, Token);
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.Weighed(coordinator.OfferAmendmentAsync("the one item is different"))).How);
            _ = await UntilAsync(harness, layout, flow => flow.Steps.Any(step => step.Instance == "rounds.items[0]" && step.EndedFor == "u1"));

            // The retry's wait passes once the piece is placed: a retry still owed would run the lint again now.
            clock.Pass(TimeSpan.FromSeconds(10));
            _ = await coordinator.Ends(session);

            Assert.Equal("rounds.items[1].probe", coordinator.OpenQuestions.Single().AskedBy(coordinator));
            var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
            Assert.Equal((nameof(FlowInstanceState.Stopped), "u1", 1), (steps["rounds.items[0].lint"].State, steps["rounds.items[0].lint"].EndedFor, steps["rounds.items[0].lint"].Attempt));
            Assert.Single(runner.Started, started => started == "rounds.items[0].lint");

            Assert.Equal($"{EndedForTheUpdate}. Then, met beside it: the inputs moved.", steps["rounds.items[0].lint"].Error);
            var attempt = Assert.Single(steps["rounds.items[0].lint"].Measure!.Attempts!);
            Assert.Equal<(string?, int?, string?)>((nameof(FlowInstanceState.Failed), DssHarness.Core.Execution.LegExit.InputsMoved, "the inputs moved"), (attempt.Outcome, attempt.Exit, attempt.Error));
        }
    }

    /// <summary>The flow of <see cref="WithLint"/> whose lint has a time limit of one minute.</summary>
    private static string TimedLint()
        => WithLint().Replace(
            "            type: orient\n            dependsOn: [make]\n",
            "            type: orient\n            dependsOn: [make]\n            timeoutMinutes: 1\n",
            StringComparison.Ordinal);

    /// <summary>The words every step of the one item ends on where update <c>u1</c> changes that item.</summary>
    private const string EndedForTheUpdate = "ended for update u1: its work item 'one' is done again, and another goes on from where it leaves the work";

    /// <summary>What the stop of a step's work says it left.</summary>
    private const string LeftBehind = "'lint.part-1', the temporary copy made for 'lint', could not be removed: it is held";

    /// <summary>The answer of a runner its stop ended, leaving something: given once <paramref name="stopped"/> is asked, held until then in <paramref name="starts"/>.</summary>
    private static async Task<FlowStepResult> LeavingSomethingAsync(StepStarts starts, CancellationToken stopped)
    {
        _ = await Task.WhenAny(new StepStarts.Gate(starts).Hand(stopped));
        return FlowStepResult.Ended(passed: false, HarnessExit.Cancelled, "the command was stopped") with { StopLeft = LeftBehind };
    }

    /// <summary>
    /// What a step of an instance a plan update is bringing to rest ended by is said after the update's own words, on the
    /// step and on its attempt alike, never dropped for them: its own failure, a leg's line where its legs say it, a dry run
    /// refused for itself, a pause for its accounts, a limit of its own, checks that never came, a question it asked, its time
    /// limit with what its stop left, or its time limit with its runner still going. Red where the update's words stand
    /// alone.
    /// </summary>
    /// <param name="way">How the step ended.</param>
    /// <param name="exit">The code its attempt's entry keeps; none where its runner never answered.</param>
    /// <param name="words">What is said after the update's words.</param>
    [Theory]
    [InlineData("its own failure", HarnessExit.CommandFailed, "the linter found an error.")]
    [InlineData("a leg that failed", DssHarness.Core.Execution.LegExit.Unwitnessed, "leg 'native' ended unwitnessed (5).")]
    [InlineData("a dry run refused", HarnessExit.Refused, "the fold was refused for itself.")]
    [InlineData("a pause", HarnessExit.Incomplete, "every account is at its limit.")]
    [InlineData("a limit", HarnessExit.CommandFailed, "reached its turns (12 turns).")]
    [InlineData("checks that never came", HarnessExit.CommandFailed, "found what it cannot end on: no check was found.")]
    [InlineData("a question", HarnessExit.Incomplete, "the linter asks which rule holds.")]
    [InlineData("its time limit, its stop leaving something", HarnessExit.Incomplete, $"passed its timeoutMinutes (1). Then, met beside it: {LeftBehind}.")]
    [InlineData("its time limit, its runner still going", null, "passed its timeoutMinutes (1), and its runner did not end within 90 s of the stop.")]
    public async Task WhatAStepEndedForAnUpdateHadEndedBy_IsSaidAfterTheUpdatesWords(string way, int? exit, string words)
    {
        using var temp = new TempDirectory();
        var definition = Parse(TimedLint());
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var clock = new HeldClock();
        var passed = FlowStepResult.Ended(passed: true, HarnessExit.Success);
        var timed = way.StartsWith("its time limit", StringComparison.Ordinal);
        var runner = ChangingOne();
        var answer = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner
            .OnAsync("lint", (run, stopped) => run.Spelling != "rounds.items[0].lint" ? Task.FromResult(passed)
                : way == "its time limit, its stop leaving something" ? LeavingSomethingAsync(runner.Starts, stopped)
                : answer.Hand());

        using (records)
        {
            var coordinator = CoordinatorOf(definition, runner, records, harness, layout, clock: clock);

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            // The amendment reaches the session while the item's lint is in flight; the lint ends once its piece is placed.
            var session = coordinator.RunAsync(Token);
            await clock.AskedAsync(TimeSpan.FromMinutes(1)).WaitAsync(Bound, Token);
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.Weighed(coordinator.OfferAmendmentAsync("the one item is different"))).How);
            _ = await UntilAsync(harness, layout, flow => flow.Steps.Any(step => step.Instance == "rounds.items[0].probe" && step.State == nameof(FlowInstanceState.Skipped)));

            if (timed)
            {
                clock.Pass(TimeSpan.FromMinutes(1));
            }
            else
            {
                answer.SetResult(way switch
                {
                    "a leg that failed" => FlowStepResult.Ended(passed: false, DssHarness.Core.Execution.LegExit.Unwitnessed) with { Legs = [new FlowLeg("native", DssHarness.Core.Execution.LegVerdict.Unwitnessed)] },
                    "a dry run refused" => FlowStepResult.Standing(new FlowDryRun(RequestStanding.Refused, [], [], [RefusalKind.Other], "the fold was refused for itself")),
                    "a pause" => FlowStepResult.SafelyPausing("every account is at its limit"),
                    "a limit" => FlowStepResult.AtLimit("turns", "12 turns"),
                    "checks that never came" => FlowStepResult.Found("none", "no check was found"),
                    "a question" => FlowStepResult.Asking(new FlowQuestion(FlowQuestions.RunsOwn, "ask", "lint", "the linter asks which rule holds", ["answer", "abort"])),
                    _ => FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "the linter found an error"),
                });
            }

            if (way == "its time limit, its runner still going")
            {
                await clock.AskedAsync(DssHarness.Core.Execution.PointOfNoReturn.SafePauseDrain).WaitAsync(Bound, Token);
                clock.Pass(DssHarness.Core.Execution.PointOfNoReturn.SafePauseDrain);
            }

            _ = await coordinator.Ends(session);
            Assert.Equal("rounds.items[1].probe", coordinator.OpenQuestions.Single().AskedBy(coordinator));

            var ended = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "rounds.items[0].lint");
            var attempt = Assert.Single(ended.Measure!.Attempts!);
            var said = $"{EndedForTheUpdate}. Then, met beside it: {words}";
            Assert.Equal<(string, string?, string?)>((nameof(FlowInstanceState.Stopped), "u1", said), (ended.State, ended.EndedFor, ended.Error));
            Assert.Equal<(string?, int?, string?)>((nameof(FlowInstanceState.Stopped), exit, said), (attempt.Outcome, attempt.Exit, attempt.Error));

            _ = answer.TrySetResult(passed);
        }
    }

    /// <summary>
    /// What a stop of the run said as it ended a step of an instance being brought to rest - what the step's work left
    /// above all - stands after the update's words: a step there that ends otherwise than done ends stopped for the update,
    /// the one way it does (<c>FlowCoordinator.StopForTheUpdate</c>), in the session the stop ends, and the attempt's entry,
    /// ended by that stop, is left as it ended; the session that takes the run up leaves both as they stand. Red where the
    /// update's words take the stop's place, or the entry is written again.
    /// </summary>
    [Fact]
    public async Task WhatAStopSaidOfAStepInAnInstanceBroughtToRest_StandsAfterTheUpdatesWords_AtTheResume()
    {
        const string AtTheStop = $"the step was stopped. Then, met beside it: {LeftBehind}.";

        using var temp = new TempDirectory();
        var definition = Parse(WithLint());
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = ChangingOne();
        _ = runner.OnAsync("lint", (_, stopped) => LeavingSomethingAsync(runner.Starts, stopped));

        using (records)
        {
            // The stop's drain never passes of itself, so the runner's answer is always what the stop is told.
            var coordinator = CoordinatorOf(definition, runner, records, harness, layout, clock: new HeldClock());

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            // The item is being brought to rest, its lint in flight, when the run is stopped.
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("rounds.items[0].lint");
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.Weighed(coordinator.OfferAmendmentAsync("the one item is different"))).How);
            _ = await UntilAsync(harness, layout, flow => flow.Steps.Any(step => step.Instance == "rounds.items[0].probe" && step.State == nameof(FlowInstanceState.Skipped)));

            coordinator.RequestStop();
            var stopped = await coordinator.Ends(session);
            Assert.True(FlowRunStatus.Stopped == stopped.Status, stopped.Summary);
        }

        // The stop ended the step as it ends one in an instance being brought to rest: for the update, the stop's words after.
        var said = $"{EndedForTheUpdate}. Then, met beside it: {AtTheStop}";
        var left = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "rounds.items[0].lint");
        Assert.Equal<(string, string?, string?, string?)>(
            (nameof(FlowInstanceState.Stopped), "u1", said, AtTheStop),
            (left.State, left.EndedFor, left.Error, Assert.Single(left.Measure!.Attempts!).Error));

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var resumed = CoordinatorOf(definition, ChangingOne(), again, harness, layout, ResumeOf(harness, layout, definition));
            _ = await resumed.EndsAsync(Token);
            Assert.Equal("rounds.items[1].probe", resumed.OpenQuestions.Single().AskedBy(resumed));
        }

        var ended = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "rounds.items[0].lint");
        var attempt = Assert.Single(ended.Measure!.Attempts!);
        Assert.Equal<(string, string?, string?)>((nameof(FlowInstanceState.Stopped), "u1", said), (ended.State, ended.EndedFor, ended.Error));
        Assert.Equal<(string?, string?)>((nameof(FlowInstanceState.Stopped), AtTheStop), (attempt.Outcome, attempt.Error));

        Assert.Contains(
            "ends stopped for the update, saying after the update's words what it ended by",
            Prose.Words(DssHarness.Core.Help.HelpTopics.Render("orchestrators")),
            StringComparison.Ordinal);
        Assert.Contains(
            "the attempt's entry left saying how it ended",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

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

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            // The amendment reaches the session while the item's lint is in flight; once its piece is placed, the lint
            // passes its time limit, and its runner outlives the drain's bound.
            var session = coordinator.RunAsync(Token);
            await clock.AskedAsync(TimeSpan.FromMinutes(1)).WaitAsync(Bound, Token);
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.Weighed(coordinator.OfferAmendmentAsync("the one item is different"))).How);
            _ = await UntilAsync(harness, layout, flow => flow.Steps.Any(step => step.Instance == "rounds.items[0]" && step.EndedFor == "u1"));

            clock.Pass(TimeSpan.FromMinutes(1));
            await clock.AskedAsync(DssHarness.Core.Execution.PointOfNoReturn.SafePauseDrain).WaitAsync(Bound, Token);
            clock.Pass(DssHarness.Core.Execution.PointOfNoReturn.SafePauseDrain);
            _ = await coordinator.Ends(session);

            Assert.Equal("rounds.items[1].probe", coordinator.OpenQuestions.Single().AskedBy(coordinator));
            var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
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

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            // The catch-up runs to its own end once the piece is placed, and its success raises the handler.
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("rounds.items[0].reconcile.catch-up");
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.Weighed(coordinator.OfferAmendmentAsync("the one item is different"))).How);
            _ = await UntilAsync(harness, layout, flow => flow.Steps.Any(step => step.Instance == "rounds.items[0]" && step.EndedFor == "u1"));
            catchUp.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            _ = await coordinator.Ends(session);

            Assert.Equal("rounds.items[1].probe", coordinator.OpenQuestions.Single().AskedBy(coordinator));
            var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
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

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            // The amendment reaches the session while the item's lint is in flight: the item is brought to rest, and
            // the lint runs to its own end there - which is a failure the retry table would run again.
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("rounds.items[0].lint");
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.Weighed(coordinator.OfferAmendmentAsync("the one item is different"))).How);
            _ = await UntilAsync(harness, layout, flow => flow.Steps.Any(step => step.Instance == "rounds.items[0].probe" && step.State == nameof(FlowInstanceState.Skipped)));

            lint.TrySetResult(FlowStepResult.Ended(passed: false, HarnessExit.Incomplete, error: "the linter was cut off"));
            _ = await coordinator.Ends(session);

            // The lint ended stopped for the update at its first attempt, and the instance visited again asks.
            Assert.Equal("rounds.items[1].probe", coordinator.OpenQuestions.Single().AskedBy(coordinator));
            var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
            Assert.Equal((nameof(FlowInstanceState.Stopped), "u1", 1), (steps["rounds.items[0].lint"].State, steps["rounds.items[0].lint"].EndedFor, steps["rounds.items[0].lint"].Attempt));
            Assert.Single(runner.Started, started => started == "rounds.items[0].lint");

            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            var end = await coordinator.EndsAsync(Token);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        }
    }

    /// <summary>
    /// A step of an instance a plan update is bringing to rest whose check named units under a key another owner's entry
    /// holds keeps none of them, and ends stopped for the update, its ending the update's alone, never the refusal in its
    /// place: the attempt's own entry says beside it why none of its units is kept. In a run an earlier release began, which
    /// goes on naming an item's own key by its spelling, so a step can fill it: this build's no workflow writes. Red where
    /// the refusal is said nowhere, or in the update's ending.
    /// </summary>
    [Fact]
    public async Task AStepBroughtToRestWhoseCheckNamedUnitsUnderAnotherOwnersKey_SaysThemUnkeptBesideTheUpdatesEnding()
    {
        using var temp = new TempDirectory();

        // A step of no work item, among the planning's steps, keeps its units under the key of the round's one item.
        const string Check = "      - name: check\n";
        Assert.Contains(Check, WithLint(), StringComparison.Ordinal);

        var definition = Parse(WithLint().Replace(
            Check,
            "      - name: seed\n        type: test\n        dependsOn: [plan]\n        filter: [A.1]\n        affected: 'rounds.items[0]'\n" + Check,
            StringComparison.Ordinal));
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        using (records)
        {
            _ = await CoordinatorOf(definition, ChangingOne(), records, harness, layout).EndsAsync(Token);
        }

        // The run as an earlier release left it, waiting on the planning's first question, which the next session answers:
        // the seed, after it, fills the round's item key there, under the names that release gave the run's steps.
        _ = EarlierRelease.NamesOf072(layout);
        var asked = Assert.Single(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps);
        Assert.Equal(("ask", nameof(FlowInstanceState.Paused)), (asked.Instance, asked.State));
        Assert.Empty(harness.OrchestrationStore.ReadSpeltAffectedTests(layout)!.Entries);

        var (_, _, again) = Records("r1", temp.Path, definition);
        var runner = ChangingOne();
        var lint = runner.HoldPastItsStop("lint");

        using (again)
        {
            var coordinator = CoordinatorOf(definition, runner, again, harness, layout, ResumeOf(harness, layout, definition));
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            // The amendment reaches the session while the item's lint is in flight; its check names a unit for the item, whose
            // own key a step of no work item kept its units under.
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("rounds.items[0].lint");
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.Weighed(coordinator.OfferAmendmentAsync("the one item is different"))).How);
            _ = await UntilAsync(harness, layout, flow => flow.Steps.Any(step => step.Instance == "rounds.items[0].probe" && step.State == nameof(FlowInstanceState.Skipped)));

            lint.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success) with { Named = [new DssHarness.Core.Testing.Affected.AffectedNamed("Check.1", DssHarness.Core.Testing.Affected.AffectedNamers.Check)] });
            _ = await coordinator.Ends(session);

            var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
            var stopped = steps["rounds.items[0].lint"];
            Assert.Equal(
                (nameof(FlowInstanceState.Stopped), "u1", "ended for update u1: its work item 'one' is done again, and another goes on from where it leaves the work"),
                (stopped.State, stopped.EndedFor, stopped.Error));
            Assert.Equal<string?>(
                ["its check named Check.1 for work item 'rounds.items[0]', kept under the item itself, 'rounds.items[0]', under which the run's record of affected tests keeps the units 'planning.seed' kept, of a step of no work item: a key holds the units of one work item, or of steps of none, so the gate credits each item with its own alone - none of them is kept, and 'planning.seed' fills a key of its own"],
                stopped.Measure!.Attempts!.Select(attempt => attempt.KeptNowhere));

            var entry = Assert.Single(harness.OrchestrationStore.ReadSpeltAffectedTests(layout)!.Entries);
            Assert.Equal(("rounds.items[0]", "planning.seed", 0), (entry.Key, entry.By, entry.Named.Count));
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
            .On("lint", run => run.Spelling == "rounds.items[0].lint"
                ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "the lint met a hole")
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("diagnose", run => run.Spelling == "rounds.items[0].recover.diagnose"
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

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            // The item's lint fails and a visit of the recovery inside the item takes it; its diagnosis reports an issue
            // the triage sends to fix, which waits for that visit while its mend works.
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("rounds.items[0].recover.mend");
            _ = await UntilAsync(harness, layout, flow => flow.Steps.Any(step => step.Instance == "triage" && step.State == nameof(FlowInstanceState.Done)));
            Assert.False(coordinator.Instances.ContainsKey("recover"));

            // The amendment brings the item to rest: its mend runs to its own end, and the visit around it ends stopped
            // for the update with the item.
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.Weighed(coordinator.OfferAmendmentAsync("the one item is different"))).How);
            _ = await UntilAsync(harness, layout, flow => flow.Steps.Any(step => step.Instance == "rounds.items[0]" && step.EndedFor == "u1"));
            mend.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            _ = await coordinator.Ends(session);

            // The visit is over, and the fix that waited for it was given to the recovery at the flow's top level, which
            // fixed the issue; the item visited again asks at its probe.
            var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
            Assert.Equal((nameof(FlowInstanceState.Stopped), "u1"), (steps["rounds.items[0].recover"].State, steps["rounds.items[0].recover"].EndedFor));
            Assert.Equal((nameof(FlowInstanceState.Done), "triage"), (steps["recover"].State, steps["recover"].RaisedBy));
            Assert.Equal("rounds.items[1].probe", coordinator.OpenQuestions.Single().AskedBy(coordinator));

            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            var end = await coordinator.EndsAsync(Token);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        }
    }

    /// <summary>
    /// A visit of the recovery in a work item, open while an issue stops a step in it, waits for that issue no more once a plan update
    /// brings the item to rest: the visit is over with it, the item is visited anew beside that issue's fix, which is made to its end,
    /// and the stopped step is run again by nothing. Red where the item waits for the fix to come to rest, or where the fix's end
    /// goes on with the visit in the item that is over.
    /// </summary>
    [Fact]
    public async Task AVisitAnIssueHoldsOpenInAWorkItemBroughtToRest_IsOverWithTheItem_AndTheFixBesideItIsMadeStill()
    {
        using var temp = new TempDirectory();
        var definition = Parse(WithARecoveryThatMeetsAnIssue());
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = ChangingOne();
        var mended = new StepStarts.Gate(runner.Starts);
        _ = runner
            .On("lint", run => run.Spelling == "rounds.items[0].lint"
                ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "the lint met a hole")
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("diagnose", run => run.Spelling == "rounds.items[0].recover.diagnose"
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [new FlowPreExistingReport("a hole the diagnosis met", "what it is", "src/Parser.cs", "read the file and saw it", true)])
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
                await mended.Hand(token);
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });

        using (records)
        {
            var coordinator = CoordinatorOf(definition, runner, records, harness, layout);

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            // The item's lint fails and a visit of the recovery inside the item takes it; its diagnosis meets an issue that stops
            // it, whose fix is made beside that visit, which stands open.
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("recover.mend");
            await coordinator.SettledAsync(Token);
            Assert.Equal((FlowInstanceState.Running, true), (coordinator.Instances["rounds.items[0].recover"].State, coordinator.Instances["rounds.items[0].recover.diagnose"].StoppedByAnIssue));

            // The amendment brings the item to rest and it is visited anew, the fix at work still.
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.Weighed(coordinator.OfferAmendmentAsync("the one item is different"))).How);
            _ = await UntilAsync(harness, layout, flow => flow.Steps.Any(step => step.Instance == "rounds.items[1].lint" && step.State == nameof(FlowInstanceState.Done)));
            await coordinator.SettledAsync(Token);
            Assert.Equal(FlowInstanceState.Running, coordinator.Instances["recover.mend"].State);
            Assert.Equal((FlowInstanceState.Stopped, "u1"), (coordinator.Instances["rounds.items[0].recover"].State, coordinator.Instances["rounds.items[0].recover"].EndedFor));
            Assert.Null(coordinator.Instances["rounds.items[0].recover.diagnose"].WaitsForIssues);

            mended.TrySetResult();
            _ = await coordinator.Ends(session);

            // The fix is done, and nothing goes on with the visit that is over.
            Assert.Equal((FlowInstanceState.Done, "triage"), (coordinator.Instances["recover"].State, coordinator.Instances["recover"].RaisedBy!.Spelling));
            Assert.Equal("rounds.items[1].probe", coordinator.OpenQuestions.Single().AskedBy(coordinator));
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            var end = await coordinator.EndsAsync(Token);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
            Assert.Equal(["rounds.items[0].recover.diagnose"], runner.Started.Where(started => started.StartsWith("rounds.items[0].recover", StringComparison.Ordinal)));
            Assert.Null(coordinator.Instances["rounds.items[0].recover.diagnose"].LeftBy);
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

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            // The item is being brought to rest, its lint in flight, when the run is stopped.
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("rounds.items[0].lint");
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.Weighed(coordinator.OfferAmendmentAsync("the one item is different"))).How);
            _ = await UntilAsync(harness, layout, flow => flow.Steps.Any(step => step.Instance == "rounds.items[0].probe" && step.State == nameof(FlowInstanceState.Skipped)));

            coordinator.RequestStop();
            var stopped = await coordinator.Ends(session);
            Assert.True(FlowRunStatus.Stopped == stopped.Status, stopped.Summary);
        }

        var (_, _, again) = Records("r1", temp.Path, definition);
        var resumedRunner = ChangingOne();

        using (again)
        {
            var resumed = CoordinatorOf(definition, resumedRunner, again, harness, layout, ResumeOf(harness, layout, definition));
            _ = await resumed.EndsAsync(Token);

            Assert.Equal("rounds.items[1].probe", resumed.OpenQuestions.Single().AskedBy(resumed));
            Assert.DoesNotContain("rounds.items[0].lint", resumedRunner.Started);

            var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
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
        var checking = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var checks = 0;
        var runner = ChangingOne();
        var mended = new StepStarts.Gate(runner.Starts);
        var checkedAgain = new StepStarts.Gate(runner.Starts);
        _ = runner
            .OnAsync("tidy", async (run, token) =>
            {
                if (run.Spelling == "rounds.items[0].tidy")
                {
                    await new StepStarts.Gate(runner.Starts).Hand(token);
                }

                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            })
            .On("verify", run => run.Spelling == "rounds.items[0].fixit.verify"
                ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)")
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .OnAsync("mend", async (run, token) =>
            {
                await mended.Hand(token);
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            })
            .OnAsync("check", async (run, token) =>
            {
                if (Interlocked.Increment(ref checks) > 1)
                {
                    checking.TrySetResult();
                    await checkedAgain.Hand(token);
                }

                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });

        var crashing = new CrashingRecords(records, updates => crash && updates.Updates.Any(update => update.State == FlowUpdateStates.Done));

        using (records)
        {
            var coordinator = CoordinatorOf(definition, runner, crashing, harness, layout);

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            // The item's group fails and the recovery takes it, while the item's tidy is in flight; the amendment is taken
            // and its plan is being checked when the recovery's mend puts the group right, so the visit's redirect back to
            // the group - which would leave the group's agent open - asks while the update holds the run.
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("rounds.items[0].recover.mend");
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.Weighed(coordinator.OfferAmendmentAsync("the one item is different"))).How);
            await checking.Task.WaitAsync(Bound, Token);
            mended.TrySetResult();
            _ = await UntilAsync(harness, layout, flow => flow.Redirects is [{ Handler: "rounds.items[0].recover", Question: not null }]);

            // The plan stands: the item is brought to rest, dropping the redirect with its question, and the run is stopped -
            // or the process ends once the update is done - before the item is at rest, its tidy still in flight.
            checkedAgain.TrySetResult();
            _ = await UntilAsync(harness, layout, flow => flow.Redirects is null or [] && (!crash || crashing.Ended));
            Assert.Equal(FlowInstanceState.Running, coordinator.Instances["rounds.items[0].tidy"].State);

            coordinator.RequestStop();
            var stopped = await coordinator.Ends(session);
            Assert.True(crash || FlowRunStatus.Stopped == stopped.Status, stopped.Summary);
        }

        Assert.Equal(crash ? nameof(FlowInstanceState.Running) : nameof(FlowInstanceState.Stopped), harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "rounds.items[0]").State);

        // On disk: the visit's record says the rerun it decided, the redirect is gone, and its question was withdrawn with it.
        var visitAgent = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "rounds.items[0].recover").Agent;
        var visit = harness.OrchestrationStore.ReadSpeltStepRecord(layout, Path.Combine(layout.InstanceDirectory("rounds.items[0].recover", visitAgent), OrchestratorLayout.StepRecordFileName))!;
        Assert.Equal(["rounds.items[0].fixit"], visit.Reruns);
        Assert.True(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Redirects is null or []);
        Assert.Equal("withdrawn", Assert.Single(harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Questions, question => question.Kind == "openAgents").State);

        var (_, _, again) = Records("r1", temp.Path, definition);
        var resumedRunner = ChangingOne();

        using (again)
        {
            var resumed = CoordinatorOf(definition, resumedRunner, again, harness, layout, ResumeOf(harness, layout, definition));
            _ = await resumed.EndsAsync(Token);

            // The item came to rest and was visited again, whose probe asks; nothing asks of the dropped redirect again.
            Assert.Equal("rounds.items[1].probe", resumed.OpenQuestions.Single().AskedBy(resumed));
            Assert.Null(resumed.Instances["rounds.items[0].fixit"].LeftBy);
        }

        Assert.Single(harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Questions, question => question.Kind == "openAgents");
    }

    /// <summary>
    /// A rerun a visit of the recovery owes in a work item, undecided on disk - the process ended between the visit's done
    /// record and the redirect's write - is never decided once a plan update is bringing that item to rest: a stop asked
    /// before the session that takes the run up decides nothing the run owed, yet the answer that session was given lets the
    /// updated plan stand, and its pieces are placed, marking the item; the process ends there, and the session after goes on
    /// bringing the item to rest and sends nothing back into it - no question of the agent such a redirect would leave open is
    /// ever asked - for its work is done again in the item visited in its place. Red where a rerun its visit's record does not
    /// name is read as owed whatever becomes of the work item (FlowCoordinator.RerunDecided).
    /// </summary>
    [Fact]
    public async Task ARecoveryRerunACrashLeftUndecided_IsNeverDecided_InAnItemAPlanUpdateIsBringingToRest()
    {
        using var temp = new TempDirectory();
        var definition = Parse(WithAGroupTheRecoverySendsBack().Replace(
            "        dependsOn: [plan]\n  - name: rounds\n",
            "        dependsOn: [plan]\n      - name: agreed\n        type: pause\n        question: agreed?\n        options: [go, stop]\n        dependsOn: [check]\n  - name: rounds\n",
            StringComparison.Ordinal)) with { MaxOpenAgents = 3 };
        Assert.Contains(definition.Steps.Single(step => step.Name == "planning").Steps, step => step.Name == "agreed");
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = ChangingOne();
        var mended = new StepStarts.Gate(runner.Starts);
        _ = runner
            .OnAsync("tidy", async (_, token) =>
            {
                await new StepStarts.Gate(runner.Starts).Hand(token);
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            })
            .On("verify", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)"))
            .OnAsync("mend", async (_, token) =>
            {
                await mended.Hand(token);
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });
        var crashing = new CrashingRecords(records, _ => false, picksStep: (instance, to) => instance == "rounds.items[0].recover" && to == nameof(FlowInstanceState.Done));

        using (records)
        {
            var coordinator = CoordinatorOf(definition, runner, crashing, harness, layout);

            // The request is confirmed, then the plan.
            for (var at = 0; at < 2; at++)
            {
                _ = await coordinator.EndsAsync(Token);
                Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out var problem), problem);
            }

            // The update's plan is checked and waits to be agreed to, the recovery at work in the item; then the recovery puts
            // the item's group right, and the process ends at the visit's done record.
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("rounds.items[0].recover.mend");
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.Weighed(coordinator.OfferAmendmentAsync("the one item is different"))).How);

            using (var bound = CancellationTokenSource.CreateLinkedTokenSource(Token))
            {
                bound.CancelAfter(Bound);

                while (harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Questions.SingleOrDefault(AgreedAgain) is not { } asked
                    || FlowAnswerRules.OwesRecommendation(asked.Kind, asked.Recommendation, 0))
                {
                    await Task.Delay(10, bound.Token);
                }

                mended.TrySetResult();

                while (!crashing.Ended)
                {
                    await Task.Delay(10, bound.Token);
                }
            }

            coordinator.RequestStop();
            _ = await coordinator.Ends(session);
        }

        // On disk: the visit done, the rerun it owes decided nowhere, and the item no update has marked.
        var left = harness.OrchestrationStore.ReadSpeltFlow(layout)!;
        var visit = left.Steps.Single(step => step.Instance == "rounds.items[0].recover");
        Assert.Equal(nameof(FlowInstanceState.Done), visit.State);
        Assert.Equal([], visit.Reruns!);
        Assert.True(left.Redirects is null or []);
        Assert.Null(left.Steps.Single(step => step.Instance == "rounds.items[0]").EndedFor);

        var (_, _, stopping) = Records("r1", temp.Path, definition);
        var placing = new CrashingRecords(stopping, _ => false, picksRun: run => run.Steps.Single(step => step.Instance == "rounds.items[0]").EndedFor is not null);

        using (stopping)
        {
            // The plan is agreed to and the run stopped, both between sessions: the plan stands, and the process ends as the
            // item is marked.
            var stopped = CoordinatorOf(definition, ChangingOne(), placing, harness, layout, ResumeOf(harness, layout, definition));
            Assert.True(stopped.TryAnswer(stopped.OpenQuestions.Single(asked => asked.AskedBy(stopped) == "planning.agreed+2").Id, "go", null, out var problem), problem);
            stopped.RequestStop();
            _ = await stopped.EndsAsync(Token);
            Assert.True(placing.Ended);
        }

        left = harness.OrchestrationStore.ReadSpeltFlow(layout)!;
        Assert.Equal([], left.Steps.Single(step => step.Instance == "rounds.items[0].recover").Reruns!);
        Assert.NotEqual(nameof(FlowInstanceState.Stopped), left.Steps.Single(step => step.Instance == "rounds.items[0]").State);

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var resumed = CoordinatorOf(definition, ChangingOne(), again, harness, layout, ResumeOf(harness, layout, definition));
            _ = await resumed.EndsAsync(Token);
            Assert.Equal("rounds.items[1].probe", Assert.Single(resumed.OpenQuestions).AskedBy(resumed));
            Assert.Equal((FlowInstanceState.Stopped, "u1"), (resumed.Instances["rounds.items[0]"].State, resumed.Instances["rounds.items[0]"].EndedFor));
            Assert.Equal([], resumed.Instances["rounds.items[0].recover"].Reruns!);
            Assert.Null(resumed.Instances["rounds.items[0].fixit"].LeftBy);
        }

        Assert.DoesNotContain(harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Questions, question => question.Kind == "openAgents");

        static bool AgreedAgain(FlowQuestionEntry question) => question.RaisedBy?.Step == "planning.agreed+2";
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
    /// brings it to rest, withdrawing that question with it.
    /// </summary>
    [Theory]
    [InlineData("the question's withdrawal")]
    [InlineData("the drop")]
    public async Task ARedirectAPlanUpdateDrops_LeavesTheRecordsBeforeItsQuestionIsWithdrawn_AndTheResumeNeverMakesIt(string crashAfter)
    {
        using var temp = new TempDirectory();
        var definition = Parse(WithAGroupTheRecoverySendsBack()) with { MaxOpenAgents = 3 };
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        // The process ends at the write that withdraws the redirect's question, or at the first write of the run's state
        // that no longer holds the redirect once it was owed asking.
        var owed = false;
        var crashing = crashAfter == "the drop"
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
            crashAfter == "the drop" ? "open" : "withdrawn",
            Assert.Single(harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Questions, question => question.Kind == "openAgents").State);

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            // The resume asks nothing of the dropped redirect, and nothing the placement withdrew: the item's own records
            // said it was being brought to rest before the drop, so the resume brings it to rest - its probe's question
            // withdrawn with the step that asked it - and its visit again in its place is what asks.
            var resumed = CoordinatorOf(definition, ChangingOne(), again, harness, layout, ResumeOf(harness, layout, definition));
            _ = await resumed.EndsAsync(Token);
            Assert.Equal("rounds.items[1].probe", Assert.Single(resumed.OpenQuestions).AskedBy(resumed));

            // No redirect was made for the one dropped: the group it would reset stands as it was, its agent never left open
            // by a reset no one answered.
            Assert.Null(resumed.Instances["rounds.items[0].fixit"].LeftBy);
            Assert.DoesNotContain(resumed.Instances.Keys, id => id == "rounds.items[0].fixit+2");
        }

        Assert.Equal("withdrawn", Assert.Single(harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Questions, question => question.Kind == "openAgents").State);
        Assert.DoesNotContain(
            SpeltRun.ReadEvents(layout).Events.Select(read => read.Detail),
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
                        Assert.Equal(FlowRunStatus.Stopped, (await stopped.EndsAsync(Token)).Status);
                        Assert.Empty(stopped.OpenQuestions);
                    }

                    var left = harness.OrchestrationStore.ReadSpeltFlow(layout)!;
                    Assert.True(left.Redirects is null or [], "no redirect of the item is owed once the stop has ended the session");
                    Assert.DoesNotContain(harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Questions, question => question.State == "open");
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
                    _ = await resumed.EndsAsync(Token);
                    Assert.Equal("rounds.items[1].probe", Assert.Single(resumed.OpenQuestions).AskedBy(resumed));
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

                var questions = harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Questions;
                Assert.Equal("withdrawn", Assert.Single(questions, question => question.RaisedBy?.Step == "rounds.items[0].probe").State);
                Assert.Equal("withdrawn", Assert.Single(questions, question => question.Kind == "openAgents").State);

                // The update is placed once: done, its one piece placed against the item and visited again in its place.
                var update = Assert.Single(harness.OrchestrationStore.ReadSpeltUpdates(layout)!.Updates);
                Assert.Equal(FlowUpdateStates.Done, update.State);
                var piece = Assert.Single(update.ThePieces);
                Assert.Equal(("rounds.items[0]", "rounds.items[1]"), (piece.Placed, piece.Again));

                // The item was ended for the update once and visited again once, whichever session did each.
                var details = SpeltRun.ReadEvents(layout).Events.Select(read => read.Detail).ToList();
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
    /// gives them up before anything runs. Records an older build left saying the handler of the success passed by, its one
    /// visit the skip of the item's coming to rest, are left so: the session that takes the run up draws nothing into the
    /// item at rest, and the handler's visit stays the update's skip, never one passed by. Where those records hold no visit
    /// of that handler at all, the session draws none either: a handler passed by in an item at rest is over with it. Red
    /// there where the session's start draws every handler a record says passed by with no visit, the item at rest among
    /// them (FlowCoordinator.GoOnWhereTheRunStood).
    /// </summary>
    /// <param name="shape">What the step's ending owes, and whose records hold it.</param>
    [Theory]
    [InlineData("a failure owed")]
    [InlineData("a failure owed, with its handler")]
    [InlineData("a success, its handler owed")]
    [InlineData("a failure owed, with its handler, in an older build's records")]
    [InlineData("a success, its handler passed by, in an older build's records")]
    [InlineData("a success, its handler passed by with no visit of it, in an older build's records")]
    public async Task WhatAStepsEndingOwesInsideAWorkItemBroughtToRest_IsGivenUpWithTheItem_NeverRaisedIntoItAtRest(string shape)
    {
        using var temp = new TempDirectory();
        var succeeds = shape.StartsWith("a success", StringComparison.Ordinal);
        var handled = shape.Contains("handler", StringComparison.Ordinal);
        var passedBy = shape.Contains("passed by", StringComparison.Ordinal);
        var unvisited = shape.Contains("no visit", StringComparison.Ordinal);
        var definition = Parse(WithATidy(handled ? succeeds ? "success" : "failure" : null));
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var checking = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var checks = 0;
        var runner = ChangingOne();
        var tidyEnds = new StepStarts.Gate(runner.Starts);
        var checkedAgain = new StepStarts.Gate(runner.Starts);
        _ = runner
            .OnAsync("tidy", async (run, token) =>
            {
                if (run.Spelling == "rounds.items[0].tidy")
                {
                    await tidyEnds.Hand(token);
                    return succeeds ? FlowStepResult.Ended(passed: true, HarnessExit.Success) : FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "the tidy failed");
                }

                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            })
            .OnAsync("check", async (run, token) =>
            {
                if (Interlocked.Increment(ref checks) > 1)
                {
                    checking.TrySetResult();
                    await checkedAgain.Hand(token);
                }

                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });

        using (records)
        {
            var coordinator = CoordinatorOf(definition, runner, records, harness, layout);
            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            // The update's plan is checked while the item's tidy runs; a safe pause is asked, which leaves the tidy running
            // and records how it ends - before the piece is placed against the item, where it fails, and once the item is
            // being ended for the update, where it succeeds.
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("rounds.items[0].tidy");
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.Weighed(coordinator.OfferAmendmentAsync("the one item is different"))).How);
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
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
        }

        // The item came to rest, the tidy's ending given up with it: its failure owed no more, its handler left.
        var flow = harness.OrchestrationStore.ReadSpeltFlow(layout)!;
        Assert.Equal((nameof(FlowInstanceState.Stopped), "u1"), (flow.Steps.Single(step => step.Instance == "rounds.items[0]").State, flow.Steps.Single(step => step.Instance == "rounds.items[0]").EndedFor));
        var tidy = flow.Steps.Single(step => step.Instance == "rounds.items[0].tidy");
        Assert.Equal((succeeds ? nameof(FlowInstanceState.Done) : nameof(FlowInstanceState.Failed), null), (tidy.State, tidy.Failure));
        Assert.Equal<IEnumerable<FlowHandlerState>>(handled ? [new FlowHandlerState("after-tidy", "left")] : [], tidy.Handlers ?? []);

        // The status of the records counts nothing the item owes: no failure owed, no raise owed.
        var facts = FlowStatus.Facts(harness.OrchestrationStore.ReadFlow(layout)!.PlacedIn(definition), harness.OrchestrationStore.ReadFlowQuestions(layout), harness.OrchestrationStore.ReadFlowUpdates(layout), new FlowEngineState(FlowEngineState.None, null, []), DateTimeOffset.UtcNow);
        Assert.DoesNotContain(facts, line => line.Contains("owed to the session that goes on", StringComparison.Ordinal) || line.Contains("an ending owes a raise", StringComparison.Ordinal));

        if (shape.EndsWith("in an older build's records", StringComparison.Ordinal))
        {
            // The records as an older build left them: the failure owed in the item at rest, and its handler owed - or the
            // success's handler passed by, with no visit of it raised or passed by: its one visit is the one the item's
            // coming to rest skipped, for an item at rest draws each of its steps.
            _ = EarlierRelease.NamesOf072(layout);
            flow = harness.OrchestrationStore.ReadFlow(layout)!;
            var owedFile = Path.Combine(layout.InstanceDirectory("rounds.items[0].tidy", tidy.Agent), OrchestratorLayout.StepRecordFileName);
            var held = flow.Steps.Single(step => step.Instance == tidy.Instance);
            var owed = passedBy
                ? held with { Handlers = [new FlowHandlerState("after-tidy", "passed")] }
                : held with { Failure = FlowStepRecord.NameOf(FlowFailure.Owed), Handlers = [new FlowHandlerState("after-tidy", "owed")] };
            harness.OrchestrationStore.WriteFlow(layout, flow with { Steps = [.. flow.Steps.Select(step => step.Instance == owed.Instance ? owed : step).Where(step => !(unvisited && step.Instance == "rounds.items[0].after-tidy"))] });
            harness.OrchestrationStore.WriteStepRecord(owedFile, harness.OrchestrationStore.ReadStepRecord(owedFile)! with { Failure = owed.Failure, Handlers = owed.Handlers });

            if (unvisited)
            {
                // An older build that brought the item to rest drew no visit of the handler: its records hold none.
                var handlerOf = flow.Steps.Single(step => step.Instance == "rounds.items[0].after-tidy");
                File.Delete(Path.Combine(layout.InstanceDirectory("rounds.items[0].after-tidy", handlerOf.Agent), OrchestratorLayout.StepRecordFileName));
            }
        }

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            // The visit again runs in the item's place and asks at its probe: nothing is raised into the item at rest, and the
            // failure never reaches the item's group, which would fail the round.
            var resumed = CoordinatorOf(definition, ChangingOne(), again, harness, layout, ResumeOf(harness, layout, definition));
            var end = await resumed.EndsAsync(Token);
            Assert.True(FlowRunStatus.Paused == end.Status, end.Summary);
            Assert.Equal("rounds.items[1].probe", Assert.Single(resumed.OpenQuestions).AskedBy(resumed));
            Assert.Equal(FlowInstanceState.Running, resumed.Instances["rounds.items"].State);
            Assert.DoesNotContain(resumed.Instances.Keys, id => id.StartsWith("rounds.items[0].after-tidy+", StringComparison.Ordinal));
            Assert.Equal(FlowInstanceState.Done, resumed.Instances["rounds.items[1].tidy"].State);

            if (passedBy)
            {
                // Nothing drawn into the item at rest for a handler its records say passed by: its one visit is the skip of the
                // item's coming to rest, never one passed by.
                if (unvisited)
                {
                    Assert.DoesNotContain("rounds.items[0].after-tidy", resumed.Instances.Keys);
                }
                else
                {
                    var handler = resumed.Instances["rounds.items[0].after-tidy"];
                    Assert.Equal((FlowInstanceState.Skipped, "ended for update u1"), (handler.State, handler.SkippedBecause));
                }
            }
        }

        var after = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "rounds.items[0].tidy");
        Assert.Equal((null, null), (after.Failure, after.HandledBy));
        Assert.Equal<IEnumerable<FlowHandlerState>>(handled ? [new FlowHandlerState("after-tidy", passedBy ? "passed" : "left")] : [], after.Handlers ?? []);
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
        var checking = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var checks = 0;
        var runner = ChangingOne();
        var mended = new StepStarts.Gate(runner.Starts);
        var checkedAgain = new StepStarts.Gate(runner.Starts);
        _ = runner
            .OnAsync("tidy", async (run, token) =>
            {
                if (run.Spelling == "rounds.items[0].tidy")
                {
                    await new StepStarts.Gate(runner.Starts).Hand(token);
                }

                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            })
            .On("verify", run => run.Spelling == "rounds.items[0].fixit.verify"
                ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "leg 'windows' ended Red (20)")
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .OnAsync("mend", async (run, token) =>
            {
                await mended.Hand(token);
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            })
            .OnAsync("check", async (run, token) =>
            {
                if (Interlocked.Increment(ref checks) > 1)
                {
                    checking.TrySetResult();
                    await checkedAgain.Hand(token);
                }

                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });

        using (records)
        {
            var coordinator = CoordinatorOf(definition, runner, crashing, harness, layout);

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            // The recovery puts the item's group right while the update's plan is being checked: the visit's redirect back to
            // the group, which would leave the group's agent open, asks; the plan stands, and the item is brought to rest.
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("rounds.items[0].recover.mend");
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.Weighed(coordinator.OfferAmendmentAsync("the one item is different"))).How);
            await checking.Task.WaitAsync(Bound, Token);
            mended.TrySetResult();
            _ = await UntilAsync(harness, layout, flow => flow.Redirects is [{ Handler: "rounds.items[0].recover", Question: not null }]);

            if (planStands)
            {
                checkedAgain.TrySetResult();
                _ = await UntilAsync(harness, layout, _ => crashing.Ended);
            }

            coordinator.RequestStop();
            _ = await coordinator.Ends(session);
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
        var runner = ChangingOne();
        var lint = new StepStarts.Gate(runner.Starts);
        var mended = new StepStarts.Gate(runner.Starts);
        _ = runner
            .OnAsync("lint", async (run, token) =>
            {
                if (run.Spelling == "rounds.items[0].lint")
                {
                    await lint.Hand(token);
                }

                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            })
            .On("review", run => run.Spelling == "rounds.items[0].review"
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
                await mended.Hand(token);
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });

        using (records)
        {
            var coordinator = CoordinatorOf(definition, runner, records, harness, layout);

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            // The item's review reports an issue the triage sends to fix, and the recovery's mend works on it while the
            // item's lint is in flight; the amendment brings the item to rest, and the fix ends done before it is at rest.
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("recover.mend");
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.Weighed(coordinator.OfferAmendmentAsync("the one item is different"))).How);
            _ = await UntilAsync(harness, layout, flow => flow.Steps.Any(step => step.Instance == "rounds.items[0]" && step.EndedFor == "u1"));
            mended.TrySetResult();
            _ = await UntilAsync(harness, layout, flow => flow.Steps.Any(step => step.Instance == "recover" && step.State == nameof(FlowInstanceState.Done)));

            // Nothing of the item is sent back; it comes to rest once its lint ends, and is visited again.
            Assert.True(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Redirects is null or []);
            Assert.Null(coordinator.Instances["rounds.items[0].review"].LeftBy);
            lint.TrySetResult();
            _ = await coordinator.Ends(session);

            Assert.Equal("rounds.items[1].probe", coordinator.OpenQuestions.Single().AskedBy(coordinator));
            Assert.Equal(["rounds.items[0].review", "rounds.items[1].review"], runner.Started.Where(started => started.Contains(".review", StringComparison.Ordinal)));
            Assert.Equal((nameof(FlowInstanceState.Stopped), "u1"), (coordinator.Instances["rounds.items[0]"].State.ToString(), coordinator.Instances["rounds.items[0]"].EndedFor));
        }
    }

    /// <summary>
    /// An issue that stops a step of a work item is said to block the work until a plan update ends that item, and no longer,
    /// though its fix is made still: the item visited in its place waits for nothing of it. Red where nothing of the issue's
    /// triage is judged again as its reporter's item is ended, for the run is then said held until the fix ends.
    /// </summary>
    [Fact]
    public async Task ABlockerWhoseReportersWorkItemAnUpdateEnds_IsSaidToHoldNothing_ThoughItsFixIsMadeStill()
    {
        using var temp = new TempDirectory();
        var definition = Parse(WithAReviewThatReports());
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = ChangingOne();
        var mended = new StepStarts.Gate(runner.Starts);
        _ = runner
            .On("review", run => run.Spelling == "rounds.items[0].review"
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, preExisting: [new FlowPreExistingReport("a hole the review met", "what it is", "src/Parser.cs", "read the file and saw it", true)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("triage", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["course"] = "fix",
                ["title"] = run.Issue!.Title,
                ["description"] = "what it is",
                ["why"] = "it is in the work's way",
                ["where"] = new JsonArray("src/Parser.cs"),
                ["solution"] = "Parse each line once",
                ["days"] = 1,
                ["blocks"] = true,
            }))
            .OnAsync("mend", async (_, token) =>
            {
                await mended.Hand(token);
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });

        using (records)
        {
            var coordinator = CoordinatorOf(definition, runner, records, harness, layout);

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("recover.mend");
            _ = await UntilAsync(harness, layout, flow => Held(flow) is ["rounds.items[0].review"]);
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.Weighed(coordinator.OfferAmendmentAsync("the one item is different"))).How);

            // The item is ended for the update while the fix is held at work: nothing is said to hold the run any more.
            var ended = await UntilAsync(harness, layout, flow => flow.Steps.Any(step => step.Instance == "rounds.items[0]" && step.EndedFor == "u1") && Held(flow) is []);
            Assert.Equal(nameof(FlowInstanceState.Running), ended.Steps.Single(step => step.Instance == "recover").State);
            mended.TrySetResult();
            _ = await coordinator.Ends(session);

            Assert.Equal(["rounds.items[0].review", "rounds.items[1].review"], runner.Started.Where(started => started.Contains(".review", StringComparison.Ordinal)));
        }

        static IReadOnlyList<string?> Held(FlowFile flow) => [.. FlowBlocker.Holding(flow, FlowInstanceTree.Of(flow)).Select(blocker => blocker.Step)];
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
        var runner = ChangingOne();

        return runner.OnAsync(held, async (_, token) =>
        {
            if (Interlocked.Increment(ref runs) == 1)
            {
                await new StepStarts.Gate(runner.Starts).Hand(token);
            }

            return FlowStepResult.Ended(passed: true, HarnessExit.Success);
        });
    }

    /// <summary>How every instance of the first item's nested group, and the item itself, stands in the run's records: its state, and the update it was ended for.</summary>
    private static IReadOnlyList<(string Instance, string State, string? EndedFor)> NestedOf(HarnessFactory harness, OrchestratorLayout layout)
    {
        var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);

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

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            // The piece is placed while the lint and the nested catch-up are in flight; the catch-up ends first, which
            // ends every step of its group, and the lint after it.
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("rounds.items[0].lint");
            await runner.StartedAsync("rounds.items[0].reconcile.catch-up");
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.Weighed(coordinator.OfferAmendmentAsync("the one item is different"))).How);
            _ = await UntilAsync(harness, layout, flow => flow.Steps.Any(step => step.Instance == "rounds.items[0]" && step.EndedFor == "u1"));
            catchUp.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            _ = await UntilAsync(harness, layout, flow => flow.Steps.Any(step => step.Instance == "rounds.items[0].reconcile.catch-up" && step.State == nameof(FlowInstanceState.Done)));
            lint.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            _ = await coordinator.Ends(session);

            Assert.Equal("rounds.items[1].probe", coordinator.OpenQuestions.Single().AskedBy(coordinator));
            var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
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
        var runner = new FakeRunner();
        var caughtUp = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        _ = runner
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
            .OnAsync("catch-up", (run, _) => run.Spelling == "rounds.items[1].reconcile.catch-up" ? caughtUp.Hand() : Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success)));

        using (records)
        {
            var coordinator = CoordinatorOf(definition, runner, records, harness, layout);

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("rounds.items[1].reconcile.catch-up");
            Assert.Equal(nameof(FlowInstanceState.NotStarted), harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "rounds.items[1].make").State);
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.Weighed(coordinator.OfferAmendmentAsync("the two item is different"))).How);

            // The piece brings the second item to rest; its catch-up runs to its own end there, and it is visited again.
            _ = await UntilAsync(harness, layout, flow => flow.Steps.Any(step => step.Instance == "rounds.items[1]" && step.EndedFor == "u1"));
            caughtUp.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            _ = await coordinator.Ends(session);

            var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
            Assert.Equal((nameof(FlowInstanceState.Stopped), "u1"), (steps["rounds.items[1]"].State, steps["rounds.items[1]"].EndedFor));
            Assert.Equal("The two item", (steps["rounds.items[1]"].Item as JsonObject)?["title"]?.GetValue<string>());
            Assert.Equal("The two item, done differently", (steps["rounds.items[2]"].Item as JsonObject)?["title"]?.GetValue<string>());
            var piece = UpdatesOf(harness, layout).Updates.Single().ThePieces.Single();
            Assert.Equal(("rounds.items[1]", "rounds.items[2]"), (piece.Placed, piece.Again));
        }
    }

    /// <summary>
    /// A handoff turn a plan update asked, whose answer cannot be read past a place the walk could not see past, still
    /// leaves the step its handoff - the engine's - before the place is raised, ending the session 13 naming it.
    /// </summary>
    [Fact]
    public async Task AHandoffTurnAnUpdateAsked_WhoseAnswerMeetsAnUntoldPlace_LeavesItsHandoff_BeforeThePlaceIsRaised()
    {
        using var temp = new TempDirectory();
        var definition = Parse(WithReconcile());
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = HoldingFirst("settle");
        var untold = new UntoldPathException(Path.Combine(temp.Path, "locked", "x"), Path.Combine(temp.Path, "locked"), "is a directory this process may not look in");
        runner.Handoff = _ => Task.FromException<string?>(untold);

        using (records)
        {
            var coordinator = CoordinatorOf(definition, runner, records, harness, layout);

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("rounds.items[0].reconcile.settle");
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.Weighed(coordinator.OfferAmendmentAsync("the one item is different"))).How);
            var raised = await Assert.ThrowsAsync<UntoldPathException>(async () => await coordinator.Ends(session));

            Assert.Same(untold, raised);
            Assert.Equal("engine", coordinator.Instances["rounds.items[0].reconcile.settle"].Handoff?.By);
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

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            // The amendment reaches the session while the nested settle is in flight.
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("rounds.items[0].reconcile.settle");
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.Weighed(coordinator.OfferAmendmentAsync("the one item is different"))).How);
            _ = await coordinator.Ends(session);

            Assert.Equal("rounds.items[1].probe", coordinator.OpenQuestions.Single().AskedBy(coordinator));
            Assert.Equal(
                [
                    ("rounds.items[0]", nameof(FlowInstanceState.Stopped), "u1"),
                    ("rounds.items[0].reconcile", nameof(FlowInstanceState.Stopped), "u1"),
                    ("rounds.items[0].reconcile.catch-up", nameof(FlowInstanceState.Done), null),
                    ("rounds.items[0].reconcile.settle", nameof(FlowInstanceState.Stopped), "u1"),
                ],
                NestedOf(harness, layout));

            var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
            Assert.Equal("agent", steps["rounds.items[0].reconcile.settle"].Handoff?.By);
            Assert.Equal((nameof(FlowInstanceState.Skipped), "ended for update u1"), (steps["rounds.items[0].build"].State, steps["rounds.items[0].build"].SkippedBecause));
            Assert.Single(runner.Started, started => started == "rounds.items[0].reconcile.settle");

            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            var end = await coordinator.EndsAsync(Token);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        }
    }

    /// <summary>
    /// A reason step a plan update hands off keeps what its attempt made as its runner answers, once the handoff has ended
    /// the attempt: the account its runner gave on the attempt's entry - ended stopped, as the step stands, for the update -
    /// what its agent assumed and the skills it was given, in its own record, the step ended for the update all the same,
    /// what its runner met apart from the stop of its turn said after the update's words. Red where the answer of an attempt
    /// a handoff ended is dropped, and where what it met beside the stop is.
    /// </summary>
    [Fact]
    public async Task AReasonStepAPlanUpdateHandsOff_KeepsWhatItsAttemptMade_AsItsRunnerAnswers()
    {
        using var temp = new TempDirectory();
        var definition = Parse(WithReconcile());
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var assumed = new DssHarness.Core.Agents.AgentAssumption("the base", "it builds", "nothing said otherwise");
        var skill = new DssHarness.Core.Agents.AgentSkill("review", ".harness-config/skills", "SKILL.md", "digest", "folder digest", "skills/review");
        var runs = 0;
        var runner = ChangingOne();
        _ = runner.OnAsync("settle", async (run, _) =>
        {
            if (Interlocked.Increment(ref runs) > 1)
            {
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            }

            // Its handoff turn: the client ends the attempt with what it made.
            await runner.Starts.AskedAsync(run.Telling!.Handoff, Token);
            return FlowStepResult.Ended(passed: false, HarnessExit.Incomplete, "handed off") with
            {
                Attempt = new FlowStepAttempt(1) { Model = "model-one", Turns = 3 },
                Assumptions = [assumed],
                Skills = [skill],
                AnswersTheStop = true,
                BesideTheStop = "the disk is full",
            };
        });

        using (records)
        {
            // A clock that passes no bound of its own: the turn ends only as the step's runner answers it.
            var coordinator = CoordinatorOf(definition, runner, records, harness, layout, clock: new TimerClock());

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("rounds.items[0].reconcile.settle");
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.Weighed(coordinator.OfferAmendmentAsync("the one item is different"))).How);
            _ = await coordinator.Ends(session);

            Assert.Equal("rounds.items[1].probe", coordinator.OpenQuestions.Single().AskedBy(coordinator));
        }

        var settle = harness.OrchestrationStore.ReadSpeltStepRecord(layout, layout.OwnStepRecordFile("rounds.items[0].reconcile.settle"))!;
        var entry = Assert.Single(settle.Measure!.Attempts!);

        Assert.Equal<(string, string?, string?)>((nameof(FlowInstanceState.Stopped), "u1", "agent"), (settle.State, settle.EndedFor, settle.Handoff?.By));
        Assert.Equal((nameof(FlowInstanceState.Stopped), "model-one", (int?)3), (entry.Outcome, entry.Model, entry.Turns));
        Assert.Equal([assumed], settle.Assumptions!);
        Assert.Equal([skill], settle.Skills!);

        const string Met = "ended for update u1: its work item 'one' is done again, and another goes on from where it leaves the work. Then, met beside it: the disk is full.";
        Assert.Equal<(string?, string?)>((Met, Met), (settle.Error, entry.Error));
    }

    /// <summary>
    /// The handoff the engine writes for a reason step a plan update ends in order, where its agent gave no account, says
    /// in its first line why the agent gave none, as a pause's does, after the update's own words: here that its handoff
    /// turn passed its bound. Red where the update's words stand alone.
    /// </summary>
    [Fact]
    public async Task TheHandoffTheEngineWritesForAStepAnUpdateEnded_SaysWhyTheAgentGaveNone()
    {
        const string Why = $"{EndedForTheUpdate}; the agent's handoff turn passed its 180 s";

        using var temp = new TempDirectory();
        var definition = Parse(WithReconcile());
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var clock = new HeldClock();
        var runner = HoldingFirst("settle");
        runner.Handoff = _ => Task.FromResult<string?>(null);

        using (records)
        {
            var coordinator = CoordinatorOf(definition, runner, records, harness, layout, clock: clock);

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("rounds.items[0].reconcile.settle");
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.Weighed(coordinator.OfferAmendmentAsync("the one item is different"))).How);

            // The agent gives no answer within the turn's bound, and ends as it is stopped there.
            await clock.AskedAsync(TimeSpan.FromSeconds(180)).WaitAsync(Bound, Token);
            clock.Pass(TimeSpan.FromSeconds(180));
            _ = await coordinator.Ends(session);

            Assert.Equal("rounds.items[1].probe", coordinator.OpenQuestions.Single().AskedBy(coordinator));
            Assert.Equal(new FlowHandoff($"Written by the engine: {Why}.", "engine", Why), coordinator.Instances["rounds.items[0].reconcile.settle"].Handoff);
        }
    }

    /// <summary>
    /// The account a step's agent gave at a pause, which no prompt of the attempt after it holds yet, is never written over
    /// by the engine where a plan update ends that attempt and its agent gives none: it stands as the agent wrote it, for
    /// the step that goes on with the work. Red where the update's path writes the engine's over it.
    /// </summary>
    [Fact]
    public async Task AnAgentsAccountNoPromptHoldsYet_IsNotWrittenOver_WhereAnUpdateEndsItsStep()
    {
        const string Settle = "rounds.items[0].reconcile.settle";

        using var temp = new TempDirectory();
        var definition = Parse(WithReconcile());
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var account = new FlowHandoff("what I did, what is left, what I was in the middle of", "agent");

        using (records)
        {
            var runner = HandingOffFirst("settle");
            var coordinator = CoordinatorOf(definition, runner, records, harness, layout, clock: new TimerClock());

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync(Settle);
            coordinator.RequestPause("command");
            Assert.Equal(FlowRunStatus.Paused, (await coordinator.Ends(session)).Status);
            Assert.Equal(account, coordinator.Instances[Settle].Handoff);
        }

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            // The next attempt is ended for the update before its prompt holds the account, and its agent gives none.
            var runner = HandingOffFirst("settle");
            runner.Handoff = _ => Task.FromResult<string?>(null);
            var resumed = CoordinatorOf(definition, runner, again, harness, layout, ResumeOf(harness, layout, definition), clock: new TimerClock());

            var session = resumed.RunAsync(Token);
            await runner.StartedAsync(Settle);
            Assert.Equal(FlowHandedOver.Taken, (await resumed.Weighed(resumed.OfferAmendmentAsync("the one item is different"))).How);
            _ = await resumed.Ends(session);

            Assert.Equal((FlowInstanceState.Stopped, "u1", 2), (resumed.Instances[Settle].State, resumed.Instances[Settle].EndedFor, resumed.Instances[Settle].Attempt));
            Assert.Equal(account, resumed.Instances[Settle].Handoff);
        }
    }

    /// <summary>The runner of <see cref="WithReconcile"/> that changes "one", whose first run of <paramref name="held"/> answers once its agent is asked for its handoff, and every later run at once.</summary>
    private static FakeRunner HandingOffFirst(string held)
    {
        var runs = 0;
        var runner = ChangingOne();

        return runner.OnAsync(held, async (run, _) =>
        {
            if (Interlocked.Increment(ref runs) > 1)
            {
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            }

            await runner.Starts.AskedAsync(run.Telling!.Handoff, Token);
            return FlowStepResult.Ended(passed: false, HarnessExit.Incomplete, "handed off") with { AnswersTheStop = true };
        });
    }

    /// <summary>
    /// A reason step a plan update hands off whose runner outlives its handoff turn and the drain ends as the turn is over,
    /// stopped for the update and saying its runner did not end - in its own record, when it finished with it, and on its
    /// attempt's entry - before that runner answers, and the answer that comes later leaves the ending as it stands. A
    /// record an earlier release left of such a step - its visit over, its entry never ended - is ended at the resume:
    /// for the update, where its stream stopped, with the account the stream gives, nothing charged again, and written
    /// into the step's own record. Red where only the runner's answer ends such an attempt, where its ending says nothing of
    /// the runner, and where the resume leaves the entry open or ends it as one a crash cut off.
    /// </summary>
    [Fact]
    public async Task AReasonStepAPlanUpdateHandsOffWhoseRunnerOutlivesItsTurn_EndsAsTheTurnIsOver_AndAtAResumeOfAnEarlierReleasesRecord()
    {
        const string Settle = "rounds.items[0].reconcile.settle";
        const string ForTheUpdate = "ended for update u1: its work item 'one' is done again, and another goes on from where it leaves the work";
        const string Ended = $"{ForTheUpdate}, and its runner did not end within 90 s of the stop";

        using var temp = new TempDirectory();
        var definition = Parse(WithReconcile());
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var clock = new HeldClock();
        var runner = ChangingOne();
        var settle = runner.HoldPastItsStop("settle");

        using (records)
        {
            var coordinator = CoordinatorOf(definition, runner, records, harness, layout, clock: clock);

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync(Settle);
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.Weighed(coordinator.OfferAmendmentAsync("the one item is different"))).How);

            // The agent gives no answer: the turn's bound passes, then the drain's, its runner still going.
            await clock.AskedAsync(TimeSpan.FromSeconds(180)).WaitAsync(Bound, Token);
            clock.Pass(TimeSpan.FromSeconds(180));
            await clock.AskedAsync(TimeSpan.FromSeconds(90)).WaitAsync(Bound, Token);
            clock.Pass(TimeSpan.FromSeconds(90));
            _ = await UntilAsync(harness, layout, flow => flow.Steps.Any(step => step.Instance == Settle && step.Handoff is not null));

            var over = harness.OrchestrationStore.ReadStepRecord(layout.OwnStepRecordFile(Settle))!;
            Assert.Equal<(string, string?, string?, bool)>((nameof(FlowInstanceState.Stopped), "u1", Ended, true), (over.State, over.EndedFor, over.Error, over.FinishedAt is not null));

            var attempt = Assert.Single(over.Measure!.Attempts!);
            Assert.Equal<(string?, string?)>((nameof(FlowInstanceState.Stopped), Ended), (attempt.Outcome, attempt.Error));

            settle.SetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            _ = await coordinator.Ends(session);

            Assert.Equal("rounds.items[1].probe", coordinator.OpenQuestions.Single().AskedBy(coordinator));
        }

        var left = harness.OrchestrationStore.ReadStepRecord(layout.OwnStepRecordFile(Settle))!;
        var entry = Assert.Single(left.Measure!.Attempts!);
        Assert.Equal<(string?, string?, string?)>((Ended, nameof(FlowInstanceState.Stopped), Ended), (left.Error, entry.Outcome, entry.Error));

        // As an earlier release left it: the visit stopped for the update, and its attempt's entry never ended.
        var began = entry.Runs!.Single().StartedAt;
        harness.OrchestrationStore.WriteStepRecord(layout.OwnStepRecordFile(Settle), left with
        {
            Error = ForTheUpdate,
            FinishedAt = null,
            EndedIn = null,
            Measure = left.Measure with { Attempts = [new FlowStepAttempt(1, StartedAt: began, Reports: 1, Runs: [new FlowStepSpan(began)])] },
        });

        var (_, _, again) = Records("r1", temp.Path, definition);
        var account = new StreamEnded(new FlowCutAttempt(
            new FlowStepAttempt(0, Model: "model-one", Turns: 3),
            [new FlowTurnSpend(new DssHarness.Core.Agents.AgentUsage(600, 100, 0, 0, 0, 0), 0.25), new FlowTurnSpend(new DssHarness.Core.Agents.AgentUsage(60, 10, 0, 0, 0, 0), 0.125)],
            began.AddSeconds(5)));

        using (again)
        {
            var resumed = TestAdvice.Coordinator(
                definition,
                ChangingOne(),
                new RunnerFacts(),
                new JumpingClock(),
                inputs: new Dictionary<string, string> { ["request"] = "build the tool" },
                records: again,
                resume: ResumeOf(harness, layout, definition),
                streamAccount: account,
                updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            Assert.True(resumed.TryAnswer(resumed.OpenQuestions.Single().Id, "go", null, out _));
            var end = await resumed.EndsAsync(Token);

            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
            Assert.Equal([(Settle, 1)], account.Asked);
        }

        var spent = harness.OrchestrationStore.ReadFlow(layout)!.Spent;
        Assert.Equal((0, 0.0), (spent.Tokens, spent.Usd));

        var taken = harness.OrchestrationStore.ReadStepRecord(layout.OwnStepRecordFile(Settle))!;
        var settled = Assert.Single(taken.Measure!.Attempts!);

        Assert.Equal<(string?, string?, string?, int?, int?)>((nameof(FlowInstanceState.Stopped), ForTheUpdate, "model-one", 3, 1), (settled.Outcome, settled.Error, settled.Model, settled.Turns, settled.Reports));
        Assert.Equal([new FlowStepSpan(began, began.AddSeconds(5))], settled.Runs!);
        Assert.Equal((began.AddSeconds(5), null), (taken.FinishedAt, taken.Measure.WaitingOn));
    }

    /// <summary>The account of a step's stored stream, as a test writes it, naming each attempt it was asked of.</summary>
    private sealed class StreamEnded(FlowCutAttempt cut) : IFlowStreamAccount
    {
        /// <summary>Each attempt the account was asked of, by its step's spelling, in order.</summary>
        public List<(string Instance, int Attempt)> Asked { get; } = [];

        /// <inheritdoc/>
        public string? Account(FlowStepRun run) => null;

        /// <inheritdoc/>
        public Task<FlowCutAttempt?> AttemptOf(FlowStepRun run, CancellationToken cancellationToken)
        {
            Asked.Add((run.Spelling, run.Attempt));
            return Task.FromResult<FlowCutAttempt?>(cut);
        }
    }

    /// <summary>
    /// A session its cancellation token ends while a plan update's handoff turn runs ends once the turn has answered,
    /// keeping what the turn gave - the step stopped for the update, its handoff written, and what its runner answered of
    /// the attempt, the skills its agent was given among it, kept as the session ends - and decides nothing more: the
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
        var skill = new DssHarness.Core.Agents.AgentSkill("review", ".harness-config/skills", "SKILL.md", "digest", "folder digest", "skills/review");
        var runs = 0;
        var runner = ChangingOne();
        var handedOff = new StepStarts.Gate(runner.Starts);
        _ = runner.OnAsync("settle", async (run, _) =>
        {
            if (Interlocked.Increment(ref runs) > 1)
            {
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            }

            // Its handoff turn, answered only once the test lets it: the session waits on it as the token ends it.
            await runner.Starts.AskedAsync(run.Telling!.Handoff, Token);
            handingOff.TrySetResult();
            await handedOff.Hand(Token);
            return FlowStepResult.Ended(passed: false, HarnessExit.Incomplete, "handed off") with { Skills = [skill], AnswersTheStop = true };
        });

        using (records)
        {
            // A clock that passes no bound of its own: the turn ends only as the step's runner answers it.
            var coordinator = CoordinatorOf(definition, runner, records, harness, layout, clock: new TimerClock());

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            using var ending = CancellationTokenSource.CreateLinkedTokenSource(Token);
            var session = coordinator.RunAsync(ending.Token);
            await runner.StartedAsync("rounds.items[0].reconcile.settle");
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.Weighed(coordinator.OfferAmendmentAsync("the one item is different"))).How);
            await handingOff.Task.WaitAsync(Bound, Token);
            List<string> startedBefore = [.. runner.Started];

            await ending.CancelAsync();
            handedOff.SetResult();

            _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.WaitAsync(Bound, Token));

            var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);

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
            Assert.Equal([skill], harness.OrchestrationStore.ReadSpeltStepRecord(layout, layout.OwnStepRecordFile("rounds.items[0].reconcile.settle"))!.Skills!);
            Assert.DoesNotContain("rounds.items[0].build", steps.Keys);

            _ = await coordinator.EndsAsync(Token);

            Assert.Equal("rounds.items[1].probe", coordinator.OpenQuestions.Single().AskedBy(coordinator));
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

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            // The item is being brought to rest, the nested catch-up in flight, when the run is stopped.
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("rounds.items[0].reconcile.catch-up");
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.Weighed(coordinator.OfferAmendmentAsync("the one item is different"))).How);
            _ = await UntilAsync(harness, layout, flow => flow.Steps.Any(step => step.Instance == "rounds.items[0]" && step.EndedFor == "u1"));

            coordinator.RequestStop();
            var stopped = await coordinator.Ends(session);
            Assert.True(FlowRunStatus.Stopped == stopped.Status, stopped.Summary);
        }

        var (_, _, again) = Records("r1", temp.Path, definition);
        var resumedRunner = ChangingOne();

        using (again)
        {
            var resumed = CoordinatorOf(definition, resumedRunner, again, harness, layout, ResumeOf(harness, layout, definition));
            _ = await resumed.EndsAsync(Token);

            Assert.Equal("rounds.items[1].probe", resumed.OpenQuestions.Single().AskedBy(resumed));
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

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            // The process ends once the update is done, the nested catch-up still in flight; the session's own end is
            // never written.
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("rounds.items[0].reconcile.catch-up");
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.Weighed(coordinator.OfferAmendmentAsync("the one item is different"))).How);
            _ = await UntilAsync(harness, layout, _ => crashing.Ended);
            coordinator.RequestStop();
            _ = await coordinator.Ends(session);
        }

        // On disk: the nested catch-up in flight, as the crash left it.
        var cut = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "rounds.items[0].reconcile.catch-up");
        Assert.Equal((nameof(FlowInstanceState.Running), (string?)null), (cut.State, cut.EndedFor));

        var (_, _, again) = Records("r1", temp.Path, definition);
        var resumedRunner = ChangingOne();

        using (again)
        {
            var resumed = CoordinatorOf(definition, resumedRunner, again, harness, layout, ResumeOf(harness, layout, definition));
            _ = await resumed.EndsAsync(Token);

            Assert.Equal("rounds.items[1].probe", resumed.OpenQuestions.Single().AskedBy(resumed));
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
    /// A <c>forEach</c>'s visit in an instance of the work-item group whose own record is all that was written of its
    /// opening - an earlier release wrote the visit before its items - opens none of them at a resume where a plan update
    /// is bringing that instance to rest, or has: its work is done again, or taken back, in the instance visited in its
    /// place, whose own visit opens its own.
    /// </summary>
    /// <param name="atRest">Whether the instance had come to rest before the session ended.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AForEachsVisitRecordedAlone_InAnInstanceAnUpdateEnded_OpensNoItemAtTheResume(bool atRest)
    {
        using var temp = new TempDirectory();
        var definition = Parse(Flow.Replace(
            "          - name: probe\n",
            "          - name: reconcile\n            dependsOn: [make]\n            forEach: item.ownedPaths\n            steps:\n              - name: catch-up\n                type: orient\n          - name: probe\n",
            StringComparison.Ordinal).Replace(
            "            dependsOn: [make]\n            prompt: build.md\n",
            "            dependsOn: [make, reconcile]\n            prompt: build.md\n",
            StringComparison.Ordinal));
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = ChangingOne();
        var catchUp = runner.Hold("catch-up");

        // The process ends once the update is done, the item being brought to rest, or once the item has come to rest.
        var crashing = new CrashingRecords(
            records,
            updates => !atRest && updates.Updates.Any(update => update.State == FlowUpdateStates.Done),
            picksStep: (instance, to) => atRest && instance == "rounds.items[0]" && to == nameof(FlowInstanceState.Stopped));

        using (records)
        {
            var coordinator = CoordinatorOf(definition, runner, crashing, harness, layout);

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("rounds.items[0].reconcile[0].catch-up");
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.Weighed(coordinator.OfferAmendmentAsync("the one item is different"))).How);

            if (atRest)
            {
                _ = await UntilAsync(harness, layout, flow => flow.Steps.Any(step => step.Instance == "rounds.items[0]" && step.EndedFor == "u1"));
                _ = catchUp.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            }

            _ = await UntilAsync(harness, layout, _ => crashing.Ended);
            coordinator.RequestStop();
            _ = catchUp.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            _ = await coordinator.Ends(session);
        }

        // As an earlier release left the visit: its own record, and none of what it opened.
        _ = EarlierRelease.NamesOf072(layout);
        var left = harness.OrchestrationStore.ReadFlow(layout)!;
        var opened = left.Steps.Where(step => step.Instance.StartsWith("rounds.items[0].reconcile[", StringComparison.Ordinal)).ToList();
        Assert.Equal(["rounds.items[0].reconcile[0]", "rounds.items[0].reconcile[0].catch-up"], opened.Select(step => step.Instance));
        harness.OrchestrationStore.WriteFlow(layout, left with { Steps = [.. left.Steps.Where(step => !opened.Contains(step))] });

        foreach (var step in opened)
        {
            Directory.Delete(layout.StepDirectory(step.Instance), recursive: true);
        }

        var stands = atRest ? nameof(FlowInstanceState.Stopped) : nameof(FlowInstanceState.Running);
        Assert.Equal(
            [("rounds.items[0]", stands, "u1"), ("rounds.items[0].reconcile", stands, atRest ? "u1" : null)],
            left.Steps.Where(step => step.Instance is "rounds.items[0]" or "rounds.items[0].reconcile").Select(step => (step.Instance, step.State, step.EndedFor)));

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var resumed = CoordinatorOf(definition, ChangingOne(), again, harness, layout, ResumeOf(harness, layout, definition));
            _ = await resumed.EndsAsync(Token);

            Assert.Equal("rounds.items[1].probe", resumed.OpenQuestions.Single().AskedBy(resumed));
            var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps;
            Assert.DoesNotContain(steps, step => step.Instance.StartsWith("rounds.items[0].reconcile[", StringComparison.Ordinal));
            Assert.Equal(
                [
                    ("rounds.items[0]", nameof(FlowInstanceState.Stopped), "u1"),
                    ("rounds.items[0].reconcile", nameof(FlowInstanceState.Stopped), "u1"),
                    ("rounds.items[1].reconcile[0].catch-up", nameof(FlowInstanceState.Done), null),
                ],
                steps.Where(step => step.Instance is "rounds.items[0]" or "rounds.items[0].reconcile" or "rounds.items[1].reconcile[0].catch-up").Select(step => (step.Instance, step.State, step.EndedFor)));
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

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            // The run is paused safely while the nested settle is in flight: it hands off and stops.
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("rounds.items[0].reconcile.settle");
            coordinator.RequestPause("command");
            var paused = await coordinator.Ends(session);
            Assert.True(FlowRunStatus.Paused == paused.Status, paused.Summary);

            // The amendment is taken while the run is paused, and the next session plans it and places its piece.
            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("the one item is different", "amend-orchestrator-request", out var problem), problem ?? "taken");
            _ = await coordinator.EndsAsync(Token);

            Assert.Equal("rounds.items[1].probe", coordinator.OpenQuestions.Single().AskedBy(coordinator));
            Assert.Single(runner.Started, started => started == "rounds.items[0].reconcile.settle");

            var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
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

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("rounds.items[0].build");
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.Weighed(coordinator.OfferAmendmentAsync("the one item is different"))).How);
            _ = await coordinator.Ends(session);
            Assert.True(crashing.Ended);
        }

        // On disk: the old instance still being brought to rest, and its piece's entry naming no visit made again.
        Assert.Null(UpdatesOf(harness, layout).Updates.Single().ThePieces.Single().Again);
        var before = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "rounds.items[0]");
        Assert.Equal((nameof(FlowInstanceState.Running), "u1"), (before.State, before.EndedFor));

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var resumed = CoordinatorOf(definition, ChangingOne(), again, harness, layout, ResumeOf(harness, layout, definition));
            _ = await resumed.EndsAsync(Token);

            Assert.Equal("rounds.items[1].probe", resumed.OpenQuestions.Single().AskedBy(resumed));
            Assert.True(resumed.TryAnswer(resumed.OpenQuestions.Single().Id, "go", null, out _));
            var end = await resumed.EndsAsync(Token);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);

            var piece = UpdatesOf(harness, layout).Updates.Single().ThePieces.Single();
            Assert.Equal(("rounds.items[0]", "rounds.items[1]", "rounds.items[1].build", "done"), (piece.Placed, piece.Again, piece.CarriedBy, piece.Ended));
            var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps;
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
            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            _ = await coordinator.EndsAsync(Token);
            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("the one item is different", "amend-orchestrator-request", out var problem), problem ?? "taken");
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            _ = await coordinator.EndsAsync(Token);
            Assert.Equal("rounds.items[1].probe", coordinator.OpenQuestions.Single().AskedBy(coordinator));

            // The second update takes the item back while the visit made again is begun, and the process ends before
            // the update is done.
            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("leave the one item out", "amend-orchestrator-request", out problem), problem ?? "taken");
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            _ = await coordinator.EndsAsync(Token);
            Assert.True(crashing.Ended);
        }

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var resumed = CoordinatorOf(definition, ChangingThenRemovingOne(), again, harness, layout, ResumeOf(harness, layout, definition));
            _ = await resumed.EndsAsync(Token);

            // The instance the second update brought to rest is visited again for its piece, which takes the work back.
            var asked = resumed.OpenQuestions.Single();
            Assert.Equal(("rounds.items[2].probe", "removed|the one item is taken back"), (asked.AskedBy(resumed), string.Join('|', asked.Problem.Split('|')[..2])));
            Assert.True(resumed.TryAnswer(asked.Id, "go", null, out _));
            var end = await resumed.EndsAsync(Token);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);

            var piece = UpdatesOf(harness, layout).Updates.Single(update => update.Id == "u2").ThePieces.Single();
            Assert.Equal(("removed", "rounds.items[1]", "rounds.items[2]", "rounds.items[2].build", "done"), (piece.Kind, piece.Placed, piece.Again, piece.CarriedBy, piece.Ended));

            var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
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

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("rounds.items[0].build");
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.Weighed(coordinator.OfferAmendmentAsync("the one item is different"))).How);
            _ = await coordinator.Ends(session);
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
            _ = await resumed.EndsAsync(Token);

            var asked = resumed.OpenQuestions.Single();
            Assert.Equal("rounds.items[1].probe", asked.AskedBy(resumed));
            Assert.Equal(["changed", "the one item is done differently"], asked.Problem.Split('|')[..2]);
            Assert.DoesNotContain("rounds.items[0].build", resumedRunner.Started);

            Assert.True(resumed.TryAnswer(asked.Id, "go", null, out _));
            var end = await resumed.EndsAsync(Token);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);

            var piece = UpdatesOf(harness, layout).Updates.Single().ThePieces.Single();
            Assert.Equal(("rounds.items[0]", "rounds.items[1]", "rounds.items[1].build", "done"), (piece.Placed, piece.Again, piece.CarriedBy, piece.Ended));
            var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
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

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("rounds.items[0].build");
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.Weighed(coordinator.OfferAmendmentAsync("the one item is different"))).How);
            _ = await coordinator.Ends(session);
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
            _ = await resumed.EndsAsync(Token);

            // The resumed visit asks word for word as the crashed one did: the piece, its kind and the account of the
            // instance it replaces all read back from the visit's own record.
            var asked = resumed.OpenQuestions.Single();
            Assert.Equal(("rounds.items[1].probe", before), (asked.AskedBy(resumed), asked.Problem));

            Assert.True(resumed.TryAnswer(asked.Id, "go", null, out _));
            var end = await resumed.EndsAsync(Token);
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

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            _ = await coordinator.EndsAsync(Token);

            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("build the parser too", "amend-orchestrator-request", out var problem), problem ?? "taken");
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            _ = await coordinator.EndsAsync(Token);
            Assert.True(crashing.Ended);
        }

        // On disk: the new item made for the piece, and the update still under way.
        Assert.Equal(FlowUpdateStates.UnderWay, UpdatesOf(harness, layout).Updates.Single().State);
        Assert.Contains("rounds.items[1]", harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Select(step => step.Instance));

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var resumed = CoordinatorOf(definition, runner, again, harness, layout, ResumeOf(harness, layout, definition));
            _ = await resumed.EndsAsync(Token);

            Assert.Equal(("rounds.items[1].probe", "added|the parser is a second work item|"), (resumed.OpenQuestions.Single().AskedBy(resumed), resumed.OpenQuestions.Single().Problem));
            Assert.True(resumed.TryAnswer(resumed.OpenQuestions.Single().Id, "go", null, out _));
            var end = await resumed.EndsAsync(Token);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);

            var update = UpdatesOf(harness, layout).Updates.Single();
            var piece = update.ThePieces.Single();
            Assert.Equal((FlowUpdateStates.Done, "added", "rounds.items[1]", "rounds.items[1].build", "done"), (update.State, piece.Kind, piece.Placed, piece.CarriedBy, piece.Ended));

            var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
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

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("rounds.items[0].build");
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.Weighed(coordinator.OfferAmendmentAsync("the one item is different"))).How);

            // The old build is ended for the update, its runner still running: the visit made again waits on the claim
            // it still holds.
            var waiting = await UntilAsync(harness, layout, flow => flow.Steps.Any(step => step.Instance == "rounds.items[1].build" && step.WaitsOn.Contains(FlowWaits.Claim)));
            Assert.Equal((nameof(FlowInstanceState.Stopped), "u1"), waiting.Steps.Where(step => step.Instance == "rounds.items[0].build").Select(step => (step.State, step.EndedFor)).Single());
            Assert.DoesNotContain("rounds.items[1].build", runner.Started);

            // The old runner answers, and gives its claim back: the visit made again starts.
            deaf.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            _ = await coordinator.Ends(session);

            Assert.Equal("rounds.items[1].probe", coordinator.OpenQuestions.Single().AskedBy(coordinator));
            Assert.Contains("rounds.items[1].build", runner.Started);
        }
    }

    /// <summary>The run's records, which do <paramref name="before"/> once, on the loop's own thread, before the first change <paramref name="picks"/> chooses - by its kind, its instance and what it says - is written through.</summary>
    private sealed class BeforeTheChange(IFlowRecords inner, Func<FlowChangeKind, string?, string?, bool> picks, Action before) : RecordsOver(inner)
    {
        private bool _done;

        public override void Write(FlowChangeKind kind, FlowSnapshot snapshot, string? instance = null, string? from = null, string? to = null, int? attempt = null, string? detail = null)
        {
            if (!_done && picks(kind, snapshot.Said(instance), detail))
            {
                _done = true;
                before();
            }

            base.Write(kind, snapshot, instance, from, to, attempt, detail);
        }
    }

    /// <summary>
    /// A reason step of an instance an update brings to rest whose runner has answered, the loop not having read the answer
    /// yet, is asked for no handoff turn: the answer is read and ends the step as a machine step's ends one - done here, its
    /// output kept - never stopped for the update with a handoff in the place of what it answered; the instance then comes
    /// to rest and is visited again in its place. The build answers as the piece is placed, on the loop's own thread, which
    /// waits until the answer is in its channel: the pass that placed the piece settles the update's handoffs next, the
    /// answer unread. Red where the update asks the step for its handoff and stops it, its answer then dropped.
    /// </summary>
    [Fact]
    public async Task AReasonStepWhoseAnswerTheLoopHasNotReadYet_IsAskedForNoHandoffByAnUpdate_AndEndsByItsAnswer()
    {
        using var temp = new TempDirectory();
        var definition = Parse();
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = ChangingOne();
        var building = runner.Hold("build");
        const string Build = "rounds.items[0].build";
        FlowCoordinator? coordinator = null;

        using (records)
        {
            var placing = new BeforeTheChange(
                records,
                (kind, instance, detail) => kind == FlowChangeKind.Step && instance == "rounds.items[0]" && detail?.StartsWith("ended for update u1:", StringComparison.Ordinal) == true,
                () =>
                {
                    _ = building.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["built"] = "one" }));
                    coordinator!.Instances[Build].Runner!.Wait(Token);
                });
            coordinator = CoordinatorOf(definition, runner, placing, harness, layout);

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync(Build);
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.Weighed(coordinator.OfferAmendmentAsync("the one item is different"))).How);
            _ = await coordinator.Ends(session);

            var build = coordinator.Instances[Build];

            Assert.Equal<(FlowInstanceState, string?, string?, string?)>(
                (FlowInstanceState.Done, null, null, """{"built":"one"}"""),
                (build.State, build.EndedFor, build.Handoff?.By, build.Output?.ToJsonString()));
            Assert.Equal((nameof(FlowInstanceState.Stopped), "u1"), harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Where(step => step.Instance == "rounds.items[0]").Select(step => (step.State, step.EndedFor)).Single());
            Assert.Equal("rounds.items[1].probe", coordinator.OpenQuestions.Single().AskedBy(coordinator));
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

        var runner = new FakeRunner();
        _ = runner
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
                if (run.Spelling is not (First or Second))
                {
                    return FlowStepResult.Ended(passed: true, HarnessExit.Success);
                }

                inFlight[run.Spelling] = run;
                _ = await runner.Starts.AskedAsync(run.Telling!.Handoff, Token);

                // Asked: the other is looked for asked too, for a few seconds - one asked after this turn ended never is.
                var other = run.Spelling == First ? Second : First;
                var asked = false;

                for (var tries = 0; tries < 300 && !asked; tries++)
                {
                    asked = inFlight.TryGetValue(other, out var theOther) && theOther.Telling?.Asked is not null;

                    if (!asked)
                    {
                        await Task.Delay(10, Token);
                    }
                }

                sawTheOtherAsked[run.Spelling] = asked;
                return FlowStepResult.Ended(passed: false, HarnessExit.Incomplete, "handed off") with { AnswersTheStop = true };
            });

        using (records)
        {
            // A clock that ends no handoff turn by its bound: each turn ends as its agent answers.
            var coordinator = TestAdvice.Coordinator(definition, runner, new RunnerFacts(), new TimerClock(), inputs: new Dictionary<string, string> { ["request"] = "build the tool" }, records: records, updates: () => harness.OrchestrationStore.ReadFlowUpdates(layout));

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));

            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync(First);
            await runner.StartedAsync(Second);
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.Weighed(coordinator.OfferAmendmentAsync("both items are different"))).How);
            _ = await coordinator.Ends(session);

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

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            _ = await coordinator.EndsAsync(Token);

            // The first update changes the item under way: it is ended and visited again.
            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("the one item is different", "amend-orchestrator-request", out var first), first ?? "taken");
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            _ = await coordinator.EndsAsync(Token);
            Assert.Equal("rounds.items[1].probe", coordinator.OpenQuestions.Single().AskedBy(coordinator));

            // The second adds an item, the visit made again still waiting on its probe: its check is handed the round
            // with the one item visited again, once.
            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("build the parser too", "amend-orchestrator-request", out var second), second ?? "taken");
            _ = await coordinator.EndsAsync(Token);

            Assert.Equal(["one"], rounds[^1]!);

            // Both items end, and the run with them: each update done, its piece said done where it was placed.
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single(asked => asked.AskedBy(coordinator) == "rounds.items[2].probe").Id, "go", null, out _));
            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single(asked => asked.AskedBy(coordinator) == "rounds.items[1].probe").Id, "go", null, out _));
            var end = await coordinator.EndsAsync(Token);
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
        Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single(asked => asked.AskedBy(coordinator) == instance).Id, "go", null, out var refused), refused);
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
        => coordinator.OpenQuestions.Single(asked => asked.AskedBy(coordinator) == instance).Problem;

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

        var flow = harness.OrchestrationStore.ReadSpeltFlow(layout)!;
        var counted = harness.OrchestrationStore.ReadSpeltItems(layout);
        string? MadeIn(string item) => flow.Steps.Single(step => step.Instance == $"{item}.make").Made;

        Assert.Equal(
            [
                ("rounds.items[0]", "one", null, "rounds.items[0]", null, "rounds.items[0]"),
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
                + "whose work is over. Its record says it (`FlowStepRecord.CarriesOn`), settled as the instance is opened or made and changed by none after. An "
                + "item a `forEach` opens where its visit took no other's place is its own (`FlowCoordinator.CarryOnTheItemsBefore`), save one that joins its "
                + "round for a piece of a plan update it was owed, which the piece settles first, as it does an instance made for it. An instance made for a "
                + "piece is settled by the piece (`FlowCoordinator.Give`, the one owner of what a piece makes of an instance):",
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

        var flow = harness.OrchestrationStore.ReadSpeltFlow(layout)!;
        var carrying = flow.Steps.Last(step => step.Group && FlowWorkItems.NameOf(step.Item) == name);
        Assert.Equal((instance, withdrawn ? "u2" : "u1", carriesOn, againOf), (carrying.Instance, carrying.PieceOf, carrying.CarriesOn, carrying.AgainOf));
        Assert.Equal(carriesOn, harness.OrchestrationStore.ReadSpeltItems(layout).ItemOf($"{instance}.build"));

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
            Assert.Equal("rounds.items[1].probe", coordinator.OpenQuestions.Single().AskedBy(coordinator));
            _ = await GoAsync(coordinator, counting, "rounds.items[1].probe", 3);

            Assert.Equal("changed|the added item is done differently|", AskedBy(coordinator, "rounds.items[2].probe"));
            var end = await GoAsync(coordinator, counting, "rounds.items[2].probe", 1);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        }

        var added = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "rounds.items[2]");
        Assert.Equal(("u2", "rounds.items[2]", null), (added.PieceOf, added.CarriesOn, added.AgainOf));
    }

    /// <summary>
    /// A work item an update has visited again is carried on once its group is opened anew, whole: the opening is owed the
    /// change whose work failed, so its check is drawn again, and the instance made of the item done differently carries on
    /// the visit again, the newest instance of that work item. Red where the change is owed no more once its work failed.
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
        var rebuilt = 0;
        var runner = new FakeRunner()
            .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"), Item("two"))))
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = run.Read!["items"]!.ToNode()!.DeepClone(),
            }))
            .On("rebuild", _ => Interlocked.Increment(ref rebuilt) == 1
                ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "it did not build")
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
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

            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single(asked => asked.AskedBy(coordinator) == "rounds.items").Id, "retry", null, out var refused), refused);

            // The retry's visit is owed the change again, so its check is drawn again to open it from a list that holds it;
            // it makes an agent for each of its two items, and builds each.
            _ = await counting.EndedAsync(coordinator, 5);
            _ = await GoAsync(coordinator, counting, "rounds.items+2[0].probe", 1);
            var end = await GoAsync(coordinator, counting, "rounds.items+2[1].probe", 1);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        }

        var flow = harness.OrchestrationStore.ReadSpeltFlow(layout)!;
        var counted = harness.OrchestrationStore.ReadSpeltItems(layout);

        Assert.Equal("rounds.items", flow.Steps.Single(step => step.Instance == "rounds.items+2").InPlaceOf);
        Assert.Equal(
            [
                ("rounds.items+2[0]", "one", "rounds.items[2]", "rounds.items[0]"),
                ("rounds.items+2[1]", "two", "rounds.items[1]", "rounds.items[1]"),
                ("rounds.items[0]", "one", "rounds.items[0]", "rounds.items[0]"),
                ("rounds.items[1]", "two", "rounds.items[1]", "rounds.items[1]"),
                ("rounds.items[2]", "one", "rounds.items[0]", "rounds.items[0]"),
            ],
            flow.Steps
                .Where(step => FlowInstanceTree.Of(flow).ItemOrNone(step.Instance) == step.Instance)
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
            .On("make", run => run.Spelling == "rounds.items[2].make" && makeFails && Interlocked.Increment(ref making) == 1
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
            PlaceOf(harness.OrchestrationStore.ReadSpeltFlow(layout)!, "rounds.items[2]"));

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
                PlaceOf(harness.OrchestrationStore.ReadSpeltFlow(layout)!, "rounds.items[2]"));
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
            PlaceOf(harness.OrchestrationStore.ReadSpeltFlow(layout)!, "rounds.items[2]"));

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
            PlaceOf(harness.OrchestrationStore.ReadSpeltFlow(layout)!, "rounds.items[2]"));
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
            PlaceOf(harness.OrchestrationStore.ReadSpeltFlow(layout)!, "rounds.items[2]"));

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
        var builds = 0;
        var runner = Planning(null);
        var built = new StepStarts.Gate<FlowStepResult>(runner.Starts, inline: true);
        var planned = new StepStarts.Gate<FlowStepResult>(runner.Starts, inline: true);
        _ = runner
            .OnAsync("build", (_, token) => Interlocked.Increment(ref builds) == 1 ? built.Hand(token) : Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success)))
            .OnAsync("planupdate", (_, token) => planned.Hand(token));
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
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.Weighed(coordinator.OfferAmendmentAsync("the two item is different")).WaitAsync(counting.Token)).How);
            await runner.StartedAsync("planning.planupdate").WaitAsync(counting.Token);

            // The first build fails and stops the run: the second item's place is drawn NotRun as the item is, added.
            built.SetResult(FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "the one item did not build"));
            await coordinator.SettledAsync(counting);
            Assert.Equal(drawnAdded, PlaceOf(harness.OrchestrationStore.ReadSpeltFlow(layout)!, "rounds.items[1]"));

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
        Assert.Equal(crash ? drawnAdded : drawnAgain, PlaceOf(harness.OrchestrationStore.ReadSpeltFlow(layout)!, "rounds.items[1]"));

        var (_, _, resumedRecords) = Records("r1", temp.Path, definition);

        using (resumedRecords)
        {
            // The first build runs again, and its probe asks; answered, the first item's agent is closed, the second's
            // made, and the step the changed kind names runs, once, in the add step's name.
            var resumed = CoordinatorOf(definition, counting, resumedRecords, harness, layout, ResumeOf(harness, layout, definition));
            _ = await counting.EndedAsync(resumed, "rounds.items[0].build");
            Assert.True(resumed.TryAnswer(resumed.OpenQuestions.Single(asked => asked.AskedBy(resumed) == "rounds.items[0].probe").Id, "go", null, out var refused), refused);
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
            PlaceOf(harness.OrchestrationStore.ReadSpeltFlow(layout)!, "rounds.items[1]"));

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
    /// never admitted as the item's and left after, and the place drawn for the item's kind runs its carrier once. Where
    /// the process ends right after the write that makes that new attempt, its admission owed, the session after finds the
    /// carrier not started under the add step's name and leaves it, withdrawn before it started: the leaving takes the owed
    /// admission back, so the carrier is ended once, never admitted after it was left and ended again, and its record says
    /// no admission owed of a step skipped - one this build reads. Red there where the mark outlives NotStarted
    /// (FlowInstance.State), which writes a record the reader refuses. Each order is forced: the first build and the
    /// planning step are held by gates the test opens.
    /// </summary>
    /// <param name="cutAfterTheAttempt">Whether the process ends at the write that makes the carrier's new attempt.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AWaitingItemsCarrierThatFailedAtItsDrawForItsOldKind_IsLeftBeforeItsFailureRunsAgain_AndSkippedAsNotTheItems(bool cutAfterTheAttempt)
    {
        using var temp = new TempDirectory();
        const string Built = "          - name: build\n            type: reason\n";
        Assert.Contains(Built, Flow, StringComparison.Ordinal);
        var parsed = Parse(Flow.Replace(Built, Built + "            onFailure: stop\n", StringComparison.Ordinal));

        // No then: the plan stands as the planning step ends, and its piece is placed in the session the stop is ending.
        var definition = parsed with { Amend = parsed.Amend! with { Then = null }, MaxOpenAgents = 1 };
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var builds = 0;
        var runner = Planning(null);
        var built = new StepStarts.Gate<FlowStepResult>(runner.Starts, inline: true);
        var planned = new StepStarts.Gate<FlowStepResult>(runner.Starts, inline: true);
        _ = runner
            .OnAsync("build", (_, token) => Interlocked.Increment(ref builds) == 1 ? built.Hand(token) : Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success)))
            .OnAsync("planupdate", (_, token) => planned.Hand(token));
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
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.Weighed(coordinator.OfferAmendmentAsync("the two item is different")).WaitAsync(counting.Token)).How);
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
        var carrier = flow.Steps.Single(step => step.Is("rounds.items[1].build"));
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

        if (cutAfterTheAttempt)
        {
            var (_, _, cutRecords) = Records("r1", temp.Path, definition);

            using (cutRecords)
            {
                // The carrier's new attempt is written, owing its admission, and nothing after it reaches the disk: the first
                // build runs again in this process alone, and its probe asks.
                var cut = new CrashingRecords(cutRecords, _ => false, picksStep: (instance, to) => instance == "rounds.items[1].build" && to == nameof(FlowInstanceState.NotStarted));
                _ = await counting.EndedAsync(CoordinatorOf(definition, counting, cut, harness, layout, ResumeOf(harness, layout, definition)), "rounds.items[0].build");
                Assert.True(cut.Ended, "the process never ended at the carrier's new attempt");
            }

            var owed = harness.OrchestrationStore.ReadFlow(layout)!.Steps.Single(step => step.Is("rounds.items[1].build"));
            Assert.Equal((nameof(FlowInstanceState.NotStarted), 2, (bool?)true), (owed.State, owed.Attempt, owed.AdmissionOwed));
        }

        var (_, _, resumedRecords) = Records("r1", temp.Path, definition);

        using (resumedRecords)
        {
            // The first build runs again, and its probe asks; answered, the first item's agent is closed, the second's
            // made, and the step the changed kind names runs, once, in the add step's name - the old carrier never.
            var resumed = CoordinatorOf(definition, counting, resumedRecords, harness, layout, ResumeOf(harness, layout, definition));
            _ = await counting.EndedAsync(resumed, "rounds.items[0].build");
            Assert.True(resumed.TryAnswer(resumed.OpenQuestions.Single(asked => asked.AskedBy(resumed) == "rounds.items[0].probe").Id, "go", null, out var refused), refused);
            _ = await counting.EndedAsync(resumed, "rounds.items[0].drop", "rounds.items[1].make", "rounds.items[1].build+2");
            Assert.Equal("changed|the two item is done differently|", AskedBy(resumed, "rounds.items[1].probe"));
        }

        // Where the cut left the carrier not started, the session after left it before anything admitted it: withdrawn, the
        // one ending it was given, its record owing nothing.
        var after = harness.OrchestrationStore.ReadSpeltFlow(layout)!;
        const string Withdrawn = "withdrawn before it started: its work item is 'changed' now, and its place is drawn again for it";
        Assert.Equal(
            [
                ("rounds.items[1].build", "rounds.items.build", nameof(FlowInstanceState.Skipped), 1, cutAfterTheAttempt ? Withdrawn : NotTheItems),
                ("rounds.items[1].build+2", "rounds.items.rebuild", nameof(FlowInstanceState.Done), 2, null),
                ("rounds.items[1].rebuild", "rounds.items.rebuild", NotRun, 1, Ended),
                ("rounds.items[1].withdraw", "rounds.items.withdraw", NotRun, 1, Ended),
                ("rounds.items[1].withdraw+2", "rounds.items.withdraw", nameof(FlowInstanceState.Skipped), 2, NotTheItems),
            ],
            PlaceOf(after, "rounds.items[1]"));
        var carried = after.Steps.Single(step => step.Instance == "rounds.items[1].build");
        Assert.Equal((2, (bool?)null), (carried.Attempt, carried.AdmissionOwed));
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
        var builds = 0;
        var runner = Planning(null);
        var built = new StepStarts.Gate<FlowStepResult>(runner.Starts, inline: true);
        var held = new StepStarts.Gate<FlowStepResult>(runner.Starts, inline: true);
        var planned = new StepStarts.Gate<FlowStepResult>(runner.Starts, inline: true);
        _ = runner
            .OnAsync("build", (run, token) => run.Spelling switch
            {
                "rounds.items[0].build" when Interlocked.Increment(ref builds) == 1 => built.Hand(token),
                "rounds.items[1].build" => held.Hand(token),
                _ => Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success)),
            })
            .OnAsync("planupdate", (_, token) => planned.Hand(token));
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
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.Weighed(coordinator.OfferAmendmentAsync("the two item is different")).WaitAsync(counting.Token)).How);
            await runner.StartedAsync("planning.planupdate").WaitAsync(counting.Token);

            // The first build fails and stops the run: the second item's steps after its build, never drawn, are drawn
            // NotRun - its probe because the run ended before it, its drop behind that probe.
            built.SetResult(FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "the one item did not build"));
            await coordinator.SettledAsync(counting);
            Assert.Equal(leftByTheStop, LeftOf(harness.OrchestrationStore.ReadSpeltFlow(layout)!));

            // The planning step ends with a changed piece for the item that has begun, which is brought to rest: its build is
            // ended in order, the visit made again in its place is recorded, and the process ends at the write that would
            // have ended the item stopped for the update.
            planned.SetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: TwoDoneDifferently()));
            var end = await counting.Ended(session);
            Assert.True(FlowRunStatus.Failed == end.Status, end.Summary);
            Assert.True(crashing.Ended, "the process never ended at the item's rest");
        }

        var crashed = harness.OrchestrationStore.ReadSpeltFlow(layout)!;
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

        var after = harness.OrchestrationStore.ReadSpeltFlow(layout)!;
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
        var builds = 0;
        var runner = new FakeRunner();
        var built = new StepStarts.Gate<FlowStepResult>(runner.Starts, inline: true);
        var planning = new StepStarts.Gate<FlowStepResult>(runner.Starts, inline: true);
        _ = runner
            .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"))))
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject
            {
                ["ok"] = true,
                ["problems"] = new JsonArray(),
                ["items"] = run.Read!["items"]!.ToNode()!.DeepClone(),
            }))
            .OnAsync("build", (run, token) => run.Spelling == "rounds.items[0].build" && Interlocked.Increment(ref builds) == 1
                ? built.Hand(token)
                : Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success)))
            .OnAsync("planupdate", (_, token) => planning.Hand(token));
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
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.Weighed(coordinator.OfferAmendmentAsync("the one item is different")).WaitAsync(counting.Token)).How);
            await runner.StartedAsync("planning.planupdate").WaitAsync(counting.Token);

            // The build fails and stops the run; then the planning step ends with the piece naming its item, which is brought
            // to rest and visited again in its place - its failure given up for the update, saying so.
            built.SetResult(FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "the one item did not build"));
            await coordinator.SettledAsync(counting);
            planning.SetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success, output: planned));
            var end = await counting.Ended(session);
            Assert.True(FlowRunStatus.Failed == end.Status, end.Summary);
        }

        var atRest = harness.OrchestrationStore.ReadSpeltFlow(layout)!;
        var build = atRest.Steps.Single(step => step.Instance == "rounds.items[0].build");
        var item = atRest.Steps.Single(step => step.Instance == "rounds.items[0]");
        Assert.Equal(
            (nameof(FlowInstanceState.Failed), 1, (string?)null, nameof(FlowInstanceState.Stopped), "u1"),
            (build.State, build.Attempt, build.Failure, item.State, item.EndedFor));
        Assert.Equal(
            ["its failure is given up for update u1: the work item it is a step of is ended for that update, and nothing of it runs again"],
            SpeltRun.ReadEvents(layout).Events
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
            Assert.Equal("rounds.items[1].probe", resumed.OpenQuestions.Single().AskedBy(resumed));
        }

        var after = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "rounds.items[0].build");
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
    /// link - and the run's status, an entry for each step of the chain, is written as a pass ends, never at each step's
    /// change. Counted by the steps the session takes, the status's entries among them, at three lengths of the chain,
    /// never by a clock.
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

            Assert.Equal(length, harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Count(step => step.State == nameof(FlowInstanceState.NotRun)));
            var (_, _, resumedRecords) = Records("r1", temp.Path, definition);

            using (resumedRecords)
            {
                // The session that takes the run up takes the chain back and draws it again behind the first step's new
                // attempt, which fails again and stops the run.
                var resumed = CoordinatorOf(definition, counting, resumedRecords, harness, layout, ResumeOf(harness, layout, definition));
                counted[length] = await DssHarness.Core.Work.CountedAsync(async () => _ = await counting.EndedAsync(resumed, "a"));
            }

            Assert.Equal(length, harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Count(step => step.State == nameof(FlowInstanceState.NotRun)));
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
        var builds = 0;
        var runner = Planning(TwoDoneDifferently);
        var built = new StepStarts.Gate<FlowStepResult>(runner.Starts, inline: true);
        _ = runner
            .OnAsync("build", (_, token) => Interlocked.Increment(ref builds) == 1 ? built.Hand(token) : Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success)));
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
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.Weighed(coordinator.OfferAmendmentAsync("the two item is different")).WaitAsync(counting.Token)).How);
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
            PlaceOf(harness.OrchestrationStore.ReadSpeltFlow(layout)!, "rounds.items[1]"));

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
        var builds = 0;
        var runner = Planning(() => Concluded(new JsonArray(Piece("removed", Item("two"), "the two item is withdrawn")), Item("one")));
        var built = new StepStarts.Gate<FlowStepResult>(runner.Starts, inline: true);
        _ = runner
            .OnAsync("build", (_, token) => Interlocked.Increment(ref builds) == 1 ? built.Hand(token) : Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success)));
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
            Assert.Equal(FlowHandedOver.Taken, (await coordinator.Weighed(coordinator.OfferAmendmentAsync("leave the two item out")).WaitAsync(counting.Token)).How);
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
            Assert.Equal("rounds.items[0].probe", resumed.OpenQuestions.Single().AskedBy(resumed));
        }

        var after = harness.OrchestrationStore.ReadSpeltFlow(layout)!;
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
        Assert.Equal(place, PlaceOf(harness.OrchestrationStore.ReadSpeltFlow(layout)!, "rounds.items[1]"));
        var piece = UpdatesOf(harness, layout).Updates.Single().ThePieces.Single();
        Assert.Equal(("added", "rounds.items[1]", "rounds.items[1].build"), (piece.Kind, piece.Placed, piece.CarriedBy));

        if (path == "an older build's records")
        {
            // The records as an older build could leave them: the item given a changed piece once its place had run as added.
            _ = EarlierRelease.NamesOf072(layout);
            var updates = harness.OrchestrationStore.ReadFlowUpdates(layout)!;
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

            Assert.Equal(place, PlaceOf(harness.OrchestrationStore.ReadSpeltFlow(layout)!, "rounds.items[1]"));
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
        Assert.Equal(visits, harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Where(step => step.Step == "tidy").Select(step => (step.Instance, step.Attempt, step.State, step.Failure, step.Retried)));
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
            Assert.Equal(asking, coordinator.OpenQuestions.Select(asked => asked.AskedBy(coordinator)));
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
        Assert.Equal(steps, harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Select(step => (step.Instance, step.Attempt, step.State, step.Failure, step.Retried)));
        Assert.Contains(
            "always run even where the dependencies did not reach this step - in a run a failure ended, whatever it left unfinished of them - once a session after the rest of it - one in a group's visit that has "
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
            Assert.Equal(["report"], coordinator.OpenQuestions.Select(asked => asked.AskedBy(coordinator)));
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
                    harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Where(step => step.Step == "report").Select(step => (step.Instance, step.State)));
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
        Assert.Equal(steps, harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Select(step => (step.Instance, step.Attempt, step.State, step.Failure, step.Retried)));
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
            harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Where(step => step.Step == "block.tidy").Select(step => (step.Instance, step.Visit, step.State)));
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
            Assert.True(resumed.TryAnswer(resumed.OpenQuestions.Single(asked => asked.AskedBy(resumed) == "gate1").Id, "go", null, out var refused), refused);
            var end = await counting.EndedAsync(resumed, "next1", "report+2");
            Assert.True(FlowRunStatus.Paused == end.Status, end.Summary);
            Assert.Equal([("pause", "gate2"), ("recoveryBound", "report+2")], resumed.OpenQuestions.Select(asked => (asked.Kind, asked.AskedBy(resumed))));
        }

        var (_, _, third) = Records("r1", temp.Path, definition);

        using (third)
        {
            // The second gate answered, the work after it runs - and report, failed on its question, is left to its answer:
            // never drawn again beside it, so the recovery's bound is asked once.
            var resumed = CoordinatorOf(definition, counting, third, harness, layout, ResumeOf(harness, layout, definition));
            Assert.True(resumed.TryAnswer(resumed.OpenQuestions.Single(asked => asked.AskedBy(resumed) == "gate2").Id, "go", null, out var refused), refused);
            var end = await counting.EndedAsync(resumed, "next2");
            Assert.True(FlowRunStatus.Paused == end.Status, end.Summary);
            Assert.Equal([("recoveryBound", "report+2")], resumed.OpenQuestions.Select(asked => (asked.Kind, asked.AskedBy(resumed))));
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

        var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps;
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
            Assert.True(resumed.TryAnswer(resumed.OpenQuestions.Single(asked => asked.AskedBy(resumed) == "gate1").Id, "go", null, out var refused), refused);
            var end = await counting.EndedAsync(resumed, "next1", "tidy.note+2");
            Assert.True(FlowRunStatus.Paused == end.Status, end.Summary);
            Assert.Equal([("pause", "gate2"), ("visitBound", "tidy.note+2")], resumed.OpenQuestions.Select(asked => (asked.Kind, asked.AskedBy(resumed))));
        }

        var (_, _, third) = Records("r1", temp.Path, definition);

        using (third)
        {
            // The second gate answered, the work after it runs - and note, failed on its question, is left to its answer:
            // never drawn again beside it, nor fix raised for it again, so the bound is asked once, and tidy stands open.
            var resumed = CoordinatorOf(definition, counting, third, harness, layout, ResumeOf(harness, layout, definition));
            Assert.True(resumed.TryAnswer(resumed.OpenQuestions.Single(asked => asked.AskedBy(resumed) == "gate2").Id, "go", null, out var refused), refused);
            var end = await counting.EndedAsync(resumed, "next2");
            Assert.True(FlowRunStatus.Paused == end.Status, end.Summary);
            Assert.Equal([("visitBound", "tidy.note+2")], resumed.OpenQuestions.Select(asked => (asked.Kind, asked.AskedBy(resumed))));
        }

        var standing = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps;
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

        var ended = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps;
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
                harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Select(step => (step.Instance, step.State, step.Failure)));
        }

        var (_, _, second) = Records("r1", temp.Path, definition);

        using (second)
        {
            // The session that takes the run up asks nothing again: the step waits on the one question, paused.
            var resumed = CoordinatorOf(definition, counting, second, harness, layout, ResumeOf(harness, layout, definition));
            var end = await counting.EndedAsync(resumed, 0);
            Assert.True(FlowRunStatus.Paused == end.Status, end.Summary);
            Assert.Equal([("failure", "work")], resumed.OpenQuestions.Select(asked => (asked.Kind, asked.AskedBy(resumed))));
        }

        Assert.Equal(
            [("work", 1, nameof(FlowInstanceState.Paused), (string?)null)],
            harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Select(step => (step.Instance, step.Attempt, step.State, step.Failure)));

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
            harness.OrchestrationStore.ReadSpeltQuestions(layout)!.Questions.Select(question => (question.Kind, question.State)));
        Assert.Equal(
            [("work", 2, nameof(FlowInstanceState.Done), (string?)null)],
            harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Select(step => (step.Instance, step.Attempt, step.State, step.Failure)));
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

        _ = EarlierRelease.NamesOf072(layout);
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
        (string, string?, string?)[] carrying = [("rounds.items[0]", "rounds.items[0]", null), ("rounds.items[1]", "rounds.items[1]", null), ("rounds.items[2]", "rounds.items[0]", null)];
        Assert.Equal(
            carrying,
            harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Where(step => step.CarriesOn is not null || step.InPlaceOf is not null).Select(step => (step.Instance, step.CarriesOn, step.InPlaceOf)));
        Assert.Equal(2 * carrying.Length, EarlierRelease.StepsOf072(layout));
        var (_, _, resumedRecords) = Records("r1", temp.Path, definition);

        using (resumedRecords)
        {
            // The carrier runs again, and its probe asks: the add step's own record and the alternative that is not the item's
            // are skipped, never asked.
            var resumed = CoordinatorOf(definition, counting, resumedRecords, harness, layout, ResumeOf(harness, layout, definition));
            _ = await counting.EndedAsync(resumed, "rounds.items[2].build+2");
        }

        var after = harness.OrchestrationStore.ReadSpeltFlow(layout)!;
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
            .On("build", run => run.Spelling == "rounds.items[1].build" && Interlocked.Increment(ref builds) == 1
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

        Assert.Equal(place, PlaceOf(harness.OrchestrationStore.ReadSpeltFlow(layout)!, "rounds.items[1]"));

        // The records as release 0.7.2 left them: it gave the item that waited the piece as a changed one, its place drawn
        // and run as it was - the other alternative failed beside its carrier, where it failed it - and wrote none of what
        // it never wrote: whose work item each of the two items carries on, in each item's own record and the index.
        _ = EarlierRelease.NamesOf072(layout);
        var updates = harness.OrchestrationStore.ReadFlowUpdates(layout)!;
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

        Assert.Equal(4, EarlierRelease.StepsOf072(layout));
        var (_, _, resumedRecords) = Records("r1", temp.Path, definition);

        using (resumedRecords)
        {
            // The carrier that release ran is the item's step: its failure's new attempt runs, and its probe asks of the
            // piece; the other alternative's is skipped, never asked.
            var resumed = CoordinatorOf(definition, counting, resumedRecords, harness, layout, ResumeOf(harness, layout, definition));
            _ = await counting.EndedAsync(resumed, "rounds.items[1].build");
            Assert.Equal("changed|another two is added|", AskedBy(resumed, "rounds.items[1].probe"));
        }

        var after = harness.OrchestrationStore.ReadSpeltFlow(layout)!;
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

        var flow = harness.OrchestrationStore.ReadSpeltFlow(layout)!;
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
            .On("make", run => run.Spelling == "rounds.items[2].make"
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
            Assert.Contains(coordinator.OpenQuestions, asked => asked.AskedBy(coordinator) == "rounds.items[2].make");

            // The second brings that visit to rest, its question withdrawn: the update, its check, and the visit made again
            // in its place - its make and the step that carries it.
            await AmendAsync(coordinator, counting, "do it differently again", 4);
            Assert.DoesNotContain(coordinator.OpenQuestions, asked => asked.AskedBy(coordinator) == "rounds.items[2].make");
        }

        var flow = harness.OrchestrationStore.ReadSpeltFlow(layout)!;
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
    /// A group that carries a work item in the add step's place runs again under the add step's name when its failure is
    /// retried by the answer to its question, as a new visit of the whole place: its steps run once more, the alternative
    /// beside it skipped again with it. A session that takes up the run its failure stopped takes it up where it stood: the
    /// same visit of the place goes on, its failed step run again and nothing else of the place.
    /// </summary>
    /// <param name="policy">The carrier's onFailure: pause asks, and stop ends the run.</param>
    [Theory]
    [InlineData("pause")]
    [InlineData("stop")]
    public async Task AGroupThatCarriesAWorkItem_RunsAgainAsANewVisitOfThePlaceAtARetry_AndGoesOnInItsVisitAtAResume(string policy)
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
                var failed = coordinator.OpenQuestions.Single(asked => asked.AskedBy(coordinator) == "rounds.items[2].build");
                Assert.Equal("'rounds.items[2].probe' waits on this. No 'fix' is offered: the workflow has no recovery, which would carry a solution out", failed.Means);
                Assert.True(coordinator.TryAnswer(failed.Id, "retry", null, out var refused), refused);
                _ = await counting.EndedAsync(coordinator, "rounds.items[2].build+2.rework");
            }
        }

        if (policy == "stop")
        {
            // The failure ended the run; the session that takes it up, the second item's probe still asking, is not refused
            // for that question: it goes on with the group where it stood, its failed step run again, and ends on the question.
            var (_, _, resumedRecords) = Records("r1", temp.Path, definition);

            using (resumedRecords)
            {
                var resumed = CoordinatorOf(definition, counting, resumedRecords, harness, layout, ResumeOf(harness, layout, definition));
                _ = await counting.EndedAsync(resumed, "rounds.items[2].build.rework");
                Assert.Contains(resumed.OpenQuestions, asked => asked.AskedBy(resumed) == "rounds.items[1].probe");
            }

            Assert.Contains(
                "an open question is refused only where nothing can run until a question is answered - no stop asked between sessions left for the start to "
                    + "apply (`FlowCoordinator.StopNotApplied`, as the start found it: it ends the session stopped, as below), no step that starts (once the "
                    + "schedule has made its "
                    + "round of decisions over what the start freed, as every pass makes it before it draws - drawn it, ended the groups it ended, settled "
                    + "what it settled: `FlowCoordinator.DecideWhatFollows` - a group a failure's stop ended and the start opens again as a retry opens it "
                    + "among it, and a step that group's ending frees where its members all end as they are drawn: "
                    + "`FlowCoordinator.NothingGoesOnBesideAQuestion`), no redirect",
                Prose.Document("docs", "architecture.md"),
                StringComparison.Ordinal);
        }

        Assert.Equal(
            policy == "stop"
            ? [
                ("rounds.items[2].build", "rounds.items.rebuild", nameof(FlowInstanceState.Done), 1, null),
                ("rounds.items[2].withdraw", "rounds.items.withdraw", nameof(FlowInstanceState.Skipped), 1, "not this work item's: it is 'changed', and 'rebuild' carries it"),
            ]
            : [
                ("rounds.items[2].build", "rounds.items.rebuild", nameof(FlowInstanceState.Failed), 1, null),
                ("rounds.items[2].build+2", "rounds.items.rebuild", nameof(FlowInstanceState.Done), 2, null),
                ("rounds.items[2].withdraw", "rounds.items.withdraw", nameof(FlowInstanceState.Skipped), 1, "not this work item's: it is 'changed', and 'rebuild' carries it"),
                ("rounds.items[2].withdraw+2", "rounds.items.withdraw", nameof(FlowInstanceState.Skipped), 2, "not this work item's: it is 'changed', and 'rebuild' carries it"),
            ],
            PlaceOf(harness.OrchestrationStore.ReadSpeltFlow(layout)!, "rounds.items[2]"));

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
            .On("make", run => run.Spelling == "rounds.items[2].make" && path == "a stop and its resume" && Interlocked.Increment(ref making) == 1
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
            harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps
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

        var steps = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.ToDictionary(step => step.Instance, StringComparer.Ordinal);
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
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single(asked => asked.AskedBy(coordinator).EndsWith(".decide", StringComparison.Ordinal)).Id, "stop", null, out var refused), refused);
            _ = await counting.EndedAsync(coordinator, 0);
        }

        var flow = harness.OrchestrationStore.ReadSpeltFlow(layout)!;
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
            PlaceOf(harness.OrchestrationStore.ReadSpeltFlow(layout)!, "rounds.items[2]"));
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
            PlaceOf(harness.OrchestrationStore.ReadSpeltFlow(layout)!, "rounds.items[2]"));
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
            PlaceOf(harness.OrchestrationStore.ReadSpeltFlow(layout)!, "rounds.items[2]"));
        Assert.Equal("stay", harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "rounds.items[2].build+2").Output?["answer"]?.GetValue<string>());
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
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single(asked => asked.AskedBy(coordinator) == "rounds.items[2].build").Id, "retry", null, out var refused), refused);
            _ = await counting.EndedAsync(coordinator, 0);
        }

        Assert.Equal(
            [
                ("rounds.items[2].build", "rounds.items.rebuild", nameof(FlowInstanceState.Skipped), 1, "its when read false"),
                ("rounds.items[2].withdraw", "rounds.items.withdraw", nameof(FlowInstanceState.Skipped), 1, "not this work item's: it is 'changed', and 'rebuild' carries it"),
            ],
            PlaceOf(harness.OrchestrationStore.ReadSpeltFlow(layout)!, "rounds.items[2]"));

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
    /// The step that carries a changed work item in the add step's place, waiting for the item's agent, which another step
    /// of the place works in, as a redirect back to the item's make is decided, is held by that redirect under the add step's
    /// name - the name it is drawn by, never its own: the agent that step gives up while the redirect waits for another step
    /// it resets to end starts nothing of the place, and the carrier runs once, after the run went back. Red where what a
    /// redirect owed keeps from starting is asked by the step's own name (FlowCoordinator.FrozenBy, read by HoldOf and
    /// AskTheHeld): the carrier starts in the agent given up, and the redirect runs it again.
    /// </summary>
    [Fact]
    public async Task ACarrierWaitingForItsAgent_IsHeldByARedirectOwedUnderTheAddStepsName_AndRunsOnceAfterIt()
    {
        using var temp = new TempDirectory();
        var definition = Parse(FlowWithPlace(
            "          - name: hog\n            type: reason\n            agent: builder\n            in: make\n            dependsOn: [make]\n            prompt: hog.md\n            outputs: out.json\n            when: piece.kind == 'changed'\n"
            + PlaceSteps
            + "          - name: slow\n            type: orient\n            dependsOn: [make]\n            when: piece.kind == 'changed'\n"
            + "          - name: tick\n            type: orient\n            when: piece.kind == 'changed'\n"
            + "          - name: remake\n            type: orient\n            on: {step: tick, outcome: success}\n            then: make\n"));
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        var rebuilt = 0;
        var runner = DoingTheOneItemAgain();
        // Made without asynchronous continuations: each end is posted before its completion returns, so the session has
        // read it once it has read what is posted after (FlowSettling.SettledAsync).
        var hogEnds = new StepStarts.Gate<FlowStepResult>(runner.Starts, inline: true);
        var slowEnds = new StepStarts.Gate<FlowStepResult>(runner.Starts, inline: true);
        var tickEnds = new StepStarts.Gate<FlowStepResult>(runner.Starts, inline: true);
        _ = runner
            .On("rebuild", _ =>
            {
                var asked = Interlocked.Increment(ref rebuilt);
                return FlowStepResult.Ended(passed: asked > 0, HarnessExit.Success);
            })
            .OnAsync("hog", (run, _) =>
            {
                if (run.Spelling != "rounds.items[2].hog")
                {
                    return Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
                }

                return hogEnds.Hand();
            })
            .OnAsync("slow", (run, _) =>
            {
                if (run.Spelling != "rounds.items[2].slow")
                {
                    return Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
                }

                return slowEnds.Hand();
            })
            .OnAsync("tick", (_, _) =>
            {
                return tickEnds.Hand();
            });
        using var counting = new SessionSteps(runner, Token);

        using (records)
        {
            var coordinator = CoordinatorOf(definition, counting, records, harness, layout);

            // The pause asks the runner for nothing: nothing runs before it is answered.
            _ = await counting.EndedAsync(coordinator, 0);

            // Each item is made and built; the first ends, and the second waits at its probe.
            _ = await GoAsync(coordinator, counting, "ask", 7);
            _ = await GoAsync(coordinator, counting, "rounds.items[0].probe", 1);

            // The update, its check and the make of the visit again; hog works in the item's agent, so the rebuild that
            // carries the item waits for it; slow runs, and tick.
            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("do the one item differently", "amend-orchestrator-request", out var problem), problem ?? "taken");
            counting.WorkIs(10);
            var session = coordinator.RunAsync(counting.Token);
            await runner.StartedAsync("rounds.items[2].hog");
            await runner.StartedAsync("rounds.items[2].slow");
            await runner.StartedAsync("rounds.items[2].tick");
            await coordinator.SettledAsync(counting);
            Assert.Equal(0, rebuilt);

            // tick ends: remake sends the run back to the make, a redirect that waits for slow to end.
            tickEnds.SetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            await coordinator.SettledAsync(counting);

            // hog ends, though the redirect resets it: the rebuild, held by the redirect under the add step's name, does not
            // start in the agent it gave up.
            hogEnds.SetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            await coordinator.SettledAsync(counting);
            Assert.Equal(0, rebuilt);

            // slow ends: the redirect goes, and the rebuild runs once, in the place drawn again, after hog and slow again.
            slowEnds.SetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            _ = await counting.Ended(session);
        }

        Assert.Equal(1, rebuilt);
        Assert.Equal(
            [
                ("rounds.items[2].build", "rounds.items.rebuild", nameof(FlowInstanceState.Skipped)),
                ("rounds.items[2].build+2", "rounds.items.rebuild", nameof(FlowInstanceState.Done)),
            ],
            PlaceOf(harness.OrchestrationStore.ReadSpeltFlow(layout)!, "rounds.items[2]").Where(step => step.Instance.StartsWith("rounds.items[2].build", StringComparison.Ordinal)).Select(step => (step.Instance, step.Step, step.State)));
    }

    /// <summary>
    /// The steps of <see cref="PlaceSteps"/> with <paramref name="rebuild"/> said of the rebuild, and <c>remake</c>, raised
    /// where a changed item's carrier - or <c>quick</c>, a step beside it, where <paramref name="quick"/> says so - first ends done, which sends the run back to the item's make: a redirect of the
    /// item's own scope, which resets the carrier - with a <c>slow</c> step that waits on the place where
    /// <paramref name="slow"/> says so, which a test holds to hold that redirect back.
    /// </summary>
    /// <param name="rebuild">What the rebuild says beyond its declaration, a line of its own each.</param>
    /// <param name="slow">Whether a <c>slow</c> step runs beside the place, once the agent is made.</param>
    /// <param name="quick">Whether a <c>quick</c> step beside the place raises it, for a carrier an issue stops raises nothing till that is settled.</param>
    private static string SentBackToTheMake(string rebuild, bool slow, bool quick = false)
    {
        const string Rebuilt = "            prompt: rebuild.md\n            outputs: out.json\n";
        Assert.Contains(Rebuilt, PlaceSteps, StringComparison.Ordinal);
        return PlaceSteps.Replace(Rebuilt, Rebuilt + rebuild, StringComparison.Ordinal)
            + (slow ? "          - name: slow\n            type: orient\n            dependsOn: [make]\n" : string.Empty)
            + (quick ? "          - name: quick\n            type: orient\n            dependsOn: [make]\n" : string.Empty)
            + $"          - name: remake\n            type: orient\n            on: {{step: {(quick ? "quick" : "build")}, outcome: success}}\n"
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
        var definition = Parse(FlowWithPlace(SentBackToTheMake("            onPreExisting: triage\n", slow: true, quick: true))
            .Replace(Named, "name: flow\nrecover:\n  onSuccess: failed-step\n  onFailure: pause\n  steps:\n    - name: mend\n      type: orient\ninputs:\n", StringComparison.Ordinal)
            + "\n  - name: triage\n    type: reason\n    prompt: triage.md\n    outputs: pre-existing.json\n    raised: preExisting\n    onAddress: recover\n");
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        var runner = DoingTheOneItemAgain();
        var slowEnds = new StepStarts.Gate<FlowStepResult>(runner.Starts);
        // Made without asynchronous continuations: remake's end and the mend's are each posted before its completion
        // returns, so the session has read it once it has read what is posted after (FlowSettling.SettledAsync).
        var remakeEnds = new StepStarts.Gate<FlowStepResult>(runner.Starts, inline: true);
        var mendEnds = new StepStarts.Gate<FlowStepResult>(runner.Starts, inline: true);
        _ = runner
            .On("rebuild", run => run.Visit == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["n"] = run.Visit }, preExisting: [new FlowPreExistingReport("a hole in the parser", "what it is", "src/Parser.cs", "read the file and saw it", true)])
                : FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["n"] = run.Visit }))
            .On("triage", run => Fixing(run.Issue!.Title))
            .On("quick", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["n"] = run.Visit }))
            .OnAsync("slow", (run, _) =>
            {
                if (run.Spelling != "rounds.items[2].slow")
                {
                    return Task.FromResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
                }

                return slowEnds.Hand();
            })
            .OnAsync("remake", (_, _) =>
            {
                return remakeEnds.Hand();
            })
            .OnAsync("mend", (_, _) =>
            {
                return mendEnds.Hand();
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

            // Each item is made and built, and its slow and its quick step run; the first ends, and the second waits at its probe.
            _ = await GoAsync(coordinator, counting, "ask", 11);
            _ = await GoAsync(coordinator, counting, "rounds.items[0].probe", 1);

            // The update, its check and the make of the visit again, and the rebuild that carries it, which reports the
            // issue, the slow step and the quick one beside it; then remake, the issue's triage and the recovery's mend; then, once
            // remake's redirect is made, the rebuild again and the two beside it.
            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("do the one item differently", "amend-orchestrator-request", out var problem), problem ?? "taken");
            counting.WorkIs(12);
            var session = coordinator.RunAsync(counting.Token);

            // remake ends while the slow step is held: its redirect back to the make is decided, and waits for the slow step.
            await runner.StartedAsync("rounds.items[2].slow");
            await runner.StartedAsync("rounds.items[2].remake");
            remakeEnds.SetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            await coordinator.SettledAsync(counting);

            // The mend ends with that redirect owed: the fix sends the rebuild back all the same, its rerun queued behind it.
            await runner.StartedAsync("recover.mend");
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
            var owed = Assert.Single(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Redirects!);
            Assert.Equal(("build", "rounds.items[2].build"), (owed.Target, owed.SentBack));

            if (crash == "an older build's records")
            {
                // The records as an older build left them: the rerun names no step it sends back, and links none.
                _ = EarlierRelease.NamesOf072(layout);
                var left = harness.OrchestrationStore.ReadFlow(layout)!;
                harness.OrchestrationStore.WriteFlow(layout, left with { Redirects = [Assert.Single(left.Redirects!) with { SentBack = null }] });
            }

            var (_, _, again) = Records("r1", temp.Path, definition);

            using (again)
            {
                // The place is drawn again by remake's redirect: the rebuild runs again, the slow step after it - the rerun
                // read back resetting nothing; named by none, it is made as it was decided, and the place is drawn by it.
                var resumed = CoordinatorOf(definition, counting, again, harness, layout, ResumeOf(harness, layout, definition));

                if (crash == "this build's records")
                {
                    _ = await counting.EndedAsync(resumed, "rounds.items[2].build+2", "rounds.items[2].slow+2", "rounds.items[2].quick+2");
                }
                else
                {
                    _ = await counting.EndedAsync(resumed, 3);
                }
            }
        }

        var details = SpeltRun.ReadEvents(layout).Events.Select(read => read.Detail).ToList();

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
                PlaceOf(harness.OrchestrationStore.ReadSpeltFlow(layout)!, "rounds.items[2]"));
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
                coordinator.OpenQuestions.Single(asked => asked.AskedBy(coordinator) == "rounds.items[2].build+2").Means);
        }

        // The architecture says it where it says what the advisor is told of a question.
        Assert.Contains(
            "`{question.problem}` with what was tried and what waits on the answer (`FlowCoordinator.WaitingOn`: each step of the asking step's scope that "
                + "depends on it, by the name its scope holds it under, and has not ended in this visit - by its spelling, or the spelling its next visit "
                + "takes where it is not drawn yet)",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// Every update keeps its place in the order taken, however late its entry is written again: the first update's
    /// piece is said done after the update queued behind it was taken and done, and <c>updates.jsonl</c> still lists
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

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            _ = await coordinator.EndsAsync(Token);

            // Two amendments: the first adds an item, the second - queued behind it - changes no work item.
            Assert.Equal(FlowHandedOver.Taken, coordinator.AmendmentHandedOver("build the parser too", "amend-orchestrator-request", out _));
            Assert.Equal(FlowHandedOver.Taken, coordinator.AmendmentHandedOver("and keep the names short", "amend-orchestrator-request", out _));
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            _ = await coordinator.EndsAsync(Token);
            Assert.Equal([FlowUpdateStates.Done, FlowUpdateStates.Done], UpdatesOf(harness, layout).Updates.Select(update => update.State));

            // The added item ends after both updates are done: the first update's entry is written last.
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single(asked => asked.AskedBy(coordinator) == "rounds.items[1].probe").Id, "go", null, out _));
            var end = await coordinator.EndsAsync(Token);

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

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            _ = await coordinator.EndsAsync(Token);

            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("number the work", "amend-orchestrator-request", out var problem), problem ?? "taken");
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            var end = await coordinator.EndsAsync(Token);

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
            .On("build", run => run.Spelling == "rounds.items[1].build"
                ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, error: "the parser did not build")
                : FlowStepResult.Ended(passed: true, HarnessExit.Success))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(
                new JsonArray(Piece("added", Item("two"), "the parser is a second work item"), Piece("removed", Item("gone"), "the old registry is not built")),
                Item("one"),
                Item("two"))));

        using (records)
        {
            var coordinator = CoordinatorOf(definition, runner, records, harness, layout);

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            _ = await coordinator.EndsAsync(Token);

            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("build the parser, drop the registry", "amend-orchestrator-request", out var problem), problem ?? "taken");
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            var end = await coordinator.EndsAsync(Token);

            Assert.True(FlowRunStatus.Failed == end.Status, end.Summary);

            var pieces = UpdatesOf(harness, layout).Updates.Single().ThePieces;
            Assert.Equal(
                [
                    ("added", "two", "rounds.items[1]", "failed (20: the parser did not build)"),
                    ("removed", "gone", null, "nothing was built and nothing is undone"),
                ],
                pieces.Select(piece => (piece.Kind, piece.ItemName()!, piece.Placed, piece.Ended)));

            _ = FlowReports.Write(harness.FileSystem, new FlowRunReportSource(layout, harness.OrchestrationStore.ReadFlow(layout)!, harness.OrchestrationStore.ReadFlowQuestions(layout), harness.OrchestrationStore.ReadFlowUpdates(layout)), end.Summary, 0, DateTimeOffset.UtcNow);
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

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            var end = await coordinator.EndsAsync(Token);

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
        => [.. harness.OrchestrationStore.ReadSpeltAffectedTests(layout)!.Entries.Select(entry => $"{entry.Key}: {string.Join(", ", entry.Units.Concat(entry.Filters))} (by {entry.By})").Order(StringComparer.Ordinal)];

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
                seen[run.Spelling] = AffectedOf(harness, layout);
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            })
            .On("planupdate", _ => Interlocked.Increment(ref updates) == 1
                ? FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(new JsonArray(Piece("changed", again.DeepClone(), "the one item is done differently")), again.DeepClone(), Tested("two", "TwoTests")))
                : FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(new JsonArray(Piece("removed", again.DeepClone(), "the one item is taken back")), Tested("two", "TwoTests"))));

        using (records)
        {
            var coordinator = CoordinatorOf(definition, runner, records, harness, layout);

            // To both items' probes: each item's test step ran on its own units, each kept before its runner was asked.
            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            _ = await coordinator.EndsAsync(Token);

            Assert.Equal(["rounds.items[0].probe", "rounds.items[1].probe"], coordinator.OpenQuestions.Select(question => question.AskedBy(coordinator)).Order(StringComparer.Ordinal));
            Assert.Equal(["OneTests", "BuiltTests"], runner.Asked("rounds.items[0].verify").Names);
            Assert.Contains("one: OneTests, BuiltTests (by rounds.items[0].verify)", seen["rounds.items[0].verify"]);
            Assert.Contains("two: TwoTests, BuiltTests (by rounds.items[1].verify)", seen["rounds.items[1].verify"]);
            Assert.Equal(["one: OneTests, BuiltTests (by rounds.items[0].verify)", "two: TwoTests, BuiltTests (by rounds.items[1].verify)"], AffectedOf(harness, layout));

            // Each entry holds the instance of the work item whose step kept it, as an entry of the item's choice does:
            // what reads the record finds whose units they are by the record alone.
            Assert.Equal(
                ["one: rounds.items[0], not its choice", "two: rounds.items[1], not its choice"],
                harness.OrchestrationStore.ReadSpeltAffectedTests(layout)!.Entries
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
            Assert.True(resumed.TryAnswer(resumed.OpenQuestions.Single(question => question.AskedBy(resumed) == "rounds.items[0].probe").Id, "go", null, out _));
            _ = await resumed.EndsAsync(Token);

            var redo = Assert.Single(seen.Keys, instance => instance is not "rounds.items[0].verify" and not "rounds.items[1].verify");
            Assert.Equal(["AgainTests"], runner.Asked(redo).Names);
            Assert.Equal([$"one: OneTests, BuiltTests, AgainTests (by {redo})", "two: TwoTests, BuiltTests (by rounds.items[1].verify)"], AffectedOf(harness, layout));

            // An undo of it is still its change: the units it runs join the entry, which stays for the gate.
            Assert.True(FlowHandedOver.Taken == resumed.AmendmentHandedOver("leave the one item out", "amend-orchestrator-request", out problem), problem ?? "taken");
            Assert.True(resumed.TryAnswer(resumed.OpenQuestions.Single(question => question.AskedBy(resumed) == redo.Replace(".verify", ".probe", StringComparison.Ordinal)).Id, "go", null, out _));
            _ = await resumed.EndsAsync(Token);

            var undo = Assert.Single(seen.Keys, instance => instance is not "rounds.items[0].verify" and not "rounds.items[1].verify" && instance != redo);
            Assert.Equal(["AgainTests"], runner.Asked(undo).Names);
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
            PlaceOf(harness.OrchestrationStore.ReadSpeltFlow(layout)!, "rounds.items[2]"));
        Assert.Equal(["two: TwoTests (by rounds.items[1].build)"], AffectedOf(harness, layout));

        // The architecture says it where it says what keeps and removes the units.
        Assert.Contains(
            "removed for a step its `when` skips, its own owner's, wherever that `when` is read (`FlowCoordinator.SkippedByItsWhen`: "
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

            _ = await coordinator.EndsAsync(Token);
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            _ = await coordinator.EndsAsync(Token);
            Assert.Equal("the probe", coordinator.OpenQuestions.Single().Problem);

            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("build a second item too", "amend-orchestrator-request", out var problem), problem ?? "taken");
            Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "go", null, out _));
            var end = await coordinator.EndsAsync(Token);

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
                checks.Add($"{run.Spelling} {(bool)output["ok"]!} [{string.Join("; ", output["problems"]!.AsArray().Select(problem => problem!.GetValue<string>()))}] {string.Join(",", output["items"]!.AsArray().Select(FlowWorkItems.NameOf))}");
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
        var end = await coordinator.EndsAsync(Token);

        for (var sessions = 1; end.Status != FlowRunStatus.Done && coordinator.OpenQuestions.Count == 0 && sessions < 5; sessions++)
        {
            end = await coordinator.EndsAsync(Token);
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
        Assert.DoesNotContain(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps, step => step.Instance.StartsWith("planning#2", StringComparison.Ordinal));

        // The planner was shown the round the check opens among the work of the run, each of its items not begun.
        Assert.Equal("work: 'one' of rounds#1.items: ended; 'three' of the round 'rounds#2.item-check' opens: not begun; 'four' of the round 'rounds#2.item-check' opens: not begun", work);

        // The second round built the audit's item, and the one the update changed by the step its piece's kind names, in
        // the add step's place and under its name.
        var built = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps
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
                ["problems"] = ok ? new JsonArray() : new JsonArray($"'{run.Spelling}' found what does not pass"),
                ["items"] = UnionOf(run),
            });

        var runner = new FakeRunner()
            .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"))))
            .On("plan-update", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"))))
            .On("check", run => Checked(run, run.Spelling is "planning#2.check" or "planning#4.check"))
            .On("item-check", run => Checked(run, run.Spelling != "rounds#1.item-check"))
            .On("audit", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["clean"] = true, ["items"] = new JsonArray() }));

        FlowQuestion asked;
        string askedBy;

        using (records)
        {
            var coordinator = CoordinatorOf(definition, runner, records, harness, layout);
            var paused = await coordinator.EndsAsync(Token);

            Assert.True(FlowRunStatus.Paused == paused.Status, paused.Summary);
            asked = coordinator.OpenQuestions.Single();
            askedBy = asked.AskedBy(coordinator);
        }

        // The update reopened the loop's second iteration and drew a third: two of its own count, the bound the loop
        // says - and only then was a person asked.
        Assert.Equal(("loopBound", "planning"), (asked.Kind, askedBy));
        Assert.Equal("'planning' has run 2 iterations since plan update u1 was planned in it and its until still reads false; at most 2 are allowed (maxIterations)", asked.Problem);
        Assert.Equal(
            ["planning#1.check", "planning#2.check", "planning#2.check+2", "planning#3.check"],
            runner.Started.Where(started => started.EndsWith(".check", StringComparison.Ordinal) || started.Contains(".check+", StringComparison.Ordinal)).Where(started => started.StartsWith("planning", StringComparison.Ordinal)));
        Assert.Equal(new FlowLoopCount("u1", 1, 0), harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "planning").Counted);

        // A session that takes the run up counts the loop as the one before did: the person's more is one more of the
        // update's count, and the plan it draws passes.
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var resumed = CoordinatorOf(definition, runner, again, harness, layout, ResumeOf(harness, layout, definition));

            Assert.True(resumed.TryAnswer(asked.Id, "more", null, out var refused), refused);
            var end = await resumed.EndsAsync(Token);

            Assert.True(FlowRunStatus.Done == end.Status, $"{end.Summary} | asked: {string.Join("; ", resumed.OpenQuestions.Select(open => open.Problem))}");
        }

        Assert.Contains("planning#4.check", runner.Started);
        Assert.DoesNotContain(runner.Started, started => started.StartsWith("planning#5", StringComparison.Ordinal));
        Assert.Equal(FlowUpdateStates.Done, UpdatesOf(harness, layout).Updates.Single().State);
    }

    /// <summary>
    /// The flow of the tests whose planning loop judges the plan: the shipped workflow's planning, by the names of its steps -
    /// the plan checked, audited and put to a person, the loop's until reading all three - and a round of work items after
    /// it, outside the loop, each item asking once it is built, so the round is in progress where an update is given.
    /// </summary>
    private const string Judged = """
        name: flow
        inputs:
          - name: request
        steps:
          - name: planning
            onFailure: continue
            repeat:
              until: "check.ok && plan-audit.go && approval.answer == 'approve'"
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
                dependsOn: [plan]
                items: 'plan.latest.items'
                scope: 'plan.latest.scope'
              - name: plan-audit
                type: reason
                agent: plan-auditor
                dependsOn: [check]
                prompt: plan-audit.md
                outputs: plan-audit.json
              - name: approval
                type: pause
                dependsOn: [check, plan-audit]
                when: 'check.ok && plan-audit.go'
                question: build it?
                options: [approve, revise]
              - name: plan-update
                type: reason
                resume: plan
                prompt: plan-update.md
                outputs: plan.json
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
                  - name: build
                    type: reason
                    agent: builder
                    prompt: build.md
                    outputs: out.json
                  - name: redo
                    type: reason
                    agent: builder
                    prompt: redo.md
                    outputs: out.json
                  - name: undo
                    type: reason
                    agent: builder
                    prompt: undo.md
                    outputs: out.json
                  - name: probe
                    type: pause
                    question: ship it?
                    options: [go, stop]
                    dependsOn: [build]
        """;

    /// <summary>The definition <paramref name="flow"/> says, the flow of <see cref="Judged"/>, its plans updated as the shipped workflow's are.</summary>
    private static WorkflowDefinition JudgedBy(string flow)
        => WorkflowFileParser.Parse("workflows/flow/flow.yml", flow) with
        {
            Amend = new FlowAmend("request", 5, null, "planning.plan-update", "check", "plan.latest.scope", "rounds.items.build", "rounds.items.redo", "rounds.items.undo", null),
        };

    /// <summary>
    /// The runner of <see cref="Judged"/>: the run's first plan holds the item <c>one</c>, and each plan made after it - the
    /// update's, and each the loop makes again - adds one item more to it, named <c>two</c>, <c>three</c> and <c>four</c> in
    /// the order they are planned, so what is placed says which plan it was taken from. Every check and audit passes.
    /// </summary>
    private static FakeRunner PlanningAgain()
    {
        var names = new Queue<string>(["two", "three", "four"]);

        FlowStepResult Planned()
        {
            var name = names.Dequeue();
            return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(new JsonArray(Piece("added", Item(name), $"the {name} item is one more")), Item("one"), Item(name)));
        }

        static FlowStepResult Checked(FlowStepRun run)
            => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["ok"] = true, ["problems"] = new JsonArray(), ["items"] = UnionOf(run) });

        return new FakeRunner()
            .On("plan", run => run.Spelling == "planning#1.plan" ? FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"))) : Planned())
            .On("plan-update", _ => Planned())
            .On("check", Checked)
            .On("item-check", Checked)
            .On("plan-audit", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["go"] = true }));
    }

    /// <summary>Gives the run's one open question that says <paramref name="problem"/> the answer <paramref name="answer"/>.</summary>
    private static void AnswerTo(FlowCoordinator coordinator, string problem, string answer)
        => Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single(asked => asked.Problem == problem).Id, answer, null, out var refused), refused);

    /// <summary>
    /// Drives a run of <see cref="Judged"/> to its first item built and asking, its plan approved, and hands it an amendment:
    /// the update is planned from there. What the runner had started before the update.
    /// </summary>
    private static async Task<int> AmendedOnceAnItemIsBuiltAsync(FlowCoordinator coordinator, FakeRunner runner)
    {
        _ = await coordinator.EndsAsync(Token);
        AnswerTo(coordinator, "build it?", "approve");
        _ = await coordinator.EndsAsync(Token);

        Assert.Equal(["ship it?"], coordinator.OpenQuestions.Select(asked => asked.Problem));
        Assert.Equal(["planning#1.plan", "planning#1.check", "planning#1.plan-audit", "rounds.item-check", "rounds.items[0].build"], runner.Started);
        Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("build one more", "amend-orchestrator-request", out var problem), problem ?? "taken");
        return runner.Started.Count;
    }

    /// <summary>How the one update of the run stands, with each piece of it by its kind, its item and where it was placed.</summary>
    private static (string State, string Pieces) UpdateStanding(HarnessFactory harness, OrchestratorLayout layout)
    {
        var update = UpdatesOf(harness, layout).Updates.Single();
        return (update.State, string.Join(", ", update.ThePieces.Select(piece => $"{piece.Kind} {piece.ItemName()} {piece.Placed}")));
    }

    /// <summary>
    /// An updated plan a person sends back is planned again, as a first plan is: the loop that judges the plan goes round
    /// again under the hold, nothing of the update placed and no work started meanwhile, and once a person approves the plan
    /// it then makes, the pieces placed are that plan's alone, each once. Red where the check's word alone lets the plan
    /// stand: the item of the plan that was sent back would be built.
    /// </summary>
    [Fact]
    public async Task AnUpdatedPlanAPersonSendsBack_IsPlannedAgainUnderTheHold_AndTheApprovedPlansPiecesAloneArePlaced()
    {
        using var temp = new TempDirectory();
        var definition = JudgedBy(Judged);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = PlanningAgain();

        using (records)
        {
            var coordinator = CoordinatorOf(definition, runner, records, harness, layout);
            var before = await AmendedOnceAnItemIsBuiltAsync(coordinator, runner);

            _ = await coordinator.EndsAsync(Token);
            AnswerTo(coordinator, "build it?", "revise");
            _ = await coordinator.EndsAsync(Token);

            Assert.Equal(
                ["planning#1.plan-update", "planning#1.check+2", "planning#1.plan-audit+2", "planning#2.plan", "planning#2.check", "planning#2.plan-audit"],
                runner.Started.Skip(before));
            Assert.Equal((FlowUpdateStates.UnderWay, string.Empty), UpdateStanding(harness, layout));
            Assert.Equal("u1", harness.OrchestrationStore.ReadSpeltFlow(layout)!.Hold?.Update);

            AnswerTo(coordinator, "build it?", "approve");
            _ = await coordinator.EndsAsync(Token);

            Assert.Equal((FlowUpdateStates.Done, "added three rounds.items[1]"), UpdateStanding(harness, layout));
            Assert.Null(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Hold);
            Assert.Equal(["rounds.items[1].build"], runner.Started.Skip(before + 6));
        }

        // The documents say it where they say when an updated plan stands.
        Assert.Contains(
            "The loop that judges the plan is the `repeat` the planning step's own scope is an iteration of, where none of the steps the `amend` block sends work to is in it",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            "where the planning is a loop of its own, with none of the work in it, the plan stands only once that loop ends",
            Prose.Document("README.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// An updated plan its audit does not pass is planned again with nobody asked: the loop's until reads the audit, so the
    /// next iteration plans it under the hold, and the person is asked to approve the plan that passed alone.
    /// </summary>
    [Fact]
    public async Task AnUpdatedPlanItsAuditDoesNotPass_IsPlannedAgain_AndNobodyIsAskedToApproveIt()
    {
        using var temp = new TempDirectory();
        var definition = JudgedBy(Judged);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = PlanningAgain()
            .On("plan-audit", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["go"] = run.Spelling != "planning#1.plan-audit+2" }));

        using (records)
        {
            var coordinator = CoordinatorOf(definition, runner, records, harness, layout);
            _ = await AmendedOnceAnItemIsBuiltAsync(coordinator, runner);
            _ = await coordinator.EndsAsync(Token);

            Assert.Equal(
                ["planning#1.approval", "rounds.items[0].probe", "planning#2.approval"],
                coordinator.Questions.Select(asked => asked.AskedBy(coordinator)));
            Assert.Equal((FlowUpdateStates.UnderWay, string.Empty), UpdateStanding(harness, layout));

            AnswerTo(coordinator, "build it?", "approve");
            _ = await coordinator.EndsAsync(Token);

            Assert.Equal((FlowUpdateStates.Done, "added three rounds.items[1]"), UpdateStanding(harness, layout));
        }
    }

    /// <summary>The runner of <see cref="PlanningAgain"/> whose first plan's audit fails, so the planning loop fails with it; whether the audit of the update's own plan passes it is <paramref name="secondPasses"/>.</summary>
    private static FakeRunner FailingItsFirstAudit(bool secondPasses = true)
        => PlanningAgain()
            .On("plan-audit", run => run.Spelling == "planning#1.plan-audit"
                ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "no audit")
                : FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["go"] = secondPasses || run.Spelling != "planning#1.plan-audit+2" }));

    /// <summary>
    /// A failure the planning loop had taken before it was put in progress again for an update is over with that end: a
    /// session that takes the run up while the updated plan waits for its approval fails the loop no second time over it, and
    /// the plan a person approves there stands. Red where the failed audit still reads as its group's failure: the resume
    /// would fail the loop again, and give the update up.
    /// </summary>
    [Fact]
    public async Task AResumeOfAPlanningInProgressAgain_TakesNoFailureOfItsEndASecondTime()
    {
        using var temp = new TempDirectory();
        var definition = JudgedBy(Judged);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = FailingItsFirstAudit();

        using (records)
        {
            var coordinator = CoordinatorOf(definition, runner, records, harness, layout);
            _ = await coordinator.EndsAsync(Token);
            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("build one more", "amend-orchestrator-request", out var problem), problem ?? "taken");
            _ = await coordinator.EndsAsync(Token);
            Assert.Contains("build it?", coordinator.OpenQuestions.Select(asked => asked.Problem));
        }

        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var resumed = CoordinatorOf(definition, runner, again, harness, layout, ResumeOf(harness, layout, definition));
            AnswerTo(resumed, "build it?", "approve");
            _ = await resumed.EndsAsync(Token);
        }

        Assert.Equal((FlowUpdateStates.Done, "added two rounds.items[1]"), UpdateStanding(harness, layout));
        Assert.Equal(nameof(FlowInstanceState.Done), harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "planning").State);
    }

    /// <summary>
    /// A planning loop judges an update's plan however it had ended before - failed and passed over here, its first plan's
    /// audit having failed, or skipped by a person's answer to that failure - as it judged the first: it is in progress again
    /// with its count begun for the update, so a plan a person sends back, or its audit does not pass, is planned again in
    /// its next iteration, nothing placed meanwhile, and the plan a person approves stands. Red where a loop that had failed
    /// judges nothing: the plan sent back would be built; and where one skipped is not put in progress again: the plan
    /// approved would be given up, over a loop said to have failed.
    /// </summary>
    /// <param name="skipped">Whether the person skipped the loop that failed; otherwise its failure was passed over.</param>
    /// <param name="judged">What the updated plan first meets: <c>approve</c> or <c>revise</c>, the person's answer, or <c>audit</c>, an audit that does not pass it.</param>
    [Theory]
    [InlineData(false, "approve")]
    [InlineData(false, "revise")]
    [InlineData(false, "audit")]
    [InlineData(true, "approve")]
    [InlineData(true, "revise")]
    public async Task AnUpdatePlannedInALoopThatHadEndedWithoutPassing_IsJudgedByThatLoop(bool skipped, string judged)
    {
        using var temp = new TempDirectory();
        var definition = JudgedBy(skipped ? Judged.Replace("    onFailure: continue\n", "    skippable: true\n    onFailure: pause\n", StringComparison.Ordinal) : Judged);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = FailingItsFirstAudit(secondPasses: judged != "audit");

        using (records)
        {
            var coordinator = CoordinatorOf(definition, runner, records, harness, layout);
            _ = await coordinator.EndsAsync(Token);

            if (skipped)
            {
                Assert.True(coordinator.TryAnswer(coordinator.OpenQuestions.Single().Id, "skip", null, out var unskipped), unskipped);
                _ = await coordinator.EndsAsync(Token);
            }

            Assert.Equal(["ship it?"], coordinator.OpenQuestions.Select(asked => asked.Problem));
            Assert.Equal(
                skipped ? nameof(FlowInstanceState.Skipped) : nameof(FlowInstanceState.Failed),
                harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "planning").State);
            Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("build one more", "amend-orchestrator-request", out var problem), problem ?? "taken");
            _ = await coordinator.EndsAsync(Token);

            if (judged != "approve")
            {
                if (judged == "revise")
                {
                    AnswerTo(coordinator, "build it?", "revise");
                    _ = await coordinator.EndsAsync(Token);
                }

                Assert.Equal((FlowUpdateStates.UnderWay, string.Empty), UpdateStanding(harness, layout));
                Assert.Contains("planning#2.plan", runner.Started);
            }

            AnswerTo(coordinator, "build it?", "approve");
            _ = await coordinator.EndsAsync(Token);

            Assert.Equal((FlowUpdateStates.Done, $"added {(judged == "approve" ? "two" : "three")} rounds.items[1]"), UpdateStanding(harness, layout));
            Assert.Equal(nameof(FlowInstanceState.Done), harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps.Single(step => step.Instance == "planning").State);

            // Nothing of the loop's end before the update is read of its end after it: no code, no words, no failure, no skip,
            // nor the answer to its failure that made one.
            var loop = coordinator.Instances["planning"];
            Assert.Equal(
                (FlowInstanceState.Done, (int?)null, (string?)null, (FlowFailure?)null, (string?)null, false),
                (loop.State, loop.Exit, loop.Error, loop.Failure, loop.SkippedBecause, loop.SkippedOverItsFailure));
        }

        Assert.Contains(
            "However that loop had ended before the update - done, failed and passed over, or skipped - it judges the update's plan as it judged the first, its count begun again.",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// Drives a run of <see cref="Judged"/> whose updated plan a person sends back each time to the bound of its planning
    /// loop, counted from the iteration the update is planned in: the question it asks, the update under way and nothing of
    /// it placed while the question stands.
    /// </summary>
    private static async Task<FlowQuestion> ToTheBoundOfAnUpdatesPlanningAsync(FlowCoordinator coordinator, FakeRunner runner, HarnessFactory harness, OrchestratorLayout layout)
    {
        _ = await AmendedOnceAnItemIsBuiltAsync(coordinator, runner);

        for (var plans = 0; plans < 2; plans++)
        {
            _ = await coordinator.EndsAsync(Token);
            AnswerTo(coordinator, "build it?", "revise");
        }

        _ = await coordinator.EndsAsync(Token);

        var bound = coordinator.OpenQuestions.Single(asked => asked.Kind == "loopBound");
        Assert.Equal(
            "'planning' has run 2 iterations since plan update u1 was planned in it and its until still reads false; at most 2 are allowed (maxIterations)",
            bound.Problem);
        Assert.Equal((FlowUpdateStates.UnderWay, string.Empty), UpdateStanding(harness, layout));
        return bound;
    }

    /// <summary>
    /// An updated plan whose loop a person accepts at its bound stands as it stood there: the loop has ended, and the pieces
    /// of its last iteration's plan are placed, as a first plan accepted so is built.
    /// </summary>
    [Fact]
    public async Task AnUpdatedPlanAcceptedAtItsLoopsBound_StandsAsItStood()
    {
        using var temp = new TempDirectory();
        var definition = JudgedBy(Judged);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = PlanningAgain();

        using (records)
        {
            var coordinator = CoordinatorOf(definition, runner, records, harness, layout);
            var bound = await ToTheBoundOfAnUpdatesPlanningAsync(coordinator, runner, harness, layout);

            Assert.True(coordinator.TryAnswer(bound.Id, "accept", null, out var refused), refused);
            _ = await coordinator.EndsAsync(Token);

            Assert.Equal((FlowUpdateStates.Done, "added three rounds.items[1]"), UpdateStanding(harness, layout));
        }
    }

    /// <summary>
    /// An updated plan whose loop's bound a person answers with the run's end is never built: the run stops with the update
    /// under way and nothing of it placed.
    /// </summary>
    [Fact]
    public async Task AnUpdatedPlanWhoseLoopsBoundEndsTheRun_PlacesNothing()
    {
        using var temp = new TempDirectory();
        var definition = JudgedBy(Judged);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = PlanningAgain();

        using (records)
        {
            var coordinator = CoordinatorOf(definition, runner, records, harness, layout);
            var bound = await ToTheBoundOfAnUpdatesPlanningAsync(coordinator, runner, harness, layout);

            Assert.True(coordinator.TryAnswer(bound.Id, "abort", null, out var refused), refused);
            Assert.Equal(FlowRunStatus.Stopped, (await coordinator.EndsAsync(Token)).Status);
        }

        Assert.Equal((FlowUpdateStates.UnderWay, string.Empty), UpdateStanding(harness, layout));
        Assert.DoesNotContain(runner.Started, started => started.StartsWith("rounds.items[1]", StringComparison.Ordinal));
    }

    /// <summary>
    /// A loop an update owes work runs again with the group around it, which had ended too: that group reads running while
    /// the iteration is built, so what depends on it waits for the work the update added, as it waited for the first. Red
    /// where the loop alone is put in progress again: the group would read done over a round at work, and the step after it
    /// start before the piece is built.
    /// </summary>
    [Fact]
    public async Task ALoopAnUpdateOwesWork_RunsAgainWithTheGroupAroundIt_AndWhatComesAfterWaits()
    {
        using var temp = new TempDirectory();
        var definition = LoopOwedWork();
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = LoopOwedWorkRunner(out var built);
        var survey = runner.Hold("survey");

        using (records)
        {
            var coordinator = CoordinatorOf(definition, runner, records, harness, layout);
            var session = coordinator.RunAsync(Token);
            _ = await UntilAsync(harness, layout, flow => flow.Steps.Any(step => step.Instance == "work" && step.State == nameof(FlowInstanceState.Done)));

            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("build one more")));
            await runner.StartedAsync("work.cycle#2.items[0].build");
            survey.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            var flow = await UntilAsync(harness, layout, flow => flow.Steps.Any(step => step.Instance == "survey" && step.State == nameof(FlowInstanceState.Done)));

            Assert.Equal(nameof(FlowInstanceState.Running), flow.Steps.Single(step => step.Instance == "work").State);
            Assert.DoesNotContain("finish", runner.Started);

            built.TrySetResult();
            var end = await coordinator.Ends(session);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        }

        Assert.Equal("finish", runner.Started[^1]);
        Assert.Equal((FlowUpdateStates.Done, "added two work.cycle#2.items[1]"), UpdateStanding(harness, layout));
    }

    /// <summary>
    /// The loop of <see cref="ALoopAnUpdateOwesWork_RunsAgainWithTheGroupAroundIt_AndWhatComesAfterWaits"/> and the group
    /// around it are put in progress again by a write each, the loop's first: whichever of the two the process ends at, the
    /// session that takes the run up has the group read running while the added iteration is built, so the step after it
    /// waits for that work as it waited for the first. Red where the groups around the loop are put in progress again only
    /// where the loop itself is reopened: a session that finds the loop running already - the crash came after its write,
    /// before the group's - would leave the group done, and the step after it would start before the item is built.
    /// </summary>
    /// <param name="reopened">The instance whose write that puts it in progress again is the last to reach the disk.</param>
    [Theory]
    [InlineData("work.cycle")]
    [InlineData("work")]
    public async Task ALoopAnUpdateOwesWork_RunsAgainWithTheGroupAroundIt_WhereTheProcessEndsAtAWriteOfItsReopening(string reopened)
    {
        using var temp = new TempDirectory();
        var definition = LoopOwedWork();
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = LoopOwedWorkRunner(out _);
        _ = runner.Hold("survey");

        // The process ends at the first write, once the group had ended, that has the reopened instance read running again.
        var groupEnded = false;
        var crashing = new CrashingRecords(records, _ => false, picksRun: run =>
        {
            groupEnded |= run.Steps.Any(step => step is { Instance: "work", State: FlowInstanceState.Done });
            return groupEnded && run.Steps.Any(step => step.Instance == reopened && step.State == FlowInstanceState.Running);
        });

        using (records)
        {
            var coordinator = CoordinatorOf(definition, runner, crashing, harness, layout);
            var session = coordinator.RunAsync(Token);
            _ = await UntilAsync(harness, layout, flow => flow.Steps.Any(step => step.Instance == "work" && step.State == nameof(FlowInstanceState.Done)));

            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("build one more")));
            _ = await UntilAsync(harness, layout, _ => crashing.Ended);
            coordinator.RequestStop();
            _ = await coordinator.Ends(session);
        }

        // On disk: the loop running again, and the group around it as the crash left it.
        var left = harness.OrchestrationStore.ReadSpeltFlow(layout)!.Steps;
        Assert.Equal(
            (nameof(FlowInstanceState.Running), reopened == "work" ? nameof(FlowInstanceState.Running) : nameof(FlowInstanceState.Done)),
            (left.Single(step => step.Instance == "work.cycle").State, left.Single(step => step.Instance == "work").State));

        var resumedRunner = LoopOwedWorkRunner(out var built);
        var (_, _, again) = Records("r1", temp.Path, definition);

        using (again)
        {
            var resumed = CoordinatorOf(definition, resumedRunner, again, harness, layout, ResumeOf(harness, layout, definition));
            var session = resumed.RunAsync(Token);
            await resumedRunner.StartedAsync("work.cycle#2.items[0].build");
            var flow = await UntilAsync(harness, layout, flow => flow.Steps.Any(step => step.Instance == "survey" && step.State == nameof(FlowInstanceState.Done)));

            Assert.Equal(nameof(FlowInstanceState.Running), flow.Steps.Single(step => step.Instance == "work").State);
            Assert.DoesNotContain("finish", resumedRunner.Started);

            built.TrySetResult();
            var end = await resumed.Ends(session);
            Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
        }

        Assert.Equal("finish", resumedRunner.Started[^1]);
        Assert.Equal((FlowUpdateStates.Done, "added two work.cycle#2.items[1]"), UpdateStanding(harness, layout));
    }

    /// <summary>
    /// A loop an update owes work inside a group whose own failure is still to be decided - a member of the group failed
    /// after the loop had ended, the group took that failure and ended failed, and the handler of the group's failure is at
    /// work - is not run again while that is decided: the group stands no more as the visit it was
    /// (<c>FlowCoordinator.Stands</c>), for what that handler comes to may put a visit in its place, so none of the work runs
    /// inside it, and the loop and the group stay as they ended, the member's failure as the group took it. Once the handler
    /// has ended the visit stands again, and the work is carried there in the same pass: the loop runs again with the group
    /// around it, and the member keeps its failure as handled by that handler. Red where the loop is run again inside the
    /// visit whose failure is still to be decided: the added iteration is drawn before the handler ends; and where what was
    /// held back is never carried once the visit stands: the added iteration never runs.
    /// </summary>
    [Fact]
    public async Task ALoopAnUpdateOwesWork_InAGroupWhoseFailureIsStillToBeDecided_RunsAgainOnceThatIsDecided()
    {
        using var temp = new TempDirectory();
        var owed = LoopOwedWork();
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            inputs:
              - name: request
            steps:
              - name: planning
                steps:
                  - name: plan
                    type: reason
                    agent: planner
                    prompt: plan.md
                    outputs: plan.json
                  - name: planupdate
                    type: reason
                    resume: plan
                    prompt: plan-update.md
                    outputs: plan.json
                  - name: check
                    type: orient
                    dependsOn: [plan]
              - name: work
                dependsOn: [planning]
                steps:
                  - name: cycle
                    repeat:
                      until: 'true'
                      maxIterations: 2
                    steps:
                      - name: item-check
                        type: validate-plan
                        items: 'planning.plan.latest.items'
                      - name: items
                        dependsOn: [item-check]
                        forEach: 'item-check.items'
                        steps:
                          - name: build
                            type: reason
                            agent: builder
                            prompt: build.md
                            outputs: out.json
                          - name: redo
                            type: reason
                            agent: builder
                            prompt: redo.md
                            outputs: out.json
                          - name: undo
                            type: reason
                            agent: builder
                            prompt: undo.md
                            outputs: out.json
                  - name: side
                    type: orient
                    dependsOn: [cycle]
              - name: fixwork
                type: orient
                on:
                  step: work
                  outcome: failure
            """) with
        {
            Amend = owed.Amend,
        };
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = LoopOwedWorkRunner(out var built);
        _ = runner.On("side", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it broke"));
        var fixing = runner.Hold("fixwork");

        using (records)
        {
            var coordinator = CoordinatorOf(definition, runner, records, harness, layout);
            var session = coordinator.RunAsync(Token);
            await runner.StartedAsync("fixwork");
            Assert.Equal(FlowInstanceState.Failed, coordinator.Instances["work"].State);

            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("build one more")));
            _ = await UntilAsync(harness, layout, _ => harness.OrchestrationStore.ReadSpeltUpdates(layout)?.Updates.SingleOrDefault()?.State == FlowUpdateStates.Done);

            // The update is done, and the work it owes the loop waits: the loop and the group around it stay as they ended
            // while the group's handler works.
            Assert.Equal(
                (FlowInstanceState.Done, FlowInstanceState.Failed, FlowInstanceState.Failed, (FlowFailure?)FlowFailure.TakenByGroup),
                (coordinator.Instances["work.cycle"].State, coordinator.Instances["work"].State, coordinator.Instances["work.side"].State, coordinator.Instances["work.side"].Failure));
            Assert.Equal(FlowInstanceState.Running, coordinator.Instances["fixwork"].State);

            fixing.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            await runner.StartedAsync("work.cycle#2.items[0].build");

            // Drawn once the handler had ended, never before: none of the work ran in the visit whose failure was undecided.
            var handler = coordinator.Instances["fixwork"];
            var added = coordinator.Instances.Values.Single(instance => instance.Spelling == "work.cycle#2.items[0].build");
            Assert.True(added.DrawnIn > handler.EndedIn, $"the added iteration's build was drawn at {added.DrawnIn}, and the handler ended at {handler.EndedIn}");

            // The loop runs again with the group around it, and the member keeps its failure as the handler took it.
            Assert.Equal(
                (FlowInstanceState.Running, FlowInstanceState.Running, (FlowFailure?)null, "fixwork"),
                (coordinator.Instances["work.cycle"].State, coordinator.Instances["work"].State, coordinator.Instances["work.side"].Failure, coordinator.Instances["work.side"].HandledBy));

            coordinator.RequestStop();
            _ = await coordinator.Ends(session);
        }
    }

    /// <summary>
    /// A loop an update owes work, still running as the group around it takes a member's failure - its iteration's last
    /// step under way, the round of its work-item group ended, so the work is owed to its next iteration - decides at that
    /// iteration's end as if nothing were owed: the group stands no more as the visit it was (<c>FlowCoordinator.Stands</c>),
    /// so the work is not carried there (<c>FlowCoordinator.IterationCarried</c>), and the loop's until, true, ends it. The
    /// group then ends failed, and once its handler has ended the visit stands again and the work is carried there: the
    /// loop runs again with the group around it. Red where the loop reads the owed work itself: it goes on past its until
    /// into a second iteration, drawn inside the visit whose failure is still to be decided, before the group's handler
    /// has even started, or, where the visit's standing no more stops it instead, ends it saying it took no next iteration.
    /// The same where the loop decides at its last step (<c>decideAfter</c>): the decision ends it, and the iteration's end
    /// leaves it ended as decided until the visit stands.
    /// </summary>
    /// <param name="deciding">Whether the loop decides at its last step rather than at its iteration's end.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ALoopAnUpdateOwesWork_StillRunningAsItsGroupTakesAFailure_EndsAsItsUntilSays_AndRunsAgainOnceThatIsDecided(bool deciding)
    {
        using var temp = new TempDirectory();
        var owed = LoopOwedWork();
        var yaml = """
            name: flow
            inputs:
              - name: request
            steps:
              - name: planning
                steps:
                  - name: plan
                    type: reason
                    agent: planner
                    prompt: plan.md
                    outputs: plan.json
                  - name: planupdate
                    type: reason
                    resume: plan
                    prompt: plan-update.md
                    outputs: plan.json
                  - name: check
                    type: orient
                    dependsOn: [plan]
              - name: work
                dependsOn: [planning]
                steps:
                  - name: cycle
                    repeat:
                      until: 'true'
                      maxIterations: 2
                    steps:
                      - name: item-check
                        type: validate-plan
                        items: 'planning.plan.latest.items'
                      - name: items
                        dependsOn: [item-check]
                        forEach: 'item-check.items'
                        steps:
                          - name: build
                            type: reason
                            agent: builder
                            prompt: build.md
                            outputs: out.json
                          - name: redo
                            type: reason
                            agent: builder
                            prompt: redo.md
                            outputs: out.json
                          - name: undo
                            type: reason
                            agent: builder
                            prompt: undo.md
                            outputs: out.json
                      - name: wrap
                        type: orient
                        dependsOn: [items]
                  - name: side
                    type: orient
              - name: fixwork
                type: orient
                on:
                  step: work
                  outcome: failure
            """;
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", deciding ? DecidingAt(yaml, "wrap") : yaml) with
        {
            Amend = owed.Amend,
        };
        Assert.Equal(deciding ? "wrap" : null, definition.Steps.Single(step => step.Name == "work").Steps.Single(step => step.Name == "cycle").Repeat!.DecideAfter);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var wrapping = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runner = LoopOwedWorkRunner(out var built);
        var wrapped = new StepStarts.Gate(runner.Starts);
        _ = runner.OnAsync("wrap", async (run, cancellationToken) =>
        {
            wrapping.TrySetResult();
            await wrapped.Hand(cancellationToken);
            return FlowStepResult.Ended(passed: true, HarnessExit.Success);
        });
        var siding = runner.Hold("side");
        var fixing = runner.Hold("fixwork");

        using (records)
        {
            var coordinator = CoordinatorOf(definition, runner, records, harness, layout);
            var session = coordinator.RunAsync(Token);

            // The loop's first iteration at its last step, its round ended; then the member beside it fails, and the group
            // takes that failure with the loop still running.
            await wrapping.Task.WaitAsync(Bound, Token);
            siding.TrySetResult(FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it broke"));
            _ = await UntilAsync(harness, layout, flow => flow.Steps.Any(step => step.Instance == "work.side" && step.State == nameof(FlowInstanceState.Failed)));

            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("build one more")));
            _ = await UntilAsync(harness, layout, _ => harness.OrchestrationStore.ReadSpeltUpdates(layout)?.Updates.SingleOrDefault()?.State == FlowUpdateStates.Done);

            // The update is done, the work it owes the loop's next iteration; the iteration ends, and the loop decides.
            var second = runner.StartedAsync("work.cycle#2.items[0].build");
            wrapped.TrySetResult();
            await runner.StartedAsync("fixwork");

            // Its until ended it - not the visit around it standing no more, which ends a loop its until would take on - so
            // no iteration was drawn for the work inside the visit whose failure was undecided, and the group ended failed
            // over the member's failure, its handler at work.
            Assert.False(second.IsCompleted, "the loop went on into its second iteration inside the group that had taken a failure");
            Assert.DoesNotContain(SpeltRun.ReadEvents(layout).Events, read => read.Detail?.Contains("takes no next iteration", StringComparison.Ordinal) == true);
            Assert.Equal(
                (FlowInstanceState.Done, FlowInstanceState.Failed, FlowInstanceState.Failed, (FlowFailure?)FlowFailure.TakenByGroup),
                (coordinator.Instances["work.cycle"].State, coordinator.Instances["work"].State, coordinator.Instances["work.side"].State, coordinator.Instances["work.side"].Failure));
            Assert.Equal(FlowInstanceState.Running, coordinator.Instances["fixwork"].State);

            fixing.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            await second;

            // Drawn once the handler had ended: the loop runs again with the group around it for the work it is owed.
            var handler = coordinator.Instances["fixwork"];
            var added = coordinator.Instances.Values.Single(instance => instance.Spelling == "work.cycle#2.items[0].build");
            Assert.True(added.DrawnIn > handler.EndedIn, $"the second iteration's build was drawn at {added.DrawnIn}, and the handler ended at {handler.EndedIn}");
            Assert.Equal(
                (FlowInstanceState.Running, FlowInstanceState.Running, (FlowFailure?)null, "fixwork"),
                (coordinator.Instances["work.cycle"].State, coordinator.Instances["work"].State, coordinator.Instances["work.side"].Failure, coordinator.Instances["work.side"].HandledBy));

            coordinator.RequestStop();
            _ = await coordinator.Ends(session);
        }
    }

    /// <summary>
    /// A loop an update owes work, still running as the group around it takes a member's failure, whose until reads false
    /// at that iteration's end - or at its last step, where it decides there (<c>decideAfter</c>) - is not taken into its
    /// next iteration while that visit stands no more (<c>FlowCoordinator.TakesNoNextIteration</c>): it ends as it stands,
    /// drawing no iteration and asking no bound's question there, and the run says why. The group then ends failed, and
    /// once its handler has ended the visit stands again and the work is carried there: the loop runs again with the group
    /// around it. Red where the loop goes on: below its bound it draws its second iteration inside the visit whose failure
    /// is still to be decided, before the group's handler has even started; at its bound it asks, the update's work left to
    /// that question, and the group around waits on the answer - its handler never starts.
    /// </summary>
    /// <param name="deciding">Whether the loop decides at its last step rather than at its iteration's end.</param>
    /// <param name="bound">The loop's maxIterations: 2 draws a second iteration, 1 asks at the bound.</param>
    [Theory]
    [InlineData(false, 2)]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    [InlineData(true, 1)]
    public async Task ALoopWhoseUntilReadsFalse_StillRunningAsItsGroupTakesAFailure_TakesNoNextIteration_AndRunsAgainForItsOwedWorkOnceThatIsDecided(bool deciding, int bound)
    {
        using var temp = new TempDirectory();
        var owed = LoopOwedWork();
        var yaml = """
            name: flow
            inputs:
              - name: request
            steps:
              - name: planning
                steps:
                  - name: plan
                    type: reason
                    agent: planner
                    prompt: plan.md
                    outputs: plan.json
                  - name: planupdate
                    type: reason
                    resume: plan
                    prompt: plan-update.md
                    outputs: plan.json
                  - name: check
                    type: orient
                    dependsOn: [plan]
              - name: work
                dependsOn: [planning]
                steps:
                  - name: cycle
                    repeat:
                      until: 'false'
                      maxIterations: 2
                    steps:
                      - name: item-check
                        type: validate-plan
                        items: 'planning.plan.latest.items'
                      - name: items
                        dependsOn: [item-check]
                        forEach: 'item-check.items'
                        steps:
                          - name: build
                            type: reason
                            agent: builder
                            prompt: build.md
                            outputs: out.json
                          - name: redo
                            type: reason
                            agent: builder
                            prompt: redo.md
                            outputs: out.json
                          - name: undo
                            type: reason
                            agent: builder
                            prompt: undo.md
                            outputs: out.json
                      - name: wrap
                        type: orient
                        dependsOn: [items]
                  - name: side
                    type: orient
              - name: fixwork
                type: orient
                on:
                  step: work
                  outcome: failure
            """;
        var bounded = yaml.Replace("      maxIterations: 2\n", $"      maxIterations: {bound.ToString(System.Globalization.CultureInfo.InvariantCulture)}\n", StringComparison.Ordinal);
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", deciding ? DecidingAt(bounded, "wrap") : bounded) with
        {
            Amend = owed.Amend,
        };
        Assert.Equal(deciding ? "wrap" : null, definition.Steps.Single(step => step.Name == "work").Steps.Single(step => step.Name == "cycle").Repeat!.DecideAfter);
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var wrapping = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runner = LoopOwedWorkRunner(out var built);
        var wrapped = new StepStarts.Gate(runner.Starts);
        _ = runner.OnAsync("wrap", async (run, cancellationToken) =>
        {
            wrapping.TrySetResult();
            await wrapped.Hand(cancellationToken);
            return FlowStepResult.Ended(passed: true, HarnessExit.Success);
        });
        var siding = runner.Hold("side");
        var fixing = runner.Hold("fixwork");

        using (records)
        {
            var coordinator = CoordinatorOf(definition, runner, records, harness, layout);
            var session = coordinator.RunAsync(Token);

            // The loop's first iteration at its last step, its round ended; then the member beside it fails, and the group
            // takes that failure with the loop still running.
            await wrapping.Task.WaitAsync(Bound, Token);
            siding.TrySetResult(FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it broke"));
            _ = await UntilAsync(harness, layout, flow => flow.Steps.Any(step => step.Instance == "work.side" && step.State == nameof(FlowInstanceState.Failed)));

            Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("build one more")));
            _ = await UntilAsync(harness, layout, _ => harness.OrchestrationStore.ReadSpeltUpdates(layout)?.Updates.SingleOrDefault()?.State == FlowUpdateStates.Done);

            // The update is done, the work it owes the loop's next iteration; the iteration ends, and the loop decides.
            var second = runner.StartedAsync("work.cycle#2.items[0].build");
            wrapped.TrySetResult();
            await runner.StartedAsync("fixwork");

            // The loop ended as it stood: no iteration drawn and no question asked inside the visit whose failure was
            // undecided, the update's work left to no bound, and the group ended failed over the member's failure, its
            // handler at work.
            Assert.False(second.IsCompleted, "the loop went on into its second iteration inside the group that had taken a failure");
            Assert.Equal(
                (FlowInstanceState.Done, (string?)null, 1, FlowInstanceState.Failed, (FlowFailure?)FlowFailure.TakenByGroup),
                (coordinator.Instances["work.cycle"].State, coordinator.Instances["work.cycle"].WaitingQuestion, coordinator.Instances["work.cycle"].Children.Count, coordinator.Instances["work"].State, coordinator.Instances["work.side"].Failure));
            Assert.Equal((FlowUpdateStates.Done, (string?)null), (UpdatesOf(harness, layout).Updates.Single().State, UpdatesOf(harness, layout).Updates.Single().AskedAtBound));
            Assert.Equal(
                ["'work.cycle' takes no next iteration and ends as it stands: 'work', around it, stands no more"],
                SpeltRun.ReadEvents(layout).Events.Select(read => read.Detail).Where(detail => detail?.Contains("takes no next iteration", StringComparison.Ordinal) == true));
            Assert.Equal(FlowInstanceState.Running, coordinator.Instances["fixwork"].State);

            fixing.TrySetResult(FlowStepResult.Ended(passed: true, HarnessExit.Success));
            await second;

            // Drawn once the handler had ended: the loop runs again with the group around it for the work it is owed.
            var handler = coordinator.Instances["fixwork"];
            var added = coordinator.Instances.Values.Single(instance => instance.Spelling == "work.cycle#2.items[0].build");
            Assert.True(added.DrawnIn > handler.EndedIn, $"the second iteration's build was drawn at {added.DrawnIn}, and the handler ended at {handler.EndedIn}");
            Assert.Equal(
                (FlowInstanceState.Running, FlowInstanceState.Running, (FlowFailure?)null, "fixwork"),
                (coordinator.Instances["work.cycle"].State, coordinator.Instances["work"].State, coordinator.Instances["work.side"].Failure, coordinator.Instances["work.side"].HandledBy));

            coordinator.RequestStop();
            _ = await coordinator.Ends(session);
        }
    }

    /// <summary>
    /// <paramref name="yaml"/> with its one <c>maxIterations</c> line followed by <c>decideAfter</c> naming
    /// <paramref name="step"/>, at that line's own indent - under the same <c>repeat</c>, wherever the flow has it.
    /// </summary>
    /// <param name="yaml">A workflow file whose one loop says maxIterations.</param>
    /// <param name="step">The step of each iteration the loop decides at.</param>
    private static string DecidingAt(string yaml, string step)
    {
        var key = yaml.IndexOf("maxIterations: ", StringComparison.Ordinal);
        Assert.True(key > 0 && yaml.IndexOf("maxIterations: ", key + 1, StringComparison.Ordinal) < 0, "the flow's one maxIterations");
        var line = yaml.LastIndexOf('\n', key) + 1;
        return yaml.Insert(yaml.IndexOf('\n', key) + 1, $"{yaml[line..key]}decideAfter: {step}\n");
    }

    /// <summary>
    /// What waits on a visit to turn costs what turned, never the rounds of the schedule's decisions it waited through
    /// (<c>FlowTurnWaits</c>): work an update owes a loop, held while the group around the loop asks a person over a
    /// failure it took (<c>FlowCoordinator.CarriedIn</c>), and an update whose planning waits while the group its planning
    /// step is in asks over its own (<c>FlowCoordinator.PlansIn</c>), each beside a loop that runs as many iterations as the
    /// size, cost as much more than the same run with no update at every size - each step counted
    /// (<see cref="DssHarness.Core.Work"/>), never a clock; the sizes spell the loop's iterations in two digits alike. Where
    /// the update was planned, so its hold was placed, the loop's one step of each iteration costs two more, once: it is
    /// filed by whether that hold's scope covers it (<c>FlowWaitHold.Covers</c>), one look at each of the two scopes around
    /// it, its iteration and the run's top. Where its planning waits still, no hold was placed, and it costs none.
    /// Red where what waits is asked again at each round of the schedule's decisions: its cost grows by more with each
    /// iteration run beside it.
    /// </summary>
    [Fact]
    public async Task WhatWaitsOnAVisitToTurn_CostsTheSame_HoweverMuchRunsBesideIt()
    {
        foreach (var held in new[] { HeldBeside.Carry, HeldBeside.Planning })
        {
            var more = new long[3];

            for (var at = 0; at < 3; at++)
            {
                var iterations = (at + 1) * 12;
                more[at] = await SpunBesideAsync(held, iterations, amended: true) - await SpunBesideAsync(held, iterations, amended: false);
            }

            Assert.True(more[0] > 0, $"{held}: the update cost nothing more");
            var filed = held == HeldBeside.Carry ? 2 * 12 : 0;
            Assert.Equal([more[0], more[0] + filed, more[0] + (2 * filed)], more);
        }
    }

    /// <summary>
    /// Whether the scope the planning step is in stands, while the run is held for that step, is read once and read anew only
    /// as a visit of a group around it turns (<c>FlowCoordinator.StandsForThePlanning</c>), never walked at each round of the
    /// schedule's decisions: four more steps beside the planning step, in its own block, ending one by one while it plans,
    /// cost as much more than four more in the same run handed no update, however deep the planning is nested - each step
    /// counted (<see cref="DssHarness.Core.Work"/>), never a clock, so what the steps beside cost by themselves at each depth
    /// is the same in both. Red where the scope is walked at each round: each step ending beside the planning costs a walk
    /// as deep as the planning.
    /// </summary>
    [Fact]
    public async Task WhetherThePlanningStands_IsReadOnceWhileTheRunIsHeldForIt_HoweverDeepItIsNested()
    {
        var more = new long[3];

        for (var at = 0; at < 3; at++)
        {
            var depth = (at + 1) * 2;
            var planned = await PlannedBesideAsync(depth, 8, amended: true) - await PlannedBesideAsync(depth, 4, amended: true);
            var unplanned = await PlannedBesideAsync(depth, 8, amended: false) - await PlannedBesideAsync(depth, 4, amended: false);
            more[at] = planned - unplanned;
        }

        Assert.Equal([more[0], more[0], more[0]], more);
    }

    /// <summary>
    /// A redirect owed outside the scope a plan update is planned in, which the run's hold keeps from being made, is passed
    /// over once and looked at again only once the run is held otherwise (<c>FlowCoordinator.RedirectToMake</c>,
    /// <c>OwedRedirects.PassOver</c>), never at each round of the schedule's decisions while the hold stands: four more steps
    /// beside the planning step, ending one by one while it plans, cost as much more than four with two, four or six such
    /// redirects owed - each step counted (<see cref="DssHarness.Core.Work"/>), never a clock. Red where every redirect owed
    /// is read again at each round while the run is held: each step ending beside the planning costs a look at every one.
    /// </summary>
    [Fact]
    public async Task RedirectsTheHoldPassesOver_CostNothingMoreAtEachRound_HoweverManyAreOwed()
    {
        var more = new long[3];

        for (var at = 0; at < 3; at++)
        {
            var redirects = (at + 1) * 2;
            more[at] = await RedirectedBesideAsync(redirects, 8) - await RedirectedBesideAsync(redirects, 4);
        }

        Assert.True(more[0] > 0, "four more steps beside the planning cost nothing");
        Assert.Equal([more[0], more[0], more[0]], more);
    }

    /// <summary>
    /// Counts a run of <see cref="LoopOwedWork"/> handed an update while <paramref name="beside"/> steps beside its planning
    /// step and the handlers of <paramref name="redirects"/> failed steps outside its planning are at work, each handler
    /// sending its step back: the handlers end once the planning step is raised, so each redirect is decided while the run
    /// is held for it, outside the scope it is planned in; the steps beside it then end one by one while it plans, and it
    /// ends once they all have - the redirects made then - to the run's end: the steps it took
    /// (<see cref="DssHarness.Core.Work.CountedAsync"/>). Six such steps are declared, each with its handler, whatever
    /// <paramref name="redirects"/> is, and that many of them fail - the rest pass, their handlers never raised - and eight
    /// steps beside the planning, whatever <paramref name="beside"/> is, that many of them ending while it plans and the rest
    /// as they start, before the update is handed: the flow is the same in every run, so what each pass costs by the flow's
    /// size alone - its status, written whole of every place as the pass ends - is the same in every run too, and what the
    /// runs differ by is where the steps end alone.
    /// </summary>
    private static async Task<long> RedirectedBesideAsync(int redirects, int beside)
    {
        using var temp = new TempDirectory();
        string[] words = ["one", "two", "three", "four", "five", "six", "seven", "eight"];
        var asides = words.Select(word => $"aside-{word}").ToList();
        Assert.InRange(beside, 1, asides.Count);
        var besides = asides.Take(beside).ToList();
        var declared = words.Take(6).Select(word => $"side-{word}").ToList();
        Assert.InRange(redirects, 1, declared.Count);
        var sides = declared.Take(redirects).ToList();
        var check = "      - name: check\n        type: orient\n        dependsOn: [plan]\n";
        Assert.True(LoopOwedWorkYaml.IndexOf(check, StringComparison.Ordinal) is var found && found > 0 && LoopOwedWorkYaml.IndexOf(check, found + 1, StringComparison.Ordinal) < 0, "the flow's one check");
        var flow = new System.Text.StringBuilder(LoopOwedWorkYaml.Replace(
            check,
            check + string.Concat(asides.Select(aside => $"      - name: {aside}\n        type: orient\n        dependsOn: [check]\n")),
            StringComparison.Ordinal));
        _ = flow.Append("\n  - name: others\n    steps:\n");

        foreach (var side in declared)
        {
            _ = flow.Append("      - name: ").Append(side).Append("\n        type: orient\n")
                .Append("      - name: mend").Append(side[4..]).Append("\n        type: orient\n        on: {step: ").Append(side).Append(", outcome: failure}\n        then: ").Append(side).Append('\n');
        }

        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", flow.ToString()) with
        {
            Amend = new FlowAmend("request", 5, null, "planning.planupdate", null, "planning.plan.latest.scope", "work.cycle.items.build", "work.cycle.items.redo", "work.cycle.items.undo", null),
        };
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner();
        var planning = new StepStarts.Gate(runner.Starts);
        var mended = new StepStarts.Gate(runner.Starts);
        var ended = new StepStarts.Gate(runner.Starts);
        _ = runner
            .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"))))
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["ok"] = true, ["problems"] = new JsonArray(), ["items"] = UnionOf(run) }))
            .OnAsync("planupdate", async (run, cancellationToken) =>
            {
                planning.TrySetResult();
                await ended.Hand(cancellationToken);
                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(new JsonArray(Piece("added", Item("two"), "one item more")), Item("one"), Item("two")));
            });

        foreach (var side in declared)
        {
            _ = runner
                .On(side, run => run.Spelling == $"others.{side}" && sides.Contains(side) ? FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it broke") : FlowStepResult.Ended(passed: true, HarnessExit.Success))
                .OnAsync($"mend{side[4..]}", async (run, cancellationToken) =>
                {
                    await planning.Hand(cancellationToken);
                    return FlowStepResult.Ended(passed: true, HarnessExit.Success);
                });
        }

        foreach (var aside in asides.Except(besides))
        {
            // Ends as it starts, before the update is handed: the same step, ended outside the hold.
            _ = runner.On(aside, FlowStepResult.Ended(passed: true, HarnessExit.Success));
        }

        foreach (var aside in besides)
        {
            _ = runner.OnAsync(aside, async (run, cancellationToken) =>
            {
                await mended.Hand(cancellationToken);
                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });
        }

        using (records)
        {
            // The run itself has taken every handler's end before a step beside the planning ends, so each redirect is decided while the
            // run is held, and each of those ends before the planning does, whatever the threads' timing.
            FlowCoordinator coordinator = null!;
            coordinator = CoordinatorOf(definition, runner, records, harness, layout, taken: _ =>
            {
                OpensOnceEnded(mended, coordinator, sides.Select(side => $"others.mend{side[4..]}"));
                OpensOnceEnded(ended, coordinator, besides.Select(aside => $"planning.{aside}"));
            });
            var steps = await DssHarness.Core.Work.CountedAsync(async () =>
            {
                var session = coordinator.RunAsync(Token);

                foreach (var started in asides.Select(aside => $"planning.{aside}").Concat(sides.Select(side => $"others.mend{side[4..]}")))
                {
                    await runner.StartedAsync(started);
                }

                // The steps that end as they start have ended in the run before the update is handed, whatever the threads'
                // timing: the look at the records is no step of the run's, and is held to the test's bound.
                using (var bound = CancellationTokenSource.CreateLinkedTokenSource(Token))
                {
                    bound.CancelAfter(Bound);

                    while (!DssHarness.Core.Work.Uncounted(() => harness.OrchestrationStore.ReadSpeltFlow(layout) is { } flow
                        && asides.Except(besides).All(aside => flow.Steps.Any(step => step.Instance == $"planning.{aside}" && step.State == nameof(FlowInstanceState.Done)))))
                    {
                        await Task.Delay(TimeSpan.FromMilliseconds(5), bound.Token);
                    }
                }

                Assert.Equal(new FlowWeighed(FlowHandedOver.Taken), await coordinator.Weighed(coordinator.OfferAmendmentAsync("build one more")));
                var end = await coordinator.Ends(session);
                Assert.True(FlowRunStatus.Done == end.Status, end.Summary);
            });

            // Every handler ended while the run was held for the planning, so its redirect was owed there; each was made
            // once the plan stood, and the step it sent back ran again.
            var planner = coordinator.Instances["planning.planupdate"];
            Assert.Equal(FlowInstanceState.Done, planner.State);
            Assert.All(sides, side => Assert.True(coordinator.Instances[$"others.mend{side[4..]}"].EndedIn < planner.EndedIn, $"'mend{side[4..]}' ended after the planning"));
            Assert.All(asides, aside => Assert.True(coordinator.Instances[$"planning.{aside}"].EndedIn < planner.EndedIn, $"'{aside}' ended after the planning"));
            Assert.Equal(
                sides.Select(side => $"others.{side}+2").Order(StringComparer.Ordinal),
                runner.Started.Where(started => started.StartsWith("others.side-", StringComparison.Ordinal) && started.EndsWith("+2", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
            Assert.All(sides, side => Assert.True(runner.Started.IndexOf($"others.{side}+2") > runner.Started.IndexOf("planning.planupdate"), $"'{side}' ran again before the planning"));
            return steps;
        }
    }

    /// <summary>
    /// Counts a run of <see cref="LoopOwedWork"/> whose planning and work are nested in <paramref name="depth"/> blocks, with
    /// <paramref name="beside"/> steps in the planning's own block after a question there: the run asks it and stops, is
    /// handed an update where <paramref name="amended"/> and the answer, and goes on - the update's planning step raised, and
    /// the steps beside it each starting once it has and ending while it plans, which ends once they all have; with no update
    /// they end as they start - to its end: the steps it took (<see cref="DssHarness.Core.Work.CountedAsync"/>).
    /// </summary>
    private static async Task<long> PlannedBesideAsync(int depth, int beside, bool amended)
    {
        using var temp = new TempDirectory();
        string[] words = ["one", "two", "three", "four", "five", "six", "seven", "eight"];
        var rings = words.Take(depth).Select(word => $"ring-{word}").ToList();
        var asides = words.Take(beside).Select(word => $"aside-{word}").ToList();
        var top = LoopOwedWorkYaml.IndexOf("  - name: planning\n", StringComparison.Ordinal);
        var work = LoopOwedWorkYaml.IndexOf("  - name: work\n", StringComparison.Ordinal);
        var end = LoopOwedWorkYaml.IndexOf("  - name: survey\n", StringComparison.Ordinal);
        Assert.True(top > 0 && work > top && end > work, "the planning and the work of the flow");
        var inner = new System.Text.StringBuilder(LoopOwedWorkYaml[top..work])
            .Append("      - name: gate\n        type: pause\n        question: go on?\n        options: [go]\n        dependsOn: [check]\n");

        foreach (var aside in asides)
        {
            _ = inner.Append("      - name: ").Append(aside).Append("\n        type: orient\n        dependsOn: [gate]\n");
        }

        _ = inner.Append(LoopOwedWorkYaml[work..end]);
        var flow = new System.Text.StringBuilder(LoopOwedWorkYaml[..top]);

        for (var ring = 0; ring < depth; ring++)
        {
            var indent = new string(' ', 4 * ring);
            _ = flow.Append(indent).Append("  - name: ").Append(rings[ring]).Append("\n").Append(indent).Append("    steps:\n");
        }

        foreach (var line in inner.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            _ = flow.Append(new string(' ', 4 * depth)).Append(line).Append('\n');
        }

        var path = string.Join('.', rings);
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", flow.ToString()) with
        {
            Amend = new FlowAmend("request", 5, null, $"{path}.planning.planupdate", null, "planning.plan.latest.scope", $"{path}.work.cycle.items.build", $"{path}.work.cycle.items.redo", $"{path}.work.cycle.items.undo", null),
        };
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = new FakeRunner();
        var planning = new StepStarts.Gate(runner.Starts);
        var ended = new StepStarts.Gate(runner.Starts);
        _ = runner
            .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"))))
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["ok"] = true, ["problems"] = new JsonArray(), ["items"] = UnionOf(run) }))
            .OnAsync("planupdate", async (run, cancellationToken) =>
            {
                planning.TrySetResult();
                await ended.Hand(cancellationToken);
                return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(new JsonArray(Piece("added", Item("two"), "one item more")), Item("one"), Item("two")));
            });

        foreach (var aside in asides)
        {
            _ = runner.OnAsync(aside, async (run, cancellationToken) =>
            {
                if (amended)
                {
                    await planning.Hand(cancellationToken);
                }

                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });
        }

        using (records)
        {
            // The planning ends once the run itself has taken the end of every step beside it, whatever the threads' timing.
            FlowCoordinator coordinator = null!;
            coordinator = CoordinatorOf(definition, runner, records, harness, layout, taken: _ => OpensOnceEnded(ended, coordinator, asides.Select(aside => $"{path}.planning.{aside}")));
            var steps = await DssHarness.Core.Work.CountedAsync(async () =>
            {
                _ = await coordinator.EndsAsync(Token);

                if (amended)
                {
                    Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("build one more", "amend-orchestrator-request", out var problem), problem ?? "taken");
                }

                AnswerTo(coordinator, "go on?", "go");
                _ = await coordinator.EndsAsync(Token);
            });

            // Every step beside ended; where an update was handed over, while it was planned.
            Assert.All(asides, aside => Assert.Equal(FlowInstanceState.Done, coordinator.Instances[$"{path}.planning.{aside}"].State));

            if (amended)
            {
                var planner = coordinator.Instances[$"{path}.planning.planupdate"];
                Assert.Equal(FlowInstanceState.Done, planner.State);
                Assert.All(asides, aside => Assert.True(coordinator.Instances[$"{path}.planning.{aside}"].EndedIn < planner.EndedIn, $"'{aside}' ended after the planning"));
            }

            return steps;
        }
    }

    /// <summary>
    /// The waits of an owner that takes what woke (<c>FlowWokenWaits</c>, the work held back while its scope stood no more,
    /// <c>FlowCoordinator._heldCarries</c>) list each one woken, once for each waking, until the owner takes them; what woke
    /// waits no more. An owner that asks only whether something waits - the plan update whose planning waits for a visit,
    /// <c>FlowCoordinator._planWaits</c> - holds waits of the other kind (<c>FlowAskedWaits</c>), which have no list a turn
    /// could grow. Red where the listing kind lists nothing that woke: held work is never carried again.
    /// </summary>
    [Fact]
    public void WhatIsWoken_IsListedForAnOwnerThatTakesIt_OnceForEachWaking()
    {
        var waits = new FlowWokenWaits<string>(StringComparer.Ordinal);
        var place = new object();

        for (var turn = 0; turn < 3; turn++)
        {
            waits.Wait("u1", [place]);
            Assert.True(waits.Waits("u1"));
            waits.Turned(place);
            Assert.False(waits.Waits("u1"));
        }

        Assert.True(waits.Woke);
        Assert.Equal(["u1", "u1", "u1"], waits.TakeWoken());
        Assert.False(waits.Woke);
        Assert.Empty(waits.TakeWoken());
    }

    /// <summary>
    /// The waits of an owner that asks only whether something waits (<c>FlowAskedWaits</c>) tell it that by
    /// <c>Waits</c> alone: one kept waiting waits until what it waits on turns, and waits again once kept again. Red where a
    /// turn leaves it waiting: the plan update would wait for ever on a visit that came.
    /// </summary>
    [Fact]
    public void WhatWaitsForAnOwnerThatAsksOnlyWhetherItWaits_WaitsUntilWhatItWaitsOnTurns()
    {
        var waits = new FlowAskedWaits<string>(StringComparer.Ordinal);
        var (place, other) = (new object(), new object());

        for (var turn = 0; turn < 3; turn++)
        {
            waits.Wait("u1", [place]);
            waits.Turned(other);
            Assert.True(waits.Waits("u1"));
            waits.Turned(place);
            Assert.False(waits.Waits("u1"));
        }
    }

    /// <summary>
    /// One that waits under two keys, woken through one of them again and again and kept waiting again under both each
    /// time, is kept once under the other: that one's turn costs two steps - the one it wakes, and the key it lets it go
    /// of - however often the first turned (<c>FlowWokenWaits</c>, each step counted by <see cref="DssHarness.Core.Work"/>,
    /// never a clock). Red where each keeping again adds it once more under the key that did not turn: its turn costs as many
    /// steps as the other turned.
    /// </summary>
    [Fact]
    public void OneWokenThroughAKeyAgainAndAgain_IsKeptOnceUnderTheOther_HoweverOftenThatTurned()
    {
        var steps = new long[3];

        for (var at = 0; at < 3; at++)
        {
            var waits = new FlowWokenWaits<string>(StringComparer.Ordinal);
            var (inner, outer) = (new object(), new object());
            waits.Wait("u1", [inner, outer]);

            for (var turn = 0; turn < (at + 1) * 10; turn++)
            {
                waits.Turned(inner);
                Assert.Equal(["u1"], waits.TakeWoken());
                waits.Wait("u1", [inner, outer]);
            }

            steps[at] = DssHarness.Core.Work.Counted(() => waits.Turned(outer));
            Assert.Equal(["u1"], waits.TakeWoken());
        }

        Assert.Equal([2L, 2L, 2L], steps);
    }

    /// <summary>
    /// One woken through one key waits no more under any other it waited under (<c>FlowTurnWaits.Turned</c>): as many as the
    /// size, each waiting under a key of its own and one they share, each woken through its own and never kept again, leave
    /// the shared key holding none - its turn wakes nothing and costs no step - and each waking costs a step for the one it
    /// wakes and one for each other key it waited under, whatever the size (each step counted by
    /// <see cref="DssHarness.Core.Work"/>, never a clock). Red where a woken one is left under the keys that did not turn:
    /// the shared key holds every one that ever woke, so what it holds grows for the run, and its turn costs a step for each.
    /// </summary>
    [Fact]
    public void OneWokenThroughAKey_IsLetGoOfEveryOtherKeyItWaitedUnder()
    {
        var shared = new long[3];
        var waking = new long[3];

        for (var at = 0; at < 3; at++)
        {
            var size = (at + 1) * 3;
            var waits = new FlowWokenWaits<string>(StringComparer.Ordinal);
            var common = new object();
            var own = Enumerable.Range(0, size).Select(_ => new object()).ToList();
            var names = Enumerable.Range(0, size).Select(index => $"u{index.ToString(System.Globalization.CultureInfo.InvariantCulture)}").ToList();

            for (var index = 0; index < size; index++)
            {
                waits.Wait(names[index], [own[index], common]);
            }

            for (var index = 0; index < size; index++)
            {
                var (key, name) = (own[index], names[index]);
                waking[at] += DssHarness.Core.Work.Counted(() => waits.Turned(key));
                Assert.Equal([name], waits.TakeWoken());
                Assert.False(waits.Waits(name));
            }

            shared[at] = DssHarness.Core.Work.Counted(() => waits.Turned(common));
            Assert.False(waits.Woke);
        }

        Assert.Equal([0L, 0L, 0L], shared);
        Assert.Equal([6L, 12L, 18L], waking);
    }

    /// <summary>What waits beside the loop of <see cref="WhatWaitsOnAVisitToTurn_CostsTheSame_HoweverMuchRunsBesideIt"/>.</summary>
    private enum HeldBeside
    {
        /// <summary>The work an update owes the loop <c>work.cycle</c>, while <c>work</c> asks over the failure of its member <c>side</c>.</summary>
        Carry,

        /// <summary>The planning of an update, while <c>planning</c> asks over the failure of its member <c>pside</c>.</summary>
        Planning,
    }

    /// <summary>
    /// Counts a run of <see cref="LoopOwedWork"/> whose group asks over a failure (<paramref name="held"/>), handed an update
    /// where <paramref name="amended"/>, with a loop <c>spin</c> of <paramref name="iterations"/> beside it once its gate is
    /// answered, to that loop's bound: the steps it took (<see cref="DssHarness.Core.Work.CountedAsync"/>).
    /// </summary>
    private static async Task<long> SpunBesideAsync(HeldBeside held, int iterations, bool amended)
    {
        using var temp = new TempDirectory();
        var owed = LoopOwedWork();
        var flow = held == HeldBeside.Carry
            ? LoopOwedWorkYaml
                .Replace("  - name: work\n    dependsOn: [planning]\n    steps:\n", "  - name: work\n    dependsOn: [planning]\n    onFailure: pause\n    steps:\n", StringComparison.Ordinal)
                .Replace("                outputs: out.json\n  - name: survey\n", "                outputs: out.json\n      - name: side\n        type: orient\n        dependsOn: [cycle]\n  - name: survey\n", StringComparison.Ordinal)
            : LoopOwedWorkYaml
                .Replace("  - name: planning\n    steps:\n", "  - name: planning\n    onFailure: pause\n    steps:\n", StringComparison.Ordinal)
                .Replace("        type: orient\n        dependsOn: [plan]\n", "        type: orient\n        dependsOn: [plan]\n      - name: pside\n        type: orient\n        dependsOn: [check]\n", StringComparison.Ordinal);
        Assert.Equal(
            (true, true),
            (flow.Contains("    onFailure: pause\n", StringComparison.Ordinal), flow.Contains(held == HeldBeside.Carry ? "      - name: side\n" : "      - name: pside\n", StringComparison.Ordinal)));
        var definition = WorkflowFileParser.Parse(
            "workflows/flow/flow.yml",
            flow.Replace(
                "  - name: survey\n    type: orient\n  - name: finish\n    type: orient\n    dependsOn: [work, survey]",
                "  - name: gate\n    type: pause\n    question: spin?\n    options: [go]\n  - name: spin\n    dependsOn: [gate]\n    repeat:\n      until: 'false'\n      maxIterations: " + iterations.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\n    steps:\n      - name: turn\n        type: orient",
                StringComparison.Ordinal)) with
        {
            Amend = owed.Amend,
        };
        Assert.NotNull(definition.Steps.SingleOrDefault(step => step.Name == "spin"));
        var (harness, layout, records) = Records("r1", temp.Path, definition);
        var runner = LoopOwedWorkRunner(out _)
            .On(held == HeldBeside.Carry ? "side" : "pside", FlowStepResult.Ended(passed: false, HarnessExit.CommandFailed, "it broke"));

        using (records)
        {
            // Each asking of the advisor ends on the loop's own turn: one that ended after the loop had waited again would cost it one
            // pass more, to take the advice alone, in one run and not in another.
            var coordinator = CoordinatorOf(definition, runner, records, harness, layout, startAsking: asking => asking());
            var steps = await DssHarness.Core.Work.CountedAsync(async () =>
            {
                _ = await coordinator.EndsAsync(Token);

                if (amended)
                {
                    Assert.True(FlowHandedOver.Taken == coordinator.AmendmentHandedOver("build one more", "amend-orchestrator-request", out var problem), problem ?? "taken");
                    _ = await coordinator.EndsAsync(Token);
                }

                AnswerTo(coordinator, "spin?", "go");
                _ = await coordinator.EndsAsync(Token);
            });

            // The loop beside ran every iteration and asks at its bound, and the group still asks over its failure: paused on
            // that question, as a step whose own failure asks stands (FlowCoordinator.WaitOn).
            var failing = held == HeldBeside.Carry ? "work" : "planning";
            Assert.Equal((FlowInstanceState.Paused, FlowInstanceState.Paused), (coordinator.Instances["spin"].State, coordinator.Instances[failing].State));
            Assert.Equal(["failure", "loopBound"], coordinator.OpenQuestions.Select(asked => asked.Kind).Order(StringComparer.Ordinal));

            if (amended)
            {
                // The update waited all the while: done, its work held off the loop; or under way, its planning not raised.
                var update = UpdatesOf(harness, layout).Updates.Single();
                Assert.Equal(held == HeldBeside.Carry ? FlowUpdateStates.Done : FlowUpdateStates.UnderWay, update.State);
                Assert.DoesNotContain(
                    coordinator.Instances.Values,
                    instance => held == HeldBeside.Carry ? instance.Spelling.StartsWith("work.cycle#2", StringComparison.Ordinal) : instance.Step.Name == "planupdate");
            }

            return steps;
        }
    }

    /// <summary>
    /// The flow of <see cref="ALoopAnUpdateOwesWork_RunsAgainWithTheGroupAroundIt_AndWhatComesAfterWaits"/>: a plan whose
    /// items a loop inside the group <c>work</c> builds, its until true after one iteration, and <c>finish</c> after that group
    /// and <c>survey</c>.
    /// </summary>
    private static WorkflowDefinition LoopOwedWork()
        => WorkflowFileParser.Parse("workflows/flow/flow.yml", LoopOwedWorkYaml) with
        {
            Amend = new FlowAmend("request", 5, null, "planning.planupdate", "check", "planning.plan.latest.scope", "work.cycle.items.build", "work.cycle.items.redo", "work.cycle.items.undo", null),
        };

    /// <summary>The workflow file of <see cref="LoopOwedWork"/>, before its <c>amend</c> block.</summary>
    private const string LoopOwedWorkYaml = """
            name: flow
            inputs:
              - name: request
            steps:
              - name: planning
                steps:
                  - name: plan
                    type: reason
                    agent: planner
                    prompt: plan.md
                    outputs: plan.json
                  - name: planupdate
                    type: reason
                    resume: plan
                    prompt: plan-update.md
                    outputs: plan.json
                  - name: check
                    type: orient
                    dependsOn: [plan]
              - name: work
                dependsOn: [planning]
                steps:
                  - name: cycle
                    repeat:
                      until: 'true'
                      maxIterations: 2
                    steps:
                      - name: item-check
                        type: validate-plan
                        items: 'planning.plan.latest.items'
                      - name: items
                        dependsOn: [item-check]
                        forEach: 'item-check.items'
                        steps:
                          - name: build
                            type: reason
                            agent: builder
                            prompt: build.md
                            outputs: out.json
                          - name: redo
                            type: reason
                            agent: builder
                            prompt: redo.md
                            outputs: out.json
                          - name: undo
                            type: reason
                            agent: builder
                            prompt: undo.md
                            outputs: out.json
              - name: survey
                type: orient
              - name: finish
                type: orient
                dependsOn: [work, survey]
            """;

    /// <summary>
    /// The runner of <see cref="LoopOwedWork"/>: the update adds the item <c>two</c>, and each build of the loop's second
    /// iteration waits for <paramref name="built"/>.
    /// </summary>
    /// <param name="built">The hand the second iteration's builds are held on.</param>
    private static FakeRunner LoopOwedWorkRunner(out StepStarts.Gate built)
    {
        var runner = new FakeRunner();
        var held = built = new StepStarts.Gate(runner.Starts);

        return runner
            .On("plan", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(Item("one"))))
            .On("planupdate", _ => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: Concluded(new JsonArray(Piece("added", Item("two"), "one item more")), Item("one"), Item("two"))))
            .On("item-check", run => FlowStepResult.Ended(passed: true, HarnessExit.Success, output: new JsonObject { ["ok"] = true, ["problems"] = new JsonArray(), ["items"] = UnionOf(run) }))
            .OnAsync("build", async (run, cancellationToken) =>
            {
                if (run.Spelling.StartsWith("work.cycle#2", StringComparison.Ordinal))
                {
                    await held.Hand(cancellationToken);
                }

                return FlowStepResult.Ended(passed: true, HarnessExit.Success);
            });
    }

    /// <summary>
    /// An update whose plan is judged by a loop that fails - its until cannot be read over the plan - is given up, saying why:
    /// nothing judges the plan any more, nothing of it is placed, and the run goes on with the plan as it was. Red where the
    /// loop is held open with the planning: the run would be held for ever on a loop that can neither end nor go round again.
    /// </summary>
    [Fact]
    public async Task AnUpdateWhoseJudgingLoopFailed_IsGivenUp_SayingWhy()
    {
        using var temp = new TempDirectory();
        var definition = JudgedBy(Judged.Replace("approval.answer == 'approve'\"", "approval.answer == 'approve' && plan.latest.settled\"", StringComparison.Ordinal));
        var (harness, layout, records) = Records("r1", temp.Path, definition);

        static FlowStepResult Settled(JsonNode settled, params JsonNode?[] items)
        {
            var plan = Concluded(items)!.AsObject();
            plan["settled"] = settled;
            return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: plan);
        }

        var runner = PlanningAgain()
            .On("plan", _ => Settled(true, Item("one")))
            .On("plan-update", _ => Settled("nearly", Item("one"), Item("two")));

        using (records)
        {
            var coordinator = CoordinatorOf(definition, runner, records, harness, layout);
            _ = await AmendedOnceAnItemIsBuiltAsync(coordinator, runner);
            _ = await coordinator.EndsAsync(Token);
            AnswerTo(coordinator, "build it?", "approve");
            _ = await coordinator.EndsAsync(Token);

            var update = UpdatesOf(harness, layout).Updates.Single();

            Assert.Equal(
                (FlowUpdateStates.Failed, $"its plan never passed 'planning', which failed ({HarnessExit.ConfigInvalid}: expression 'repeat.until' of 'planning#1': 'plan.latest.settled' is a text, and nothing is read as true or as false but true and false): the request is recorded and no plan holds it"),
                (update.State, update.Why));
            Assert.Null(harness.OrchestrationStore.ReadSpeltFlow(layout)!.Hold);

            AnswerTo(coordinator, "ship it?", "go");
            Assert.Equal(FlowRunStatus.Done, (await coordinator.EndsAsync(Token)).Status);
        }

        Assert.DoesNotContain(runner.Started, started => started.StartsWith("rounds.items[1]", StringComparison.Ordinal));
    }
}
